using JobFinder.Web.Components;
using JobFinder.Web.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddDbContextFactory<JobDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Jobs")));

// The Map page keeps its cached district outlines in a separate database (districts.db).
builder.Services.AddDbContextFactory<DistrictDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Districts") ?? "Data Source=districts.db"));

// Nominatim (OpenStreetMap search) asks for an identifying User-Agent and at most one request per second.
builder.Services.AddHttpClient("nominatim", c =>
{
    c.BaseAddress = new Uri("https://nominatim.openstreetmap.org/");
    c.DefaultRequestHeaders.UserAgent.ParseAdd("JobFinder/1.8.2 (personal job search tool; https://github.com/GLUR-DEV/job-finder)");
    c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
});
builder.Services.AddSingleton<SuburbBoundaries>();
builder.Services.AddSingleton<TradeMeBoundaries>();
builder.Services.AddSingleton<DistrictLookupService>();

// The automatic watch keeps its settings in its own database (watch.db) and notifies through the public ntfy.sh server.
builder.Services.AddDbContextFactory<WatchDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Watch") ?? "Data Source=watch.db"));
builder.Services.AddHttpClient("ntfy", c =>
{
    c.BaseAddress = new Uri(NtfyClient.Server + "/");
    c.DefaultRequestHeaders.UserAgent.ParseAdd("JobFinder (personal job search tool; https://github.com/GLUR-DEV/job-finder)");
});
builder.Services.AddSingleton<NtfyClient>();
builder.Services.AddSingleton<WatchService>();

// Cover letters: the CV, Gemini settings and saved letters live in their own database (documents.db).
builder.Services.AddDbContextFactory<DocumentsDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Documents") ?? "Data Source=documents.db"));
builder.Services.AddHttpClient("gemini", c =>
{
    c.BaseAddress = new Uri(GeminiClient.BaseUrl);
    c.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddSingleton<GeminiClient>();
builder.Services.AddSingleton<CoverLetterService>();
builder.Services.AddSingleton<CvService>();

// Cover letter templates (Word files with {{placeholders}}) and the PDF made from them by LibreOffice.
builder.Services.AddSingleton<TemplateService>();
builder.Services.AddSingleton<PdfConverter>();
builder.Services.AddSingleton<CoverLetterExport>();

// Sent applications, shown on the Progress page, live in their own database (applications.db).
builder.Services.AddDbContextFactory<ApplicationsDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Applications") ?? "Data Source=applications.db"));
builder.Services.AddSingleton<ApplicationService>();

// Deleting picked jobs from the Jobs and Favourites pages, and wiping tables on the Data settings page.
builder.Services.AddSingleton<JobDeletionService>();
builder.Services.AddSingleton<DataWipeService>();

var app = builder.Build();

// Create the SQLite file and tables on first run.
using (var scope = app.Services.CreateScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<JobDbContext>>();
    using var db = factory.CreateDbContext();
    db.Database.EnsureCreated();

    var districtFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<DistrictDbContext>>();
    using var districtDb = districtFactory.CreateDbContext();
    districtDb.Database.EnsureCreated();

    var watchFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<WatchDbContext>>();
    using var watchDb = watchFactory.CreateDbContext();
    watchDb.Database.EnsureCreated();
    WatchSchema.Upgrade(watchDb);   // adds columns that came after the first watch.db, keeping existing settings

    var docsFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<DocumentsDbContext>>();
    using var docsDb = docsFactory.CreateDbContext();
    docsDb.Database.EnsureCreated();
    DocumentsSchema.Upgrade(docsDb);   // adds the CVs table to an older documents.db and moves the old CV into it

    var applicationsFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationsDbContext>>();
    using var applicationsDb = applicationsFactory.CreateDbContext();
    applicationsDb.Database.EnsureCreated();

    // Replace any circles or "not found" results from earlier runs with official Auckland suburb outlines.
    scope.ServiceProvider.GetRequiredService<DistrictLookupService>().ApplyOfficialBoundaries();
}

app.UseAntiforgery();
app.MapStaticAssets();

// API used by the Chrome extension. Accepts a JSON array of jobs and upserts them by id.
app.MapPost("/api/jobs", async (List<JobDto> incoming, IDbContextFactory<JobDbContext> factory) =>
{
    await using var db = await factory.CreateDbContextAsync();
    var r = await JobIngest.UpsertAsync(db, incoming, DateTime.UtcNow);
    return Results.Ok(new { received = r.Received, added = r.Added, updated = r.Updated, skipped = r.Skipped });
}).DisableAntiforgery();

// The automatic watch. The extension scrape buttons tell the site which SEEK search to watch,
// and the extension then polls /claim to find out when a scan is due.
app.MapPost("/api/watch/url", async (WatchUrlDto dto, WatchService watch) =>
    await watch.SetSearchUrlAsync(dto.Url)
        ? Results.Ok(new { saved = true })
        : Results.BadRequest(new { error = "Not a SEEK search link." })).DisableAntiforgery();

app.MapPost("/api/watch/claim", async (WatchService watch) =>
{
    var claim = await watch.ClaimAsync();
    return Results.Ok(claim is null
        ? new { run = false, runId = "", url = "", source = "" }
        : new { run = true, runId = claim.RunId, url = claim.Url, source = claim.Source });
}).DisableAntiforgery();

app.MapPost("/api/watch/results", async (WatchResultDto dto, WatchService watch) =>
    await watch.CompleteAsync(dto)
        ? Results.Ok(new { saved = true })
        : Results.Conflict(new { error = "That scan is no longer the current one." })).DisableAntiforgery();

// Jobs waiting for the extension to scrape their detail page.
app.MapGet("/api/queue", async (IDbContextFactory<JobDbContext> factory) =>
{
    await using var db = await factory.CreateDbContextAsync();
    var items = await db.QueuedJobs
        .OrderBy(q => q.QueuedAt)
        .Select(q => new { id = q.JobId, url = q.Job!.Url })
        .ToListAsync();
    return Results.Ok(items);
});

// Receives one job's detail page from the extension and takes the job off the queue.
app.MapPost("/api/job-details", async (JobDetailDto dto, IDbContextFactory<JobDbContext> factory) =>
{
    var id = dto.Id?.Trim();
    if (string.IsNullOrEmpty(id))
        return Results.BadRequest(new { error = "Missing job id." });

    await using var db = await factory.CreateDbContextAsync();
    if (!await db.Jobs.AnyAsync(j => j.Id == id))
        return Results.NotFound(new { error = "Unknown job id. Send the job to the site first." });

    var detail = await db.JobDetails.FindAsync(id);
    if (detail is null)
    {
        detail = new JobDetail { JobId = id };
        db.JobDetails.Add(detail);
    }
    JobDetailMapper.Apply(detail, dto, DateTime.UtcNow);

    var queued = await db.QueuedJobs.FindAsync(id);
    if (queued is not null) db.QueuedJobs.Remove(queued);

    await db.SaveChangesAsync();
    return Results.Ok(new { id, saved = true });
}).DisableAntiforgery();

// Downloads a saved cover letter as a Word file. ?template=<id> puts it into one of the uploaded templates.
app.MapGet("/api/cover-letters/{jobId}/docx", async (string jobId, string? template, IDbContextFactory<DocumentsDbContext> docsFactory, IDbContextFactory<JobDbContext> jobsFactory, CoverLetterExport export) =>
{
    await using var docs = await docsFactory.CreateDbContextAsync();
    var letter = await docs.CoverLetters.AsNoTracking().FirstOrDefaultAsync(c => c.JobId == jobId);
    if (letter is null) return Results.NotFound(new { error = "No saved cover letter for that job." });

    await using var jobs = await jobsFactory.CreateDbContextAsync();
    var job = await jobs.Jobs.AsNoTracking().Include(j => j.Detail).FirstOrDefaultAsync(j => j.Id == jobId);

    try
    {
        return Results.File(await export.DocxAsync(letter.Text, job, template), CoverLetterExport.DocxMime, CoverLetterService.FileName(job));
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

// Downloads an uploaded cover letter template as it was uploaded.
app.MapGet("/api/cover-letter-templates/{id}/docx", async (string id, TemplateService templates) =>
    await templates.DocxAsync(id) is { } docx
        ? Results.File(docx, CoverLetterExport.DocxMime, await templates.NameAsync(id) ?? "Template.docx")
        : Results.NotFound(new { error = "No such template." }));

// Shows an uploaded CV in the PDF view on the Documents page.
app.MapGet("/api/cvs/{id}/pdf", async (string id, CvService cvs) =>
    await cvs.PdfAsync(id) is { } pdf
        ? Results.File(pdf, "application/pdf")
        : Results.NotFound(new { error = "No PDF for that CV." }));

app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

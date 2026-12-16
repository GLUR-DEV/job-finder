using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace JobFinder.Web.Data;

/// <summary>Records sent applications and moves them between Application sent, Responded and Rejected.</summary>
public class ApplicationService(
    IDbContextFactory<ApplicationsDbContext> applicationsFactory,
    IDbContextFactory<JobDbContext> jobsFactory,
    IDbContextFactory<DocumentsDbContext> docsFactory)
{
    /// <summary>
    /// Records that an application was sent, keeping a copy of the job ad and any saved cover letter.
    /// Only favourites (jobs with scraped details) can be marked as sent, so anything else is ignored.
    /// The job also comes off the detail scrape queue. Does nothing if it is already recorded.
    /// </summary>
    public async Task MarkSentAsync(string jobId, DateTime sentAtUtc)
    {
        await using var db = await applicationsFactory.CreateDbContextAsync();
        if (await db.Applications.AnyAsync(a => a.JobId == jobId)) return;

        await using var jobs = await jobsFactory.CreateDbContextAsync();
        var job = await jobs.Jobs.AsNoTracking().Include(j => j.Detail).FirstOrDefaultAsync(j => j.Id == jobId);
        if (job?.Detail is null) return;

        await using var docs = await docsFactory.CreateDbContextAsync();
        var letter = await docs.CoverLetters.AsNoTracking().FirstOrDefaultAsync(c => c.JobId == jobId);

        db.Applications.Add(new JobApplication
        {
            JobId = job.Id,
            Source = job.Source,
            Title = job.Title,
            Company = job.Company != "" ? job.Company : job.Detail?.Advertiser ?? "",
            Location = job.Location,
            Url = job.Url,
            Status = ApplicationStatus.Sent,
            SentAt = sentAtUtc,
            CoverLetter = letter?.Text ?? "",
            AdJson = JsonSerializer.Serialize(Snapshot(job)),
        });
        await db.SaveChangesAsync();

        await jobs.QueuedJobs.Where(q => q.JobId == jobId).ExecuteDeleteAsync();
    }

    /// <summary>The job ad as label and value rows: the job's own page if it was scraped, then the search card.</summary>
    private static List<Row> Snapshot(Job job)
    {
        var rows = new List<Row>();
        if (job.Detail is not null) rows.AddRange(JobDisplay.DetailRows(job.Detail, job.Source));
        rows.AddRange(JobDisplay.JobRows(job));

        // Empty values add nothing to a kept copy.
        return rows.Where(r => r.Value != "").ToList();
    }

    public static List<Row> AdRows(JobApplication a) =>
        a.AdJson == "" ? new() : JsonSerializer.Deserialize<List<Row>>(a.AdJson) ?? new();

    /// <summary>Every application, newest first.</summary>
    public async Task<List<JobApplication>> AllAsync()
    {
        await using var db = await applicationsFactory.CreateDbContextAsync();
        return await db.Applications.AsNoTracking().OrderByDescending(a => a.SentAt).ToListAsync();
    }

    public async Task<ApplicationIndex> IndexAsync()
    {
        await using var db = await applicationsFactory.CreateDbContextAsync();
        var marks = await db.Applications
            .Select(a => new ApplicationMark(a.JobId, a.Title, a.Company, a.Status, a.SentAt))
            .ToListAsync();
        return new ApplicationIndex(marks);
    }

    /// <summary>
    /// Moves an application to another column, dating the step. Moving backwards (to correct a mistake)
    /// clears the dates of the steps that are undone.
    /// </summary>
    public async Task SetStatusAsync(string jobId, ApplicationStatus status)
    {
        await using var db = await applicationsFactory.CreateDbContextAsync();
        var a = await db.Applications.FindAsync(jobId);
        if (a is null || a.Status == status) return;

        var now = DateTime.UtcNow;
        switch (status)
        {
            case ApplicationStatus.Sent:
                a.RespondedAt = null;
                a.RejectedAt = null;
                break;
            case ApplicationStatus.Responded:
                a.RespondedAt ??= now;
                a.RejectedAt = null;
                break;
            case ApplicationStatus.Rejected:
                a.RejectedAt = now;
                break;
        }
        a.Status = status;
        await db.SaveChangesAsync();
    }

    public async Task SaveNotesAsync(string jobId, string notes)
    {
        await using var db = await applicationsFactory.CreateDbContextAsync();
        await db.Applications.Where(a => a.JobId == jobId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Notes, notes));
    }

    /// <summary>Forgets an application, for one marked by mistake. Its notes and copies go with it.</summary>
    public async Task RemoveAsync(string jobId)
    {
        await using var db = await applicationsFactory.CreateDbContextAsync();
        await db.Applications.Where(a => a.JobId == jobId).ExecuteDeleteAsync();
    }
}

using Microsoft.EntityFrameworkCore;

namespace JobFinder.Web.Data;

/// <summary>A table (or group of tables) on the Data settings page that can be wiped.</summary>
public enum WipeTarget
{
    Jobs,
    FavouriteDetails,
    DetailQueue,
    MapCache,
    WatchSettings,
    Cvs,
    Templates,
    CoverLetters,
    DocumentSettings,
    Applications,
}

/// <summary>What the Data settings page shows for one wipe target.</summary>
public record WipeItem(WipeTarget Target, string Database, string Title, string Description);

/// <summary>Counts and wipes the data in each database, one table at a time. Nothing is wiped unless asked for by name.</summary>
public class DataWipeService(
    IDbContextFactory<JobDbContext> jobsFactory,
    IDbContextFactory<DistrictDbContext> districtsFactory,
    IDbContextFactory<WatchDbContext> watchFactory,
    IDbContextFactory<DocumentsDbContext> docsFactory,
    IDbContextFactory<ApplicationsDbContext> applicationsFactory)
{
    /// <summary>The databases in the order they are shown, each with its file name (the defaults in appsettings.json).</summary>
    public static readonly IReadOnlyList<(string Database, string Blurb)> Databases = new[]
    {
        ("jobs.db", "Every job the extension has sent, the details scraped for favourites, and the detail scrape queue."),
        ("districts.db", "The map outlines looked up for each location."),
        ("watch.db", "The automatic watch and its phone notification settings."),
        ("documents.db", "Your CVs, cover letter templates, saved cover letters, Gemini key and prompt."),
        ("applications.db", "The jobs marked as sent, shown on the Progress page."),
    };

    public static readonly IReadOnlyList<WipeItem> Items = new[]
    {
        new WipeItem(WipeTarget.Jobs, "jobs.db", "Jobs",
            "Every job on the Jobs page. Their favourite details and queue entries go with them. Saved cover letters and sent applications are kept."),
        new WipeItem(WipeTarget.FavouriteDetails, "jobs.db", "Favourite details",
            "The details scraped from each job's own page. The jobs stay, but they stop being favourites. Saved cover letters are kept."),
        new WipeItem(WipeTarget.DetailQueue, "jobs.db", "Detail scrape queue",
            "The jobs waiting for the extension's Scrape queued details."),

        new WipeItem(WipeTarget.MapCache, "districts.db", "Map location cache",
            "Outlines looked up for each location. They are found again the next time you open the Map page (new lookups take about a second each)."),

        new WipeItem(WipeTarget.WatchSettings, "watch.db", "Watch settings",
            "The on/off switch, interval, saved SEEK and Trade Me searches, notification filters and the ntfy topic. A new topic is made the next time the Watch page opens, so you would need to subscribe to it again."),

        new WipeItem(WipeTarget.Cvs, "documents.db", "CVs",
            "Every uploaded CV, with its text."),
        new WipeItem(WipeTarget.Templates, "documents.db", "Cover letter templates",
            "Every Word template used when downloading a cover letter."),
        new WipeItem(WipeTarget.CoverLetters, "documents.db", "Saved cover letters",
            "Every cover letter saved against a job. Copies kept with sent applications are not affected."),
        new WipeItem(WipeTarget.DocumentSettings, "documents.db", "Gemini API key, model and prompt",
            "Your saved Gemini API key and model, and your edited cover letter prompt (the default prompt is used again)."),

        new WipeItem(WipeTarget.Applications, "applications.db", "Sent applications",
            "Every application on the Progress page, with its notes and the copies of the ad and cover letter."),
    };

    public async Task<int> CountAsync(WipeTarget target)
    {
        switch (target)
        {
            case WipeTarget.Jobs:
            case WipeTarget.FavouriteDetails:
            case WipeTarget.DetailQueue:
            {
                await using var db = await jobsFactory.CreateDbContextAsync();
                return target switch
                {
                    WipeTarget.Jobs => await db.Jobs.CountAsync(),
                    WipeTarget.FavouriteDetails => await db.JobDetails.CountAsync(),
                    _ => await db.QueuedJobs.CountAsync(),
                };
            }
            case WipeTarget.MapCache:
            {
                await using var db = await districtsFactory.CreateDbContextAsync();
                return await db.Districts.CountAsync();
            }
            case WipeTarget.WatchSettings:
            {
                await using var db = await watchFactory.CreateDbContextAsync();
                return await db.Watch.CountAsync();
            }
            case WipeTarget.Cvs:
            case WipeTarget.Templates:
            case WipeTarget.CoverLetters:
            case WipeTarget.DocumentSettings:
            {
                await using var db = await docsFactory.CreateDbContextAsync();
                return target switch
                {
                    WipeTarget.Cvs => await db.Cvs.CountAsync(),
                    WipeTarget.Templates => await db.CoverLetterTemplates.CountAsync(),
                    WipeTarget.CoverLetters => await db.CoverLetters.CountAsync(),
                    _ => await db.Settings.CountAsync(),
                };
            }
            case WipeTarget.Applications:
            {
                await using var db = await applicationsFactory.CreateDbContextAsync();
                return await db.Applications.CountAsync();
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(target));
        }
    }

    /// <summary>Deletes every row in the target's table. Returns how many rows went.</summary>
    public async Task<int> WipeAsync(WipeTarget target)
    {
        switch (target)
        {
            case WipeTarget.Jobs:
            {
                await using var db = await jobsFactory.CreateDbContextAsync();
                await using var tx = await db.Database.BeginTransactionAsync();
                await db.QueuedJobs.ExecuteDeleteAsync();
                await db.JobDetails.ExecuteDeleteAsync();
                var n = await db.Jobs.ExecuteDeleteAsync();
                await tx.CommitAsync();
                return n;
            }
            case WipeTarget.FavouriteDetails:
            {
                // A queued job is waiting to become a favourite, so it isn't touched here.
                await using var db = await jobsFactory.CreateDbContextAsync();
                return await db.JobDetails.ExecuteDeleteAsync();
            }
            case WipeTarget.DetailQueue:
            {
                await using var db = await jobsFactory.CreateDbContextAsync();
                return await db.QueuedJobs.ExecuteDeleteAsync();
            }
            case WipeTarget.MapCache:
            {
                await using var db = await districtsFactory.CreateDbContextAsync();
                return await db.Districts.ExecuteDeleteAsync();
            }
            case WipeTarget.WatchSettings:
            {
                await using var db = await watchFactory.CreateDbContextAsync();
                return await db.Watch.ExecuteDeleteAsync();
            }
            case WipeTarget.Cvs:
            {
                await using var db = await docsFactory.CreateDbContextAsync();
                return await db.Cvs.ExecuteDeleteAsync();
            }
            case WipeTarget.Templates:
            {
                await using var db = await docsFactory.CreateDbContextAsync();
                return await db.CoverLetterTemplates.ExecuteDeleteAsync();
            }
            case WipeTarget.CoverLetters:
            {
                await using var db = await docsFactory.CreateDbContextAsync();
                return await db.CoverLetters.ExecuteDeleteAsync();
            }
            case WipeTarget.DocumentSettings:
            {
                await using var db = await docsFactory.CreateDbContextAsync();
                return await db.Settings.ExecuteDeleteAsync();
            }
            case WipeTarget.Applications:
            {
                await using var db = await applicationsFactory.CreateDbContextAsync();
                return await db.Applications.ExecuteDeleteAsync();
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(target));
        }
    }
}

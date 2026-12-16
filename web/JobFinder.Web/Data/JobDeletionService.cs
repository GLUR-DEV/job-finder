using Microsoft.EntityFrameworkCore;

namespace JobFinder.Web.Data;

/// <summary>How a delete went: how many jobs were removed, and how many were left alone because they have been marked as sent.</summary>
public record JobDeleteResult(int Deleted, int SkippedApplied);

/// <summary>
/// Deletes jobs picked on the Jobs or Favourites page. A job goes with its scraped details and its place in the
/// detail scrape queue, and its saved cover letter (documents.db) goes too, so nothing is left orphaned.
/// A job that has been marked as sent is never deleted. The Progress page keeps its own copy of those.
/// </summary>
public class JobDeletionService(
    IDbContextFactory<JobDbContext> jobsFactory,
    IDbContextFactory<DocumentsDbContext> docsFactory,
    ApplicationService applications)
{
    /// <summary>Kept well under SQLite's limit on the number of values in one query.</summary>
    private const int BatchSize = 500;

    public async Task<JobDeleteResult> DeleteAsync(IReadOnlyCollection<string> jobIds)
    {
        // The page already leaves these out, but the check is repeated here in case an application was
        // marked from another tab after the cards were selected.
        var applied = (await applications.IndexAsync()).JobIds.ToHashSet();
        var ids = jobIds.Distinct().Where(id => !applied.Contains(id)).ToList();
        var skipped = jobIds.Distinct().Count() - ids.Count;

        var deleted = 0;
        await using var jobs = await jobsFactory.CreateDbContextAsync();
        await using var docs = await docsFactory.CreateDbContextAsync();

        foreach (var batch in ids.Chunk(BatchSize))
        {
            var part = batch.ToList();

            await using (var tx = await jobs.Database.BeginTransactionAsync())
            {
                await jobs.QueuedJobs.Where(q => part.Contains(q.JobId)).ExecuteDeleteAsync();
                await jobs.JobDetails.Where(d => part.Contains(d.JobId)).ExecuteDeleteAsync();
                deleted += await jobs.Jobs.Where(j => part.Contains(j.Id)).ExecuteDeleteAsync();
                await tx.CommitAsync();
            }

            await docs.CoverLetters.Where(c => part.Contains(c.JobId)).ExecuteDeleteAsync();
        }

        return new JobDeleteResult(deleted, skipped);
    }
}

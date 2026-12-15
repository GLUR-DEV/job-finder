using System.Globalization;

namespace JobFinder.Web.Data;

/// <summary>The few fields of an application needed to mark cards and alerts.</summary>
public record ApplicationMark(string JobId, string Title, string Company, ApplicationStatus Status, DateTime SentAt);

/// <summary>Answers "have I applied for this job?" and "does this look like one I applied for?".</summary>
public class ApplicationIndex
{
    public static readonly ApplicationIndex Empty = new(Array.Empty<ApplicationMark>());

    private readonly Dictionary<string, ApplicationMark> byId;
    private readonly ILookup<(string, string), ApplicationMark> byName;

    public ApplicationIndex(IReadOnlyCollection<ApplicationMark> marks)
    {
        byId = marks.ToDictionary(m => m.JobId);
        byName = marks
            .Where(m => m.Title.Trim() != "" && m.Company.Trim() != "")
            .ToLookup(m => Key(m.Title, m.Company));
    }

    public List<string> JobIds => byId.Keys.ToList();

    /// <summary>The application for this job, or null if none has been sent.</summary>
    public ApplicationMark? For(string jobId) => byId.GetValueOrDefault(jobId);

    /// <summary>
    /// An application for a different listing with the same title and company, which is probably a repost
    /// (or the same job on the other site). Null when the job itself has been applied for.
    /// </summary>
    public ApplicationMark? RepostOf(Job job)
    {
        if (byId.ContainsKey(job.Id) || job.Title.Trim() == "") return null;

        // The card and the job page can spell the company differently, so both are tried.
        foreach (var company in new[] { job.Company, job.Detail?.Advertiser ?? "" })
        {
            if (company.Trim() == "") continue;
            var match = byName[Key(job.Title, company)].OrderByDescending(m => m.SentAt).FirstOrDefault();
            if (match is not null) return match;
        }
        return null;
    }

    private static (string, string) Key(string title, string company) => (Normalise(title), Normalise(company));

    private static string Normalise(string s) =>
        string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    /// <summary>A stored UTC time as a local date, for example "15 Dec 2026".</summary>
    public static string LocalDate(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}

using System.Globalization;

namespace JobFinder.Web.Data;

/// <summary>
/// The filters shared by the Jobs, Favourites and Map pages.
/// <see cref="Contact"/> and <see cref="Hours"/> only apply to favourites.
/// </summary>
public class JobFilter
{
    private static readonly int[] ListedChoices = { 0, 1, 3, 7, 14, 30 };
    private static readonly string[] ApplicantChoices = { "", "strong", "very", "both" };
    private static readonly string[] ContactChoices = { "", "phone", "email", "both", "none" };
    private static readonly string[] HoursChoices = { "", "yes", "no" };
    private static readonly string[] SourceChoices = { "", JobSources.Seek, JobSources.TradeMe };

    public string Keyword { get; set; } = "";

    /// <summary>"seek" or "trademe" (see <see cref="JobSources"/>), or "" for either. The Jobs and Map pages always pick one.</summary>
    public string Source { get; set; } = "";

    /// <summary>Trade Me jobs have no applicant strength, so the Applicant filter doesn't apply when only Trade Me is shown.</summary>
    public bool ApplicantApplies => Source != JobSources.TradeMe;

    /// <summary>SEEK only: the suburb text SEEK gave the job, for example "Penrose, Auckland".</summary>
    public string Location { get; set; } = "";

    /// <summary>Trade Me only: the Trade Me district, for example "North Shore City". Stands in for <see cref="Location"/>.</summary>
    public string District { get; set; } = "";

    public string WorkType { get; set; } = "";
    public string Classification { get; set; } = "";
    public string SubClass { get; set; } = "";
    public int ListedDays { get; set; }

    /// <summary>"", "strong", "very" or "both".</summary>
    public string Applicant { get; set; } = "";

    /// <summary>Favourites only: "", "phone", "email", "both" or "none".</summary>
    public string Contact { get; set; } = "";

    /// <summary>Favourites only: "", "yes" or "no".</summary>
    public string Hours { get; set; } = "";

    /// <summary>
    /// Leaves out jobs that have been marked as sent. Applications live in their own database, so this is applied
    /// by the pages with <see cref="JobQueries.ExcludeApplied"/> rather than inside <see cref="JobQueries.Apply"/>.
    /// </summary>
    public bool HideApplied { get; set; }

    public bool HasJobFilters =>
        Keyword.Trim() != "" || Location != "" || District != "" || WorkType != "" || Classification != "" ||
        SubClass != "" || ListedDays != 0 || Applicant != "" || HideApplied;

    public bool HasFavouriteFilters => Contact != "" || Hours != "";

    public bool Has(bool includeFavourite) => HasJobFilters || (includeFavourite && HasFavouriteFilters);

    /// <summary>Resets every filter except <see cref="Source"/>, which is the site being viewed rather than a filter.</summary>
    public void Clear()
    {
        Keyword = Location = District = WorkType = Classification = SubClass = Applicant = Contact = Hours = "";
        ListedDays = 0;
        HideApplied = false;
    }

    /// <summary>Fills the filter from query string values, ignoring anything it doesn't recognise.</summary>
    public void Load(string? keyword, string? location, string? workType, string? classification,
                     string? subClass, int? listed, string? applicant, string? contact, string? hours,
                     string? source = null, string? district = null, bool hideApplied = false)
    {
        Keyword = keyword?.Trim() ?? "";
        Source = source is not null && SourceChoices.Contains(source) ? source : "";
        Location = location ?? "";
        District = district ?? "";
        WorkType = workType ?? "";
        Classification = classification ?? "";
        SubClass = subClass ?? "";
        ListedDays = listed is { } l && ListedChoices.Contains(l) ? l : 0;
        Applicant = ApplicantApplies && applicant is not null && ApplicantChoices.Contains(applicant) ? applicant : "";
        Contact = contact is not null && ContactChoices.Contains(contact) ? contact : "";
        Hours = hours is not null && HoursChoices.Contains(hours) ? hours : "";
        HideApplied = hideApplied;
    }

    /// <summary>
    /// Builds a query string ("?keyword=...&amp;location=...") for linking to another page with the same filters.
    /// Pass <paramref name="location"/> or <paramref name="district"/> to replace that part of the filter.
    /// </summary>
    public string ToQueryString(bool includeFavourite, string? location = null, string? district = null)
    {
        var pairs = new List<string>();

        void Add(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value)) pairs.Add($"{key}={Uri.EscapeDataString(value)}");
        }

        Add("keyword", Keyword.Trim());
        Add("source", Source);
        Add("location", location ?? Location);
        Add("district", district ?? District);
        Add("workType", WorkType);
        Add("classification", Classification);
        Add("subClass", SubClass);
        if (ListedDays > 0) Add("listed", ListedDays.ToString(CultureInfo.InvariantCulture));
        Add("applicant", Applicant);
        if (HideApplied) Add("hideApplied", "true");
        if (includeFavourite)
        {
            Add("contact", Contact);
            Add("hours", Hours);
        }

        return pairs.Count == 0 ? "" : "?" + string.Join("&", pairs);
    }
}

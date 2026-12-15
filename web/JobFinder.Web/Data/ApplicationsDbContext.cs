using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace JobFinder.Web.Data;

/// <summary>
/// A separate small database (applications.db) for the jobs an application has been sent to. It is its own file so
/// that an existing jobs.db doesn't need changing, and so the record of an application survives if the job data is removed.
/// </summary>
public class ApplicationsDbContext(DbContextOptions<ApplicationsDbContext> options) : DbContext(options)
{
    public DbSet<JobApplication> Applications => Set<JobApplication>();
}

/// <summary>Where an application is up to. These are the three columns on the Progress page.</summary>
public enum ApplicationStatus
{
    /// <summary>Sent, and nothing heard back yet.</summary>
    Sent,

    /// <summary>A positive or neutral reply: an interview, questions or an offer.</summary>
    Responded,

    Rejected,
}

/// <summary>One sent application (by the job's id in jobs.db), with its own copy of everything worth keeping.</summary>
public class JobApplication
{
    [Key]
    public string JobId { get; set; } = "";

    public string Source { get; set; } = JobSources.Seek;
    public string Title { get; set; } = "";
    public string Company { get; set; } = "";
    public string Location { get; set; } = "";
    public string Url { get; set; } = "";

    public ApplicationStatus Status { get; set; }

    public DateTime SentAt { get; set; }
    public DateTime? RespondedAt { get; set; }
    public DateTime? RejectedAt { get; set; }

    public string Notes { get; set; } = "";

    /// <summary>The saved cover letter as it was when the application was marked sent. Empty if there wasn't one.</summary>
    public string CoverLetter { get; set; } = "";

    /// <summary>The job ad as it was when the application was marked sent: the detail rows, as JSON.</summary>
    public string AdJson { get; set; } = "";
}

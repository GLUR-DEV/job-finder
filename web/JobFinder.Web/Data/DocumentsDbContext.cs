using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace JobFinder.Web.Data;

/// <summary>
/// A separate small database (documents.db) for the CV, the Gemini settings and saved cover letters,
/// so adding cover letters doesn't change the jobs database.
/// </summary>
public class DocumentsDbContext(DbContextOptions<DocumentsDbContext> options) : DbContext(options)
{
    public DbSet<DocumentSettings> Settings => Set<DocumentSettings>();
    public DbSet<CoverLetter> CoverLetters => Set<CoverLetter>();
    public DbSet<Cv> Cvs => Set<Cv>();
    public DbSet<CoverLetterTemplate> CoverLetterTemplates => Set<CoverLetterTemplate>();

    /// <summary>The single settings row, created on first use.</summary>
    public async Task<DocumentSettings> GetSettingsAsync()
    {
        var s = await Settings.FindAsync(DocumentSettings.SingleId);
        if (s is null)
        {
            s = new DocumentSettings();
            Settings.Add(s);
            await SaveChangesAsync();
        }
        return s;
    }
}

/// <summary>The Documents page: the CV as plain text, the Gemini key and model, and the cover letter prompt. Always one row.</summary>
public class DocumentSettings
{
    public const int SingleId = 1;
    public const string DefaultModel = "gemini-3.5-flash-lite";

    [Key]
    public int Id { get; set; } = SingleId;

    // Before v1.8.1 the one CV lived here. These are only read once, to move it into the Cvs table
    // (see DocumentsSchema), and are left empty afterwards.
    public string CvText { get; set; } = "";
    public string CvFileName { get; set; } = "";
    public DateTime? CvUpdatedAt { get; set; }

    public string GeminiApiKey { get; set; } = "";
    public string Model { get; set; } = DefaultModel;

    /// <summary>The cover letter prompt with {{placeholders}}. Empty means the default prompt.</summary>
    public string Prompt { get; set; } = "";

    public string EffectivePrompt => string.IsNullOrWhiteSpace(Prompt) ? CoverLetterPrompt.Default : Prompt;
    public string EffectiveModel => string.IsNullOrWhiteSpace(Model) ? DefaultModel : Model.Trim();
}

/// <summary>A cover letter saved against one job (by the job's id in jobs.db).</summary>
public class CoverLetter
{
    [Key]
    public string JobId { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime GeneratedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// One uploaded CV: the PDF itself (shown on the Documents page) and its text (sent to Gemini with a cover letter).
/// <see cref="Pdf"/> is empty for a CV that was only ever pasted as text, as the single CV was before v1.8.1.
/// </summary>
public class Cv
{
    [Key]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>The file name it was uploaded with.</summary>
    public string Name { get; set; } = "";

    public byte[] Pdf { get; set; } = Array.Empty<byte>();

    /// <summary>The CV as plain text. Read from the PDF by Gemini, and can be corrected on the Documents page.</summary>
    public string Text { get; set; } = "";

    /// <summary>The CV cover letters use unless another is chosen. At most one CV has this set.</summary>
    public bool IsDefault { get; set; }

    public DateTime UploadedAt { get; set; }
}

/// <summary>
/// A Word (.docx) layout that a cover letter can be put into. <c>{{body}}</c> in the file marks where the letter goes and
/// other <c>{{placeholders}}</c> are filled in for the job (see <see cref="DocxTemplate"/>).
/// </summary>
public class CoverLetterTemplate
{
    [Key]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>The file name it was uploaded with.</summary>
    public string Name { get; set; } = "";

    public byte[] Docx { get; set; } = Array.Empty<byte>();

    /// <summary>The template chosen first in the cover letter window. At most one template has this set.</summary>
    public bool IsDefault { get; set; }

    public DateTime UploadedAt { get; set; }
}

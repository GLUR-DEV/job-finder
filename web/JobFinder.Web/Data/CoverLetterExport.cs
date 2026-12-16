namespace JobFinder.Web.Data;

/// <summary>Makes the .docx and PDF downloads of a cover letter, either as a plain letter or put into an uploaded template.</summary>
public class CoverLetterExport(TemplateService templates, PdfConverter pdf)
{
    public const string DocxMime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    public bool PdfAvailable => pdf.IsAvailable;

    /// <summary>The letter as a .docx. With no template id it is a plain letter. Throws <see cref="InvalidOperationException"/> if the template is gone.</summary>
    public async Task<byte[]> DocxAsync(string text, Job? job, string? templateId)
    {
        if (string.IsNullOrEmpty(templateId)) return WordDocs.Write(text);

        var docx = await templates.DocxAsync(templateId)
            ?? throw new InvalidOperationException("That template isn't there any more. Pick another one.");
        return DocxTemplate.Fill(docx, CoverLetterPrompt.TemplateValues(job, text));
    }

    /// <summary>The same document as a PDF, made by LibreOffice.</summary>
    public async Task<byte[]> PdfAsync(string text, Job? job, string? templateId, CancellationToken ct = default) =>
        await pdf.ConvertAsync(await DocxAsync(text, job, templateId), ct);
}

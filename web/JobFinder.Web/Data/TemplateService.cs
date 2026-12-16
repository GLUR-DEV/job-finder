using Microsoft.EntityFrameworkCore;

namespace JobFinder.Web.Data;

public record TemplateInfo(string Id, string Name, DateTime UploadedAt, bool IsDefault);

/// <summary>Stores the Word templates uploaded on the Documents page. Works like <see cref="CvService"/>.</summary>
public class TemplateService(IDbContextFactory<DocumentsDbContext> factory)
{
    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>Every template in the order it was uploaded.</summary>
    public async Task<List<TemplateInfo>> ListAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.CoverLetterTemplates.AsNoTracking()
            .OrderBy(t => t.UploadedAt)
            .Select(t => new TemplateInfo(t.Id, t.Name, t.UploadedAt, t.IsDefault))
            .ToListAsync();
    }

    public async Task<byte[]?> DocxAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        var docx = await db.CoverLetterTemplates.AsNoTracking().Where(t => t.Id == id).Select(t => t.Docx).FirstOrDefaultAsync();
        return docx is { Length: > 0 } ? docx : null;
    }

    public async Task<string?> NameAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.CoverLetterTemplates.AsNoTracking().Where(t => t.Id == id).Select(t => t.Name).FirstOrDefaultAsync();
    }

    /// <summary>Saves a template. The first one saved becomes the default.</summary>
    public async Task<TemplateInfo> AddAsync(string name, byte[] docx)
    {
        await using var db = await factory.CreateDbContextAsync();
        var t = new CoverLetterTemplate
        {
            Name = name,
            Docx = docx,
            IsDefault = !await db.CoverLetterTemplates.AnyAsync(),
            UploadedAt = DateTime.UtcNow,
        };
        db.CoverLetterTemplates.Add(t);
        await db.SaveChangesAsync();
        return new TemplateInfo(t.Id, t.Name, t.UploadedAt, t.IsDefault);
    }

    public async Task SetDefaultAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        if (!await db.CoverLetterTemplates.AnyAsync(t => t.Id == id)) return;

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.CoverLetterTemplates.Where(t => t.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(t => t.IsDefault, false));
        await db.CoverLetterTemplates.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.IsDefault, true));
        await tx.CommitAsync();
    }

    /// <summary>Deletes a template. If it was the default, the most recently uploaded one that is left takes over.</summary>
    public async Task DeleteAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.CoverLetterTemplates.Where(t => t.Id == id).ExecuteDeleteAsync();

        if (await db.CoverLetterTemplates.AnyAsync(t => t.IsDefault)) return;
        var next = await db.CoverLetterTemplates.OrderByDescending(t => t.UploadedAt).Select(t => t.Id).FirstOrDefaultAsync();
        if (next is not null)
            await db.CoverLetterTemplates.Where(t => t.Id == next).ExecuteUpdateAsync(s => s.SetProperty(t => t.IsDefault, true));
    }
}

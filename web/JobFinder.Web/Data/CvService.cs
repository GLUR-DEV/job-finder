using Microsoft.EntityFrameworkCore;

namespace JobFinder.Web.Data;

/// <summary>A CV without its PDF or text, for lists.</summary>
public record CvInfo(string Id, string Name, DateTime UploadedAt, bool IsDefault, bool HasPdf, bool HasText);

/// <summary>Stores the CVs uploaded on the Documents page.</summary>
public class CvService(IDbContextFactory<DocumentsDbContext> factory)
{
    /// <summary>Every CV in the order it was uploaded.</summary>
    public async Task<List<CvInfo>> ListAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Cvs.AsNoTracking()
            .OrderBy(c => c.UploadedAt)
            .Select(c => new CvInfo(c.Id, c.Name, c.UploadedAt, c.IsDefault, c.Pdf.Length > 0, c.Text != ""))
            .ToListAsync();
    }

    public async Task<byte[]?> PdfAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        var pdf = await db.Cvs.AsNoTracking().Where(c => c.Id == id).Select(c => c.Pdf).FirstOrDefaultAsync();
        return pdf is { Length: > 0 } ? pdf : null;
    }

    public async Task<string> TextAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Cvs.AsNoTracking().Where(c => c.Id == id).Select(c => c.Text).FirstOrDefaultAsync() ?? "";
    }

    /// <summary>Saves a CV. The first one saved becomes the default.</summary>
    public async Task<CvInfo> AddAsync(string name, byte[] pdf, string text)
    {
        await using var db = await factory.CreateDbContextAsync();
        var cv = new Cv
        {
            Name = name,
            Pdf = pdf,
            Text = text.Trim(),
            IsDefault = !await db.Cvs.AnyAsync(),
            UploadedAt = DateTime.UtcNow,
        };
        db.Cvs.Add(cv);
        await db.SaveChangesAsync();
        return new CvInfo(cv.Id, cv.Name, cv.UploadedAt, cv.IsDefault, pdf.Length > 0, cv.Text != "");
    }

    public async Task SaveTextAsync(string id, string text)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.Cvs.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.Text, text.Trim()));
    }

    public async Task SetDefaultAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        if (!await db.Cvs.AnyAsync(c => c.Id == id)) return;

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Cvs.Where(c => c.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsDefault, false));
        await db.Cvs.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsDefault, true));
        await tx.CommitAsync();
    }

    /// <summary>Deletes a CV. If it was the default, the most recently uploaded one that is left takes over.</summary>
    public async Task DeleteAsync(string id)
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.Cvs.Where(c => c.Id == id).ExecuteDeleteAsync();

        if (await db.Cvs.AnyAsync(c => c.IsDefault)) return;
        var next = await db.Cvs.OrderByDescending(c => c.UploadedAt).Select(c => c.Id).FirstOrDefaultAsync();
        if (next is not null)
            await db.Cvs.Where(c => c.Id == next).ExecuteUpdateAsync(s => s.SetProperty(c => c.IsDefault, true));
    }

    /// <summary>True if the bytes start like a PDF. The "%PDF-" marker may follow a few bytes of padding.</summary>
    public static bool LooksLikePdf(byte[] bytes) =>
        System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(1024, bytes.Length)).Contains("%PDF-", StringComparison.Ordinal);
}

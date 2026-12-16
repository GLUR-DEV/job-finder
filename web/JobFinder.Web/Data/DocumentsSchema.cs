using Microsoft.EntityFrameworkCore;

namespace JobFinder.Web.Data;

/// <summary>
/// Brings an older documents.db up to date. The database is created with <c>EnsureCreated</c>, which never adds tables to a
/// database that already exists, so the CVs table that came in v1.8.1 and the cover letter templates table that came in v1.8.2
/// are added here, and the single CV that older versions kept in the settings is moved into the CVs table. Nothing is deleted,
/// so an existing CV, key and letters carry over as they were.
/// </summary>
public static class DocumentsSchema
{
    public static void Upgrade(DocumentsDbContext db)
    {
        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "Cvs" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Cvs" PRIMARY KEY,
                "Name" TEXT NOT NULL,
                "Pdf" BLOB NOT NULL,
                "Text" TEXT NOT NULL,
                "IsDefault" INTEGER NOT NULL,
                "UploadedAt" TEXT NOT NULL
            )
            """);

        db.Database.ExecuteSqlRaw(
            """
            CREATE TABLE IF NOT EXISTS "CoverLetterTemplates" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_CoverLetterTemplates" PRIMARY KEY,
                "Name" TEXT NOT NULL,
                "Docx" BLOB NOT NULL,
                "IsDefault" INTEGER NOT NULL,
                "UploadedAt" TEXT NOT NULL
            )
            """);

        // The CV from before v1.8.1 becomes the first CV, and the default. It has no PDF, only the text.
        var settings = db.Settings.Find(DocumentSettings.SingleId);
        if (settings is null || settings.CvText.Trim() == "" || db.Cvs.Any()) return;

        db.Cvs.Add(new Cv
        {
            Name = settings.CvFileName != "" ? settings.CvFileName : "Pasted CV",
            Text = settings.CvText.Trim(),
            IsDefault = true,
            UploadedAt = settings.CvUpdatedAt ?? DateTime.UtcNow,
        });
        settings.CvText = "";
        db.SaveChanges();
    }
}

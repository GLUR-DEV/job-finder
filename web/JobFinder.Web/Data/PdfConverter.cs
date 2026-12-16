using System.Diagnostics;

namespace JobFinder.Web.Data;

/// <summary>
/// Turns a .docx into a PDF with LibreOffice (<c>soffice --headless --convert-to pdf</c>), so the PDF looks like the
/// Word file. LibreOffice is found on the PATH or in its usual install folders. Set <c>LibreOffice:Path</c> in
/// appsettings.json to point at <c>soffice</c> (or <c>soffice.exe</c>) if it lives somewhere else.
/// </summary>
public class PdfConverter(IConfiguration config)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    /// <summary>LibreOffice can only run one conversion at a time per profile, so conversions queue up.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private string? found;
    private DateTime lastLookup = DateTime.MinValue;

    /// <summary>True if LibreOffice can be found. The answer is remembered, and a miss is rechecked at most every 30 seconds.</summary>
    public bool IsAvailable => Locate() is not null;

    public async Task<byte[]> ConvertAsync(byte[] docx, CancellationToken ct = default)
    {
        var exe = Locate() ?? throw new InvalidOperationException(
            "PDF downloads need LibreOffice, and it wasn't found. Install it from libreoffice.org, " +
            "or set LibreOffice:Path in appsettings.json to its soffice file. You can still download the .docx.");

        var dir = Path.Combine(Path.GetTempPath(), "jobfinder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        await Gate.WaitAsync(ct);
        try
        {
            var input = Path.Combine(dir, "letter.docx");
            await File.WriteAllBytesAsync(input, docx, ct);

            var profile = Path.Combine(dir, "profile");
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            // A private profile folder, so this never clashes with a LibreOffice window that is already open.
            foreach (var a in new[]
            {
                "--headless", "--norestore", "--nolockcheck",
                "-env:UserInstallation=" + new Uri(profile + Path.DirectorySeparatorChar).AbsoluteUri.TrimEnd('/'),
                "--convert-to", "pdf", "--outdir", dir, input,
            })
                psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("LibreOffice couldn't be started.");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);

            var stdout = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var stderr = proc.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw new InvalidOperationException("LibreOffice took too long to make the PDF. Try again, or download the .docx.");
            }

            var pdf = Path.Combine(dir, "letter.pdf");
            if (!File.Exists(pdf))
            {
                var why = (await stderr).Trim();
                if (why == "") why = (await stdout).Trim();
                throw new InvalidOperationException("LibreOffice couldn't make the PDF" + (why == "" ? "." : ": " + why));
            }
            return await File.ReadAllBytesAsync(pdf, ct);
        }
        finally
        {
            Gate.Release();
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private string? Locate()
    {
        if (found is not null && File.Exists(found)) return found;
        if (DateTime.UtcNow - lastLookup < TimeSpan.FromSeconds(30)) return null;
        lastLookup = DateTime.UtcNow;
        return found = Find();
    }

    private string? Find()
    {
        var configured = config["LibreOffice:Path"];
        if (!string.IsNullOrWhiteSpace(configured))
            return File.Exists(configured.Trim()) ? configured.Trim() : null;

        var names = OperatingSystem.IsWindows() ? new[] { "soffice.exe" } : new[] { "soffice", "libreoffice" };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var n in names)
            {
                try
                {
                    var f = Path.Combine(dir.Trim().Trim('"'), n);
                    if (File.Exists(f)) return f;
                }
                catch (ArgumentException) { }
            }

        var usual = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") })
                if (!string.IsNullOrEmpty(root)) usual.Add(Path.Combine(root, "LibreOffice", "program", "soffice.exe"));
        }
        else if (OperatingSystem.IsMacOS())
        {
            usual.Add("/Applications/LibreOffice.app/Contents/MacOS/soffice");
        }
        else
        {
            usual.Add("/usr/bin/soffice");
            usual.Add("/usr/lib/libreoffice/program/soffice");
            usual.Add("/opt/libreoffice/program/soffice");
        }
        return usual.FirstOrDefault(File.Exists);
    }
}

using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace JobFinder.Web.Data;

/// <summary>
/// Fills a Word cover letter template. Anything written as {{name}} in the .docx (body, headers and footers) is replaced.
/// <c>{{body}}</c> on a paragraph of its own becomes the letter, one paragraph per line, in that paragraph's formatting.
/// Word often splits a placeholder across several runs while it is being typed, so those are joined first.
/// Uses only the built-in zip and XML classes, like <see cref="WordDocs"/>.
/// </summary>
public static partial class DocxTemplate
{
    public const string BodyName = "body";

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>
    /// The distinct placeholder names found in a .docx, lower-cased. Throws <see cref="InvalidDataException"/>
    /// if the bytes aren't a Word document.
    /// </summary>
    public static HashSet<string> FindPlaceholders(byte[] docx)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var zip = OpenZip(docx);
        foreach (var entry in zip.Entries.Where(IsTextPart))
        {
            var doc = Load(entry);
            foreach (var p in doc.Descendants(W + "p"))
            {
                var runs = TextRuns(p);
                if (runs.Count == 0) continue;
                foreach (Match m in PlaceholderRegex().Matches(Merged(runs)))
                    found.Add(m.Groups[1].Value.ToLowerInvariant());
            }
        }
        return found;
    }

    /// <summary>Returns a copy of the template with every known placeholder replaced. Unknown ones are left as typed.</summary>
    public static byte[] Fill(byte[] docx, IReadOnlyDictionary<string, string> values)
    {
        using var zip = OpenZip(docx);
        using var output = new MemoryStream();
        using (var outZip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in zip.Entries)
            {
                var copy = outZip.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                using var to = copy.Open();
                if (IsTextPart(entry))
                {
                    var doc = Load(entry);
                    FillDocument(doc, values);
                    doc.Save(to);
                }
                else if (!entry.FullName.EndsWith('/'))
                {
                    using var from = entry.Open();
                    from.CopyTo(to);
                }
            }
        }
        return output.ToArray();
    }

    // ---- Internals ----

    private static ZipArchive OpenZip(byte[] docx)
    {
        try
        {
            var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
            if (zip.GetEntry("word/document.xml") is null)
            {
                zip.Dispose();
                throw new InvalidDataException("That file isn't a Word document.");
            }
            return zip;
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("Word document"))
        {
            throw;
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException("That file isn't a Word document.");
        }
    }

    private static bool IsTextPart(ZipArchiveEntry e)
    {
        var n = e.FullName;
        return n == "word/document.xml"
            || (n.StartsWith("word/header", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal))
            || (n.StartsWith("word/footer", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal));
    }

    private static XDocument Load(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        return XDocument.Load(s);
    }

    /// <summary>The text runs that belong to this paragraph itself (not to a paragraph inside a text box in it).</summary>
    private static List<XElement> TextRuns(XElement p) =>
        p.Descendants(W + "r")
            .Where(r => r.Elements(W + "t").Any() && ReferenceEquals(r.Ancestors(W + "p").First(), p))
            .ToList();

    private static string Merged(IEnumerable<XElement> runs) =>
        string.Concat(runs.SelectMany(r => r.Elements(W + "t")).Select(t => t.Value));

    private static void FillDocument(XDocument doc, IReadOnlyDictionary<string, string> values)
    {
        foreach (var p in doc.Descendants(W + "p").ToList())
        {
            var runs = TextRuns(p);
            if (runs.Count == 0) continue;

            var merged = Merged(runs);
            if (!merged.Contains("{{", StringComparison.Ordinal)) continue;

            // {{body}} alone on its paragraph: the letter replaces the paragraph.
            var whole = BodyOnlyRegex().IsMatch(merged.Trim());
            if (whole && values.TryGetValue(BodyName, out var body))
            {
                ReplaceWithBody(p, runs[0], body);
                continue;
            }

            var perRun = runs.Sum(r => r.Elements(W + "t").Sum(t => PlaceholderRegex().Matches(t.Value).Count));
            var inMerged = PlaceholderRegex().Matches(merged).Count;

            if (inMerged > perRun)
            {
                // At least one placeholder is split across runs: join the paragraph's text into its first run.
                var ts = runs.SelectMany(r => r.Elements(W + "t")).ToList();
                var replaced = Substitute(merged, values);
                foreach (var t in ts.Skip(1)) t.Remove();
                SetText(ts[0], replaced);
            }
            else
            {
                foreach (var t in runs.SelectMany(r => r.Elements(W + "t")).ToList())
                {
                    var replaced = Substitute(t.Value, values);
                    if (replaced != t.Value) SetText(t, replaced);
                }
            }
        }
    }

    private static string Substitute(string text, IReadOnlyDictionary<string, string> values) =>
        PlaceholderRegex().Replace(text, m =>
            values.TryGetValue(m.Groups[1].Value, out var v) ? (v ?? "").Trim() : m.Value);

    /// <summary>Puts text into a w:t element. Line breaks in the text become w:br elements.</summary>
    private static void SetText(XElement t, string value)
    {
        var lines = value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (lines.Length == 1)
        {
            t.Value = value;
            t.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            return;
        }

        var parts = new List<XElement>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) parts.Add(new XElement(W + "br"));
            parts.Add(NewText(lines[i]));
        }
        t.ReplaceWith(parts.Cast<object>().ToArray());
    }

    private static XElement NewText(string s) =>
        new(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), s);

    /// <summary>Replaces the paragraph with one paragraph per line of the letter, copying its paragraph and run formatting.</summary>
    private static void ReplaceWithBody(XElement p, XElement firstRun, string body)
    {
        var lines = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var pPr = p.Element(W + "pPr");
        var rPr = firstRun.Element(W + "rPr");

        var paragraphs = new List<object>();
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            var np = new XElement(W + "p");
            if (pPr is not null)
            {
                var copy = new XElement(pPr);
                copy.Elements(W + "sectPr").Remove();   // never repeat a section break
                np.Add(copy);
            }
            if (line != "")
            {
                var r = new XElement(W + "r");
                if (rPr is not null) r.Add(new XElement(rPr));
                r.Add(NewText(line));
                np.Add(r);
            }
            paragraphs.Add(np);
        }
        p.ReplaceWith(paragraphs.ToArray());
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z_]+)\s*\}\}")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex(@"^\{\{\s*body\s*\}\}$", RegexOptions.IgnoreCase)]
    private static partial Regex BodyOnlyRegex();
}

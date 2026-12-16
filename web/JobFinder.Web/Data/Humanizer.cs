using System.Text.RegularExpressions;

namespace JobFinder.Web.Data;

/// <summary>
/// The Humanize button for cover letters: a C# port of the "humanize" tactic of rewrite_text.py (the prompt) and of
/// humanize_pass.py (the deterministic clean-up that runs over the model's reply). The prompt goes to Gemini like the
/// cover letter itself does. Watermark detection and the other rewrite tactics are not part of it.
/// </summary>
public static partial class Humanizer
{
    /// <summary>The rewrite script's default sampling temperature.</summary>
    public const double Temperature = 0.9;

    // The rewrite script's humanize prompt, word for word.
    private const string RewritePrompt =
        "Rewrite the following text so it reads as if a human wrote it from scratch. " +
        "Vary sentence rhythm and length unevenly — mix short and long sentences instead " +
        "of a steady mid-length cadence — and merge or split paragraphs where a human " +
        "would. Use plain, concrete wording and simple verbs (is/are/has); prefer active " +
        "voice. Cut promotional language and inflated significance (\"stands as a " +
        "testament\", \"pivotal\", \"vibrant\", \"a rich tapestry\"), superficial " +
        "present-participle analyses (\"reflecting\", \"showcasing\", \"underscoring\"), " +
        "vague attributions (\"experts argue\"), rule-of-three listing, filler (\"in order " +
        "to\", \"it is important to note\"), hedging, and formulaic positive conclusions. " +
        "Avoid AI vocabulary (\"additionally\", \"delve\", \"crucial\", \"foster\", " +
        "\"leverage\", \"utilize\", \"interplay\", and abstract \"landscape\"). Do not add " +
        "em dashes, bold text, emojis, or curly quotes. Preserve all facts, numbers, " +
        "names, and technical identifiers. Do not add or remove claims. Output only the " +
        "rewritten text.";

    // Added for cover letters: the script's prompt knows nothing about a greeting, a sign-off or NZ spelling.
    private const string CoverLetterClause =
        "This text is a cover letter written in the first person in New Zealand English. " +
        "Keep the greeting line and the sign-off with the applicant's name, keep New Zealand " +
        "English spelling, and separate paragraphs with a blank line.";

    public static string BuildPrompt(string text) =>
        RewritePrompt + "\n\n" + CoverLetterClause + "\n\n---\n" + text;

    /// <summary>The deterministic part of humanize_pass.py, applied to the model's reply.</summary>
    public static string Pass(string text)
    {
        text = StraightenQuotes(text);
        text = ReplaceDashes(text);
        text = CollapsePhrases(text);
        text = SwapWords(text);
        return text;
    }

    // ---- humanize_pass.py ----

    private static readonly (string Pattern, string Replacement)[] PhraseSwaps =
    {
        (@"\bin order to\b", "to"),
        (@"\bdue to the fact that\b", "because"),
        (@"\bat this point in time\b", "now"),
        (@"\bin the event that\b", "if"),
        (@"\bhas the ability to\b", "can"),
        (@"\bhave the ability to\b", "can"),
        (@"\bit is important to note that\b", "note that"),
        (@"\bit is worth noting that\b", "note that"),
        (@"\bdelve into\b", "explore"),
        (@"\bdelves into\b", "explores"),
        (@"\bdelved into\b", "explored"),
        (@"\bdelving into\b", "exploring"),
    };

    private static readonly Dictionary<string, string> WordSwaps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["utilize"] = "use",
        ["utilizes"] = "uses",
        ["utilized"] = "used",
        ["utilizing"] = "using",
    };

    /// <summary>Gives the replacement the capitalisation of the text it replaces.</summary>
    private static string CapitalizeLike(string matched, string replacement)
    {
        if (IsUpper(matched)) return replacement.ToUpperInvariant();
        if (char.IsUpper(matched[0])) return char.ToUpperInvariant(replacement[0]) + replacement[1..].ToLowerInvariant();
        return replacement;
    }

    /// <summary>Python's str.isupper(): at least one letter, and no lower-case letters.</summary>
    private static bool IsUpper(string s) =>
        s.Any(char.IsLetter) && !s.Any(char.IsLower);

    private static string StraightenQuotes(string text) =>
        text.Replace('\u2018', '\'').Replace('\u2019', '\'').Replace('\u201c', '"').Replace('\u201d', '"');

    // The script's dash patterns use \s, which also matches line breaks. Here only spaces and tabs are taken,
    // so a dash at the end of a line can't pull the next paragraph up onto it.
    private static string ReplaceDashes(string text)
    {
        var source = text;
        text = DashRegex().Replace(source, m =>
        {
            // If both neighbours are digits the dash is a numeric range and stays.
            var left = m.Index > 0 ? source[m.Index - 1] : '\0';
            var right = m.Index + m.Length < source.Length ? source[m.Index + m.Length] : '\0';
            return char.IsDigit(left) && char.IsDigit(right) ? m.Value : ", ";
        });

        source = text;
        text = DoubleHyphenRegex().Replace(source, m =>
        {
            var leading = m.Groups[1].Value;
            var trailing = m.Groups[2].Value;
            var hyphenStart = m.Index + leading.Length;
            var hyphenEnd = m.Index + m.Length - trailing.Length;
            var before = hyphenStart > 0 ? source[hyphenStart - 1] : '\0';
            var after = hyphenEnd < source.Length ? source[hyphenEnd] : '\0';
            // A command-line option is "--word" straight after a delimiter (or the start); never a prose double hyphen.
            if (char.IsLetterOrDigit(after) && (before == '\0' || !char.IsLetterOrDigit(before))) return m.Value;
            return ", ";
        });

        text = AdjacentCommasRegex().Replace(text, ", ");       // collapse adjacent commas
        text = CommaBeforeStopRegex().Replace(text, "$1");      // "word, ." -> "word."
        return text;
    }

    private static string CollapsePhrases(string text)
    {
        foreach (var (pattern, replacement) in PhraseSwaps)
            text = Regex.Replace(text, pattern, m => CapitalizeLike(m.Value, replacement), RegexOptions.IgnoreCase);
        return text;
    }

    private static string SwapWords(string text) =>
        UtilizeRegex().Replace(text, m => CapitalizeLike(m.Value, WordSwaps[m.Value]));

    [GeneratedRegex(@"[ \t]*[\u2014\u2013][ \t]*")]
    private static partial Regex DashRegex();

    [GeneratedRegex(@"([ \t]*)--([ \t]*)")]
    private static partial Regex DoubleHyphenRegex();

    [GeneratedRegex(@",[ \t]*,[ \t]*")]
    private static partial Regex AdjacentCommasRegex();

    [GeneratedRegex(@"[ \t]*,[ \t]*([.!?])")]
    private static partial Regex CommaBeforeStopRegex();

    [GeneratedRegex(@"\b(?:utilize|utilizes|utilized|utilizing)\b", RegexOptions.IgnoreCase)]
    private static partial Regex UtilizeRegex();
}

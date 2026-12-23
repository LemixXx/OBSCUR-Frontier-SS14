using System.Text.RegularExpressions;

namespace Content.Shared._NF.Voice;

/// <summary>
/// Text preparation for TTS synthesis: strips markup, collapses whitespace, truncates to the
/// proxy limit and decides whether the text is Russian enough to be voiced (English speech is
/// intentionally not synthesised — the proxy only ships a Russian Piper voice).
/// </summary>
public static class TtsText
{
    /// <summary>Maximum text length accepted by the voice proxy (Tts:MaxTextLength).</summary>
    public const int MaxLength = 500;

    // GeneratedRegex is not allowed inside the content sandbox (it generates types outside
    // content namespaces), so compile the pattern with a plain Regex instance instead.
    private static readonly Regex MarkupRegex = new("\\[(?:/?[a-zA-Z][^\\]]*)\\]", RegexOptions.Compiled);

    /// <summary>
    /// Cleans a chat/announcement message for synthesis and returns null when it should be skipped
    /// (empty after cleaning, or not Russian enough).
    /// </summary>
    public static string? Prepare(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var text = MarkupRegex.Replace(raw, " ");
        text = text.Replace("\\[", "[").Replace("\\]", "]");

        // Collapse whitespace (newlines, double spaces) into single spaces.
        var builder = new System.Text.StringBuilder(text.Length);
        var lastWasSpace = true; // also trims the leading edge
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    builder.Append(' ');
                    lastWasSpace = true;
                }
            }
            else
            {
                builder.Append(ch);
                lastWasSpace = false;
            }
        }

        text = builder.ToString().Trim();
        if (text.Length == 0)
            return null;

        if (!IsRussianEnough(text))
            return null;

        if (text.Length > MaxLength)
        {
            var cut = text[..MaxLength];
            var lastSpace = cut.LastIndexOf(' ');
            if (lastSpace > MaxLength / 2)
                cut = cut[..lastSpace];
            text = cut.Trim();
        }

        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// True when the text is predominantly Russian: at least a few Cyrillic letters and no more
    /// Latin letters than Cyrillic ones. Numbers and punctuation are ignored.
    /// </summary>
    public static bool IsRussianEnough(string text)
    {
        var cyrillic = 0;
        var latin = 0;
        foreach (var ch in text)
        {
            if (ch is >= 'Ѐ' and <= 'ӿ')
                cyrillic++;
            else if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z')
                latin++;
        }

        return cyrillic >= 3 && cyrillic >= latin;
    }
}

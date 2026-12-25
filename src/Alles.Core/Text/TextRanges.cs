using System.Text.RegularExpressions;

namespace Alles.Core.Text;

public readonly record struct Span(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>Finds sentences, paragraphs and phrases around a cursor.</summary>
public static partial class TextRanges
{
    static readonly HashSet<string> Abbreviations = ["mr", "mrs", "ms", "dr", "prof", "sr", "jr", "st", "vs", "etc", "e.g", "i.e", "no", "inc", "ltd", "co", "approx"];

    [GeneratedRegex(@"[.?!…]+[""”’')\]]*(?=\s|$)|\n+")]
    private static partial Regex Stops();

    [GeneratedRegex(@"[\p{L}.]+$")]
    private static partial Regex LastWord();

    /// <summary>Sentences without surrounding whitespace, in order.</summary>
    public static List<Span> Sentences(string text)
    {
        var spans = new List<Span>();
        var from = 0;
        foreach (Match m in Stops().Matches(text))
        {
            if (m.Value == "." && Abbreviations.Contains(LastWord().Match(text[from..m.Index]).Value.ToLowerInvariant())) continue;
            Add(text, from, m.Index + m.Length, spans);
            from = m.Index + m.Length;
        }
        Add(text, from, text.Length, spans);
        return spans;
    }

    public static List<Span> Paragraphs(string text)
    {
        var spans = new List<Span>();
        var from = 0;
        for (var i = 0; i <= text.Length; i++)
            if (i == text.Length || text[i] == '\n') { Add(text, from, i, spans); from = i + 1; }
        return spans;
    }

    static void Add(string text, int from, int to, List<Span> spans)
    {
        while (from < to && char.IsWhiteSpace(text[from])) from++;
        while (to > from && char.IsWhiteSpace(text[to - 1])) to--;
        if (to > from) spans.Add(new Span(from, to - from));
    }

    /// <summary>The span holding the cursor, or the one just before it when the cursor sits between spans.</summary>
    public static Span? Current(List<Span> spans, int cursor)
    {
        foreach (var s in spans) if (cursor >= s.Start && cursor < s.End) return s;
        return spans.LastOrDefault(s => s.End <= cursor) is { Length: > 0 } before ? before : spans.Count > 0 ? spans[0] : null;
    }

    /// <summary>
    /// The span before the cursor. Right after a full stop that is the sentence just finished; inside a sentence it is
    /// the one before. Repeating from the start of a selection therefore walks backwards.
    /// </summary>
    public static Span? Previous(List<Span> spans, int cursor) =>
        spans.LastOrDefault(s => s.End <= cursor) is { Length: > 0 } found ? found : null;

    /// <summary>Last occurrence of a spoken phrase before the cursor, ignoring case and punctuation between words.</summary>
    public static Span? FindPhrase(string text, string phrase, int cursor)
    {
        var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
        var pattern = new Regex(@"(?<![\p{L}\p{N}])" + string.Join(@"[\s\p{P}]+", words) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        Match? best = null;
        foreach (Match m in pattern.Matches(text)) if (best is null || m.Index + m.Length <= cursor) best = m;
        return best is null ? null : new Span(best.Index, best.Length);
    }
}

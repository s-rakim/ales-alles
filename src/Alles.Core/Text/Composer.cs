using System.Text;
using System.Text.RegularExpressions;

namespace Alles.Core.Text;

/// <summary>Joins dictated pieces to the text already on the page: spacing, capitals and stray full stops.</summary>
public sealed partial class Composer
{
    /// <summary>Text just before the cursor. Null when nothing is known about it.</summary>
    public string? Before { get; private set; }
    public bool CapsLock { get; set; }
    public bool TitleLock { get; set; }
    public NextCase NextCase { get; set; }
    bool _glued;

    // Words safe to lower-case mid-sentence. Anything else may be a name, so its capital stays.
    static readonly HashSet<string> Small = [.. (
        "a about after all also although an and any are as at because been before both but by can could did do does each even every few for from had has have " +
        "he her here him his how if in into is it its just like many may maybe me might more most much my no not now of on once one only or other our out over " +
        "perhaps she should since so some still such than that the their them then there these they this those though through to too under until up us very was " +
        "we well were what when where whether which while who whose why will with without would yes yet you your").Split(' ')];

    [GeneratedRegex(@"[.?!…](?=[""”’')\]]*(\s|$))|[,;:](?=\s|$)")]
    private static partial Regex SentencePunctuation();

    public void Prime(string? before) { Before = before; _glued = false; }

    public void Advance(string typed)
    {
        Before = (Before ?? "") + typed;
        if (Before.Length > 400) Before = Before[^300..];
    }

    public void Retreat(int characters)
    {
        if (Before is not null) Before = Before[..Math.Max(0, Before.Length - characters)];
        _glued = false;
    }

    bool AtSentenceStart
    {
        get
        {
            if (Before is null) return false;
            var t = Before.TrimEnd(' ', '"', '“', '‘', '(', '[', '•');
            return t.Length == 0 || t[^1] is '.' or '?' or '!' or '…' or '\n' or '\r';
        }
    }

    bool NeedsSpace => !_glued && !string.IsNullOrEmpty(Before) && !char.IsWhiteSpace(Before[^1]) && Before[^1] is not ('(' or '[' or '{' or '“' or '‘');

    public static string StripPunctuation(string text) => SentencePunctuation().Replace(text, "");

    /// <summary>Drops the full stop a recogniser adds to a fragment such as a subject line or a search.</summary>
    public static string TrimShortPhrase(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length is > 0 and <= 3 && text.EndsWith('.') && !text.EndsWith("..") && text.Count(c => c == '.') == 1 ? text[..^1] : text;
    }

    public string Words(string text, bool keepCase = false)
    {
        text = text.Trim();
        if (text.Length == 0) return "";
        var first = text.Split(' ')[0].TrimEnd('.', ',', ';', ':', '?', '!');
        var cased = NextCase;
        NextCase = NextCase.None;
        if (cased != NextCase.None)
        {
            var rest = text[first.Length..];
            text = cased switch
            {
                NextCase.Upper => char.ToUpper(first[0]) + first[1..],
                NextCase.Lower => char.ToLower(first[0]) + first[1..],
                _ => first.ToUpper(),
            } + rest;
        }
        else if (keepCase) { }
        else if (AtSentenceStart) text = char.ToUpper(text[0]) + text[1..];
        else if (Before is not null && Small.Contains(first.ToLowerInvariant())) text = char.ToLower(text[0]) + text[1..];

        if (CapsLock) text = text.ToUpper();
        else if (TitleLock) text = Regex.Replace(text, @"(?<![\p{L}\p{N}'’])\p{L}", m => m.Value.ToUpper());
        return Join(text);
    }

    public string Symbol(string text, Glue glue)
    {
        // Straight quotes and minus signs are the same character on both sides, so placement comes from the glue.
        var lead = glue is Glue.Right or Glue.Spaced && NeedsSpace ? " " : "";
        var result = lead + text;
        Advance(result);
        _glued = glue is Glue.Right or Glue.Both;
        return result;
    }

    public string Lines(int count)
    {
        var text = new string('\n', count);
        Advance(text);
        _glued = false;
        return text;
    }

    string Join(string text)
    {
        var result = NeedsSpace ? new StringBuilder(" ").Append(text).ToString() : text;
        _glued = false;
        Advance(result);
        return result;
    }
}

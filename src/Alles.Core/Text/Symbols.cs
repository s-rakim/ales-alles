namespace Alles.Core.Text;

/// <summary>Spoken names for punctuation and symbols, and the rules for when a name is really just a word.</summary>
public static class Symbols
{
    public sealed record Entry(string Text, Glue Glue, bool NeedsNumbers = false, bool Guarded = false);

    public static readonly IReadOnlyDictionary<string, Entry> Table = Build();
    public static readonly int LongestPhrase = Table.Keys.Max(k => k.Count(c => c == ' ') + 1);

    static Dictionary<string, Entry> Build()
    {
        var d = new Dictionary<string, Entry>();

        // Names that work on their own. Guarded ones are also ordinary words, so context decides.
        void Plain(string text, Glue glue, bool guarded, params string[] names)
        {
            foreach (var n in names) d[n] = new Entry(text, glue, Guarded: guarded);
        }
        // Names that need "press", "sign" or "symbol" to be unambiguous.
        void Formal(string text, Glue glue, params string[] names)
        {
            foreach (var n in names)
                foreach (var form in new[] { $"press {n}", $"{n} sign", $"{n} symbol" })
                    d.TryAdd(form, new Entry(text, glue));
        }

        // "Kama" is what the recogniser often hears for a clipped "comma".
        Plain(",", Glue.Left, true, "comma", "kama");
        Plain(".", Glue.Left, true, "period", "full stop");
        Plain("?", Glue.Left, false, "question mark");
        Plain("!", Glue.Left, false, "exclamation mark", "exclamation point");
        Plain(":", Glue.Left, true, "colon");
        Plain(";", Glue.Left, false, "semicolon", "semi colon");
        Plain("…", Glue.Left, false, "ellipsis", "dot dot dot");
        Plain("-", Glue.Both, true, "hyphen");
        Plain("—", Glue.Both, false, "em dash", "m dash");
        Plain("–", Glue.Both, false, "en dash", "n dash");
        Plain("'", Glue.Both, true, "apostrophe");
        Plain("&", Glue.Spaced, false, "ampersand", "and symbol", "and sign");
        Plain("_", Glue.Both, false, "underscore");
        Plain("#", Glue.Right, false, "hash tag", "hashtag");
        Plain("/", Glue.Both, false, "forward slash");
        Plain("\\", Glue.Both, false, "backslash", "back slash");
        Plain("*", Glue.Both, false, "asterisk");
        Plain("^", Glue.Both, false, "to the power of");
        Plain(".com", Glue.Left, false, "dot com");
        Plain("•", Glue.Spaced, false, "bullet point");

        foreach (var (l, r, names) in new (string, string, string[])[]
        {
            ("(", ")", ["paren", "parenthesis", "parentheses", "parens"]),
            ("[", "]", ["bracket", "square bracket", "brackets"]),
            ("{", "}", ["brace", "curly brace", "braces", "curly bracket"]),
            ("<", ">", ["angle bracket"]),
            ("\"", "\"", ["quote", "quotes", "quotation", "quotation mark", "quotation marks", "double quote"]),
            ("'", "'", ["single quote"]),
        })
            foreach (var n in names)
            {
                Plain(l, Glue.Right, false, $"open {n}", $"left {n}");
                Plain(r, Glue.Left, false, $"close {n}", $"right {n}", $"closed {n}");
            }
        Plain("\"", Glue.Left, false, "unquote", "end quote");

        Formal(",", Glue.Left, "comma");
        Formal(".", Glue.Left, "period", "dot");
        Formal(":", Glue.Left, "colon");
        Formal("-", Glue.Both, "hyphen", "dash", "minus");
        Formal("@", Glue.Both, "at");
        Formal("#", Glue.Right, "pound", "hash");
        Formal("$", Glue.Right, "dollar");
        Formal("%", Glue.Left, "percent");
        Formal("^", Glue.Both, "caret");
        Formal("&", Glue.Spaced, "ampersand", "and");
        Formal("*", Glue.Both, "asterisk", "star");
        Formal("_", Glue.Both, "underscore");
        Formal("+", Glue.Spaced, "plus");
        Formal("=", Glue.Spaced, "equals", "equal");
        Formal("~", Glue.Right, "tilde");
        Formal("`", Glue.Both, "backtick", "back tick");
        Formal("|", Glue.Spaced, "pipe");
        Formal("—", Glue.Both, "em dash");
        Formal("/", Glue.Both, "slash", "forward slash");
        Formal("\\", Glue.Both, "backslash");
        Formal("<", Glue.Spaced, "less", "less than");
        Formal(">", Glue.Spaced, "greater", "greater than");
        Formal("©", Glue.Left, "copyright");
        Formal("€", Glue.Right, "euro");
        Formal("°", Glue.Left, "degree", "degrees");

        // Arithmetic words are symbols only between numbers: "12 times 4", never "three times a week".
        foreach (var (name, text) in new[] { ("times", "*"), ("multiplied by", "*"), ("plus", "+"), ("minus", "-"), ("divided by", "/"), ("equals", "=") })
            d[name] = new Entry(text, Glue.Spaced, NeedsNumbers: true);
        return d;
    }

    static readonly HashSet<string> Determiners = ["a", "an", "the", "this", "that", "each", "every", "another", "any", "no", "one",
        "first", "second", "last", "missing", "same", "my", "your", "his", "her", "our", "their", "its", "per", "some", "extra", "word", "called", "single"];
    static readonly HashSet<string> BeforePeriod = ["time", "trial", "grace", "notice", "waiting", "long", "short", "brief", "whole", "entire", "class",
        "free", "lunch", "payment", "pay", "reporting", "probation", "cooling", "billing", "warranty", "historical", "early", "late", "month", "year", "week", "day"];
    static readonly Dictionary<string, HashSet<string>> After = new()
    {
        ["period"] = ["of", "piece", "pieces", "drama", "pain", "pains", "between", "ends", "ended", "starts", "started"],
        ["colon"] = ["cancer", "polyp", "polyps", "surgery", "screening", "cleanse"],
        ["comma"] = ["separated", "splice", "splices", "delimited"],
        ["hyphen"] = ["ated"],
        ["kama"] = ["sutra"],
    };

    /// <summary>False when a guarded name reads as a normal word here, as in "a trial period of ten days".</summary>
    public static bool Applies(Entry entry, string phrase, string? before, string? after)
    {
        if (entry.NeedsNumbers)
            return before is not null && after is not null && Numbers.LooksNumeric(before) && Numbers.LooksNumeric(after);
        if (!entry.Guarded) return true;
        if (before is not null && (Determiners.Contains(before) || phrase == "period" && BeforePeriod.Contains(before))) return false;
        return after is null || !After.TryGetValue(phrase, out var blocked) || !blocked.Contains(after);
    }
}

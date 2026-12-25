using System.Text;
using System.Text.RegularExpressions;
using Alles.Core.Data;

namespace Alles.Core.Text;

/// <summary>
/// Fixes names and jargon the recogniser gets wrong. Exact "sounds like" matches are always replaced. A near miss is
/// replaced only when it both sounds the same and is spelled almost the same, so everyday words are left alone.
/// </summary>
public sealed class PersonalDictionary
{
    const int ShortestFuzzyTerm = 5;
    readonly List<(Regex Pattern, string Term)> _exact = [];
    readonly List<(string Term, string Flat, string Sound, int Words)> _fuzzy = [];

    public PersonalDictionary(IEnumerable<DictionaryEntry> entries)
    {
        foreach (var e in entries)
        {
            var term = e.Term.Trim();
            if (term.Length == 0) continue;
            foreach (var heard in e.SoundsLike.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Append(term))
            {
                var body = string.Join(@"[\s-]+", heard.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));
                _exact.Add((new Regex($@"(?<![\p{{L}}\p{{N}}]){body}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), term));
            }
            var flat = Flatten(term);
            if (flat.Length >= ShortestFuzzyTerm) _fuzzy.Add((term, flat, Sound(flat), term.Split(' ').Length));
        }
        // Longer patterns first, so "new york times" wins over "new york".
        _exact.Sort((a, b) => b.Pattern.ToString().Length.CompareTo(a.Pattern.ToString().Length));
    }

    public string Apply(string text)
    {
        foreach (var (pattern, term) in _exact) text = pattern.Replace(text, _ => term);
        if (_fuzzy.Count == 0) return text;

        var words = text.Split(' ');
        var output = new List<string>(words.Length);
        for (var i = 0; i < words.Length;)
        {
            var hit = false;
            foreach (var (term, flat, sound, count) in _fuzzy)
            {
                // A term is often heard as one word more or fewer: "Hub Spot", "Albuquerque".
                for (var n = Math.Min(count + 1, words.Length - i); n >= Math.Max(1, count - 1) && !hit; n--)
                {
                    var joined = string.Concat(words.Skip(i).Take(n));
                    var heard = Flatten(joined);
                    if (heard == flat ? string.Join(' ', words.Skip(i).Take(n)).Contains(term) : !Near(heard, flat, sound)) continue;
                    var trail = Regex.Match(joined, @"('s)?[\p{P}]*$").Value;
                    output.Add(term + trail);
                    i += n;
                    hit = true;
                }
                if (hit) break;
            }
            if (!hit) output.Add(words[i++]);
        }
        return string.Join(' ', output);
    }

    static bool Near(string heard, string flat, string sound) =>
        heard.Length >= ShortestFuzzyTerm && Sound(heard) == sound && Distance(heard, flat) <= Math.Max(1, flat.Length / 4);

    static string Flatten(string s)
    {
        s = Regex.Replace(s, @"'s\b", "");
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>A coarse consonant skeleton: letters that sound alike collapse together and inner vowels drop out.</summary>
    static string Sound(string s)
    {
        s = s.Replace("ph", "f").Replace("gh", "g").Replace("ck", "k").Replace("qu", "kw").Replace("x", "ks").Replace("wh", "w").Replace("kn", "n");
        var sb = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i] switch
            {
                'c' when i + 1 < s.Length && s[i + 1] is 'e' or 'i' or 'y' => 's',
                'c' or 'q' => 'k', 'z' => 's', 'd' => 't', 'b' => 'p', 'v' => 'f', 'j' => 'g',
                'a' or 'e' or 'i' or 'o' or 'u' or 'y' or 'h' or 'w' => i == 0 ? 'a' : '\0',
                var other => other,
            };
            if (c != '\0' && (sb.Length == 0 || sb[^1] != c)) sb.Append(c);
        }
        return sb.ToString();
    }

    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var up = row[j];
                row[j] = Math.Min(Math.Min(up, row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = up;
            }
        }
        return row[b.Length];
    }
}

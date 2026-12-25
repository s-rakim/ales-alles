using System.Text;

namespace Alles.Core.Text;

/// <summary>Turns spoken letters ("B O B", "bravo oscar", "B as in boy") into a word.</summary>
public static class Speller
{
    static readonly Dictionary<string, char> Phonetic = new()
    {
        ["alpha"] = 'a', ["alfa"] = 'a', ["bravo"] = 'b', ["charlie"] = 'c', ["delta"] = 'd', ["echo"] = 'e', ["foxtrot"] = 'f', ["golf"] = 'g',
        ["hotel"] = 'h', ["india"] = 'i', ["juliet"] = 'j', ["juliett"] = 'j', ["kilo"] = 'k', ["lima"] = 'l', ["mike"] = 'm', ["november"] = 'n',
        ["oscar"] = 'o', ["papa"] = 'p', ["quebec"] = 'q', ["romeo"] = 'r', ["sierra"] = 's', ["tango"] = 't', ["uniform"] = 'u', ["victor"] = 'v',
        ["whiskey"] = 'w', ["whisky"] = 'w', ["xray"] = 'x', ["x ray"] = 'x', ["yankee"] = 'y', ["zulu"] = 'z',
    };

    /// <summary>
    /// Reads <paramref name="words"/> (lower-case) as spelling. Without an explicit "spell" every word must be a letter,
    /// and there must be enough of them that it cannot be ordinary speech such as "I" or "a b".
    /// </summary>
    public static string? Read(IReadOnlyList<string> words, bool explicitSpell)
    {
        var sb = new StringBuilder();
        var upper = false;
        var phonetic = 0;
        for (var i = 0; i < words.Count; i++)
        {
            var w = words[i];
            if (w is "capital" or "uppercase" && i + 1 < words.Count) { upper = true; continue; }
            if (w is "space" && explicitSpell) { sb.Append(' '); continue; }
            char c;
            if (w.Length == 1 && char.IsLetterOrDigit(w[0])) c = w[0];
            else if (i + 1 < words.Count && w == "x" && words[i + 1] == "ray") { c = 'x'; i++; phonetic++; }
            else if (Phonetic.TryGetValue(w, out var p)) { c = p; phonetic++; }
            else if (explicitSpell && Numbers.TryRead(w, out var n) && n is >= 0 and <= 9) c = (char)('0' + n);
            else return null;
            // "b as in boy", "b for bravo"
            if (i + 3 < words.Count && words[i + 1] is "as" or "is" && words[i + 2] == "in" && words[i + 3].StartsWith(c)) i += 3;
            else if (i + 2 < words.Count && words[i + 1] == "for" && words[i + 2].StartsWith(c)) i += 2;
            sb.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        var letters = sb.Length;
        if (letters == 0) return null;
        if (!explicitSpell && (letters < 3 || phonetic > 0 && phonetic < 3)) return null;
        return sb.ToString();
    }
}

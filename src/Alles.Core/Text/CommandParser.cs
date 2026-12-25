using System.Text.RegularExpressions;
using Alles.Core.Data;

namespace Alles.Core.Text;

/// <summary>
/// Turns recognised speech into actions. Punctuation can be said mid-sentence. Anything that edits text, presses a
/// shortcut or opens something must stand on its own, so ordinary prose about "pressing control C" is typed as prose.
/// Say "literal" first to type a command's words instead of running it.
/// </summary>
public sealed partial class CommandParser(Func<IReadOnlyList<Automation>>? automations = null)
{
    /// <summary>A spoken word: the text as recognised, its lower-case core, and the punctuation the recogniser attached.</summary>
    readonly record struct Word(string Lead, string Core, string Trail)
    {
        public string Key { get; } = Core.ToLowerInvariant().Replace('’', '\'');
        public string Raw => Lead + Core + Trail;
        public bool EndsSentence => Trail.AsSpan().IndexOfAny(".?!") >= 0;
    }

    static readonly Dictionary<string, Act> Phrases = BuildPhrases();

    static Dictionary<string, Act> BuildPhrases()
    {
        var d = new Dictionary<string, Act>();
        void Add(Act act, params string[] names) { foreach (var n in names) d[n] = act; }
        static Act Ctrl(char c, Mods extra = Mods.None) => new PressKey(new Chord(c, Mods.Control | extra));

        Add(new Edit(EditKind.Restore), "restore that");
        Add(new Edit(EditKind.Undo), "undo that", "undo dictation");
        Add(new Edit(EditKind.Select), "select that");
        Add(new Edit(EditKind.SelectSentence), "select sentence", "select the sentence", "select this sentence");
        Add(new Edit(EditKind.SelectPreviousSentence), "select previous sentence", "select the previous sentence", "select last sentence", "select the last sentence");
        Add(new Edit(EditKind.SelectParagraph), "select paragraph", "select the paragraph", "select this paragraph");
        Add(new Edit(EditKind.SelectPreviousParagraph), "select previous paragraph", "select the previous paragraph", "select last paragraph", "select the last paragraph");
        Add(new Edit(EditKind.SelectLine), "select line", "select the line", "select this line");
        Add(new Edit(EditKind.DeleteLine), "delete line", "delete the line", "delete this line");
        Add(new Edit(EditKind.Uppercase), "uppercase that", "upper case that", "all caps that");
        Add(new Edit(EditKind.Lowercase), "lowercase that", "lower case that");
        Add(new Edit(EditKind.Bold), "bold that");
        Add(new Edit(EditKind.Unbold), "unbold that", "un bold that", "remove bold");
        Add(new Edit(EditKind.Italic), "italicize that", "italicise that", "italic that");
        Add(new Edit(EditKind.Underline), "underline that");
        Add(new Edit(EditKind.Apply), "apply edit", "apply the edit");
        Add(new Edit(EditKind.Cancel), "cancel edit", "cancel the edit");

        Add(Ctrl('C'), "press copy", "copy that");
        Add(Ctrl('X'), "press cut", "cut that");
        Add(Ctrl('V'), "press paste", "paste that");
        Add(Ctrl('Z'), "press undo");
        Add(Ctrl('Y'), "press redo", "redo that");
        Add(Ctrl('A'), "press select all", "select all");
        Add(Ctrl('P'), "press print");
        Add(Ctrl('S'), "press save");
        Add(Ctrl('F'), "press find");
        Add(Ctrl('T'), "press new tab");
        Add(Ctrl('W'), "press close tab");
        Add(Ctrl('T', Mods.Shift), "press reopen tab");

        Add(new Tell(AppCommand.StopListening), "stop listening", "stop dictation", "stop dictating");
        Add(new Tell(AppCommand.ShowSettings), "press settings", "open settings");
        Add(new Tell(AppCommand.ShowCommands), "press help", "press learn", "show commands");
        Add(new Tell(AppCommand.EmojiPicker), "press emoji", "open emoji");
        return d;
    }

    // Safe to say in the middle of a sentence.
    static readonly Dictionary<string, Act> Inline = new()
    {
        ["new line"] = new Break(1), ["newline"] = new Break(1), ["next line"] = new Break(1), ["press enter"] = new Break(1),
        ["new paragraph"] = new Break(2), ["next paragraph"] = new Break(2),
        ["press tab"] = new PressKey(new Chord(Keys.Tab)), ["press space"] = new Mark(" ", Glue.Both), ["add space"] = new Mark(" ", Glue.Both),
        ["insert space"] = new Mark(" ", Glue.Both),
        ["press caps lock"] = new SetLock(LockKind.Caps, null), ["enable caps lock"] = new SetLock(LockKind.Caps, true),
        ["disable caps lock"] = new SetLock(LockKind.Caps, false), ["caps lock on"] = new SetLock(LockKind.Caps, true),
        ["caps lock off"] = new SetLock(LockKind.Caps, false),
        ["press title lock"] = new SetLock(LockKind.Title, null), ["enable title lock"] = new SetLock(LockKind.Title, true),
        ["disable title lock"] = new SetLock(LockKind.Title, false),
        ["uppercase"] = new CaseNext(NextCase.Upper), ["upper case"] = new CaseNext(NextCase.Upper),
        ["lowercase"] = new CaseNext(NextCase.Lower), ["lower case"] = new CaseNext(NextCase.Lower),
        ["all caps"] = new CaseNext(NextCase.AllCaps),
    };

    [GeneratedRegex(@"^(?<lead>[\(\[\{""“‘']*)(?<core>.*?)(?<trail>[\.,;:\?!…""”’\)\]\}]*)$", RegexOptions.Singleline)]
    private static partial Regex WordShape();

    [GeneratedRegex(@"^(\p{L}[\.\-]){2,}\p{L}?\.?$")]
    private static partial Regex DottedLetters();

    [GeneratedRegex(@"^(scratch|delete) that( (?<n>.+))?$")]
    private static partial Regex ScratchThat();

    [GeneratedRegex(@"^(?<verb>select|bold|italici[sz]e|underline) (?<phrase>.+)$")]
    private static partial Regex PhraseEdit();

    static List<Word> Split(string text)
    {
        var words = new List<Word>();
        foreach (var piece in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (DottedLetters().IsMatch(piece))
            {
                foreach (var c in piece.Where(char.IsLetter)) words.Add(new Word("", c.ToString(), ""));
                continue;
            }
            var m = WordShape().Match(piece);
            words.Add(new Word(m.Groups["lead"].Value, m.Groups["core"].Value, m.Groups["trail"].Value));
        }
        return words;
    }

    static string Phrase(IEnumerable<Word> words) =>
        string.Join(' ', words.Select(w => w.Key).Where(k => k.Length > 0)).Replace('-', ' ').Replace("+", " ").Replace("  ", " ").Trim();

    static string Raw(IEnumerable<Word> words) => string.Join(' ', words.Select(w => w.Raw));

    public List<Act> Parse(string utterance)
    {
        var acts = new List<Act>();
        var words = Split(utterance);
        if (words.Count == 0) return acts;

        if (words[0].Key == "literal" && words.Count > 1)
        {
            var rest = Raw(words.Skip(1));
            acts.Add(new Say(char.ToUpperInvariant(rest[0]) + rest[1..]));
            return acts;
        }

        // An automation phrase may itself contain sentence breaks once recognised, so try the whole breath first.
        if (FindAutomation(Phrase(words)) is { } whole) return [whole];
        // Spelled letters arrive as "B. O. B.", which would otherwise look like three sentences.
        if (Speller.Read(Phrase(words).Split(' '), false) is { } letters) return [new Say(letters)];

        var prose = new List<Word>();
        foreach (var sentence in Sentences(words))
        {
            if (Standalone(sentence) is { } act)
            {
                Flush(prose, acts);
                acts.Add(act);
            }
            else if (TrailingCommand(sentence, out var head) is { } tail)
            {
                prose.AddRange(head);
                Flush(prose, acts);
                acts.Add(tail);
            }
            else prose.AddRange(sentence);
        }
        Flush(prose, acts);
        return acts;
    }

    static IEnumerable<List<Word>> Sentences(List<Word> words)
    {
        var current = new List<Word>();
        foreach (var w in words)
        {
            current.Add(w);
            if (!w.EndsSentence) continue;
            yield return current;
            current = [];
        }
        if (current.Count > 0) yield return current;
    }

    RunAutomation? FindAutomation(string phrase)
    {
        if (automations is null) return null;
        foreach (var a in automations())
            foreach (var p in a.Phrases)
                if (p.Trim().Length > 0 && Phrase(Split(p)) == phrase) return new RunAutomation(a);
        return null;
    }

    /// <summary>"Hello there, scratch that" ends in a command even though the recogniser heard one sentence.</summary>
    Act? TrailingCommand(List<Word> sentence, out List<Word> head)
    {
        for (var i = sentence.Count - 1; i > 0; i--)
        {
            if (!sentence[i - 1].Trail.Contains(',')) continue;
            var act = Standalone(sentence[i..]);
            if (act is Edit { Kind: EditKind.Scratch or EditKind.Undo or EditKind.Restore } or Tell { Command: AppCommand.StopListening })
            {
                head = sentence[..i];
                head[^1] = head[^1] with { Trail = head[^1].Trail.Replace(",", "") };
                return act;
            }
        }
        head = sentence;
        return null;
    }

    Act? Standalone(List<Word> words)
    {
        var phrase = Phrase(words);
        if (phrase.Length == 0) return null;
        if (FindAutomation(phrase) is { } run) return run;
        if (Phrases.TryGetValue(phrase, out var known)) return known;

        if (ScratchThat().Match(phrase) is { Success: true } scratch)
        {
            if (!scratch.Groups["n"].Success) return new Edit(EditKind.Scratch);
            var left = Numbers.TakeCount(["that", .. scratch.Groups["n"].Value.Split(' ')], out var n);
            if (left.Length == 1) return new Edit(EditKind.Scratch, n);
        }

        var hadPress = false;
        var rest = phrase;
        foreach (var verb in (string[])["press ", "hit "])
            if (phrase.StartsWith(verb)) { rest = phrase[verb.Length..]; hadPress = true; break; }

        if (!Symbols.Table.ContainsKey(phrase) && !Inline.ContainsKey(phrase))
        {
            if (Keys.TryParse(rest, hadPress, out var chord, out var count)) return new PressKey(chord, count);
            var place = hadPress ? rest : phrase.StartsWith("open ") ? phrase[5..] : phrase.StartsWith("go to ") ? phrase[6..] : null;
            if (place is not null && Places.Find(place) is { } target) return target;
        }

        if (phrase.StartsWith("spell ") && Speller.Read(phrase[6..].Split(' '), true) is { } spelled) return new Say(spelled);

        if (PhraseEdit().Match(phrase) is { Success: true } edit)
        {
            var kind = edit.Groups["verb"].Value switch
            {
                "select" => EditKind.Select, "bold" => EditKind.Bold, "underline" => EditKind.Underline, _ => EditKind.Italic,
            };
            return new Edit(kind, Phrase: edit.Groups["phrase"].Value, Spoken: Raw(words));
        }
        return null;
    }

    static void Flush(List<Word> prose, List<Act> acts)
    {
        var plain = new List<string>();
        void EndRun()
        {
            if (plain.Count > 0) acts.Add(new Say(string.Join(' ', plain)));
            plain.Clear();
        }

        for (var i = 0; i < prose.Count;)
        {
            var (act, used) = Match(prose, i);
            if (act is null)
            {
                plain.Add(prose[i].Raw);
                i++;
                continue;
            }
            // The recogniser punctuates around a spoken symbol ("Lisa, comma, great"); the spoken one wins.
            if (plain.Count > 0 && act is Mark or Break)
            {
                var stripped = act is Break ? plain[^1].TrimEnd(',', ';') : plain[^1].TrimEnd('.', ',', ';', ':', '?', '!');
                if (stripped.Length > 0) plain[^1] = stripped;
            }
            EndRun();
            acts.Add(act);
            i += used;
        }
        EndRun();
        prose.Clear();
    }

    static (Act? Act, int Used) Match(List<Word> words, int at)
    {
        for (var n = Math.Min(Symbols.LongestPhrase, words.Count - at); n > 0; n--)
        {
            var span = words.GetRange(at, n);
            if (span.Take(n - 1).Any(w => w.EndsSentence)) continue;
            var phrase = Phrase(span);
            if (phrase.Length == 0) return (null, 0);
            if (Inline.TryGetValue(phrase, out var act))
            {
                // "uppercase" and friends need something to act on.
                if (act is CaseNext && (at + n >= words.Count || span[^1].Trail.Length > 0)) continue;
                return (act, n);
            }
            if (!Symbols.Table.TryGetValue(phrase, out var symbol)) continue;
            var before = at > 0 ? words[at - 1].Key : null;
            var after = at + n < words.Count ? words[at + n].Key : null;
            if (Symbols.Applies(symbol, phrase, before, after)) return (new Mark(symbol.Text, symbol.Glue), n);
        }
        return (null, 0);
    }
}

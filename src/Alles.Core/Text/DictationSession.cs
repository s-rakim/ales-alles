using System.Globalization;
using System.Text;
using Alles.Core.Data;

namespace Alles.Core.Text;

/// <summary>Text around the cursor in the focused editor. Line breaks are always a single '\n'.</summary>
public sealed record EditorView(string Text, Span Selection);

/// <summary>The focused text field in whatever app the user is working in.</summary>
public interface IEditor
{
    /// <summary>Identifies the focused field, so a change of focus can be noticed.</summary>
    nint Window { get; }
    void Type(string text);
    void Press(Chord chord, int count = 1);
    /// <summary>Null when the app does not expose its text.</summary>
    EditorView? Read();
    /// <summary>Selects a span of the most recent <see cref="Read"/>. False if the app refused.</summary>
    bool Select(Span span);
}

public sealed record EditPreview(string Text, int Words);

/// <summary>
/// Applies what was said to the focused editor and remembers what it typed, so "scratch that" removes exactly that.
/// The memory is dropped as soon as the user types, clicks or changes window, unless the text can be read back and
/// still ends with what was dictated.
/// </summary>
public sealed class DictationSession(IEditor editor, Func<Settings> settings)
{
    abstract record Change;
    sealed record Typed(string Text) : Change;
    sealed record Removed(string Text) : Change;
    sealed record Replaced(string Old, string New) : Change;

    const int PreviewLength = 240;

    readonly Lock _gate = new();
    readonly CommandParser _parser = new(() => settings().Automations);
    readonly Composer _composer = new();
    readonly List<string> _typed = [];
    readonly Stack<Change> _changes = new();
    readonly StringBuilder _pending = new();
    PersonalDictionary _dictionary = new([]);
    string? _selected;
    bool _selectedAtEnd;
    nint _window;
    volatile bool _stale = true;
    string? _awaiting;
    bool _guessedStop;

    public event Action<string>? Notice;
    public event Action<EditPreview?>? PreviewChanged;
    public event Action<AppCommand>? AppCommand;
    public event Action<OpenTarget>? Open;
    /// <summary>Raised with the words typed for each breath.</summary>
    public event Action<string, double>? Dictated;

    public void ReloadDictionary() { lock (_gate) _dictionary = new PersonalDictionary(settings().Dictionary); }

    /// <summary>The user typed or clicked, so the cursor may have moved.</summary>
    public void UserActed() => _stale = true;

    public void Hear(string utterance, double seconds)
    {
        lock (_gate)
        {
            var acts = _parser.Parse(utterance);
            if (acts.Count == 0) return;
            Sync();
            if (_awaiting is not null && acts is not [Edit { Kind: EditKind.Apply or EditKind.Cancel }]) EndPreview();

            if (acts[0] is Mark { Glue: Glue.Left } said && IsStop(said.Text)) DropGuessedStop();
            _guessedStop = false;
            var words = new StringBuilder();
            for (var i = 0; i < acts.Count; i++)
            {
                // The name in front of an @ is an address, not the start of a sentence.
                var address = i + 1 < acts.Count && acts[i + 1] is Mark { Text: "@" };
                Do(address && acts[i] is Say name ? name with { Text = LowerLastWord(name.Text) } : acts[i], acts.Count == 1, words, address);
            }
            Flush();
            _guessedStop = acts[^1] is Say && words.Length > 0 && IsStop(words[^1].ToString());
            if (words.Length > 0) Dictated?.Invoke(words.ToString().Trim(), seconds);
        }
    }

    public void ApplyPreview() { lock (_gate) Do(new Edit(EditKind.Apply), true, new StringBuilder()); }
    public void CancelPreview() { lock (_gate) Do(new Edit(EditKind.Cancel), true, new StringBuilder()); }

    void Sync()
    {
        var window = editor.Window;
        if (!_stale && window == _window) return;
        var sameWindow = window == _window;
        _window = window;
        _stale = false;
        _selected = null;
        var view = editor.Read();
        var before = view?.Text[..view.Selection.Start];
        if (sameWindow && before is not null && _typed.Count > 0 && before.EndsWith(_typed[^1], StringComparison.Ordinal))
        {
            // The cursor is still right after the last thing dictated. Older pieces may have been edited, so forget them.
            _typed.RemoveRange(0, _typed.Count - 1);
        }
        else
        {
            _typed.Clear();
            _changes.Clear();
        }
        _composer.Prime(before);
    }

    static bool IsStop(string text) => text is "." or "," or ";" or ":" or "?" or "!" or "…";

    /// <summary>
    /// The recogniser ends most phrases with punctuation of its own. When the next thing said is "comma" or "question
    /// mark", that is what the speaker wanted there, so the guess makes way.
    /// </summary>
    void DropGuessedStop()
    {
        if (!_guessedStop || _selected is not null || _typed.Count == 0 || !IsStop(_typed[^1][^1..])) return;
        // Keep undo in step with what is left on the page.
        if (_changes.TryPeek(out var change) && change is Typed typed && typed.Text.Length > 1)
        {
            _changes.Pop();
            _changes.Push(new Typed(typed.Text[..^1]));
        }
        Remove(_typed[^1][^1..]);
    }

    static string LowerLastWord(string text)
    {
        var at = text.LastIndexOf(' ') + 1;
        return text[..at] + text[at..].ToLower();
    }

    /// <summary>Text about to be typed over a selection takes its spacing from what comes before that selection.</summary>
    void StepBeforeSelection()
    {
        if (_selected is null || _pending.Length > 0) return;
        if (_selectedAtEnd) _composer.Retreat(_selected.Length);
        else _composer.Prime(null);
    }

    void Do(Act act, bool alone, StringBuilder words, bool address = false)
    {
        if (act is Say or Mark or Break) StepBeforeSelection();
        switch (act)
        {
            case Say say:
                var text = _dictionary.Apply(say.Text);
                if (!settings().AutoPunctuation) text = Composer.StripPunctuation(text);
                else if (alone && settings().TrimShortPhrases && string.IsNullOrEmpty(_composer.Before)) text = Composer.TrimShortPhrase(text);
                Queue(_composer.Words(text, address && !text.Contains(' ')), words);
                break;
            case Mark mark: Queue(_composer.Symbol(mark.Text, mark.Glue), words); break;
            case Break line: Queue(_composer.Lines(line.Lines), words); break;
            case CaseNext next: _composer.NextCase = next.Case; break;
            case SetLock { Kind: LockKind.Caps } l:
                _composer.CapsLock = l.On ?? !_composer.CapsLock;
                Notice?.Invoke(_composer.CapsLock ? "Caps lock on" : "Caps lock off");
                break;
            case SetLock l:
                _composer.TitleLock = l.On ?? !_composer.TitleLock;
                Notice?.Invoke(_composer.TitleLock ? "Title case on" : "Title case off");
                break;
            case PressKey key: Flush(); PressKey(key); break;
            case OpenTarget target: Flush(); Open?.Invoke(target); break;
            case Tell tell: Flush(); AppCommand?.Invoke(tell.Command); break;
            case RunAutomation run: Run(run.Automation, words); break;
            case Edit edit: Flush(); DoEdit(edit, words); break;
        }
    }

    void Queue(string text, StringBuilder words)
    {
        _pending.Append(text);
        words.Append(text);
    }

    void Flush()
    {
        if (_pending.Length == 0) return;
        var text = _pending.ToString();
        _pending.Clear();
        if (_selected is not null)
        {
            // Typing replaces the selection, so the page loses that text.
            if (_selectedAtEnd) Forget(_selected.Length); else _typed.Clear();
            _selected = null;
        }
        editor.Type(text);
        _typed.Add(text);
        _changes.Push(new Typed(text));
    }

    void PressKey(PressKey key)
    {
        editor.Press(key.Chord, key.Count);
        if (key.Chord == new Chord(Keys.Backspace) && _selected is null)
        {
            Forget(key.Count);
            _composer.Retreat(key.Count);
        }
        else _stale = true;
    }

    void Run(Automation automation, StringBuilder words)
    {
        foreach (var action in automation.Actions)
        {
            switch (action.Kind)
            {
                case ActionKind.EnterText:
                    var text = action.Value.ReplaceLineEndings("\n");
                    _composer.Advance(text);
                    Queue(text, words);
                    break;
                case ActionKind.PressKeys:
                    Flush();
                    if (Keys.TryParse(action.Value.ToLowerInvariant().Replace('+', ' '), true, out var chord, out var count)) PressKey(new PressKey(chord, count));
                    else Notice?.Invoke($"“{action.Value}” isn’t a key");
                    break;
                case ActionKind.Open:
                    Flush();
                    Open?.Invoke(new OpenTarget(action.Value, action.Value));
                    break;
                case ActionKind.Wait:
                    Flush();
                    if (double.TryParse(action.Value, CultureInfo.InvariantCulture, out var s)) Thread.Sleep(TimeSpan.FromSeconds(Math.Clamp(s, 0, 30)));
                    break;
            }
        }
    }

    // Editing

    void DoEdit(Edit edit, StringBuilder words)
    {
        switch (edit.Kind)
        {
            case EditKind.Scratch:
                for (var i = 0; i < edit.Count; i++) if (!Scratch(false)) break;
                break;
            case EditKind.Apply when _awaiting is not null:
                EndPreview();
                Scratch(true);
                break;
            case EditKind.Cancel when _awaiting is not null: EndPreview(); break;
            case EditKind.Apply or EditKind.Cancel: Notice?.Invoke("No edit is waiting"); break;
            case EditKind.Restore: Restore(); break;
            case EditKind.Undo: Undo(); break;
            case EditKind.SelectLine or EditKind.DeleteLine:
                editor.Press(new Chord(Keys.Home));
                editor.Press(new Chord(Keys.End, Mods.Shift));
                if (edit.Kind == EditKind.DeleteLine) editor.Press(new Chord(Keys.Delete));
                _stale = true;
                break;
            case EditKind.Uppercase: Recase(s => s.ToUpper()); break;
            case EditKind.Lowercase: Recase(s => s.ToLower()); break;
            case EditKind.Select when edit.Phrase is null: if (!SelectRecent()) Notice?.Invoke("Nothing recent to select"); break;
            case EditKind.SelectSentence or EditKind.SelectPreviousSentence or EditKind.SelectParagraph or EditKind.SelectPreviousParagraph:
                SelectAround(edit.Kind);
                break;
            default:
                if (edit.Phrase is not null) OnPhrase(edit, words);
                else Format(edit.Kind);
                break;
        }
    }

    static Chord Shortcut(EditKind kind) => new(kind switch
    {
        EditKind.Italic => (ushort)'I', EditKind.Underline => (ushort)'U', _ => (ushort)'B',
    }, Mods.Control);

    /// <summary>The user's own selection, as opposed to one made by a command.</summary>
    string? OwnSelection(EditorView? view) =>
        _selected is null && view is { Selection.Length: > 0 } ? view.Text.Substring(view.Selection.Start, view.Selection.Length) : null;

    static int Strokes(string text) => new StringInfo(text).LengthInTextElements;

    /// <summary>The last sentence of the last breath, or the whole breath if it was a single sentence.</summary>
    string? LastPart()
    {
        if (_typed.Count == 0) return null;
        var entry = _typed[^1];
        var sentences = TextRanges.Sentences(entry);
        return sentences.Count > 1 ? entry[sentences[^2].End..] : entry;
    }

    bool Scratch(bool confirmed)
    {
        if (_selected is not null || OwnSelection(editor.Read()) is not null)
        {
            editor.Press(new Chord(Keys.Delete));
            if (_selected is not null && _selectedAtEnd)
            {
                Forget(_selected.Length);
                _composer.Retreat(_selected.Length);
                _changes.Push(new Removed(_selected));
                _selected = null;
            }
            else _stale = true;
            return true;
        }
        if (LastPart() is not { } part)
        {
            Notice?.Invoke("Nothing recent to scratch");
            return false;
        }
        if (!confirmed && part.Length > PreviewLength)
        {
            _awaiting = part;
            PreviewChanged?.Invoke(new EditPreview(part.Trim(), History.CountWords(part)));
            return false;
        }
        Remove(part);
        _changes.Push(new Removed(part));
        return true;
    }

    void EndPreview()
    {
        _awaiting = null;
        PreviewChanged?.Invoke(null);
    }

    void Remove(string text)
    {
        editor.Press(new Chord(Keys.Backspace), Strokes(text));
        Forget(text.Length);
        _composer.Retreat(text.Length);
    }

    void Insert(string text)
    {
        editor.Type(text);
        _typed.Add(text);
        _composer.Advance(text);
    }

    void Forget(int characters)
    {
        while (characters > 0 && _typed.Count > 0)
        {
            var last = _typed[^1];
            if (last.Length > characters) { _typed[^1] = last[..^characters]; return; }
            characters -= last.Length;
            _typed.RemoveAt(_typed.Count - 1);
        }
    }

    void Restore()
    {
        if (_changes.TryPeek(out var change) && change is Removed removed)
        {
            _changes.Pop();
            Insert(removed.Text);
        }
        else Notice?.Invoke("Nothing to restore");
    }

    void Undo()
    {
        if (!_changes.TryPop(out var change)) { Notice?.Invoke("Nothing to undo"); return; }
        Deselect();
        switch (change)
        {
            case Typed typed: Remove(typed.Text); break;
            case Removed removed: Insert(removed.Text); break;
            case Replaced replaced: Remove(replaced.New); Insert(replaced.Old); break;
        }
    }

    void Deselect()
    {
        if (_selected is null) return;
        editor.Press(new Chord(Keys.Right));
        _selected = null;
    }

    bool SelectRecent()
    {
        if (_selected is not null) return true;
        if (_typed.Count == 0) return false;
        var text = _typed[^1].TrimStart(' ');
        if (text.Length == 0) return false;
        editor.Press(new Chord(Keys.Left, Mods.Shift), Strokes(text));
        (_selected, _selectedAtEnd) = (text, true);
        return true;
    }

    void Recase(Func<string, string> recase)
    {
        if (OwnSelection(editor.Read()) is { } own)
        {
            editor.Type(recase(own));
            _stale = true;
            return;
        }
        if (_selected is { } selected)
        {
            editor.Type(recase(selected));
            _selected = null;
            if (!_selectedAtEnd) { _stale = true; return; }
            Forget(selected.Length);
            _composer.Retreat(selected.Length);
            _composer.Advance(recase(selected));
            _typed.Add(recase(selected));
            _changes.Push(new Replaced(selected, recase(selected)));
            return;
        }
        if (_typed.Count == 0) { Notice?.Invoke("Select some text first"); return; }
        var old = _typed[^1].TrimStart(' ');
        if (old.Length == 0) return;
        Remove(old);
        Insert(recase(old));
        _changes.Push(new Replaced(old, recase(old)));
    }

    void Format(EditKind kind)
    {
        var already = _selected is not null || OwnSelection(editor.Read()) is not null;
        if (!already && !SelectRecent()) { Notice?.Invoke("Select some text first"); return; }
        editor.Press(Shortcut(kind));
        if (!already) Deselect();
    }

    void SelectAround(EditKind kind)
    {
        var view = editor.Read();
        var text = view?.Text ?? string.Concat(_typed);
        var cursor = view?.Selection.Start ?? text.Length - (_selectedAtEnd ? _selected?.Length ?? 0 : 0);
        var spans = kind is EditKind.SelectSentence or EditKind.SelectPreviousSentence ? TextRanges.Sentences(text) : TextRanges.Paragraphs(text);
        var span = kind is EditKind.SelectSentence or EditKind.SelectParagraph ? TextRanges.Current(spans, cursor) : TextRanges.Previous(spans, cursor);
        if (span is not { } found)
        {
            Notice?.Invoke(text.Length == 0 ? "This app doesn’t share its text" : "Nothing before the cursor");
            return;
        }
        if (view is null) SelectByKeys(text, cursor, found, text.Length);
        else if (editor.Select(found)) (_selected, _stale) = (null, true);
        else if (CanUseKeys(view, found)) SelectByKeys(text, cursor, found, cursor, view.Selection.Length > 0);
        else Notice?.Invoke("This app doesn’t allow that selection");
    }

    /// <summary>
    /// Whether arrow keys can reach a span the app refused to select: it must lie behind the cursor, not too far away,
    /// and the failed attempt must not have moved anything.
    /// </summary>
    bool CanUseKeys(EditorView view, Span span) =>
        span.End <= view.Selection.Start && view.Selection.Start - span.Start < 1500 && editor.Read() == view;

    /// <summary>Selects by moving the cursor, for apps that hide their text or refuse a selection.</summary>
    /// <param name="end">Where the dictated text ends, so that typing over the selection keeps the spacing right.</param>
    void SelectByKeys(string text, int cursor, Span span, int end, bool collapse = false)
    {
        if (collapse || _selected is not null) editor.Press(new Chord(Keys.Left)); // collapses to the start of the selection
        if (cursor > span.End) editor.Press(new Chord(Keys.Left), Strokes(text[span.End..cursor]));
        editor.Press(new Chord(Keys.Left, Mods.Shift), Strokes(text.Substring(span.Start, span.Length)));
        (_selected, _selectedAtEnd) = (text.Substring(span.Start, span.Length), span.End == end);
    }

    void OnPhrase(Edit edit, StringBuilder words)
    {
        var view = editor.Read();
        var text = view?.Text ?? string.Concat(_typed);
        var cursor = view?.Selection.End ?? text.Length;
        if (TextRanges.FindPhrase(text, edit.Phrase!, cursor) is not { } span)
        {
            // Not on the page, so this was ordinary speech that happens to start with "select" or "bold".
            Do(new Say(edit.Spoken!), false, words);
            return;
        }
        if (view is not null && editor.Select(span))
        {
            (_selected, _stale) = (null, true);
            if (edit.Kind == EditKind.Select) return;
            editor.Press(Shortcut(edit.Kind));
            editor.Select(view.Selection);
            return;
        }
        if (view is not null && (view.Selection.Length > 0 || !CanUseKeys(view, span)))
        {
            Notice?.Invoke("This app doesn’t allow that selection");
            return;
        }
        Deselect();
        SelectByKeys(text, cursor, span, cursor);
        if (edit.Kind == EditKind.Select) return;
        editor.Press(Shortcut(edit.Kind));
        editor.Press(new Chord(Keys.Right), 1 + Strokes(text[span.End..cursor]));
        _selected = null;
    }
}

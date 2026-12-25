using System.Text;
using Alles.Core.Text;

namespace Alles.Tests;

/// <summary>A small text box that reacts to keystrokes the way a plain editor does.</summary>
sealed class FakeEditor(bool readable = true) : IEditor
{
    readonly StringBuilder _text = new();
    int _anchor, _caret;

    public nint Window { get; set; } = 1;
    public bool Readable { get; } = readable;
    /// <summary>False for apps that show their text but ignore requests to select it.</summary>
    public bool Selectable { get; set; } = true;
    public List<string> Shortcuts { get; } = [];
    public string Text => _text.ToString();
    public int Caret => _caret;
    public string Selected => Text.Substring(Math.Min(_anchor, _caret), Math.Abs(_anchor - _caret));

    public void Set(string text, int? caret = null)
    {
        _text.Clear().Append(text);
        _anchor = _caret = caret ?? text.Length;
    }

    public void SelectAt(int start, int length) => (_anchor, _caret) = (start, start + length);

    public void Type(string text)
    {
        Cut();
        _text.Insert(_caret, text);
        _anchor = _caret += text.Length;
    }

    bool Cut()
    {
        if (_anchor == _caret) return false;
        var start = Math.Min(_anchor, _caret);
        _text.Remove(start, Math.Abs(_anchor - _caret));
        _anchor = _caret = start;
        return true;
    }

    public void Press(Chord chord, int count = 1)
    {
        for (var i = 0; i < count; i++) PressOnce(chord);
    }

    void PressOnce(Chord chord)
    {
        var shift = chord.Mods == Mods.Shift;
        if (chord.Mods != Mods.None && !shift) { Shortcuts.Add($"{chord}:{Selected}"); return; }
        switch (chord.Vk)
        {
            case Keys.Backspace: if (!Cut() && _caret > 0) { _text.Remove(--_caret, 1); _anchor = _caret; } break;
            case Keys.Delete: if (!Cut() && _caret < _text.Length) _text.Remove(_caret, 1); break;
            case Keys.Left when !shift && _anchor != _caret: _anchor = _caret = Math.Min(_anchor, _caret); break;
            case Keys.Right when !shift && _anchor != _caret: _anchor = _caret = Math.Max(_anchor, _caret); break;
            case Keys.Left: Move(Math.Max(0, _caret - 1), shift); break;
            case Keys.Right: Move(Math.Min(_text.Length, _caret + 1), shift); break;
            case Keys.Home: Move(_caret == 0 ? 0 : Text.LastIndexOf('\n', _caret - 1) + 1, shift); break;
            case Keys.End: Move(Text.IndexOf('\n', _caret) is var e and >= 0 ? e : _text.Length, shift); break;
            case Keys.Enter: Type("\n"); break;
            default: Shortcuts.Add(chord.ToString()); break;
        }
    }

    void Move(int to, bool extend)
    {
        _caret = to;
        if (!extend) _anchor = to;
    }

    public EditorView? Read() => Readable ? new EditorView(Text, new Span(Math.Min(_anchor, _caret), Math.Abs(_anchor - _caret))) : null;

    public bool Select(Span span)
    {
        if (Selectable) SelectAt(span.Start, span.Length);
        return Selectable;
    }
}

using System.Text;
using Alles.Core.Text;
using Avalonia;
using Avalonia.Controls;

namespace Alles.App.Platform;

/// <summary>Stands in for Windows when the interface is run or tested on another system. It types into memory.</summary>
public sealed class DesktopStub : IPlatform
{
    sealed class MemoryEditor : IEditor
    {
        readonly StringBuilder _text = new();
        public nint Window => 1;
        public void Type(string text) => _text.Append(text);
        public void Press(Chord chord, int count = 1)
        {
            if (chord == new Chord(Keys.Backspace)) _text.Length = Math.Max(0, _text.Length - count);
        }
        public EditorView? Read() => new(_text.ToString(), new Span(_text.Length, 0));
        public bool Select(Span span) => false;
    }

    public IEditor Editor { get; } = new MemoryEditor();
    public IReadOnlyList<Microphone> Microphones() => [new(null, "Windows default")];
    public IMicrophoneStream OpenMicrophone(string? id) => throw new UserProblem("Dictation needs Windows");
    public Chord Hotkey { private get; set; }
    public event Action? HotkeyDown { add { } remove { } }
    public event Action? HotkeyUp { add { } remove { } }
    public event Action? UserActed { add { } remove { } }
    public void CaptureKey(Action<Chord?> done) => done(null);
    public string? TypingProblem() => null;
    public void Open(OpenTarget target) { }
    public void ShowEmojiPicker() { }
    public void Chime(bool starting) { }
    public bool StartWithWindows { get; set; }
    public bool AnimationsEnabled => true;
    public void PrepareOverlay(Window window) { }
    public bool SeeBehind(Window window, bool on) => false;
    public bool GrabScreen(PixelRect area, byte[] pixels) => false;
    public void Dispose() { }
}

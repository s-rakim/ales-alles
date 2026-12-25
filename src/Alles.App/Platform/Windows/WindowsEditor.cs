using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Alles.Core.Text;
using Interop.UIAutomationClient;
using static Alles.App.Platform.Windows.Native;

namespace Alles.App.Platform.Windows;

/// <summary>Types with synthetic key presses, and reads text through UI Automation in apps that support it.</summary>
[SupportedOSPlatform("windows")]
sealed unsafe class WindowsEditor : IEditor
{
    const int TextPatternId = 10014, Reach = 4000;
    static readonly HashSet<ushort> ExtendedKeys = [Keys.PageUp, Keys.PageDown, Keys.End, Keys.Home, Keys.Left, Keys.Up, Keys.Right, Keys.Down,
        Keys.Insert, Keys.Delete, Keys.LWin, Keys.PrintScreen];
    static readonly int[] ModifierKeys = [0x10, 0x11, 0x12, 0x5B, 0x5C];

    readonly Lazy<IUIAutomation?> _automation = new(CreateAutomation);
    IUIAutomationTextRange? _selection;
    EditorView? _view;

    static IUIAutomation? CreateAutomation()
    {
        try
        {
            var automation = new CUIAutomation8();
            // An app that has stopped responding must not hold up dictation.
            if (automation is IUIAutomation2 limits) (limits.ConnectionTimeout, limits.TransactionTimeout) = (500, 500);
            return automation;
        }
        catch (COMException) { return null; }
    }

    public nint Window
    {
        get
        {
            var top = GetForegroundWindow();
            var info = new GuiThreadInfo { Size = sizeof(GuiThreadInfo) };
            return GetGUIThreadInfo(GetWindowThreadProcessId(top, out _), ref info) && info.Focus != 0 ? info.Focus : top;
        }
    }

    public void Type(string text)
    {
        WaitForModifiers();
        var inputs = new List<Input>(text.Length * 2);
        foreach (var c in text)
        {
            if (c is '\n' or '\t') AddKey(inputs, c == '\n' ? Keys.Enter : Keys.Tab);
            else
            {
                inputs.Add(new Input { Type = 1, Key = new KeyboardInput { Scan = c, Flags = Unicode } });
                inputs.Add(new Input { Type = 1, Key = new KeyboardInput { Scan = c, Flags = Unicode | KeyUp } });
            }
        }
        Send(inputs);
    }

    public void Press(Chord chord, int count = 1)
    {
        WaitForModifiers();
        var modifiers = new List<ushort>(4);
        if (chord.Mods.HasFlag(Mods.Control)) modifiers.Add(0x11);
        if (chord.Mods.HasFlag(Mods.Shift)) modifiers.Add(0x10);
        if (chord.Mods.HasFlag(Mods.Alt)) modifiers.Add(0x12);
        if (chord.Mods.HasFlag(Mods.Win)) modifiers.Add(Keys.LWin);
        var inputs = new List<Input>();
        foreach (var m in modifiers) inputs.Add(KeyInput(m, false));
        for (var i = 0; i < count; i++) AddKey(inputs, chord.Vk);
        foreach (var m in Enumerable.Reverse(modifiers)) inputs.Add(KeyInput(m, true));
        Send(inputs);
    }

    static Input KeyInput(ushort vk, bool up) => new()
    {
        Type = 1,
        Key = new KeyboardInput
        {
            Vk = vk, Scan = (ushort)MapVirtualKeyW(vk, 0),
            Flags = (ExtendedKeys.Contains(vk) ? Extended : 0) | (up ? KeyUp : 0),
        },
    };

    static void AddKey(List<Input> inputs, ushort vk)
    {
        inputs.Add(KeyInput(vk, false));
        inputs.Add(KeyInput(vk, true));
    }

    /// <summary>Text typed while the user still holds Ctrl from the hotkey would turn into shortcuts.</summary>
    static void WaitForModifiers()
    {
        for (var waited = 0; waited < 600 && ModifierKeys.Any(k => GetAsyncKeyState(k) < 0); waited += 15) Thread.Sleep(15);
    }

    static void Send(List<Input> inputs)
    {
        // Short bursts with a breather: some apps drop input when their queue fills at once.
        const int burst = 60;
        var all = CollectionsMarshal.AsSpan(inputs);
        for (var at = 0; at < all.Length; at += burst)
        {
            var part = all.Slice(at, Math.Min(burst, all.Length - at));
            fixed (Input* p = part) SendInput((uint)part.Length, p, sizeof(Input));
            if (at + burst < all.Length) Thread.Sleep(4);
        }
        // Let the app handle this before anything reads its text back.
        Thread.Sleep(12);
    }

    static string Normalize(string? text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

    public EditorView? Read()
    {
        (_selection, _view) = (null, null);
        try
        {
            if (_automation.Value?.GetFocusedElement() is not { } element || element.CurrentIsPassword != 0) return null;
            if (element.GetCurrentPattern(TextPatternId) is not IUIAutomationTextPattern pattern) return null;
            var ranges = pattern.GetSelection();
            if (ranges is null || ranges.Length == 0) return null;
            var selection = ranges.GetElement(0);

            var before = selection.Clone();
            before.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, selection, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
            before.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, TextUnit.TextUnit_Character, -Reach);
            var after = selection.Clone();
            after.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, selection, TextPatternRangeEndpoint.TextPatternRangeEndpoint_End);
            after.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, TextUnit.TextUnit_Character, Reach);

            var head = Normalize(before.GetText(-1));
            var middle = Normalize(selection.GetText(-1));
            _selection = selection;
            return _view = new EditorView(head + middle + Normalize(after.GetText(-1)), new Span(head.Length, middle.Length));
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NotImplementedException or TimeoutException) { return null; }
    }

    public bool Select(Span span)
    {
        if (_selection is null || _view is null) return false;
        try
        {
            var expected = _view.Text.Substring(span.Start, span.Length);
            var range = _selection.Clone();
            range.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, _selection, TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
            MoveBoth(range, span.Start - _view.Selection.Start);
            range.MoveEndpointByUnit(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, TextUnit.TextUnit_Character, span.Length);
            // Apps count characters differently around line breaks and objects. Never select the wrong words.
            if (Normalize(range.GetText(-1)) != expected) return false;
            range.Select();
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NotImplementedException) { return false; }
    }

    static void MoveBoth(IUIAutomationTextRange range, int by)
    {
        if (by == 0) return;
        const TextPatternRangeEndpoint start = TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, end = TextPatternRangeEndpoint.TextPatternRangeEndpoint_End;
        range.MoveEndpointByUnit(by < 0 ? start : end, TextUnit.TextUnit_Character, by);
        range.MoveEndpointByRange(by < 0 ? end : start, range.Clone(), by < 0 ? start : end);
    }
}

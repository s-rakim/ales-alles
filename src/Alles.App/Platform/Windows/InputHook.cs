using System.Runtime.InteropServices;
using Alles.Core.Text;
using static Alles.App.Platform.Windows.Native;

namespace Alles.App.Platform.Windows;

/// <summary>
/// Watches the keyboard for the hotkey and notices when the user types or clicks. Runs on its own thread because
/// Windows waits for the hook on every key press. Keys are compared and forgotten, never stored.
/// </summary>
sealed unsafe class InputHook : IDisposable
{
    const int KeyboardHook = 13, MouseHook = 14;
    const nint KeyDown = 0x100, SysKeyDown = 0x104;
    const uint Injected = 0x10, MouseInjected = 1, Quit = 0x12;

    static InputHook? _current;
    readonly Thread _thread;
    readonly ManualResetEventSlim _started = new();
    uint _threadId;
    bool _held;
    Action<Chord?>? _capture;

    public Chord Hotkey { get; set; }
    /// <summary>Lets tests press keys. Normally keys sent by programs, Alles included, are ignored.</summary>
    public bool TrustInjected { get; set; }
    public event Action? HotkeyDown;
    public event Action? HotkeyUp;
    public event Action? UserActed;

    public InputHook()
    {
        _current = this;
        _thread = new Thread(Run) { IsBackground = true, Name = "Input hook", Priority = ThreadPriority.Highest };
        _thread.Start();
        _started.Wait();
    }

    public void Capture(Action<Chord?> done) => _capture = done;

    void Run()
    {
        _threadId = GetCurrentThreadId();
        var module = GetModuleHandleW(0);
        var keyboard = SetWindowsHookExW(KeyboardHook, &OnKey, module, 0);
        var mouse = SetWindowsHookExW(MouseHook, &OnMouse, module, 0);
        _started.Set();
        while (GetMessageW(out _, 0, 0, 0) > 0) { }
        UnhookWindowsHookEx(keyboard);
        UnhookWindowsHookEx(mouse);
    }

    [UnmanagedCallersOnly]
    static nint OnKey(int code, nint w, nint l)
    {
        if (code >= 0 && _current is { } hook)
        {
            var key = (HookKey*)l;
            if (((key->Flags & Injected) == 0 || hook.TrustInjected) && hook.Handle((ushort)key->Vk, w is KeyDown or SysKeyDown)) return 1;
        }
        return CallNextHookEx(0, code, w, l);
    }

    [UnmanagedCallersOnly]
    static nint OnMouse(int code, nint w, nint l)
    {
        // Left, right and middle button down.
        if (code >= 0 && w is 0x201 or 0x204 or 0x207 && (((HookMouse*)l)->Flags & MouseInjected) == 0 && _current is { } hook)
            Post(hook.UserActed);
        return CallNextHookEx(0, code, w, l);
    }

    static bool IsModifier(ushort vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or >= 0xA0 and <= 0xA5;

    static Mods Held()
    {
        static bool Down(int vk) => GetAsyncKeyState(vk) < 0;
        return (Down(0x11) ? Mods.Control : 0) | (Down(0x10) ? Mods.Shift : 0) | (Down(0x12) ? Mods.Alt : 0) | (Down(0x5B) || Down(0x5C) ? Mods.Win : 0);
    }

    /// <summary>Returns true to keep the key from reaching other apps.</summary>
    bool Handle(ushort vk, bool down)
    {
        if (_capture is { } capture)
        {
            if (IsModifier(vk) || !down) return false;
            _capture = null;
            var chord = new Chord(vk, Held());
            ThreadPool.QueueUserWorkItem(_ => capture(vk == Keys.Escape ? null : chord));
            return true;
        }
        if (vk == Hotkey.Vk && _held)
        {
            // Swallow auto-repeat, and the release that belongs to a press we swallowed.
            if (!down) { _held = false; Post(HotkeyUp); }
            return true;
        }
        if (vk == Hotkey.Vk && down && Held() == Hotkey.Mods)
        {
            _held = true;
            Post(HotkeyDown);
            return true;
        }
        if (down && !IsModifier(vk)) Post(UserActed);
        return false;
    }

    static void Post(Action? action)
    {
        if (action is not null) ThreadPool.QueueUserWorkItem(static a => ((Action)a!)(), action);
    }

    public void Dispose()
    {
        PostThreadMessageW(_threadId, Quit, 0, 0);
        _thread.Join(1000);
        _current = null;
    }
}

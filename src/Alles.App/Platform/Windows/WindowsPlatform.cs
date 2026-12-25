using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Alles.Core.Text;
using Avalonia;
using Avalonia.Controls;
using Microsoft.Win32;
using static Alles.App.Platform.Windows.Native;

namespace Alles.App.Platform.Windows;

[SupportedOSPlatform("windows")]
sealed unsafe class WindowsPlatform : IPlatform
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Alles";
    const int ExStyle = -20;
    const nint NoActivate = 0x08000000, ToolWindow = 0x80, AppWindow = 0x40000;
    const uint MouseActivate = 0x21, ExcludeFromCapture = 0x11;

    readonly InputHook _hook = new();
    readonly nint _start = Tone(520, 780), _stop = Tone(780, 520);
    nint _memoryDc, _bitmap, _bits;
    PixelSize _grabSize;

    public IEditor Editor { get; } = new WindowsEditor();

    public WindowsPlatform() => RunAtFullSpeed();

    /// <summary>
    /// Alles never has the active window, so Windows 11 would treat it as background work and move it to slow cores.
    /// </summary>
    public static bool RunAtFullSpeed()
    {
        const int powerThrottling = 4;
        const uint executionSpeed = 1;
        var info = new PowerThrottling { Version = 1, ControlMask = executionSpeed, StateMask = 0 };
        return SetProcessInformation(GetCurrentProcess(), powerThrottling, &info, (uint)sizeof(PowerThrottling));
    }

    public IReadOnlyList<Microphone> Microphones() => WindowsMicrophone.List();
    public IMicrophoneStream OpenMicrophone(string? id) => new WindowsMicrophone(id);

    public Chord Hotkey { set => _hook.Hotkey = value; }
    public event Action? HotkeyDown { add => _hook.HotkeyDown += value; remove => _hook.HotkeyDown -= value; }
    public event Action? HotkeyUp { add => _hook.HotkeyUp += value; remove => _hook.HotkeyUp -= value; }
    public event Action? UserActed { add => _hook.UserActed += value; remove => _hook.UserActed -= value; }
    public void CaptureKey(Action<Chord?> done) => _hook.Capture(done);

    public string? TypingProblem()
    {
        if (Environment.IsPrivilegedProcess) return null;
        GetWindowThreadProcessId(GetForegroundWindow(), out var id);
        const uint limitedQuery = 0x1000, tokenQuery = 8;
        const int elevation = 20;
        var process = OpenProcess(limitedQuery, false, id);
        if (process == 0) return null;
        try
        {
            if (!OpenProcessToken(process, tokenQuery, out var token)) return null;
            var known = GetTokenInformation(token, elevation, out var elevated, sizeof(int), out _);
            CloseHandle(token);
            return known && elevated != 0 ? "This window runs as administrator, so Windows blocks typing into it" : null;
        }
        finally { CloseHandle(process); }
    }

    public void Open(OpenTarget target)
    {
        try { Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(target.Target)) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException) { throw new UserProblem($"{target.Label} isn’t on this PC"); }
    }

    public void ShowEmojiPicker() => Editor.Press(new Chord(Keys.Period, Mods.Win));

    // Sounds

    /// <summary>A soft two-note cue as an in-memory WAV that lives as long as the app.</summary>
    static nint Tone(double from, double to)
    {
        const int rate = 22050, samples = rate * 130 / 1000;
        var wav = (byte*)NativeMemory.AllocZeroed(44 + samples * 2);
        var header = new BinaryWriter(new UnmanagedMemoryStream(wav, 44, 44, FileAccess.Write));
        header.Write("RIFF"u8); header.Write(36 + samples * 2); header.Write("WAVEfmt "u8); header.Write(16); header.Write((short)1); header.Write((short)1);
        header.Write(rate); header.Write(rate * 2); header.Write((short)2); header.Write((short)16); header.Write("data"u8); header.Write(samples * 2);
        header.Flush();
        double phase = 0;
        for (var i = 0; i < samples; i++)
        {
            var t = (double)i / samples;
            phase += 2 * Math.PI * (t < 0.42 ? from : to) / rate;
            var envelope = Math.Min(1, i / 180.0) * Math.Pow(1 - t, 1.6);
            ((short*)(wav + 44))[i] = (short)(Math.Sin(phase) * envelope * 3600);
        }
        return (nint)wav;
    }

    public void Chime(bool starting) => PlaySoundW((byte*)(starting ? _start : _stop), 0, 0x4 | 0x1 | 0x2); // memory, async, no default

    // Start with Windows

    public bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunName, $"\"{Environment.ProcessPath}\" --quiet");
            else key.DeleteValue(RunName, false);
        }
    }

    public bool AnimationsEnabled => !SystemParametersInfoW(0x1042, 0, out var on, 0) || on != 0;

    // Pill window

    public void PrepareOverlay(Window window)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } hwnd || hwnd == 0) return;
        SetWindowLongPtrW(hwnd, ExStyle, GetWindowLongPtrW(hwnd, ExStyle) & ~AppWindow | NoActivate | ToolWindow);
        Win32Properties.AddWndProcHookCallback(window, static (nint _, uint message, nint _, nint _, ref bool handled) =>
        {
            if (message != MouseActivate) return 0;
            handled = true;
            return 3; // handle the click without activating the window
        });
    }

    /// <remarks>Windows 10 before version 2004 refuses, and gets frosted glass instead.</remarks>
    public bool SeeBehind(Window window, bool on) =>
        window.TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != 0 && SetWindowDisplayAffinity(hwnd, on ? ExcludeFromCapture : 0) && on;

    public bool GrabScreen(PixelRect area, byte[] pixels)
    {
        var screen = GetDC(0);
        if (screen == 0) return false;
        try
        {
            if (_grabSize != area.Size)
            {
                FreeBitmap();
                _memoryDc = CreateCompatibleDC(screen);
                var info = new BitmapInfo { Size = 40, Width = area.Width, Height = -area.Height, Planes = 1, BitCount = 32 };
                _bitmap = CreateDIBSection(_memoryDc, &info, 0, out _bits, 0, 0);
                if (_bitmap == 0) return false;
                SelectObject(_memoryDc, _bitmap);
                _grabSize = area.Size;
            }
            if (!BitBlt(_memoryDc, 0, 0, area.Width, area.Height, screen, area.X, area.Y, 0x00CC0020)) return false;
            Marshal.Copy(_bits, pixels, 0, area.Width * area.Height * 4);
            return true;
        }
        finally { _ = ReleaseDC(0, screen); }
    }

    void FreeBitmap()
    {
        if (_memoryDc != 0) DeleteDC(_memoryDc);
        if (_bitmap != 0) DeleteObject(_bitmap);
        (_memoryDc, _bitmap, _grabSize) = (0, 0, default);
    }

    public void Dispose()
    {
        _hook.Dispose();
        FreeBitmap();
    }
}

using System.Runtime.InteropServices;

namespace Alles.App.Platform.Windows;

static unsafe partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct KeyboardInput { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }

    // The union in INPUT is as large as MOUSEINPUT: 32 bytes on 64-bit Windows.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct Input { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KeyboardInput Key; }

    [StructLayout(LayoutKind.Sequential)]
    public struct HookKey { public uint Vk, Scan, Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct HookMouse { public int X, Y; public uint Data, Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Message { public nint Hwnd; public uint Id; public nint W, L; public uint Time; public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct GuiThreadInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretRect;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfo
    {
        public int Size, Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPels, YPels;
        public uint Used, Important, Colors;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PowerThrottling { public uint Version, ControlMask, StateMask; }

    [LibraryImport("kernel32.dll")] public static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetProcessInformation(nint process, int kind, PowerThrottling* info, uint size);

    public const uint KeyUp = 2, Unicode = 4, Extended = 1;

    [LibraryImport("user32.dll", SetLastError = true)] public static partial uint SendInput(uint count, Input* inputs, int size);
    [LibraryImport("user32.dll")] public static partial short GetAsyncKeyState(int vk);
    [LibraryImport("user32.dll")] public static partial uint MapVirtualKeyW(uint code, uint type);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] public static partial uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    [LibraryImport("user32.dll", SetLastError = true)] public static partial nint SetWindowsHookExW(int id, delegate* unmanaged<int, nint, nint, nint> proc, nint module, uint thread);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] public static partial nint CallNextHookEx(nint hook, int code, nint w, nint l);
    [LibraryImport("user32.dll")] public static partial int GetMessageW(out Message message, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool PostThreadMessageW(uint thread, uint id, nint w, nint l);
    [LibraryImport("kernel32.dll")] public static partial uint GetCurrentThreadId();
    [LibraryImport("kernel32.dll")] public static partial nint GetModuleHandleW(nint name);

    [LibraryImport("user32.dll")] public static partial nint GetWindowLongPtrW(nint hwnd, int index);
    [LibraryImport("user32.dll")] public static partial nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SystemParametersInfoW(uint action, uint param, out int value, uint flags);

    [LibraryImport("user32.dll")] public static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int ReleaseDC(nint hwnd, nint dc);
    [LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] public static partial nint CreateDIBSection(nint dc, BitmapInfo* info, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] public static partial nint SelectObject(nint dc, nint item);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool DeleteObject(nint item);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool BitBlt(nint dc, int x, int y, int w, int h, nint source, int sx, int sy, uint op);

    [LibraryImport("winmm.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool PlaySoundW(byte* sound, nint module, uint flags);

    [LibraryImport("kernel32.dll")] public static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint id);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool CloseHandle(nint handle);
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool OpenProcessToken(nint process, uint access, out nint token);
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetTokenInformation(nint token, int kind, out int value, int size, out int needed);
}

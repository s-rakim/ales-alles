using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Alles.WindowsTests;

/// <summary>Runs only on Windows, with a desktop to click on.</summary>
sealed class DesktopFactAttribute : FactAttribute
{
    public DesktopFactAttribute() { if (!OperatingSystem.IsWindows()) Skip = "Needs a Windows desktop"; }
}

sealed class DesktopTheoryAttribute : TheoryAttribute
{
    public DesktopTheoryAttribute() { if (!OperatingSystem.IsWindows()) Skip = "Needs a Windows desktop"; }
}

/// <summary>Mouse, windows and pictures of the real screen.</summary>
static unsafe class Desktop
{
    [StructLayout(LayoutKind.Sequential)] public struct Box { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    delegate bool EachWindow(nint hwnd, nint state);
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, nint state);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint hwnd, out Box box);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint hwnd, StringBuilder text, int size);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, nint extra);
    [DllImport("user32.dll")] static extern bool MoveWindow(nint hwnd, int x, int y, int w, int h, bool repaint);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

    public static readonly string Shots = Directory.CreateDirectory(
        Environment.GetEnvironmentVariable("ALLES_SHOTS") ?? Path.Combine(Path.GetTempPath(), "alles-shots")).FullName;

    static Desktop() => SetProcessDpiAwarenessContext(-4); // per monitor, version 2

    public static string Title(nint hwnd)
    {
        var text = new StringBuilder(4000);
        _ = GetWindowTextW(hwnd, text, text.Capacity);
        return text.ToString();
    }

    public static List<nint> Windows(Func<nint, uint, bool> match)
    {
        var found = new List<nint>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var process);
            if (IsWindowVisible(hwnd) && GetWindowRect(hwnd, out var box) && box.Width > 40 && match(hwnd, process)) found.Add(hwnd);
            return true;
        }, 0);
        return found;
    }

    public static T WaitFor<T>(string what, Func<T?> look, double seconds = 20)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            if (look() is { } found && !found.Equals(default(T))) return found;
            Thread.Sleep(100);
        }
        Shoot("timeout-" + string.Concat(what.Where(char.IsLetterOrDigit)));
        throw new TimeoutException($"Waited {seconds} s for {what}. In front: “{Title(GetForegroundWindow())}”");
    }

    public static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(120);
        mouse_event(2, 0, 0, 0, 0);
        Thread.Sleep(60);
        mouse_event(4, 0, 0, 0, 0);
        Thread.Sleep(350);
    }

    public static void Click(nint hwnd, double x = .5, double y = .5)
    {
        GetWindowRect(hwnd, out var b);
        Click(b.Left + (int)(b.Width * x), b.Top + (int)(b.Height * y));
    }

    public static void Place(nint hwnd, int x, int y, int w, int h) { MoveWindow(hwnd, x, y, w, h, true); Thread.Sleep(400); }

    public static SKBitmap Picture(int x, int y, int w, int h)
    {
        var pixels = new byte[w * h * 4];
        using var platform = new Grabber();
        platform.Grab(x, y, w, h, pixels);
        var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        return bitmap;
    }

    public static (int W, int H) ScreenSize => (GetSystemMetrics(0), GetSystemMetrics(1));

    public static void Shoot(string name)
    {
        using var all = Picture(0, 0, ScreenSize.W, ScreenSize.H);
        Save(all, name);
    }

    public static void Save(SKBitmap picture, string name)
    {
        using var file = File.Create(Path.Combine(Shots, name + ".png"));
        picture.Encode(file, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>Plain screen copy, separate from the app's own so that one can be checked against the other.</summary>
    sealed class Grabber : IDisposable
    {
        [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd, nint dc);
        [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
        [DllImport("gdi32.dll")] static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
        [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(nint item);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
        [DllImport("gdi32.dll")] static extern bool BitBlt(nint dc, int x, int y, int w, int h, nint source, int sx, int sy, uint op);
        [DllImport("gdi32.dll")] static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, int[] info, uint usage);
        readonly nint _screen = GetDC(0);

        public void Grab(int x, int y, int w, int h, byte[] pixels)
        {
            var dc = CreateCompatibleDC(_screen);
            var bitmap = CreateCompatibleBitmap(_screen, w, h);
            var old = SelectObject(dc, bitmap);
            BitBlt(dc, 0, 0, w, h, _screen, x, y, 0x00CC0020);
            SelectObject(dc, old);
            // BITMAPINFOHEADER: size, width, top-down height, 1 plane and 32 bits, no compression.
            _ = GetDIBits(dc, bitmap, 0, (uint)h, pixels, [40, w, -h, 1 | 32 << 16, 0, 0, 0, 0, 0, 0, 0], 0);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }

        public void Dispose() => _ = ReleaseDC(0, _screen);
    }
}

/// <summary>An app to dictate into, closed again when the test ends.</summary>
sealed class TargetApp : IDisposable
{
    readonly List<Process> _mine = [];
    readonly string? _folder;
    public nint Window { get; }
    public string Name { get; }

    TargetApp(string name, string file, string arguments, Func<string, bool> title, string? folder)
    {
        (Name, _folder) = (name, folder);
        var before = Desktop.Windows((h, _) => title(Desktop.Title(h))).ToHashSet();
        _mine.Add(Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true })!);
        Window = Desktop.WaitFor(name, () => Desktop.Windows((h, _) => title(Desktop.Title(h)) && !before.Contains(h)).FirstOrDefault(), 40);
        Thread.Sleep(1200);
        Desktop.Place(Window, 60, 40, 820, 480);
        Focus();
    }

    public void Focus() => Desktop.Click(Window, .5, .55);

    public static TargetApp Notepad() => new("Notepad", "notepad.exe", "", t => t.Contains("Notepad"), null);

    /// <summary>A web page that copies its text box into the window title, so the test sees exactly what the page received.</summary>
    public static TargetApp Browser()
    {
        var folder = Directory.CreateTempSubdirectory("alles-edge").FullName;
        var page = Path.Combine(folder, "page.html");
        File.WriteAllText(page, """
            <!doctype html><meta charset="utf-8"><title>[]</title>
            <style>body{margin:0}textarea{box-sizing:border-box;width:100vw;height:100vh;padding:24px;font:18px sans-serif;border:0}</style>
            <textarea autofocus></textarea>
            <script>const t=document.querySelector('textarea');t.oninput=()=>document.title='['+t.value.replaceAll('\n','|')+']'</script>
            """);
        return new TargetApp("Edge", "msedge.exe",
            $"--user-data-dir=\"{folder}\\profile\" --no-first-run --no-default-browser-check --disable-sync --app=\"{new Uri(page)}\"", t => t.StartsWith('['), folder);
    }

    public string PageText
    {
        get
        {
            var title = Desktop.Title(Window);
            return title[1..(title.LastIndexOf(']') is var end and > 0 ? end : title.Length)].Replace('|', '\n');
        }
    }

    public void Dispose()
    {
        foreach (var p in _mine)
        {
            try { p.Kill(true); p.WaitForExit(5000); } catch (InvalidOperationException) { }
            p.Dispose();
        }
        if (_folder is null) return;
        try { Directory.Delete(_folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the browser may still be closing */ }
    }
}

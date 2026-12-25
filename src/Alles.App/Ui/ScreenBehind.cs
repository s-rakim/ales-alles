using System.Runtime.InteropServices;
using Alles.App.Platform;
using Avalonia;
using SkiaSharp;

namespace Alles.App.Ui;

/// <summary>
/// Watches the patch of screen behind the pill on its own thread and hands over a softened copy whenever it changes.
/// Pixels stay in memory and are replaced by the next frame.
/// </summary>
public sealed class ScreenBehind(IPlatform platform, Action<SKImage, double> changed) : IDisposable
{
    const int Lively = 100, Slow = 90, Resting = 220;

    readonly ManualResetEventSlim _wake = new();
    readonly Lock _gate = new();
    PixelRect _area;
    volatile bool _stopped;
    Thread? _thread;

    /// <summary>True while dictating, when recognising speech needs the processor more than the glass does.</summary>
    public bool Dictating { get; set; }

    public void Watch(PixelRect area)
    {
        lock (_gate) _area = area;
        _wake.Set();
        if (_thread is not null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Glass", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    void Run()
    {
        byte[] pixels = [], last = [];
        var unchanged = 0;
        while (!_stopped)
        {
            PixelRect area;
            lock (_gate) area = _area;
            var size = area.Width * area.Height * 4;
            if (size > 0)
            {
                if (pixels.Length != size) (pixels, last) = (new byte[size], new byte[size]);
                if (platform.GrabScreen(area, pixels) && !pixels.AsSpan().SequenceEqual(last))
                {
                    unchanged = 0;
                    changed(Soften(pixels, area.Size, out var light), light);
                    (pixels, last) = (last, pixels);
                }
                else unchanged++;
            }
            _wake.Reset();
            _wake.Wait(Dictating ? Lively : unchanged > 20 ? Resting : Slow);
        }
    }

    /// <summary>Blurs just enough that text behind the pill stops competing with its label.</summary>
    public static SKImage Soften(byte[] bgra, PixelSize size, out double light)
    {
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pin = GCHandle.Alloc(bgra, GCHandleType.Pinned);
        try
        {
            using var sharp = SKImage.FromPixelCopy(info, pin.AddrOfPinnedObject());
            using var surface = SKSurface.Create(info);
            var sigma = size.Height / 34f;
            using var filter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { ImageFilter = filter };
            surface.Canvas.DrawImage(sharp, 0, 0, paint);
            light = Lightness(bgra, size);
            return surface.Snapshot();
        }
        finally { pin.Free(); }
    }

    static double Lightness(byte[] bgra, PixelSize size)
    {
        double sum = 0;
        var count = 0;
        for (var y = size.Height / 4; y < size.Height * 3 / 4; y += 3)
            for (var x = size.Width / 8; x < size.Width * 7 / 8; x += 3, count++)
            {
                var i = (y * size.Width + x) * 4;
                sum += .114 * bgra[i] + .587 * bgra[i + 1] + .299 * bgra[i + 2];
            }
        return sum / Math.Max(1, count) / 255;
    }

    public void Dispose()
    {
        _stopped = true;
        _wake.Set();
        _thread?.Join(500);
    }
}

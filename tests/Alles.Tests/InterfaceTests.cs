using System.Runtime.InteropServices;
using Alles.App;
using Alles.App.Platform;
using Alles.App.Ui;
using Alles.Core.Data;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using SkiaSharp;

namespace Alles.Tests;

/// <summary>
/// Draws the real windows off screen. Set ALLES_SHOTS to a folder to keep the pictures, and put a 2400 by 1400 scene.png
/// there to see the glass over a desktop.
/// </summary>
public sealed class InterfaceTests : IDisposable
{
    const double Scale = 2;
    static readonly HeadlessUnitTestSession Ui = HeadlessUnitTestSession.StartNew(typeof(Entry));
    static readonly string? Shots = Environment.GetEnvironmentVariable("ALLES_SHOTS");
    readonly string _folder = Directory.CreateTempSubdirectory("alles-ui").FullName;

    public static class Entry
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<Alles.App.App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    public void Dispose() => Directory.Delete(_folder, true);

    static void Pump(int frames = 3)
    {
        for (var i = 0; i < frames; i++) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }
    }

    static SKBitmap Capture(Avalonia.Controls.Window window)
    {
        Pump();
        using var stream = new MemoryStream();
        window.CaptureRenderedFrame()!.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    /// <summary>The off-screen window surface is opaque, so draw the content alone to keep its transparency.</summary>
    static SKBitmap CaptureTransparent(Avalonia.Controls.Window window, PixelSize size)
    {
        Pump();
        using var target = new RenderTargetBitmap(size, new Vector(96 * Scale, 96 * Scale));
        target.Render((Visual)window.Content!);
        using var stream = new MemoryStream();
        target.Save(stream, new PngBitmapEncoderOptions());
        stream.Position = 0;
        return SKBitmap.Decode(stream);
    }

    static void Keep(SKBitmap picture, string name)
    {
        if (Shots is null) return;
        Directory.CreateDirectory(Shots);
        using var file = File.Create(Path.Combine(Shots, name + ".png"));
        picture.Encode(file, SKEncodedImageFormat.Png, 100);
    }

    SettingsWindow OpenSettings(DesktopStub platform, ThemeVariant theme, Tint tint)
    {
        var store = new Store(_folder);
        store.Save(new Settings
        {
            Tint = tint,
            Dictionary = [new() { Term = "Siobhán", SoundsLike = "shiv on, chevron" }, new() { Term = "Kubernetes" }],
            Automations =
            [
                new() { Phrases = ["sign off"], Actions = [new() { Kind = ActionKind.EnterText, Value = "Kind regards,\nSam" }] },
                new() { Phrases = ["start my morning"], Actions = [new() { Kind = ActionKind.Open, Value = "outlook" }, new() { Kind = ActionKind.Open, Value = "https://calendar.google.com" }] },
            ],
        });
        var host = new Host(platform, store);
        host.History.Add("Order seed potatoes before the end of the month.", 3, true);
        host.History.Add("Can we move Thursday’s call to four? I’d like Ines to join, and she’s travelling in the morning.", 6, true);
        Application.Current!.RequestedThemeVariant = theme;
        ((Alles.App.App)Application.Current).UseTint(tint);
        var window = new SettingsWindow { DataContext = new SettingsModel(host, platform) };
        window.SetRenderScaling(Scale);
        window.Show();
        return window;
    }

    [Theory, InlineData("Light", Tint.Green), InlineData("Dark", Tint.Blue), InlineData("Light", Tint.Blue), InlineData("Dark", Tint.Green)]
    public Task Every_settings_page_draws(string theme, Tint tint) => Ui.Dispatch(() =>
    {
        var window = OpenSettings(new DesktopStub(), theme == "Light" ? ThemeVariant.Light : ThemeVariant.Dark, tint);
        var model = (SettingsModel)window.DataContext!;
        foreach (var page in SettingsModel.Pages)
        {
            model.GoTo(page.Id);
            using var picture = Capture(window);
            Assert.True(picture.Pixels.Distinct().Count() > 50, $"{page.Id} is blank");
            Keep(picture, $"settings-{page.Id}-{theme.ToLower()}-{tint.ToString().ToLower()}");
        }
        model.GoTo("automations");
        model.EditAutomationCommand.Execute(model.Automations[1]);
        using var editing = Capture(window);
        Keep(editing, $"settings-automation-edit-{theme.ToLower()}-{tint.ToString().ToLower()}");
        window.Close();
    }, CancellationToken.None);

    [Theory, InlineData(Tint.Green), InlineData(Tint.Blue)]
    public Task Glass_stays_readable_over_light_and_dark_and_fills_while_listening(Tint tint) => Ui.Dispatch(() =>
    {
        var scenePath = Shots is null ? null : Path.Combine(Shots, "scene.png");
        using var scene = scenePath is not null && File.Exists(scenePath) ? SKBitmap.Decode(scenePath) : Stripes();
        using var canvas = new SKCanvas(scene);
        var tooFaint = new List<string>();
        // Over a highlighted document, over code, across a hard edge, and over plain text.
        foreach (var (state, x, y, voice) in new[]
        {
            (PillState.Ready, 190, 236, 0.0), (PillState.Ready, 735, 265, 0.0), (PillState.Listening, 463, 575, 0.8), (PillState.Listening, 100, 345, 0.25),
        })
        {
            var platform = new DesktopStub();
            var host = new Host(platform, new Store(_folder)) { State = state };
            host.Settings.Tint = tint;
            var pill = new PillWindow(host, platform);
            pill.SetRenderScaling(Scale);
            pill.Show();
            Pump();
            var size = PixelSize.FromSize(pill.ClientSize, Scale);
            var at = new PixelPoint((int)(x * Scale), (int)(y * Scale));
            using var patch = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var copy = new SKCanvas(patch)) copy.DrawBitmap(scene, -at.X, -at.Y);
            var pixels = new byte[size.Width * size.Height * 4];
            Marshal.Copy(patch.GetPixels(), pixels, 0, pixels.Length);
            pill.ShowBehind(ScreenBehind.Soften(pixels, size, out var light), light);
            for (var i = 0; i < 60; i++) pill.Step();
            pill.Surface.Voice = voice;
            pill.Surface.InvalidateVisual();
            using var picture = CaptureTransparent(pill, size);

            Assert.Equal(0, picture.GetPixel(2, 2).Alpha);
            // Every row the label's letters occupy, in the gap between the label and the divider.
            var ink = ((Avalonia.Media.ISolidColorBrush)pill.Ink).Color;
            var worst = Enumerable.Range(-(int)(8 * Scale), (int)(16 * Scale))
                .Min(dy => Contrast(picture.GetPixel((int)(size.Width * .70), size.Height / 2 + dy), new SKColor(ink.R, ink.G, ink.B)));
            if (worst < 4.5) tooFaint.Add($"{state} at {x},{y}: {worst:0.00}");
            canvas.DrawBitmap(picture, at.X, at.Y);
            pill.Close();
        }
        Keep(scene, $"pill-{tint.ToString().ToLower()}");
        Assert.Empty(tooFaint);
    }, CancellationToken.None);

    static SKBitmap Stripes()
    {
        var bitmap = new SKBitmap(2400, 1400);
        using var canvas = new SKCanvas(bitmap);
        for (var x = 0; x < 2400; x += 80) canvas.DrawRect(x, 0, 80, 1400, new SKPaint { Color = x % 160 == 0 ? SKColors.White : SKColors.Black });
        return bitmap;
    }

    static double Contrast(SKColor a, SKColor b)
    {
        static double Channel(byte c) => c / 255.0 is var v && v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
        static double Light(SKColor c) => .2126 * Channel(c.Red) + .7152 * Channel(c.Green) + .0722 * Channel(c.Blue);
        var (x, y) = (Light(a), Light(b));
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using Alles.App;
using Alles.App.Platform;
using Alles.App.Platform.Windows;
using Alles.App.Ui;
using Alles.Core.Data;
using Alles.Core.Speech;
using Alles.Core.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;
using Xunit.Abstractions;

namespace Alles.WindowsTests;

public sealed class DesktopTests(ITestOutputHelper output) : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("alles-win").FullName;
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    DictationSession Session(IEditor editor, Settings settings)
    {
        var session = new DictationSession(editor, () => settings);
        session.Notice += n => output.WriteLine("Notice: " + n);
        session.ReloadDictionary();
        return session;
    }

    static Settings WithSignature() => new()
    {
        Automations = [new() { Phrases = ["sign off"], Actions = [new() { Kind = ActionKind.EnterText, Value = "Grüße,\nZoë 🙂" }] }],
    };

    // Three rounds each, because timing faults can pass once by luck.
    [DesktopTheory, InlineData(1), InlineData(2), InlineData(3)]
    public void Notepad_can_be_dictated_into_and_edited(int round)
    {
        output.WriteLine($"Round {round}");
        using var app = TargetApp.Notepad();
        var editor = new WindowsEditor();
        var session = Session(editor, WithSignature());
        string Text() => editor.Read()?.Text.TrimEnd('\n') ?? "(cannot read)";

        session.Hear("Order seed potatoes today comma and beans for the fence.", 1);
        Assert.Equal("Order seed potatoes today, and beans for the fence.", Text());
        session.Hear("This sentence is a mistake.", 1);
        session.Hear("Scratch that.", 1);
        Assert.Equal("Order seed potatoes today, and beans for the fence.", Text());
        session.Hear("The mint stays in pots.", 1);
        session.Hear("Uppercase that.", 1);
        Assert.EndsWith("fence. THE MINT STAYS IN POTS.", Text());
        session.Hear("Undo that.", 1);
        Assert.EndsWith("fence. The mint stays in pots.", Text());

        session.Hear("Select previous sentence.", 1);
        var view = editor.Read()!;
        Assert.Equal("The mint stays in pots.", view.Text.Substring(view.Selection.Start, view.Selection.Length));
        session.Hear("The sage stays outside.", 1);
        Assert.EndsWith("fence. The sage stays outside.", Text());

        session.Hear("New paragraph.", 1);
        session.Hear("Sign off.", 1);
        Assert.EndsWith("The sage stays outside.\n\nGrüße,\nZoë 🙂", Text());
        Desktop.Shoot("notepad");
    }

    [DesktopTheory, InlineData(1), InlineData(2), InlineData(3)]
    public void A_web_page_can_be_dictated_into_and_edited(int round)
    {
        output.WriteLine($"Round {round}");
        using var app = TargetApp.Browser();
        var editor = new WindowsEditor();
        var session = Session(editor, WithSignature());
        void Expect(string text)
        {
            var clock = Stopwatch.StartNew();
            while (app.PageText != text && clock.Elapsed.TotalSeconds < 5) Thread.Sleep(50);
            Assert.Equal(text, app.PageText);
        }

        session.Hear("Order seed potatoes today comma and beans for the fence.", 1);
        Expect("Order seed potatoes today, and beans for the fence.");
        output.WriteLine($"Edge shares its text: {editor.Read() is not null}");
        session.Hear("This sentence is a mistake.", 1);
        session.Hear("Scratch that.", 1);
        Expect("Order seed potatoes today, and beans for the fence.");
        session.Hear("The mint stays in pots.", 1);
        session.Hear("Select previous sentence.", 1);
        session.Hear("The sage stays outside.", 1);
        Expect("Order seed potatoes today, and beans for the fence. The sage stays outside.");
        session.Hear("New line.", 1);
        session.Hear("Sign off.", 1);
        Expect("Order seed potatoes today, and beans for the fence. The sage stays outside.\nGrüße,\nZoë 🙂");
        Desktop.Shoot("edge");
    }

    [DesktopFact]
    public void The_shortcut_key_is_caught_and_other_keys_pass()
    {
        using var app = TargetApp.Notepad();
        var editor = new WindowsEditor();
        using var hook = new InputHook { Hotkey = new Chord(Keys.Backquote), TrustInjected = true };
        int down = 0, up = 0, acted = 0;
        hook.HotkeyDown += () => Interlocked.Increment(ref down);
        hook.HotkeyUp += () => Interlocked.Increment(ref up);
        hook.UserActed += () => Interlocked.Increment(ref acted);

        editor.Press(new Chord(Keys.Backquote));
        editor.Press(new Chord('A'));
        editor.Press(new Chord(Keys.Backquote, Mods.Shift));
        Thread.Sleep(400);
        Assert.Equal((1, 1), (down, up));
        Assert.Equal(2, acted);
        Assert.Equal("a~", editor.Read()?.Text.TrimEnd('\n'));

        Chord? caught = null;
        using var done = new ManualResetEventSlim();
        hook.Capture(c => { caught = c; done.Set(); });
        editor.Press(new Chord(Keys.F1 + 8, Mods.Control));
        Assert.True(done.Wait(3000));
        Assert.Equal("Ctrl+F9", caught?.ToString());
    }

    [DesktopFact]
    public void A_missing_microphone_is_explained()
    {
        var found = WindowsMicrophone.List();
        output.WriteLine("Microphones: " + string.Join(", ", found.Select(m => m.Name)));
        try
        {
            using var microphone = new WindowsMicrophone(null);
            var heard = 0;
            microphone.Samples += s => Interlocked.Add(ref heard, s.Length);
            Thread.Sleep(1000);
            output.WriteLine($"Recorded {heard} samples in a second");
            Assert.InRange(heard, 12000, 20000);
        }
        catch (UserProblem e)
        {
            output.WriteLine("Told the user: " + e.Message);
            Assert.Single(found);
            Assert.StartsWith("No microphone found", e.Message);
        }
    }

    [DesktopFact]
    public void Starting_with_Windows_can_be_switched()
    {
        using var platform = new WindowsPlatform();
        var before = platform.StartWithWindows;
        platform.StartWithWindows = true;
        Assert.True(platform.StartWithWindows);
        platform.StartWithWindows = false;
        Assert.False(platform.StartWithWindows);
        platform.StartWithWindows = before;
    }

    [DesktopFact]
    public void The_glass_sees_behind_itself_and_never_takes_focus()
    {
        using var app = TargetApp.Notepad();
        var typist = new WindowsEditor();
        typist.Type(string.Join('\n', Enumerable.Repeat("Beans can climb the fence behind the east bed, where the sun lasts longest.", 14)));
        Desktop.GetWindowRect(app.Window, out var target);
        var ready = new TaskCompletionSource();
        PillWindow? pill = null;
        Host? host = null;
        WindowsPlatform? platform = null;
        new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<Alles.App.App>().UsePlatformDetect().SetupWithoutStarting();
                new Store(_folder).Save(new Settings { PillX = target.Left + 180, PillY = target.Top + 170 });
                platform = new WindowsPlatform();
                host = new Host(platform, new Store(_folder)) { State = PillState.Ready };
                pill = new PillWindow(host, platform);
                pill.Show();
                ready.SetResult();
                Dispatcher.UIThread.MainLoop(CancellationToken.None);
            }
            catch (Exception e) { ready.TrySetException(e); }
        }) { IsBackground = true }.Apply(t => t.SetApartmentState(ApartmentState.STA)).Start();
        ready.Task.GetAwaiter().GetResult();
        Thread.Sleep(2500);

        T Ui<T>(Func<T> read) => Dispatcher.UIThread.Invoke(read);
        var (at, size) = Ui(() => (pill!.Position, PixelSize.FromSize(pill.ClientSize, pill.RenderScaling)));
        output.WriteLine($"Pill at {at}, {size}, transparency {Ui(() => pill!.ActualTransparencyLevel)}");
        Assert.Equal(app.Window, Desktop.GetForegroundWindow());

        SKBitmap Draw() => Ui(() =>
        {
            using var drawn = new RenderTargetBitmap(size, new Vector(96 * pill!.RenderScaling, 96 * pill.RenderScaling));
            drawn.Render((Visual)pill.Content!);
            using var stream = new MemoryStream();
            drawn.Save(stream, new PngBitmapEncoderOptions());
            stream.Position = 0;
            return SKBitmap.Decode(stream);
        });
        void Composite(string name)
        {
            // Screen capture leaves the pill out, so put its own drawing back where it is.
            using var screen = Desktop.Picture(0, 0, Desktop.ScreenSize.W, Desktop.ScreenSize.H);
            using var drawn = Draw();
            using (var canvas = new SKCanvas(screen)) canvas.DrawBitmap(drawn, at.X, at.Y);
            Desktop.Save(screen, name);
        }

        using var behind = Desktop.Picture(at.X, at.Y, size.Width, size.Height);
        Composite("glass-resting");
        Ui(() => { host!.State = PillState.Listening; return 0; });
        Thread.Sleep(1500);
        Composite("glass-listening");
        using (var me = Process.GetCurrentProcess()) output.WriteLine($"Processor for live glass while listening: {Processor(me, 3):P0} of one core");
        Assert.Equal(1, Ui(() => pill!.Surface.Level > .8 ? 1 : 0));

        // With live glass off the pill belongs in screenshots, and covers what was behind it.
        Ui(() => { host!.State = PillState.Ready; host.Settings.LiveGlass = false; host.ApplyLook(); return 0; });
        Thread.Sleep(1500);
        using var covered = Desktop.Picture(at.X, at.Y, size.Width, size.Height);
        Desktop.Shoot("glass-off-real-screen");
        var hidden = Difference(behind, covered);
        Ui(() => { host!.Settings.LiveGlass = true; host.ApplyLook(); return 0; });
        Thread.Sleep(1500);
        using var again = Desktop.Picture(at.X, at.Y, size.Width, size.Height);
        output.WriteLine($"Changed pixels, glass off: {hidden:P1}, glass on again: {Difference(behind, again):P1}");
        Assert.True(hidden > .1, "The pill is missing from screenshots with live glass off");
        Assert.True(Difference(behind, again) < .02, "The glass can see itself");

        // Dragging by the grip moves it and leaves the keyboard where it was.
        Desktop.Click(at.X + (int)(size.Width * .13), at.Y + size.Height / 2);
        Assert.Equal(app.Window, Desktop.GetForegroundWindow());
        Ui(() => { pill!.Close(); host!.Dispose(); return 0; });
        Dispatcher.UIThread.InvokeShutdown();
    }

    static double Difference(SKBitmap a, SKBitmap b)
    {
        var (x, y) = (a.Pixels, b.Pixels);
        return x.Zip(y).Count(p => Math.Abs(p.First.Red - p.Second.Red) + Math.Abs(p.First.Green - p.Second.Green) + Math.Abs(p.First.Blue - p.Second.Blue) > 24) / (double)x.Length;
    }

    [DesktopTheory, InlineData("parakeet-en"), InlineData("fast-en")]
    public async Task The_finished_app_types_what_is_spoken(string modelId)
    {
        var exe = Environment.GetEnvironmentVariable("ALLES_EXE");
        Assert.True(File.Exists(exe), "Set ALLES_EXE to the published Alles.exe");

        // Downloads the real model through the app's own installer, checksums included.
        var clock = Stopwatch.StartNew();
        var store = new Store(_folder);
        await new ModelInstaller(store.ModelsFolder).InstallAsync(ModelCatalog.Find(modelId), new Progress<double>(), CancellationToken.None);
        output.WriteLine($"Model installed in {clock.Elapsed.TotalSeconds:0} s");
        // Live glass off, so the pill shows up in the pictures.
        store.Save(new Settings { LiveGlass = false, ModelId = modelId });

        var speech = Path.Combine(_folder, "speech.wav");
        Speak(speech, "Please bring the signed forms on Thursday morning.", "We also need a projector for the second room.", "Scratch that.",
            "The early train leaves at nine, comma, so come early.");

        using var app = TargetApp.Notepad();
        using var alles = Process.Start(new ProcessStartInfo(exe!, $"--quiet --simulate \"{speech}\" --data \"{_folder}\""))!;
        try
        {
            nint[] Mine() => [.. Desktop.Windows((_, p) => p == alles.Id)];
            var pill = Desktop.WaitFor("the pill", () => Mine().FirstOrDefault(), 60);
            Thread.Sleep(1500);
            Assert.Equal(app.Window, Desktop.GetForegroundWindow());
            Desktop.Shoot($"app-1-started-{modelId}");

            // Wait for the model to load and settle, then see what Alles costs while doing nothing.
            Desktop.WaitFor("thread tuning", () => store.Load().ThreadsMeasuredWith, 60);
            Thread.Sleep(5000);
            output.WriteLine($"Threads: {store.Load().Threads}, processor while resting: {Processor(alles, 3):P1} of one core");

            // One click, even if the model is still loading.
            clock.Restart();
            Desktop.Click(pill, .42);
            Assert.Equal(app.Window, Desktop.GetForegroundWindow());

            var editor = new WindowsEditor();
            string Text() => editor.Read()?.Text.Trim() ?? "";
            Desktop.WaitFor("the first sentence", () => Text().Contains("signed forms", StringComparison.OrdinalIgnoreCase) ? "yes" : null, 60);
            Desktop.Shoot($"app-2-listening-{modelId}");
            Desktop.WaitFor("the last sentence", () => Text().Contains("come early", StringComparison.OrdinalIgnoreCase) ? "yes" : null, 60);
            Thread.Sleep(1500);
            Desktop.Shoot($"app-3-done-{modelId}");
            output.WriteLine($"Typed after {clock.Elapsed.TotalSeconds:0.0} s: {Text()}");
            Assert.Contains("Thursday morning", Text(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("projector", Text(), StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith(", so come early.", Text(), StringComparison.OrdinalIgnoreCase);

            // Opening Alles again brings up settings in the copy that is already running.
            using (var second = Process.Start(new ProcessStartInfo(exe!, $"--data \"{_folder}\""))!) Assert.True(second.WaitForExit(30000), "The second copy kept running");
            Desktop.WaitFor("the settings window", () => Mine().Length > 1 ? "yes" : null);
            Thread.Sleep(1500);
            Desktop.Shoot($"app-4-settings-{modelId}");
            alles.Refresh();
            output.WriteLine($"Memory in use: {alles.WorkingSet64 / 1_000_000} MB");
        }
        finally
        {
            if (!alles.HasExited) { alles.Kill(true); alles.WaitForExit(5000); }
        }
    }

    static double Processor(Process process, double seconds)
    {
        process.Refresh();
        var before = process.TotalProcessorTime;
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        process.Refresh();
        return (process.TotalProcessorTime - before).TotalSeconds / seconds;
    }

    [DesktopFact]
    public void Windows_is_told_not_to_slow_Alles_down() => Assert.True(WindowsPlatform.RunAtFullSpeed());

    /// <summary>Has a Windows voice read the sentences, with pauses between them.</summary>
    static void Speak(string path, params string[] sentences)
    {
        var words = string.Join("<break time='1400ms'/>", sentences);
        var script = $"""
            Add-Type -AssemblyName System.Speech
            $s = New-Object System.Speech.Synthesis.SpeechSynthesizer
            $f = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)
            $s.SetOutputToWaveFile('{path}', $f)
            $s.SpeakSsml("<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'>{words}<break time='1200ms'/></speak>")
            $s.Dispose()
            """;
        var file = path + ".ps1";
        File.WriteAllText(file, script);
        using var shell = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{file}\"") { RedirectStandardError = true })!;
        var errors = shell.StandardError.ReadToEnd();
        shell.WaitForExit();
        Assert.True(File.Exists(path) && new FileInfo(path).Length > 100_000, "The Windows voice made no audio. " + errors);
    }
}

static class Fluent
{
    public static T Apply<T>(this T item, Action<T> change) { change(item); return item; }
}

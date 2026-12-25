using Alles.App.Platform;
using Alles.Core.Speech;
using Avalonia;

namespace Alles.App;

/// <param name="Simulate">A WAV file to use in place of the microphone.</param>
/// <param name="DataFolder">Where settings, history and models live, if not the usual place.</param>
/// <param name="Quiet">Started by Windows, so do not open the settings window.</param>
public sealed record Options(string? Simulate = null, string? DataFolder = null, bool Quiet = false)
{
    public static Options Parse(string[] args)
    {
        string? After(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        return new Options(After("--simulate"), After("--data"), args.Contains("--quiet"));
    }
}

static class Program
{
    const string Name = "Alles.SingleInstance";
    static EventWaitHandle? _signal;

    [STAThread]
    public static int Main(string[] args)
    {
        App.Options = Options.Parse(args);
        if (OperatingSystem.IsWindows())
        {
            _signal = new EventWaitHandle(false, EventResetMode.AutoReset, Name, out var first);
            if (!first)
            {
                // Already running: ask that copy to show its settings, which is also how to get a hidden pill back.
                if (!App.Options.Quiet) _signal.Set();
                return 0;
            }
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static void WhenOpenedAgain(Action show)
    {
        if (_signal is not { } signal) return;
        new Thread(() => { while (signal.WaitOne()) Avalonia.Threading.Dispatcher.UIThread.Post(show); }) { IsBackground = true, Name = "Second start" }.Start();
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}

/// <summary>Plays a WAV file as if it were being spoken, at normal speed.</summary>
sealed class WavMicrophone : IMicrophoneStream
{
    volatile bool _stopped;
    public event Action<float[]>? Samples;
    public event Action? Lost;

    public WavMicrophone(string path)
    {
        var audio = WavFile.Read(path);
        new Thread(() =>
        {
            const int chunk = SpeechEngine.SampleRate / 20;
            for (var at = 0; at < audio.Length && !_stopped; at += chunk)
            {
                Thread.Sleep(50);
                Samples?.Invoke(audio[at..Math.Min(audio.Length, at + chunk)]);
            }
            if (!_stopped) Lost?.Invoke();
        }) { IsBackground = true, Name = "Simulated microphone" }.Start();
    }

    public void Dispose() => _stopped = true;
}

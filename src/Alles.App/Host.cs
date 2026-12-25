using Alles.App.Platform;
using Alles.Core.Data;
using Alles.Core.Speech;
using Alles.Core.Text;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Alles.App;

public enum PillState { NeedsModel, Loading, Ready, Listening, Finishing }

/// <summary>Connects the microphone, the speech engine and the focused app, and holds what the pill shows.</summary>
public sealed partial class Host : ObservableObject, IDisposable
{
    readonly IPlatform _platform;
    readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(3.2) };
    readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly DictationSession _session;
    readonly Func<IMicrophoneStream>? _simulated;
    SpeechEngine? _engine;
    IMicrophoneStream? _microphone;
    bool _startWhenReady;
    int _loads;

    public Store Store { get; }
    public Settings Settings { get; }
    public History History { get; }
    public ModelInstaller Installer { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PillText), nameof(PillIcon), nameof(ButtonName), nameof(ButtonHint))] PillState _state;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PillText), nameof(PillIcon))] string? _message;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAsking), nameof(Question))] EditPreview? _preview;

    /// <summary>Loudness of the microphone, 0 to 1. Read by the pill on every frame.</summary>
    public double Voice { get; private set; }
    public bool IsAsking => Preview is not null;
    public string Question => Preview is { } p ? $"Remove the last {p.Words} words?" : "";

    public string PillText => Message ?? State switch
    {
        PillState.NeedsModel => "Finish setup",
        PillState.Loading => _startWhenReady ? "Getting ready…" : "Warming up…",
        PillState.Listening => "Listening…",
        PillState.Finishing => "Finishing…",
        _ => "Start dictation",
    };
    public string PillIcon => Message is not null ? "alert" : State switch { PillState.Listening => "stop", PillState.NeedsModel => "settings", _ => "mic" };
    public string ButtonName => State switch { PillState.Listening => "Stop dictation", PillState.NeedsModel => "Finish setup", _ => "Start dictation" };
    public string ButtonHint => State == PillState.NeedsModel ? "Choose a speech model" : $"{ButtonName} ({Settings.Hotkey})";

    /// <summary>Pill size, glass or theme changed.</summary>
    public event Action? LookChanged;
    public event Action<string?>? SettingsRequested;
    public event Action? HistoryChanged;

    public Host(IPlatform platform, Store store, Func<IMicrophoneStream>? simulated = null)
    {
        (_platform, Store, _simulated) = (platform, store, simulated);
        Settings = store.Load();
        History = new History(store.Folder);
        Installer = new ModelInstaller(store.ModelsFolder);

        _session = new DictationSession(platform.Editor, () => Settings);
        _session.ReloadDictionary();
        _session.Notice += Show;
        _session.PreviewChanged += p => OnUi(() => Preview = p);
        _session.AppCommand += c => OnUi(() => Run(c));
        _session.Open += Open;
        _session.Dictated += (text, seconds) => OnUi(() =>
        {
            History.Add(text, seconds, Settings.KeepHistory);
            HistoryChanged?.Invoke();
        });

        platform.Hotkey = Settings.Hotkey;
        platform.UserActed += _session.UserActed;
        platform.HotkeyDown += () => OnUi(() => { if (Settings.HotkeyMode == HotkeyMode.Toggle) Toggle(); else Start(); });
        platform.HotkeyUp += () => OnUi(() => { if (Settings.HotkeyMode == HotkeyMode.Hold) Stop(); });

        _messageTimer.Tick += (_, _) => { _messageTimer.Stop(); Message = null; };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Store.Save(Settings); };
        State = Installer.IsInstalled(ModelCatalog.Find(Settings.ModelId)) ? PillState.Loading : PillState.NeedsModel;
    }

    static void OnUi(Action action) => Dispatcher.UIThread.Post(action);

    // Speech model

    static string DetectorPath(string folder)
    {
        // The pause detector ships inside the app but its runtime needs a file on disk.
        var path = Path.Combine(folder, "silero_vad.onnx");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(folder);
            using var source = AssetLoader.Open(new Uri("avares://Alles/Assets/silero_vad.onnx"));
            using var target = File.Create(path);
            source.CopyTo(target);
        }
        return path;
    }

    /// <summary>Loads the chosen model, replacing the current one.</summary>
    public async Task LoadModelAsync()
    {
        var load = ++_loads;
        var model = ModelCatalog.Find(Settings.ModelId);
        StopMicrophone();
        var old = _engine;
        _engine = null;
        if (!Installer.IsInstalled(model))
        {
            State = PillState.NeedsModel;
            if (old is not null) await Task.Run(old.Dispose);
            return;
        }
        State = PillState.Loading;
        try
        {
            var engine = await Task.Run(() =>
            {
                old?.Dispose();
                var folder = Installer.FolderOf(model);
                if (Settings.ThreadsMeasuredWith != model.Id)
                {
                    Settings.Threads = SpeechEngine.FindBestThreads(model, folder);
                    Settings.ThreadsMeasuredWith = model.Id;
                    OnUi(Save);
                }
                return new SpeechEngine(model, folder, DetectorPath(Store.ModelsFolder), Settings.PauseSeconds, Settings.Threads);
            });
            if (load != _loads) { engine.Dispose(); return; }
            engine.Heard += _session.Hear;
            engine.Finished += () => OnUi(() => { if (State == PillState.Finishing) State = PillState.Ready; });
            engine.Failed += e => Show(e is UserProblem ? e.Message : "Something interrupted that phrase. Say it again");
            _engine = engine;
            State = PillState.Ready;
            if (_startWhenReady) Start();
        }
        catch (Exception)
        {
            State = PillState.NeedsModel;
            Show("The speech model couldn’t load. Download it again in Settings");
        }
        finally { _startWhenReady = false; }
    }

    // Dictation

    [RelayCommand]
    public void Toggle()
    {
        switch (State)
        {
            case PillState.NeedsModel: SettingsRequested?.Invoke("voice"); break;
            case PillState.Loading:
                _startWhenReady = !_startWhenReady;
                OnPropertyChanged(nameof(PillText));
                break;
            case PillState.Listening: Stop(); break;
            default: Start(); break;
        }
    }

    public void Start()
    {
        if (State == PillState.Loading) _startWhenReady = true;
        if (State is not (PillState.Ready or PillState.Finishing) || _engine is not { } engine) return;
        if (_platform.TypingProblem() is { } problem) { Show(problem); return; }
        try
        {
            var microphone = _simulated?.Invoke() ?? _platform.OpenMicrophone(Settings.MicrophoneId);
            microphone.Samples += samples => { Measure(samples); engine.Push(samples); };
            microphone.Lost += () => OnUi(() => { if (_microphone == microphone) { Stop(); if (_simulated is null) Show("The microphone was disconnected"); } });
            _microphone = microphone;
        }
        catch (UserProblem e) { Show(e.Message); return; }
        Message = null;
        State = PillState.Listening;
        if (Settings.Sounds) _platform.Chime(true);
    }

    public void Stop()
    {
        _startWhenReady = false;
        if (State != PillState.Listening) return;
        StopMicrophone();
        State = PillState.Finishing;
        _engine?.Finish();
        if (Settings.Sounds) _platform.Chime(false);
    }

    void StopMicrophone()
    {
        var microphone = _microphone;
        _microphone = null;
        microphone?.Dispose();
        Voice = 0;
    }

    void Measure(float[] samples)
    {
        double sum = 0;
        foreach (var s in samples) sum += s * s;
        var decibels = 10 * Math.Log10(sum / Math.Max(1, samples.Length) + 1e-10);
        Voice = LoudnessOf(decibels);
    }

    /// <summary>Quiet room to raised voice, mapped to 0 to 1.</summary>
    public static double LoudnessOf(double decibels) => Math.Clamp((decibels + 52) / 34, 0, 1);

    [RelayCommand] void ApplyEdit() => Task.Run(_session.ApplyPreview);
    [RelayCommand] void CancelEdit() => Task.Run(_session.CancelPreview);
    [RelayCommand] void ShowSettings() => SettingsRequested?.Invoke(null);

    void Run(AppCommand command)
    {
        switch (command)
        {
            case AppCommand.StopListening: Stop(); break;
            case AppCommand.ShowSettings: SettingsRequested?.Invoke(null); break;
            case AppCommand.ShowCommands: SettingsRequested?.Invoke("commands"); break;
            case AppCommand.EmojiPicker: _platform.ShowEmojiPicker(); break;
        }
    }

    void Open(OpenTarget target)
    {
        try { _platform.Open(target); }
        catch (UserProblem e) { Show(e.Message); }
    }

    public void Show(string message) => OnUi(() =>
    {
        Message = message;
        _messageTimer.Stop();
        _messageTimer.Start();
    });

    // Settings

    public void Save() { _saveTimer.Stop(); _saveTimer.Start(); }

    public void ApplyHotkey()
    {
        _platform.Hotkey = Settings.Hotkey;
        OnPropertyChanged(nameof(ButtonHint));
        Save();
    }

    public void ApplyPause()
    {
        if (_engine is { } engine) engine.PauseSeconds = Settings.PauseSeconds;
        Save();
    }

    /// <summary>How long the last phrase took, which tells a slow PC apart from other problems.</summary>
    public Timing? LastPhrase => _engine?.LastPhrase;

    public void ApplyLook() { LookChanged?.Invoke(); Save(); }
    public void ApplyDictionary() { _session.ReloadDictionary(); Save(); }

    public void RememberPosition(double x, double y)
    {
        (Settings.PillX, Settings.PillY) = (x, y);
        Save();
    }

    public void Dispose()
    {
        StopMicrophone();
        if (_saveTimer.IsEnabled) Store.Save(Settings);
        _engine?.Dispose();
        _platform.Dispose();
    }
}

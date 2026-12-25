using System.Collections.ObjectModel;
using Alles.App.Platform;
using Alles.Core.Data;
using Alles.Core.Speech;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Alles.App.Ui;

public sealed record PageLink(string Id, string Title, string Icon);
public sealed record HistoryRow(string When, string Text);

/// <summary>One downloadable speech model and what can be done with it right now.</summary>
public sealed partial class ModelRow(SpeechModel model) : ObservableObject
{
    public SpeechModel Model => model;
    public string Name => model.Name;
    public bool Recommended => model == ModelCatalog.All[0];
    public string Summary => model.Summary;
    public string Size => $"{model.DownloadBytes / 1_000_000}\u00a0MB";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDownload), nameof(CanUse), nameof(CanRemove))] bool _installed;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUse), nameof(CanRemove))] bool _inUse;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDownload), nameof(ProgressText))] bool _downloading;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ProgressText))] double _progress;
    [ObservableProperty] string? _error;
    public CancellationTokenSource? Cancel { get; set; }
    public bool CanDownload => !Installed && !Downloading;
    public bool CanUse => Installed && !InUse;
    public bool CanRemove => Installed && !InUse;
    public string ProgressText => $"{Progress * 100:0}%";
}

public sealed partial class PhraseDraft : ObservableObject { [ObservableProperty] string _text = ""; }

public sealed partial class ActionDraft : ObservableObject
{
    public static string[] Kinds { get; } = ["Enter text", "Press keys", "Open", "Wait"];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Hint), nameof(ManyLines))] int _kind;
    [ObservableProperty] string _value = "";
    public bool ManyLines => Kind == (int)ActionKind.EnterText;
    public string Hint => (ActionKind)Kind switch
    {
        ActionKind.EnterText => "Kind regards,", ActionKind.PressKeys => "Ctrl+Enter", ActionKind.Open => "notepad or https://example.com", _ => "0.5 seconds",
    };
}

public sealed partial class SettingsModel : ObservableObject
{
    readonly Host _host;
    readonly IPlatform _platform;
    IMicrophoneStream? _test;

    public static PageLink[] Pages { get; } =
    [
        new("general", "General", "sliders"), new("voice", "Voice", "mic"), new("shortcut", "Shortcut", "keyboard"), new("dictionary", "Dictionary", "book"),
        new("automations", "Automations", "steps"), new("commands", "Commands", "speech"), new("history", "History", "history"),
    ];

    public SettingsModel(Host host, IPlatform platform)
    {
        (_host, _platform) = (host, platform);
        Models = [.. ModelCatalog.All.Where(m => !m.Retired || host.Installer.IsInstalled(m)).Select(m => new ModelRow(m))];
        RefreshModels();
        Entries = new(S.Dictionary);
        Automations = new(S.Automations);
        host.HistoryChanged += RefreshHistory;
        host.HistoryChanged += () => { OnPropertyChanged(nameof(SpeedText)); OnPropertyChanged(nameof(HasSpeed)); };
        RefreshHistory();
        RefreshMicrophones();
    }

    Settings S => _host.Settings;

    [ObservableProperty] PageLink _page = Pages[0];
    partial void OnPageChanged(PageLink value)
    {
        StopTest();
        if (value.Id == "voice") RefreshMicrophones();
        foreach (var n in (string[])[nameof(OnGeneral), nameof(OnVoice), nameof(OnShortcut), nameof(OnDictionary), nameof(OnAutomations), nameof(OnCommands), nameof(OnHistory)])
            OnPropertyChanged(n);
    }
    public void GoTo(string id) => Page = Pages.First(p => p.Id == id);
    public bool OnGeneral => Page.Id == "general";
    public bool OnVoice => Page.Id == "voice";
    public bool OnShortcut => Page.Id == "shortcut";
    public bool OnDictionary => Page.Id == "dictionary";
    public bool OnAutomations => Page.Id == "automations";
    public bool OnCommands => Page.Id == "commands";
    public bool OnHistory => Page.Id == "history";

    // General

    public double PillSize
    {
        get => S.PillSize;
        set
        {
            // Under half size the text is unreadable, so the slider goes from 50% straight to hidden.
            S.PillSize = value < 25 ? 0 : (int)Math.Max(50, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(PillSizeText));
            _host.ApplyLook();
        }
    }
    public string PillSizeText => S.PillSize == 0 ? "Hidden" : $"{S.PillSize}%";
    public bool LiveGlass { get => S.LiveGlass; set { S.LiveGlass = value; _host.ApplyLook(); } }
    public int Theme { get => (int)S.Theme; set { S.Theme = (ThemeChoice)value; _host.ApplyLook(); } }
    public bool Green { get => S.Tint == Tint.Green; set { if (value) SetTint(Tint.Green); } }
    public bool Blue { get => S.Tint == Tint.Blue; set { if (value) SetTint(Tint.Blue); } }
    void SetTint(Tint tint)
    {
        S.Tint = tint;
        OnPropertyChanged(nameof(Green));
        OnPropertyChanged(nameof(Blue));
        _host.ApplyLook();
    }
    public bool Sounds { get => S.Sounds; set { S.Sounds = value; _host.Save(); } }
    public bool StartWithWindows { get => _platform.StartWithWindows; set => _platform.StartWithWindows = value; }
    public bool AutoPunctuation { get => S.AutoPunctuation; set { S.AutoPunctuation = value; _host.Save(); } }
    public bool TrimShortPhrases { get => S.TrimShortPhrases; set { S.TrimShortPhrases = value; _host.Save(); } }

    // Voice

    public ObservableCollection<Microphone> Microphones { get; } = [];
    public Microphone? Microphone
    {
        get => Microphones.FirstOrDefault(m => m.Id == S.MicrophoneId) ?? Microphones.FirstOrDefault();
        set
        {
            if (value is null || value.Id == S.MicrophoneId) return;
            S.MicrophoneId = value.Id;
            _host.Save();
            if (IsTesting) { StopTest(); ToggleTest(); }
        }
    }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TestLabel))] bool _isTesting;
    [ObservableProperty] double _testLevel;
    [ObservableProperty] string? _testProblem;
    public string TestLabel => IsTesting ? "Stop test" : "Test microphone";

    void RefreshMicrophones()
    {
        Microphones.Clear();
        foreach (var m in _platform.Microphones()) Microphones.Add(m);
        OnPropertyChanged(nameof(Microphone));
    }

    [RelayCommand]
    void ToggleTest()
    {
        if (IsTesting) { StopTest(); return; }
        TestProblem = null;
        try
        {
            _test = _platform.OpenMicrophone(S.MicrophoneId);
            _test.Samples += samples =>
            {
                var level = Host.LoudnessOf(10 * Math.Log10(samples.Average(s => (double)s * s) + 1e-10));
                Dispatcher.UIThread.Post(() => TestLevel = IsTesting ? level : 0);
            };
            IsTesting = true;
        }
        catch (UserProblem e) { TestProblem = e.Message; }
    }

    public void StopTest()
    {
        _test?.Dispose();
        _test = null;
        IsTesting = false;
        TestLevel = 0;
    }

    public double Pause
    {
        get => S.PauseSeconds;
        set { S.PauseSeconds = Math.Round(value, 1); OnPropertyChanged(); OnPropertyChanged(nameof(PauseText)); _host.ApplyPause(); }
    }
    public string PauseText => $"{S.PauseSeconds:0.0}\u00a0s";

    public bool HasSpeed => _host.LastPhrase is not null;
    public string SpeedText
    {
        get
        {
            if (_host.LastPhrase is not { } last) return "";
            var text = $"Your last {last.SpeechSeconds:0.0} seconds of speech took {last.WorkSeconds:0.0} seconds to recognise.";
            if (last.WorkSeconds < last.SpeechSeconds * 0.3) return text + " This PC is keeping up well.";
            return S.ModelId == "fast-en" ? text + " This PC is working hard. Closing other apps may help." : text + " This PC is working hard, so “English, fast” would suit it better.";
        }
    }

    public ObservableCollection<ModelRow> Models { get; }
    public bool NeedsModel => !Models.Any(m => m.Installed);

    void RefreshModels()
    {
        foreach (var row in Models)
        {
            row.Installed = _host.Installer.IsInstalled(row.Model);
            row.InUse = row.Installed && S.ModelId == row.Model.Id;
        }
        OnPropertyChanged(nameof(NeedsModel));
    }

    [RelayCommand]
    async Task Download(ModelRow row)
    {
        (row.Error, row.Progress, row.Downloading) = (null, 0, true);
        row.Cancel = new CancellationTokenSource();
        try
        {
            await _host.Installer.InstallAsync(row.Model, new Progress<double>(p => row.Progress = p), row.Cancel.Token);
            row.Downloading = false;
            await Use(row);
        }
        catch (OperationCanceledException) { }
        catch (HttpRequestException) { row.Error = "The download stopped. Check your connection, then continue where it left off."; }
        catch (InvalidDataException e) { row.Error = e.Message; }
        catch (IOException) { row.Error = "The model couldn’t be saved. Check that the disk has enough free space."; }
        finally { row.Downloading = false; RefreshModels(); }
    }

    [RelayCommand] static void CancelDownload(ModelRow row) => row.Cancel?.Cancel();

    [RelayCommand]
    async Task Use(ModelRow row)
    {
        S.ModelId = row.Model.Id;
        _host.Save();
        RefreshModels();
        await _host.LoadModelAsync();
    }

    [RelayCommand]
    void RemoveModel(ModelRow row)
    {
        _host.Installer.Remove(row.Model);
        RefreshModels();
    }

    // Shortcut

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HotkeyText), nameof(CaptureLabel))] bool _capturing;
    public string HotkeyText => Capturing ? "Press a key…" : S.Hotkey.ToString();
    public string CaptureLabel => Capturing ? "Esc to cancel" : "Change key";
    public bool TapMode { get => S.HotkeyMode == HotkeyMode.Toggle; set => SetMode(value ? HotkeyMode.Toggle : HotkeyMode.Hold); }
    public bool HoldMode { get => S.HotkeyMode == HotkeyMode.Hold; set => SetMode(value ? HotkeyMode.Hold : HotkeyMode.Toggle); }

    void SetMode(HotkeyMode mode)
    {
        S.HotkeyMode = mode;
        OnPropertyChanged(nameof(TapMode));
        OnPropertyChanged(nameof(HoldMode));
        _host.Save();
    }

    [RelayCommand]
    void CaptureHotkey()
    {
        if (Capturing) return;
        Capturing = true;
        _platform.CaptureKey(chord => Dispatcher.UIThread.Post(() =>
        {
            if (chord is { } c) { S.Hotkey = c; _host.ApplyHotkey(); }
            Capturing = false;
        }));
    }

    // Dictionary

    public ObservableCollection<DictionaryEntry> Entries { get; }
    public bool HasEntries => Entries.Count > 0;
    [ObservableProperty] string _newTerm = "";
    [ObservableProperty] string _newSoundsLike = "";

    [RelayCommand]
    void AddEntry()
    {
        var term = NewTerm.Trim();
        if (term.Length == 0) return;
        if (Entries.FirstOrDefault(e => e.Term.Equals(term, StringComparison.OrdinalIgnoreCase)) is { } same) Entries.Remove(same);
        Entries.Insert(0, new DictionaryEntry { Term = term, SoundsLike = NewSoundsLike.Trim() });
        (NewTerm, NewSoundsLike) = ("", "");
        SaveEntries();
    }

    [RelayCommand] void RemoveEntry(DictionaryEntry entry) { Entries.Remove(entry); SaveEntries(); }

    void SaveEntries()
    {
        S.Dictionary = [.. Entries];
        OnPropertyChanged(nameof(HasEntries));
        _host.ApplyDictionary();
    }

    // Automations

    public ObservableCollection<Automation> Automations { get; }
    public bool HasAutomations => Automations.Count > 0;
    public ObservableCollection<PhraseDraft> DraftPhrases { get; } = [];
    public ObservableCollection<ActionDraft> DraftActions { get; } = [];
    [ObservableProperty] string? _draftProblem;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotEditing))] bool _editing;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DraftTitle))] bool _isNew;
    public bool NotEditing => !Editing;
    public string DraftTitle => IsNew ? "New automation" : "Edit automation";
    Guid _draftId;

    [RelayCommand]
    void EditAutomation(Automation? automation)
    {
        IsNew = automation is null;
        _draftId = automation?.Id ?? Guid.NewGuid();
        DraftPhrases.Clear();
        DraftActions.Clear();
        foreach (var p in automation?.Phrases ?? [""]) DraftPhrases.Add(new PhraseDraft { Text = p });
        foreach (var a in automation?.Actions ?? [new()]) DraftActions.Add(new ActionDraft { Kind = (int)a.Kind, Value = a.Value });
        (DraftProblem, Editing) = (null, true);
    }

    [RelayCommand] void AddPhrase() => DraftPhrases.Add(new PhraseDraft());
    [RelayCommand] void RemovePhrase(PhraseDraft phrase) => DraftPhrases.Remove(phrase);
    [RelayCommand] void AddAction() => DraftActions.Add(new ActionDraft());
    [RelayCommand] void RemoveAction(ActionDraft action) => DraftActions.Remove(action);
    [RelayCommand] void CancelAutomation() => Editing = false;

    [RelayCommand]
    void SaveAutomation()
    {
        var phrases = DraftPhrases.Select(p => p.Text.Trim()).Where(p => p.Length > 0).ToList();
        var actions = DraftActions.Where(a => a.Value.Trim().Length > 0).Select(a => new AutomationAction { Kind = (ActionKind)a.Kind, Value = a.Value }).ToList();
        if (phrases.Count == 0) { DraftProblem = "Add a phrase to say."; return; }
        if (actions.Count == 0) { DraftProblem = "Fill in at least one action."; return; }
        var saved = new Automation { Id = _draftId, Phrases = phrases, Actions = actions };
        var at = Automations.ToList().FindIndex(a => a.Id == _draftId);
        if (at >= 0) Automations[at] = saved; else Automations.Add(saved);
        SaveAutomations();
        Editing = false;
    }

    [RelayCommand]
    void DeleteAutomation()
    {
        if (Automations.FirstOrDefault(a => a.Id == _draftId) is { } found) Automations.Remove(found);
        SaveAutomations();
        Editing = false;
    }

    void SaveAutomations()
    {
        S.Automations = [.. Automations];
        OnPropertyChanged(nameof(HasAutomations));
        _host.Save();
    }

    // Commands

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CommandGroups), nameof(NoCommands))] string _commandSearch = "";
    public IReadOnlyList<CommandGroup> CommandGroups => CommandGuide.Search(CommandSearch);
    public bool NoCommands => CommandGroups.Count == 0;

    // History

    public ObservableCollection<HistoryRow> HistoryRows { get; } = [];
    public bool HasHistory => HistoryRows.Count > 0;
    public bool KeepHistory { get => S.KeepHistory; set { S.KeepHistory = value; _host.Save(); } }
    public string HistorySummary
    {
        get
        {
            var saved = _host.History.TimeSaved;
            var time = saved.TotalMinutes < 1 ? "" : saved.TotalHours < 1 ? $", about {saved.TotalMinutes:0} min faster than typing" : $", about {saved.TotalHours:0.0} hours faster than typing";
            return $"{_host.History.TotalWords:N0} words dictated{time}. Stored only on this PC.";
        }
    }

    void RefreshHistory()
    {
        HistoryRows.Clear();
        foreach (var i in _host.History.Items)
            HistoryRows.Add(new HistoryRow(i.At.Date == DateTimeOffset.Now.Date ? i.At.LocalDateTime.ToShortTimeString() : i.At.LocalDateTime.ToString("d MMM"), i.Text));
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HistorySummary));
    }

    [RelayCommand] void ClearHistory() { _host.History.Clear(); RefreshHistory(); }
}

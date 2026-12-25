using Alles.App.Platform;
using Alles.App.Ui;
using Alles.Core.Data;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Alles.App;

public partial class App : Application
{
    public static Options Options { get; set; } = new();
    Host? _host;
    IPlatform? _platform;
    PillWindow? _pill;
    SettingsWindow? _settings;

    // The stock text box fades example text to half strength, which is too faint to read, and a style cannot undo it.
    static App() => TemplatedControl.TemplateAppliedEvent.AddClassHandler<TextBox>(
        (_, e) => { if (e.NameScope.Find<TextBlock>("PART_Placeholder") is { } example) example.Opacity = 1; });

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _platform = OperatingSystem.IsWindows() ? new Platform.Windows.WindowsPlatform() : new DesktopStub();
            _host = new Host(_platform, new Store(Options.DataFolder ?? Store.DefaultFolder),
                Options.Simulate is { } wav ? () => new WavMicrophone(wav) : null);
            _host.SettingsRequested += ShowSettings;
            _host.LookChanged += ApplyLook;
            _pill = new PillWindow(_host, _platform);
            ApplyLook();
            AddTrayIcon(desktop);
            desktop.Exit += (_, _) => _host.Dispose();
            Program.WhenOpenedAgain(() => ShowSettings(null));
            if (_host.State == PillState.NeedsModel) ShowSettings("voice");
            _ = _host.LoadModelAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }

    void ApplyLook()
    {
        RequestedThemeVariant = _host!.Settings.Theme switch
        {
            ThemeChoice.Light => ThemeVariant.Light, ThemeChoice.Dark => ThemeVariant.Dark, _ => ThemeVariant.Default,
        };
        UseTint(_host.Settings.Tint);
        if (_host.Settings.PillSize == 0) _pill!.Hide(); else _pill!.Show();
    }

    readonly ResourceInclude _blue = new(new Uri("avares://Alles/")) { Source = new Uri("avares://Alles/Blue.axaml") };

    /// <summary>Recolours the settings window. The pill takes its colour from settings directly.</summary>
    public void UseTint(Tint tint)
    {
        var blue = tint == Tint.Blue;
        if (blue && !Resources.MergedDictionaries.Contains(_blue)) Resources.MergedDictionaries.Add(_blue);
        if (!blue) Resources.MergedDictionaries.Remove(_blue);
        var palettes = Styles.OfType<FluentTheme>().First().Palettes;
        palettes[ThemeVariant.Light].Accent = Color.Parse(blue ? "#1D5FC4" : "#16704A");
        palettes[ThemeVariant.Dark].Accent = Color.Parse(blue ? "#4C86DB" : "#3F9E6E");
    }

    void ShowSettings(string? page)
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow { DataContext = new SettingsModel(_host!, _platform!) };
            _settings.Closed += (_, _) => _settings = null;
        }
        if (page is not null) ((SettingsModel)_settings.DataContext!).GoTo(page);
        _settings.Show();
        _settings.Activate();
    }

    void AddTrayIcon(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var menu = new NativeMenu();
        void Add(string title, Action action)
        {
            var item = new NativeMenuItem(title);
            item.Click += (_, _) => action();
            menu.Add(item);
        }
        Add("Start or stop dictation", _host!.Toggle);
        Add("Settings", () => ShowSettings(null));
        menu.Add(new NativeMenuItemSeparator());
        Add("Quit Alles", () => desktop.Shutdown());
        using var image = AssetLoader.Open(new Uri("avares://Alles/Assets/alles.ico"));
        var tray = new TrayIcon { Icon = new WindowIcon(image), ToolTipText = "Alles", Menu = menu };
        tray.Clicked += (_, _) => ShowSettings(null);
        TrayIcon.SetIcons(this, [tray]);
    }
}

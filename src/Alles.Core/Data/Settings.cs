using System.Text.Json;
using System.Text.Json.Serialization;
using Alles.Core.Text;

namespace Alles.Core.Data;

public enum HotkeyMode { Toggle, Hold }
public enum ThemeChoice { System, Light, Dark }
public enum Tint { Green, Blue }
public enum ActionKind { EnterText, PressKeys, Open, Wait }

public sealed class DictionaryEntry
{
    public string Term { get; set; } = "";
    /// <summary>Ways the recogniser mishears the term, comma separated.</summary>
    public string SoundsLike { get; set; } = "";
}

public sealed class AutomationAction
{
    public ActionKind Kind { get; set; }
    public string Value { get; set; } = "";
}

public sealed class Automation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public List<string> Phrases { get; set; } = [];
    public List<AutomationAction> Actions { get; set; } = [];
}

public sealed class Settings
{
    public Chord Hotkey { get; set; } = new(Keys.Backquote);
    public HotkeyMode HotkeyMode { get; set; }
    public string? MicrophoneId { get; set; }
    public string ModelId { get; set; } = "parakeet-en";
    /// <summary>Percent. Zero hides the pill.</summary>
    public int PillSize { get; set; } = 100;
    public double? PillX { get; set; }
    public double? PillY { get; set; }
    public bool LiveGlass { get; set; } = true;
    public ThemeChoice Theme { get; set; }
    public Tint Tint { get; set; }
    public bool Sounds { get; set; } = true;
    public bool AutoPunctuation { get; set; } = true;
    public bool TrimShortPhrases { get; set; } = true;
    public double PauseSeconds { get; set; } = 0.5;
    /// <summary>Quickest thread count on this PC, and the model it was measured with.</summary>
    public int Threads { get; set; } = 2;
    public string? ThreadsMeasuredWith { get; set; }
    public bool KeepHistory { get; set; } = true;
    public List<DictionaryEntry> Dictionary { get; set; } = [];
    public List<Automation> Automations { get; set; } = [];
}

/// <summary>Everything Alles stores lives in one folder of plain files on this PC.</summary>
public sealed class Store(string folder)
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public string Folder { get; } = folder;
    public string ModelsFolder => Path.Combine(Folder, "models");
    string SettingsPath => Path.Combine(Folder, "settings.json");

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Alles");

    public Settings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath), Json) ?? new Settings();
                // Version 1.0 waited 0.6 s by default and never measured threads. Give those installs the shorter wait too.
                if (loaded is { ThreadsMeasuredWith: null, PauseSeconds: 0.6 }) loaded.PauseSeconds = new Settings().PauseSeconds;
                return loaded;
            }
        }
        catch (JsonException)
        {
            // Keep the unreadable file so hand edits are not lost, then start from defaults.
            File.Move(SettingsPath, SettingsPath + ".broken", true);
        }
        return new Settings();
    }

    public void Save(Settings settings)
    {
        Directory.CreateDirectory(Folder);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
        File.Move(temp, SettingsPath, true);
    }
}

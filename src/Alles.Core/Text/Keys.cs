namespace Alles.Core.Text;

[Flags]
public enum Mods { None = 0, Control = 1, Shift = 2, Alt = 4, Win = 8 }

/// <summary>A key plus modifiers. <see cref="Vk"/> is a Windows virtual-key code.</summary>
public readonly record struct Chord(ushort Vk, Mods Mods = Mods.None)
{
    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Mods.HasFlag(Mods.Control)) parts.Add("Ctrl");
        if (Mods.HasFlag(Mods.Win)) parts.Add("Win");
        if (Mods.HasFlag(Mods.Alt)) parts.Add("Alt");
        if (Mods.HasFlag(Mods.Shift)) parts.Add("Shift");
        parts.Add(Keys.NameOf(Vk));
        return string.Join("+", parts);
    }
}

public static class Keys
{
    public const ushort Backspace = 0x08, Tab = 0x09, Enter = 0x0D, CapsLock = 0x14, Escape = 0x1B, Space = 0x20,
        PageUp = 0x21, PageDown = 0x22, End = 0x23, Home = 0x24, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28,
        PrintScreen = 0x2C, Insert = 0x2D, Delete = 0x2E, LWin = 0x5B, F1 = 0x70, Period = 0xBE, Backquote = 0xC0;

    static readonly Dictionary<ushort, string> Names = new()
    {
        [Backspace] = "Backspace", [Tab] = "Tab", [Enter] = "Enter", [CapsLock] = "Caps Lock", [Escape] = "Esc", [Space] = "Space",
        [PageUp] = "Page Up", [PageDown] = "Page Down", [End] = "End", [Home] = "Home", [Left] = "Left", [Up] = "Up",
        [Right] = "Right", [Down] = "Down", [PrintScreen] = "Print Screen", [Insert] = "Insert", [Delete] = "Delete",
        [LWin] = "Windows", [Backquote] = "`", [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [Period] = ".",
        [0xBF] = "/", [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
        [0x13] = "Pause", [0x91] = "Scroll Lock", [0xA3] = "Right Ctrl", [0xA5] = "Right Alt",
    };

    public static string NameOf(ushort vk) =>
        Names.TryGetValue(vk, out var n) ? n
        : vk is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A ? ((char)vk).ToString()
        : vk is >= F1 and <= 0x87 ? $"F{vk - F1 + 1}"
        : vk is >= 0x60 and <= 0x69 ? $"Num {vk - 0x60}"
        : $"Key {vk}";

    static readonly Dictionary<string, ushort> Spoken = BuildSpoken();

    static Dictionary<string, ushort> BuildSpoken()
    {
        var d = new Dictionary<string, ushort>
        {
            ["backspace"] = Backspace, ["back space"] = Backspace, ["tab"] = Tab, ["enter"] = Enter, ["return"] = Enter,
            ["escape"] = Escape, ["esc"] = Escape, ["space"] = Space, ["space bar"] = Space, ["spacebar"] = Space,
            ["page up"] = PageUp, ["page down"] = PageDown, ["end"] = End, ["home"] = Home,
            ["left"] = Left, ["right"] = Right, ["up"] = Up, ["down"] = Down,
            ["left arrow"] = Left, ["right arrow"] = Right, ["up arrow"] = Up, ["down arrow"] = Down,
            ["arrow left"] = Left, ["arrow right"] = Right, ["arrow up"] = Up, ["arrow down"] = Down,
            ["print screen"] = PrintScreen, ["insert"] = Insert, ["delete"] = Delete, ["windows"] = LWin, ["windows key"] = LWin,
        };
        for (var c = 'a'; c <= 'z'; c++) d[c.ToString()] = (ushort)char.ToUpperInvariant(c);
        for (var i = 0; i <= 9; i++) d[i.ToString()] = (ushort)('0' + i);
        string[] digits = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];
        for (var i = 0; i <= 9; i++) d[digits[i]] = (ushort)('0' + i);
        for (var i = 1; i <= 12; i++)
        {
            d[$"f{i}"] = d[$"f {i}"] = d[$"f {digits[i]}"] = (ushort)(F1 + i - 1);
        }
        // How recognisers tend to write a lone letter name.
        foreach (var (word, letter) in new[]
        {
            ("ay", 'a'), ("be", 'b'), ("bee", 'b'), ("see", 'c'), ("sea", 'c'), ("dee", 'd'), ("ef", 'f'), ("gee", 'g'), ("aitch", 'h'),
            ("eye", 'i'), ("jay", 'j'), ("kay", 'k'), ("el", 'l'), ("em", 'm'), ("en", 'n'), ("oh", 'o'), ("pea", 'p'), ("pee", 'p'),
            ("cue", 'q'), ("queue", 'q'), ("are", 'r'), ("ess", 's'), ("tea", 't'), ("tee", 't'), ("you", 'u'), ("vee", 'v'),
            ("double you", 'w'), ("ex", 'x'), ("why", 'y'), ("zee", 'z'), ("zed", 'z'),
        }) d[word] = char.ToUpperInvariant(letter);
        return d;
    }

    /// <summary>Keys whose spoken name needs no "press" in front when it is the whole phrase.</summary>
    static readonly HashSet<string> Bare = ["backspace", "back space", "page up", "page down"];

    /// <summary>Parses "control shift d", "ctrl c", "page down twice". Input is lower-case, space separated.</summary>
    public static bool TryParse(string spoken, bool hadPress, out Chord chord, out int count)
    {
        chord = default;
        var words = Numbers.TakeCount(spoken.Split(' ', StringSplitOptions.RemoveEmptyEntries), out count);
        var mods = Mods.None;
        var i = 0;
        for (; i < words.Length; i++)
        {
            var m = words[i] switch
            {
                "control" or "ctrl" => Mods.Control,
                "shift" => Mods.Shift,
                "alt" or "alternate" => Mods.Alt,
                "windows" or "win" when i < words.Length - 1 && words[i + 1] != "key" => Mods.Win,
                _ => Mods.None,
            };
            if (m == Mods.None) break;
            mods |= m;
        }
        var key = string.Join(' ', words[i..]);
        if (key.Length == 0 || !Spoken.TryGetValue(key, out var vk)) return false;
        if (!hadPress && mods == Mods.None && !Bare.Contains(key)) return false;
        chord = new Chord(vk, mods);
        return true;
    }
}

public static class Numbers
{
    static readonly string[] Words = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty"];

    public static bool TryRead(string word, out int value) =>
        int.TryParse(word, out value) || (value = Array.IndexOf(Words, word)) >= 0;

    public static bool LooksNumeric(string word) =>
        word.Length > 0 && (char.IsDigit(word[0]) || Array.IndexOf(Words, word) >= 0 || word is "hundred" or "thousand" or "thirty" or "forty" or "fifty" or "sixty" or "seventy" or "eighty" or "ninety");

    /// <summary>Strips a trailing "twice", "three times" or "4 times" and returns it as a count (1 to 50).</summary>
    public static string[] TakeCount(string[] words, out int count)
    {
        count = 1;
        if (words.Length >= 2 && words[^1] == "twice") { count = 2; return words[..^1]; }
        if (words.Length >= 3 && words[^1] is "times" or "time" && TryRead(words[^2], out var n) && n > 0)
        {
            count = Math.Min(n, 50);
            return words[..^2];
        }
        return words;
    }
}

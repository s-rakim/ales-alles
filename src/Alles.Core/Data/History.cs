using System.Text.Json;

namespace Alles.Core.Data;

public sealed record HistoryItem(DateTimeOffset At, string Text, int Words, double Seconds);

/// <summary>What was dictated, newest first, kept only on this PC.</summary>
public sealed class History
{
    const int Limit = 500;
    const double TypingWordsPerMinute = 40;
    readonly string _path;
    readonly List<HistoryItem> _items = [];

    public History(string folder)
    {
        _path = Path.Combine(folder, "history.jsonl");
        if (!File.Exists(_path)) return;
        foreach (var line in File.ReadLines(_path))
        {
            try { if (JsonSerializer.Deserialize<HistoryItem>(line) is { } item) _items.Insert(0, item); }
            catch (JsonException) { /* a half-written last line after a crash */ }
        }
        if (_items.Count > Limit) { _items.RemoveRange(Limit, _items.Count - Limit); Rewrite(); }
    }

    public IReadOnlyList<HistoryItem> Items => _items;
    public int TotalWords => _items.Sum(i => i.Words);

    /// <summary>Time these words would have taken at an average 40 words a minute, less the time spent speaking.</summary>
    public TimeSpan TimeSaved =>
        TimeSpan.FromSeconds(Math.Max(0, TotalWords / TypingWordsPerMinute * 60 - _items.Sum(i => i.Seconds)));

    public static int CountWords(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    public void Add(string text, double seconds, bool persist)
    {
        text = text.Trim();
        if (text.Length == 0 || !persist) return;
        var item = new HistoryItem(DateTimeOffset.Now, text, CountWords(text), seconds);
        _items.Insert(0, item);
        if (_items.Count > Limit) _items.RemoveAt(_items.Count - 1);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.AppendAllText(_path, JsonSerializer.Serialize(item) + "\n");
    }

    public void Clear()
    {
        _items.Clear();
        File.Delete(_path);
    }

    void Rewrite() => File.WriteAllLines(_path, Enumerable.Reverse(_items).Select(i => JsonSerializer.Serialize(i)));
}

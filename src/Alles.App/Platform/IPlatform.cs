using Alles.Core.Text;
using Avalonia;
using Avalonia.Controls;

namespace Alles.App.Platform;

public sealed record Microphone(string? Id, string Name);

/// <summary>A running microphone. Samples are 16 kHz mono and arrive on a background thread.</summary>
public interface IMicrophoneStream : IDisposable
{
    event Action<float[]>? Samples;
    /// <summary>The device went away or stopped on its own.</summary>
    event Action? Lost;
}

/// <summary>A message for the user that explains what is wrong and what to do.</summary>
public sealed class UserProblem(string message) : Exception(message);

public interface IPlatform : IDisposable
{
    IEditor Editor { get; }
    IReadOnlyList<Microphone> Microphones();
    /// <exception cref="UserProblem">The microphone cannot be used.</exception>
    IMicrophoneStream OpenMicrophone(string? id);

    Chord Hotkey { set; }
    event Action? HotkeyDown;
    event Action? HotkeyUp;
    /// <summary>The user typed or clicked, as opposed to Alles doing so.</summary>
    event Action? UserActed;
    /// <summary>Reports the next key pressed instead of passing it on. Null if the user pressed Escape.</summary>
    void CaptureKey(Action<Chord?> done);

    /// <summary>Why typing into the current window cannot work, or null if it can.</summary>
    string? TypingProblem();
    void Open(OpenTarget target);
    void ShowEmojiPicker();
    void Chime(bool starting);
    bool StartWithWindows { get; set; }
    bool AnimationsEnabled { get; }

    /// <summary>Keeps the pill from taking focus when it is clicked.</summary>
    void PrepareOverlay(Window window);
    /// <summary>
    /// Hides the window from screen capture, so <see cref="GrabScreen"/> sees what is behind it, or shows it again.
    /// </summary>
    /// <returns>True if the screen behind the window can now be read.</returns>
    bool SeeBehind(Window window, bool on);
    /// <summary>Copies screen pixels as BGRA into <paramref name="pixels"/>.</summary>
    bool GrabScreen(PixelRect area, byte[] pixels);
}

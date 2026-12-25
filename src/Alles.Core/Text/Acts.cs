namespace Alles.Core.Text;

/// <summary>How a symbol sits against the words around it.</summary>
public enum Glue { Left, Right, Both, Spaced }

public enum EditKind
{
    Scratch, Restore, Undo, Select, SelectSentence, SelectPreviousSentence, SelectParagraph, SelectPreviousParagraph,
    SelectLine, DeleteLine, Uppercase, Lowercase, Bold, Unbold, Italic, Underline, Apply, Cancel,
}

public enum LockKind { Caps, Title }
public enum AppCommand { StopListening, ShowSettings, ShowCommands, EmojiPicker }
public enum NextCase { None, Upper, Lower, AllCaps }

/// <summary>One thing to do as a result of something the user said.</summary>
public abstract record Act;
public sealed record Say(string Text) : Act;
public sealed record Mark(string Text, Glue Glue) : Act;
public sealed record Break(int Lines) : Act;
public sealed record PressKey(Chord Chord, int Count = 1) : Act;
/// <param name="Spoken">What was said, typed as plain text if the phrase cannot be found.</param>
public sealed record Edit(EditKind Kind, int Count = 1, string? Phrase = null, string? Spoken = null) : Act;
public sealed record OpenTarget(string Target, string Label) : Act;
public sealed record SetLock(LockKind Kind, bool? On) : Act;
public sealed record CaseNext(NextCase Case) : Act;
public sealed record RunAutomation(Data.Automation Automation) : Act;
public sealed record Tell(AppCommand Command) : Act;

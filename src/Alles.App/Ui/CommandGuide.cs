namespace Alles.App.Ui;

public sealed record CommandLine(string Say, string Does);
public sealed record CommandGroup(string Title, IReadOnlyList<CommandLine> Lines);

/// <summary>The command reference shown in settings.</summary>
public static class CommandGuide
{
    static readonly CommandGroup[] All =
    [
        new("Fix what you just said",
        [
            new("scratch that", "Removes the last sentence. Repeat it, or say “scratch that three times”"),
            new("restore that", "Brings back what you scratched"),
            new("undo that", "Reverses the last thing Alles did"),
            new("uppercase that, lowercase that", "Changes the selection, or the last phrase"),
            new("apply edit, cancel edit", "Answers when Alles asks before a large removal"),
        ]),
        new("Select and format",
        [
            new("select that", "Selects the last phrase"),
            new("select sentence, select paragraph", "Selects around the cursor"),
            new("select previous sentence", "Selects the one before. Repeat to go further back"),
            new("select [words]", "Finds and selects those words"),
            new("bold that, italicize that, underline that", "Formats the selection, or the last phrase"),
            new("bold [words]", "Finds and formats those words"),
            new("select line, delete line", "Works on the line the cursor is on"),
        ]),
        new("Punctuation and lines",
        [
            new("comma, period, question mark", ", . ?"),
            new("exclamation mark, colon, semicolon", "! : ;"),
            new("hyphen, em dash, ellipsis", "- — …"),
            new("open quote, close quote", "\" \""),
            new("open paren, close paren", "( ) and the same for bracket, brace and angle bracket"),
            new("apostrophe, underscore, ampersand", "' _ &"),
            new("new line, new paragraph", "Starts a new line, or leaves a blank one"),
        ]),
        new("Symbols",
        [
            new("at sign, hashtag, dollar sign, percent sign", "@ # $ %"),
            new("plus sign, equals sign, asterisk", "+ = *"),
            new("forward slash, backslash, pipe sign", "/ \\ |"),
            new("12 times 4, 9 minus 3", "Between numbers, times, plus, minus and divided by become symbols"),
        ]),
        new("Capitals and spelling",
        [
            new("uppercase [word], lowercase [word]", "Changes the first letter of the next word"),
            new("all caps [word]", "Puts the next word in capitals"),
            new("press caps lock, press title lock", "Switches until you say it again"),
            new("C H E N", "Say three or more letters on their own to spell a word"),
            new("charlie hotel echo november", "The phonetic alphabet works too"),
            new("spell [letters]", "Spells anything, including two letters or numbers"),
        ]),
        new("Keys and shortcuts",
        [
            new("press enter, press tab, press escape", "Presses that key"),
            new("press control shift T", "Presses any shortcut"),
            new("press copy, press paste, press undo", "Common shortcuts by name"),
            new("control left, page down twice", "Moves around, as many times as you say"),
        ]),
        new("Open things",
        [
            new("press Google, open YouTube", "Opens a popular site"),
            new("open example dot com", "Opens any address"),
            new("press Word, open calculator", "Opens a program"),
            new("press emoji", "Opens the Windows emoji picker"),
            new("press settings, press help", "Opens this window"),
            new("stop listening", "Ends dictation"),
        ]),
        new("When you mean the words",
        [
            new("literal new line", "Types “New line” instead of starting one"),
        ]),
    ];

    public static IReadOnlyList<CommandGroup> Search(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return All;
        return [.. All.Select(g => new CommandGroup(g.Title, [.. g.Lines.Where(l => words.All(w =>
            $"{g.Title} {l.Say} {l.Does}".Contains(w, StringComparison.OrdinalIgnoreCase)))])).Where(g => g.Lines.Count > 0)];
    }
}

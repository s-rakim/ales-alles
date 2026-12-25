using Alles.Core.Data;
using Alles.Core.Text;

namespace Alles.Tests;

public class DictationTests
{
    readonly Settings _settings = new();

    (FakeEditor Editor, DictationSession Session) Start(bool readable = true)
    {
        var editor = new FakeEditor(readable);
        var session = new DictationSession(editor, () => _settings);
        session.ReloadDictionary();
        return (editor, session);
    }

    string Say(params string[] breaths)
    {
        var (editor, session) = Start();
        foreach (var b in breaths) session.Hear(b, 1);
        return editor.Text;
    }

    [Theory]
    [InlineData("Hi Lisa comma great news exclamation mark", "Hi Lisa, great news!")]
    [InlineData("Hi Lisa, comma, great news. Period.", "Hi Lisa, great news.")]
    [InlineData("Is it ready question mark new line let me know period", "Is it ready?\nLet me know.")]
    [InlineData("Dear Sam comma new paragraph thanks for coming.", "Dear Sam,\n\nThanks for coming.")]
    [InlineData("Dear Sam, new paragraph. Thanks for coming.", "Dear Sam\n\nThanks for coming.")]
    [InlineData("Call me open paren today close paren please", "Call me (today) please")]
    [InlineData("She said open quote hello there close quote and left", "She said \"hello there\" and left")]
    [InlineData("A well hyphen known writer", "A well-known writer")]
    [InlineData("It rose 12 percent sign last year", "It rose 12% last year")]
    [InlineData("It costs dollar sign 40 today", "It costs $40 today")]
    [InlineData("lisa at sign example dot com is the address", "lisa@example.com is the address")]
    [InlineData("snake underscore case is fine here", "Snake_case is fine here")]
    [InlineData("The answer is 12 times 4 I think", "The answer is 12 * 4 I think")]
    [InlineData("Wait em dash there is more", "Wait—there is more")]
    [InlineData("Bring eggs semicolon then milk please", "Bring eggs; then milk please")]
    public void Symbols_can_be_spoken_mid_sentence(string said, string typed) => Assert.Equal(typed, Say(said));

    [Theory]
    [InlineData("We offer a trial period of ten days.")]
    [InlineData("It happens three times a week.")]
    [InlineData("There is a comma missing from line two.")]
    [InlineData("He was treated for colon cancer last year.")]
    [InlineData("The pros plus the cons are listed.")]
    [InlineData("You can press control C to copy the text.")]
    [InlineData("I will select the best candidate tomorrow.")]
    [InlineData("Bold claims need strong evidence.")]
    [InlineData("I told him to delete that.")]
    [InlineData("Open the door and go to work.")]
    [InlineData("Dr. Chen will see you at 3.15 on Main St. today.")]
    public void Ordinary_speech_is_left_alone(string said) => Assert.Equal(said, Say(said));

    [Fact]
    public void Literal_types_a_command_as_words() => Assert.Equal("New line", Say("Literal new line"));

    [Fact]
    public void Breaths_are_joined_with_spaces_and_sentence_case()
    {
        Assert.Equal("The north hall is booked. See you in June.", Say("The north hall is booked.", "See you in June."));
        Assert.Equal("I was thinking, and then it rained all day.", Say("I was thinking comma", "And then it rained all day."));
        Assert.Equal("Yesterday I met, Sarah from the office downtown.", Say("Yesterday I met comma", "Sarah from the office downtown."));
    }

    [Theory]
    [InlineData("The early train leaves at nine.", "Comma, so come early.", "The early train leaves at nine, so come early.")]
    [InlineData("The early train leaves at nine,", "comma so come early.", "The early train leaves at nine, so come early.")]
    [InlineData("Will the train be late.", "Question mark.", "Will the train be late?")]
    [InlineData("The early train leaves at nine.", "Period.", "The early train leaves at nine.")]
    [InlineData("The early train leaves at nine period", "Comma.", "The early train leaves at nine.,")]
    public void Spoken_punctuation_after_a_pause_replaces_the_guess(string first, string second, string typed)
    {
        foreach (var readable in new[] { true, false })
        {
            var (editor, session) = Start(readable);
            session.Hear(first, 1);
            session.Hear(second, 1);
            Assert.Equal(typed, editor.Text);
            session.Hear("Undo that.", 1);
            session.Hear("Undo that.", 1);
            Assert.Equal("", editor.Text);
        }
    }

    [Fact]
    public void A_misheard_comma_is_still_a_comma() =>
        Assert.Equal("The early train leaves at nine, so come early.", Say("The early train leaves at nine. Kama. So come early."));

    [Fact]
    public void A_fragment_in_an_empty_field_loses_its_full_stop()
    {
        Assert.Equal("Garden plan sketch", Say("Garden plan sketch."));
        Assert.Equal("We are done here now. Thank you.", Say("We are done here now.", "Thank you."));
        Assert.Equal("Garden plan sketch.", Say("Garden plan sketch period"));
    }

    [Fact]
    public void Automatic_punctuation_can_be_turned_off()
    {
        _settings.AutoPunctuation = false;
        Assert.Equal("Well it cost 3.50 at Joe's yes. Really", Say("Well, it cost 3.50 at Joe's, yes period really?"));
    }

    [Theory]
    [InlineData("Meet uppercase bob at noon tomorrow", "Meet Bob at noon tomorrow")]
    [InlineData("The brand is lowercase Bob these days", "The brand is bob these days")]
    [InlineData("This is all caps urgent today", "This is URGENT today")]
    [InlineData("Press caps lock stop shouting press caps lock at me", "STOP SHOUTING at me")]
    [InlineData("Enable title lock the north hall disable title lock is nice", "The North Hall is nice")]
    public void Case_commands(string said, string typed) => Assert.Equal(typed, Say(said));

    [Theory]
    [InlineData("B O B", "Bob")]
    [InlineData("B. O. B.", "Bob")]
    [InlineData("B-O-B.", "Bob")]
    [InlineData("Charlie Hotel Echo November", "Chen")]
    [InlineData("Spell capital C H E N", "Chen")]
    [InlineData("C as in cat H E N", "Chen")]
    public void Spelling(string said, string typed) => Assert.Equal(typed, Say(said));

    [Theory]
    [InlineData("Press control C.", "Ctrl+C:")]
    [InlineData("Press Ctrl+C", "Ctrl+C:")]
    [InlineData("Press control see", "Ctrl+C:")]
    [InlineData("Press Control Shift Alt E.", "Ctrl+Alt+Shift+E:")]
    [InlineData("Press alt A", "Alt+A:")]
    [InlineData("Press copy", "Ctrl+C:")]
    [InlineData("Control left.", "Ctrl+Left:")]
    [InlineData("Press Undo.", "Ctrl+Z:")]
    [InlineData("Press escape", "Esc")]
    [InlineData("Page down", "Page Down")]
    [InlineData("Press F5", "F5")]
    public void Keys_and_shortcuts(string said, string pressed)
    {
        var (editor, session) = Start();
        session.Hear(said, 1);
        Assert.Equal([pressed], editor.Shortcuts);
        Assert.Equal("", editor.Text);
    }

    [Theory]
    [InlineData("Press Google.", "https://google.com")]
    [InlineData("Open example dot com", "https://example.com")]
    [InlineData("Press Word", "winword")]
    [InlineData("Open calculator.", "calc")]
    public void Places_open(string said, string target)
    {
        var (_, session) = Start();
        OpenTarget? opened = null;
        session.Open += t => opened = t;
        session.Hear(said, 1);
        Assert.Equal(target, opened?.Target);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Scratch_that_removes_the_last_breath_then_earlier_ones(bool readable)
    {
        var (editor, session) = Start(readable);
        editor.Set("Kept.");
        session.Hear("First thing I said here.", 1);
        session.Hear("Second thing I said here.", 1);
        session.Hear("Scratch that.", 1);
        Assert.EndsWith("First thing I said here.", editor.Text);
        session.Hear("Delete that", 1);
        Assert.Equal("Kept.", editor.Text);
        session.Hear("Scratch that", 1);
        Assert.Equal("Kept.", editor.Text);
    }

    [Fact]
    public void Scratch_that_counts_and_works_backwards_through_a_long_breath()
    {
        var (editor, session) = Start();
        session.Hear("One is here. Two is here. Three is here.", 1);
        session.Hear("Scratch that.", 1);
        Assert.Equal("One is here. Two is here.", editor.Text);
        session.Hear("Restore that.", 1);
        Assert.Equal("One is here. Two is here. Three is here.", editor.Text);
        session.Hear("Scratch that twice.", 1);
        Assert.Equal("One is here.", editor.Text);
        session.Hear("Two again now.", 1);
        Assert.Equal("One is here. Two again now.", editor.Text);
    }

    [Fact]
    public void A_command_can_end_the_same_breath()
    {
        var (editor, session) = Start();
        session.Hear("Please keep this sentence.", 1);
        session.Hear("Drop this one, scratch that.", 1);
        Assert.Equal("Please keep this sentence.", editor.Text);
    }

    [Fact]
    public void Nothing_is_deleted_after_the_user_moves_the_cursor()
    {
        foreach (var readable in new[] { true, false })
        {
            var (editor, session) = Start(readable);
            string? notice = null;
            session.Notice += n => notice = n;
            session.Hear("Dictated words are here.", 1);
            editor.Set("Dictated words are here. And typed ones.");
            session.UserActed();
            session.Hear("Scratch that", 1);
            Assert.Equal("Dictated words are here. And typed ones.", editor.Text);
            Assert.Equal("Nothing recent to scratch", notice);
        }
    }

    [Fact]
    public void Changing_window_forgets_what_was_typed()
    {
        var (editor, session) = Start(false);
        session.Hear("Dictated words are here.", 1);
        editor.Window = 2;
        editor.Set("Something else");
        session.Hear("Scratch that", 1);
        Assert.Equal("Something else", editor.Text);
    }

    [Fact]
    public void A_large_scratch_asks_first()
    {
        var (editor, session) = Start();
        var previews = new List<EditPreview?>();
        session.PreviewChanged += previews.Add;
        var longText = string.Join(' ', Enumerable.Repeat("word", 80)) + " end.";
        session.Hear(longText, 1);
        var typed = editor.Text;
        session.Hear("Scratch that.", 1);
        Assert.Equal(typed, editor.Text);
        Assert.Equal(81, previews[0]!.Words);
        session.Hear("Cancel edit.", 1);
        Assert.Equal(typed, editor.Text);
        session.Hear("Scratch that.", 1);
        session.Hear("Apply edit.", 1);
        Assert.Equal("", editor.Text);
        Assert.Null(previews[^1]);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Undo_reverses_each_kind_of_edit(bool readable)
    {
        var (editor, session) = Start(readable);
        session.Hear("The house is booked.", 1);
        session.Hear("Uppercase that.", 1);
        Assert.Equal("THE HOUSE IS BOOKED.", editor.Text);
        session.Hear("Undo that.", 1);
        Assert.Equal("The house is booked.", editor.Text);
        session.Hear("Undo that.", 1);
        Assert.Equal("", editor.Text);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Selecting_sentences_walks_backwards(bool readable)
    {
        var (editor, session) = Start(readable);
        session.Hear("One is here. Two is here. Three is here.", 1);
        session.Hear("Select previous sentence.", 1);
        Assert.Equal("Three is here.", editor.Selected);
        session.Hear("Select previous sentence.", 1);
        Assert.Equal("Two is here.", editor.Selected);
        session.Hear("Uppercase that.", 1);
        Assert.Equal("One is here. TWO IS HERE. Three is here.", editor.Text);
    }

    [Fact]
    public void Arrow_keys_take_over_when_an_app_refuses_to_select()
    {
        var (editor, session) = Start();
        editor.Selectable = false;
        editor.Set(" And typed afterwards.", 0);
        session.Hear("One is here. Two is here. Three is here.", 1);
        session.Hear("Select previous sentence.", 1);
        Assert.Equal("Three is here.", editor.Selected);
        session.Hear("Select previous sentence.", 1);
        Assert.Equal("Two is here.", editor.Selected);
        session.Hear("Select previous sentence.", 1);
        session.Hear("Press right.", 1);
        editor.Set("One is here. Two is here. And typed afterwards.", 25);
        session.UserActed();
        session.Hear("Bold one.", 1);
        Assert.Equal(["Ctrl+B:One"], editor.Shortcuts);
        Assert.Equal(25, editor.Caret);
        session.Hear("Select previous sentence.", 1);
        session.Hear("The second one changed.", 1);
        Assert.Equal("One is here. The second one changed. And typed afterwards.", editor.Text);
    }

    [Fact]
    public void Selecting_a_paragraph_and_the_sentence_at_the_cursor()
    {
        var (editor, session) = Start();
        editor.Set("Alpha one. Alpha two.\nBeta one. Beta two.", 25);
        session.Hear("Select sentence", 1);
        Assert.Equal("Beta one.", editor.Selected);
        session.Hear("Select paragraph", 1);
        Assert.Equal("Beta one. Beta two.", editor.Selected);
        session.Hear("Select previous paragraph", 1);
        Assert.Equal("Alpha one. Alpha two.", editor.Selected);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Phrases_can_be_formatted_and_the_cursor_comes_back(bool readable)
    {
        var (editor, session) = Start(readable);
        session.Hear("The north hall is reserved for June.", 1);
        session.Hear("Bold north hall.", 1);
        Assert.Equal(["Ctrl+B:north hall"], editor.Shortcuts);
        session.Hear("See you there soon.", 1);
        Assert.Equal("The north hall is reserved for June. See you there soon.", editor.Text);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void Select_that_then_talking_replaces_it(bool readable)
    {
        var (editor, session) = Start(readable);
        session.Hear("Keep this bit here.", 1);
        session.Hear("Wrong words entirely here.", 1);
        session.Hear("Select that.", 1);
        Assert.Equal("Wrong words entirely here.", editor.Selected);
        session.Hear("Right words this time.", 1);
        Assert.Equal("Keep this bit here. Right words this time.", editor.Text);
    }

    [Fact]
    public void Commands_use_the_users_own_selection_first()
    {
        var (editor, session) = Start();
        editor.Set("make this loud please");
        editor.SelectAt(10, 4);
        session.Hear("Uppercase that", 1);
        Assert.Equal("make this LOUD please", editor.Text);
        editor.SelectAt(9, 5);
        session.UserActed();
        session.Hear("Scratch that", 1);
        Assert.Equal("make this please", editor.Text);
    }

    [Fact]
    public void Delete_line_and_backspace()
    {
        var (editor, session) = Start();
        editor.Set("First\nSecond");
        session.Hear("Delete line", 1);
        Assert.Equal("First\n", editor.Text);
        session.Hear("Backspace twice", 1);
        Assert.Equal("Firs", editor.Text);
    }

    [Fact]
    public void Automations_run_every_action_in_order()
    {
        _settings.Automations.Add(new Automation
        {
            Phrases = ["Enter signature", "Sign off"],
            Actions =
            [
                new() { Kind = ActionKind.EnterText, Value = "Kind regards,\r\nSam" },
                new() { Kind = ActionKind.PressKeys, Value = "Ctrl+Enter" },
                new() { Kind = ActionKind.Open, Value = "notepad" },
            ],
        });
        var (editor, session) = Start();
        OpenTarget? opened = null;
        session.Open += t => opened = t;
        session.Hear("Sign off.", 1);
        Assert.Equal("Kind regards,\nSam", editor.Text);
        Assert.Equal(["Ctrl+Enter:"], editor.Shortcuts);
        Assert.Equal("notepad", opened?.Target);
    }

    [Fact]
    public void The_personal_dictionary_fixes_names_but_not_everyday_words()
    {
        _settings.Dictionary =
        [
            new() { Term = "HubSpot" }, new() { Term = "Kubernetes" }, new() { Term = "Eridani", SoundsLike = "airy Danny, eri danny" },
            new() { Term = "Sean", SoundsLike = "Shawn" },
        ];
        Assert.Equal("Put it in HubSpot's notes today.", Say("Put it in hub spot's notes today."));
        Assert.Equal("Our Kubernetes cluster is up.", Say("Our cubernetes cluster is up."));
        Assert.Equal("Ask Eridani about it, please.", Say("Ask airy Danny about it, please."));
        Assert.Equal("Sean was seen on the scene.", Say("Shawn was seen on the scene."));
    }
}

public class StorageTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("alles-tests").FullName;
    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void Settings_survive_a_round_trip()
    {
        var store = new Store(_folder);
        store.Save(new Settings { Hotkey = new Chord('D', Mods.Control | Mods.Alt), PillSize = 0, Dictionary = [new() { Term = "Çelik" }] });
        var loaded = store.Load();
        Assert.Equal("Ctrl+Alt+D", loaded.Hotkey.ToString());
        Assert.Equal(0, loaded.PillSize);
        Assert.Equal("Çelik", loaded.Dictionary[0].Term);
    }

    [Theory]
    [InlineData("""{ "PauseSeconds": 0.6 }""", 0.5)]
    [InlineData("""{ "PauseSeconds": 0.9 }""", 0.9)]
    [InlineData("""{ "PauseSeconds": 0.6, "ThreadsMeasuredWith": "fast-en" }""", 0.6)]
    public void Old_installs_get_the_shorter_pause_unless_it_was_chosen(string saved, double pause)
    {
        File.WriteAllText(Path.Combine(_folder, "settings.json"), saved);
        Assert.Equal(pause, new Store(_folder).Load().PauseSeconds);
    }

    [Fact]
    public void A_damaged_settings_file_is_kept_aside()
    {
        File.WriteAllText(Path.Combine(_folder, "settings.json"), "{ nope");
        Assert.Equal(100, new Store(_folder).Load().PillSize);
        Assert.True(File.Exists(Path.Combine(_folder, "settings.json.broken")));
    }

    [Fact]
    public void History_is_newest_first_and_can_be_cleared()
    {
        var history = new History(_folder);
        history.Add("one two three four", 1, true);
        history.Add("secret", 1, false);
        history.Add("five six", 1, true);
        var reopened = new History(_folder);
        Assert.Equal(["five six", "one two three four"], reopened.Items.Select(i => i.Text));
        Assert.Equal(6, reopened.TotalWords);
        Assert.Equal(7, reopened.TimeSaved.TotalSeconds, 0.01);
        reopened.Clear();
        Assert.Empty(new History(_folder).Items);
    }
}

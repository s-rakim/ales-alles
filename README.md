# Alles

Dictation for Windows. Click into any text field, press `` ` `` and talk. Alles types what you say.

Speech is recognised on your own PC, so audio never leaves it. There is no account and no usage limit. The first run downloads a speech model (661 MB, or 286 MB for the lighter one).

- Say punctuation, or let Alles add it
- Fix things by voice: "scratch that", "undo that", "select previous sentence", "bold that"
- Press shortcuts and open sites or programs by voice
- Teach it names and jargon, and set up phrases that type or open things for you

## Download

Get `Alles.exe` from [Releases](https://github.com/s-rakim/ales-alles/releases). It is one file and nothing else needs installing. Windows may warn about an unknown publisher because the app isn't signed: choose **More info**, then **Run anyway**.

## Run the tests

Needs the .NET 10 SDK.

```bash
dotnet test tests/Alles.Tests
```

GitHub runs those on every push, then builds `Alles.exe` and tests it on a Windows desktop: dictating into Notepad and Edge, pressing the shortcut key, and turning recorded speech into text. Those machines have no microphone, so a live one is only tested by hand. A release is published when all of that passes and `<Version>` in `Directory.Build.props` is new.

`src/Alles.Core` holds the speech engine and everything about words. `src/Alles.App` holds the interface and the Windows layer.

Bundled third-party work is listed in [THIRD-PARTY.md](THIRD-PARTY.md).

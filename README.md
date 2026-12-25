# Alles

Dictation for Windows. Click into any text field, press `` ` `` and talk. Alles types what you say.

Speech is recognised on your own PC, so audio never leaves it. There is no account and no usage limit. The first run downloads a speech model (661 MB, or 286 MB for the lighter one).

- Say punctuation, or let Alles add it
- Fix things by voice: "scratch that", "undo that", "select previous sentence", "bold that"
- Press shortcuts and open sites or programs by voice
- Teach it names and jargon, and set up phrases that type or open things for you

## Status

The language, editing, storage and interface tests pass on Linux. The Windows parts (typing into other apps, the shortcut key, the microphone, the live glass effect) have not been run on Windows yet.

## Run the tests

Needs the .NET 10 SDK.

```bash
dotnet test
```

`src/Alles.Core` holds the speech engine and everything about words. `src/Alles.App` holds the interface and the Windows layer.

Bundled third-party work is listed in [THIRD-PARTY.md](THIRD-PARTY.md).

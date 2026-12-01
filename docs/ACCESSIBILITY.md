# Screen reader support

ReBuzz can be used with NVDA, JAWS and Narrator. Spoken feedback goes through
Windows UI Automation notifications, so no screen reader specific add-on is needed.

## What is accessible

| Area | How |
|---|---|
| Machine view (F3) | A machine **list** replaces the graphical canvas when a screen reader is running. Shift+F3 switches between the list and the canvas. |
| Connections | Listed per machine, with volume (dB) and pan sliders. |
| Machine parameters | One slider per global and track parameter. Sliders speak the machine's own value text (e.g. "0.13 s"), not raw numbers. |
| Pattern editor (F2) | Cursor movement is spoken: column, track, row and value. Typed values are read back. |
| Toolbar | Icon buttons get names from their tooltips (Play, Stop, Save...). BPM, TPB, Speed and Master volume are labelled. |
| Status | View changes, play/stop/record/loop, BPM changes, machines added/removed, connections, mute/solo/bypass, song opened/saved, undo/redo. |

## Keys

Global:

| Key | Action |
|---|---|
| F2 / F3 / F4 | Pattern editor / machine view / sequence editor |
| F5, F8, F7 | Play, stop, record |
| **Shift+F1** | Speak status: view, song, playing, BPM, position, machine count |
| **Shift+F3** | Switch between the machine list and the graphical machine view |

Machine list:

| Key | Action |
|---|---|
| Up/Down, first letter | Move between machines |
| Insert | New machine (searchable list: type to filter, Enter to create) |
| Delete | Delete machine |
| Ctrl+R | Rename |
| Ctrl+T / Ctrl+Shift+T | Connect output to... / connect input from... |
| Ctrl+M / Ctrl+L / Ctrl+B | Mute / solo / bypass |
| Ctrl+E | Edit the machine's patterns (creates pattern "00" if it has none) |
| Ctrl+W | Open the machine's own window (plugin GUIs are often not accessible) |
| Enter | Jump to the machine's parameter sliders |
| Alt+M / Alt+O / Alt+A | Jump to machines / connections / parameters |

Connections list: Delete disconnects, Enter moves to the volume slider (Alt+V volume, Alt+P pan).

Pattern editor: the editor's normal keys. Moving down a column says "row 5, C 4";
moving to another column also says the column and track; Right/Left inside a field says the digit.

## Settings (Preferences, General)

| Setting | Default | Meaning |
|---|---|---|
| AccessibleMachineView | Automatic | Automatic = machine list when Windows reports a running screen reader. Always / Never to force. |
| ScreenReaderAnnouncements | true | Spoken status messages on/off. |
| AllowNetworkAccess | **false** | ReBuzz makes no network connections unless enabled (update check, machine database download, online machine search). |

## Building (x64 only)

Needs Visual Studio 2022 or newer with the "C++ MFC for latest build tools" component.

```
msbuild ReBuzz.x64.slnf -restore -p:Configuration=Release -p:Platform=x64
```

Or run `.\build-dist.ps1`: it builds the same way and keeps the latest runnable build in
`dist\` (not in git). Start ReBuzz from `dist\ReBuzz.exe`; `dist\BUILD-INFO.txt` says which
commit it was built from. `.\build-dist.ps1 -NoBuild` only refreshes `dist` from the last build.

`ReBuzz.x64.slnf` leaves out:
- `ReBuzzEngine32` (32-bit bridge). Without it 32-bit Buzz machines are skipped; ReBuzz logs a warning and keeps running.
- `ReBuzzPatternXP` (optional native pattern editor; its submodule uses `std::tr1`, which the newest MSVC no longer has).

## Developing and testing without a screen reader

Set `REBUZZ_SPEECH_LOG` to a file path before starting ReBuzz and every announcement is
appended to that file with a timestamp:

```
set REBUZZ_SPEECH_LOG=%TEMP%\rebuzz-speech.log
ReBuzz.exe
```

Code:
- `ReBuzzGUI/BuzzGUI.Common/Accessibility/ScreenReader.cs`: `ScreenReader.Announce(text)`, usable from any GUI project.
- `ReBuzzGUI/BuzzGUI.Common/Accessibility/DescribedSlider.cs`: slider that tells the screen reader a text value.
- `ReBuzzGUI/BuzzGUI.Common/Accessibility/AutomationNaming.cs`: names icon-only controls in theme XAML.
- `ReBuzz/Accessibility/`: announcer, machine list view, chooser dialog.
- `ModernPatternEditor/ModernPatternEditor.NET/PatternCursorSpeech.cs`: pattern editor speech.

## Not yet accessible

- Sequence editor (F4): custom drawn, no speech yet.
- Wavetable view, envelope editors, the graphical parameter window and most plugin GUIs.
- Copy/paste of machines in the machine list.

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
| Sequence editor (F4) | Cursor movement is spoken: track, "bar 3, tick 32", and what is there ("pattern 00, 16 ticks", "00 continues", "break", "empty"). Placed patterns, breaks, cleared and inserted bars are read back. Works in both the vertical and horizontal layout, and in the sequence pane of the pattern view. |
| Wavetable (F9) | Waves, files and layers have spoken names ("01 kick", "kick.wav, 43 KB", "Layer 1, root C 4, 0.25 seconds..."). Loading, clearing, copying and pasting are read back. Volume sliders speak dB. See [Wavetable](#wavetable). |
| Labels | Icon buttons get names from their tooltips (Play, Stop, Save...). Every box that has a label on screen ("Pattern:", "Beats:", "Wave:"...) gets that label as its name; tiny symbol buttons (+, C, X) get their tooltip. This runs for every view and for theme files. |
| Status | View changes, play/stop/record/loop, BPM changes, machines added/removed, connections, mute/solo/bypass, song opened/saved, undo/redo. |

## Finding commands

Every action is in a menu, with its shortcut shown next to it:

- **Machine menu** in the menu bar (Alt, then M): all machine list actions, "Machine list view" (Shift+F3) and "Speak status" (Shift+F1).
- **Wave menu** (Alt, then W): all wavetable actions; enabled in the wavetable view.
- **Context menus**: Applications key or Shift+F10 on a machine, a connection, a wave or a file.

Shortcuts are speed-ups for the same commands. Insert is not used, because it is the NVDA and JAWS key
(Insert still works as an extra for sighted users).

## Keys

Global:

| Key | Action |
|---|---|
| F2 / F3 / F4 | Pattern editor / machine view / sequence editor |
| F5, F6, F7, F8 | Play, play from cursor, record, stop |
| F9 | Wavetable |
| **Shift+F1** | Speak status: view, song, playing, BPM, position, machine count (in the wavetable also the selected wave) |
| **Shift+F3** | Switch between the machine list and the graphical machine view |

Machine list view (three panes: machines, connections, parameters):

| Key | Action |
|---|---|
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous pane |
| Tab / Shift+Tab | Every control in order, wrapping around |
| Escape | Back to the machine list (from connections or parameters) |
| Up/Down, first letter | Move between machines |
| Ctrl+Shift+N | New machine (searchable list: type to filter, Enter to create) |
| Delete | Delete machine |
| Ctrl+R | Rename |
| Ctrl+T / Ctrl+Shift+T | Connect output to... / connect input from... |
| Ctrl+M / Ctrl+L / Ctrl+B | Mute / solo / bypass |
| Ctrl+E | Edit the machine's patterns (creates pattern "00" if it has none) |
| Ctrl+W | Open the machine's own window (plugin GUIs are often not accessible) |
| Enter | Go to the machine's parameter sliders |

Connections: Enter goes to volume and pan, Ctrl+G goes to the machine at the other end, Delete disconnects.

Pattern editor: the editor's normal keys, plus **Shift+Enter** inserts a row and **Shift+Backspace**
deletes one (screen reader safe alternatives to Insert and Delete). Moving down a column says
"row 5, C 4"; moving to another column also says the column and track; Right/Left inside a field
says the digit.

## Sequence editor

F4 opens it; the pattern view (F2) also has a sequence pane above the pattern editor
(**Ctrl+Tab** switches between the two). Positions are spoken as bars counted from 1 plus the
tick ("bar 3, tick 32"). Nothing is spoken by itself during playback; **Shift+F1** tells the
current position.

| Key | Action |
|---|---|
| Arrows | Move between bars and tracks (vertical layout: Up/Down = time; horizontal: Left/Right = time) |
| Page Up / Page Down, Home / End | Bigger jumps, start / end |
| A pattern's key (0-9, a-z...) | Place that pattern; the cursor moves past it |
| , - _ . | Place break, mute, thru; clear |
| Backspace | Clear the bar before the cursor |
| **Shift+Enter** / **Shift+Backspace** | Insert / delete a bar in this track (Insert and Delete also work) |
| Ctrl+I / Ctrl+D | Insert / delete a bar in all tracks |
| Enter | Edit the pattern under the cursor |
| Ctrl+M / Ctrl+L | Mute / solo the track |
| **Applications key**, Shift+F10, Ctrl+Enter | Menu with every action and its key: Place Pattern (lists the track's patterns with their keys), Add Track, Delete Track, Set Start / End, time signature, copy and paste... |
| Tab | Editor, Add track, Steps, Zoom, Patterns list, and back to the editor |

Shift+Enter used to switch to the sequence view; F4 does that.

## Wavetable

F9 opens it with the keyboard in the wave list. Four panes: **Waves**, **Files**, **Layers** and
**Parameters** (volume, loop mode, player machine). Wave numbers are hex, as in the pattern editor.

| Key | Action |
|---|---|
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous pane |
| Escape | Back to the wave list |
| Tab / Shift+Tab | Every control in order, wrapping around |

In the wave list:

| Key | Action |
|---|---|
| Up/Down | Move between the 200 waves ("01 kick", "02 empty") |
| Enter | Go to the file list to choose a file for this wave |
| Space / Shift+Space | Play / stop the wave |
| Delete | Clear the wave |
| Ctrl+C / Ctrl+V | Copy / paste the wave |
| Ctrl+Z / Ctrl+Y | Undo / redo (loading and clearing can be undone) |
| Applications key | Menu with these actions and "Describe wave" |

In the file list:

| Key | Action |
|---|---|
| Enter | Open a folder, or load the file into the selected wave ("kick loaded into wave 01") |
| Backspace | Also loads the file (as in Buzz) |
| Space, Right | Play the file |
| Left | Up a folder; lands on the folder you came from |
| Ctrl+L, Alt+D | Type a folder path, Enter to go there (as in Explorer) |
| Ctrl+F | Search below this folder |

Entering a folder says its name and how many items it has. The file list opens in the folder used
last time. Only folders and supported sound files are listed; hidden folders are not.

The layer grid reads each cell with its column ("Loop end 11025"); F2 edits a cell, Enter accepts.
The clickable path bar above the file list is not in the Tab order (use Left and Ctrl+L instead).
Play layer, Stop layer and Add layer are disabled: ReBuzz has not implemented them yet.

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
- `ReBuzz/Accessibility/`: announcer, machine list view, chooser dialog, wavetable support (`AccessibleWavetable.cs` fixes up the theme's wavetable view at runtime).
- `ModernPatternEditor/ModernPatternEditor.NET/PatternCursorSpeech.cs`: pattern editor speech.

## Not yet accessible

- The waveform editor in the wavetable (selecting and editing samples), envelope editors, the graphical parameter window and most plugin GUIs.
- Copy/paste of machines in the machine list.

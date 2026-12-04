# Screen reader support

ReBuzz can be used with NVDA, JAWS and Narrator. Spoken feedback goes through
Windows UI Automation notifications, so no screen reader specific add-on is needed.

## A first song, by keyboard

1. **F3**, the machine list. **Ctrl+Shift+N**, type part of a name ("kick"), Enter. The new machine gets a
   track in the sequence with an empty pattern "00" at bar 1.
2. **Ctrl+T** (connect output to...), choose Master, Enter.
3. **Ctrl+E** opens pattern "00" in the pattern editor. Type notes and values as in Buzz; every move is spoken
   ("row 5, C 4").
4. **F5** plays, **F8** stops; **Shift+F1** says where the song is.
5. **F4**, the sequence editor, places more patterns; **Ctrl+S** saves.

Help text: many controls have a description (what the keys do, what a mixer strip is connected to). NVDA reads
it when "Report object descriptions" is on (NVDA settings, Object presentation).

## What is accessible

| Area | How |
|---|---|
| Machine view (F3) | A machine **list** replaces the graphical canvas when a screen reader is running. Shift+F3 switches between the list and the canvas. |
| Connections | Listed per machine, with volume (dB) and pan sliders. |
| Machine parameters | One slider per global and track parameter. Sliders speak the machine's own value text (e.g. "0.13 s"), not raw numbers. |
| Pattern editor (F2) | Cursor movement is spoken: column, track, row and value. Typed values are read back. |
| Sequence editor (F4) | Cursor movement is spoken: track, "bar 3, tick 32", and what is there ("pattern 00, 16 ticks", "00 continues", "break", "empty"). Placed patterns, breaks, cleared and inserted bars are read back. Works in both the vertical and horizontal layout, and in the sequence pane of the pattern view. |
| Wavetable (F9) | Waves, files, layers and wave envelopes have spoken names ("01 kick", "kick.wav, 43 KB", "Layer 1, root C 4, 0.25 seconds..."). Loading, clearing, copying and pasting are read back. Volume sliders speak dB. See [Wavetable](#wavetable). |
| Audio Block envelopes | Volume and pan envelopes of the audio in each Audio Block pattern: volume spoken in dB, pan as "left 40%", times as beat and tick or seconds. See [Audio Block envelopes](#audio-block-envelopes). |
| Envelope editor | Envelope Block automation: assign a parameter to a slot, then add, move and shape points by keys; values spoken as the parameter shows them ("1.2 kHz"), times as "beat 2, tick 3". See [Envelope editor](#envelope-editor-envelope-block). |
| Waveform editor | Chopping and editing samples by keyboard: positions spoken in your unit, jumps between hits (drum attacks), Enter saves the selection as a new wave, Slice at hits. See [Waveform editor](#waveform-editor-chopping-and-editing-samples). |
| Machine windows (Ctrl+W) | The standard parameter window: sliders named after the parameter ("Amp Env, Decay", "Track 1 Volume"), values as the machine shows them, the first slider focused when the window opens, a digit to type an exact value, Shift+F10 for the parameter's menu. Machine GUIs without labels for screen readers are named at runtime from their data and the text on screen. The Connection Mixer has named strips and a keyboard volume. See [Machine windows](#machine-windows). |
| Labels | Icon buttons get names from their tooltips (Play, Stop, Save...). Every box that has a label on screen ("Pattern:", "Beats:", "Wave:"...) gets that label as its name; tiny symbol buttons (+, C, X) get their tooltip. This runs for every view and for theme files. |
| Status | View changes, play/stop/record/loop, BPM changes, machines added/removed, connections, mute/solo/bypass, song opened/saved, undo/redo. |

## Finding commands

Every action is in a menu, with its shortcut shown next to it:

- **Machine menu** in the menu bar (Alt, then M): all machine list actions, "Machine list view" (Shift+F3) and "Speak status" (Shift+F1).
- **Wave menu** (Alt, then W): all wavetable actions; enabled in the wavetable view.
- **Context menus**: Applications key or Shift+F10 on a machine, a connection, a wave or a file, in the
  sequence editor, in the envelope editors, on a parameter in a machine window and on a Connection Mixer strip.
  Where nothing has a menu, Shift+F10 says "No menu here".
- **Menu bars** of the envelope editor windows (Pattern, Slot, Point; Pattern, Envelope, Point) and of some
  machine windows: Alt, as in any Windows program.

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
| Escape, Tab (in a toolbar) | Escape goes back to the view; Tab goes through the toolbars and then on to the view |

The toolbar time displays (elapsed, current, loop) stay quiet during playback. To read one, move to it with object
navigation: its name is fixed and the time is its description.

Machine list view (three panes: machines, connections, parameters):

| Key | Action |
|---|---|
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous pane |
| Tab / Shift+Tab | Every control in order, wrapping around |
| Escape | Back to the machine list (from connections or parameters) |
| Up/Down, first letter | Move between machines |
| Ctrl+Shift+N | New machine (searchable list: type to filter, Enter to create) |
| Shift+Up/Down, Ctrl+Space, Ctrl+A | Select several machines (Ctrl+Up/Down move without selecting, Ctrl+Space adds or removes one) |
| Delete | Delete the selected machines (never Master) |
| Ctrl+X / Ctrl+C / Ctrl+V | Cut / copy / paste the selected machines, with their connections to each other, patterns and sequences. Same clipboard as the graphical view, so they paste in another song too |
| Ctrl+D / Ctrl+Shift+D | Clone the selected machines / clone with patterns and sequences |
| Ctrl+R | Rename |
| Ctrl+T / Ctrl+Shift+T | Connect output to... / connect input from... |
| Ctrl+M / Ctrl+L / Ctrl+B | Mute / solo / bypass |
| Ctrl+E | Edit the machine's patterns (creates pattern "00" if it has none) |
| Ctrl+W | Open the machine's own window (plugin GUIs are often not accessible) |
| Enter | Go to the machine's parameter sliders |

Connections: Enter goes to volume and pan, Ctrl+G goes to the machine at the other end, Delete disconnects.

Pattern editor: columns come in groups. **Global settings** (spoken "global settings") are the machine's shared
sound settings; each **track** ("track 0", "track 1"...) is one voice with its own Note column, numbered as on screen.
Tab goes to the next track. A pattern opens on the first Note column. The editor's normal keys, plus **Shift+Enter** inserts a row and **Shift+Backspace**
deletes one (screen reader safe alternatives to Insert and Delete). Moving down a column says
"row 5, C 4"; moving to another column also says the column and track; Right/Left inside a field
says the digit. F1 shows the editor's key help on screen.

| Key | Action |
|---|---|
| Shift+arrows, Shift+Page Up / Page Down, Shift+Home / End | Select; says the cursor, then the selection ("Selected rows 0 to 7, 2 columns, Cutoff, Track 0 to Volume, Track 0") |
| Tab / Shift+Tab | Next / previous track; past the last track to the Machine, Pattern and Editor boxes and the toolbar, then the grid again. Escape goes back to the grid |
| **Applications key**, Shift+F10 | Menu: edit, interpolate, rotate, undo, copy and paste, insert and delete row, select, new, copy and delete pattern, pattern properties, settings |
| Ctrl+A | Select the track; again, everything |
| Ctrl+U | Clear the selection |
| Ctrl+X / Ctrl+C / Ctrl+V | Cut / copy / paste; says what was cut or copied, or where it was pasted |
| Ctrl+R / Ctrl+I / Ctrl+W | Randomize, interpolate, roll the selection (says which rows, or to select some first) |
| Ctrl+Enter / Ctrl+Shift+Enter | New pattern / copy of this pattern, then its name, machine and length are spoken |
| Ctrl+Delete | Delete this pattern; the next one is opened and spoken |
| Ctrl+Backspace | Pattern properties: name, length in beats, rows per beat, and a tree of the columns shown (Space checks or unchecks) |
| Space | Play this pattern alone, looping, whether or not it is in the sequence ("Playing pattern 03, Infector"); again to stop ("Stop"). If the song is playing, Space stops it first |
| Shift+Space | Play this pattern alone from the cursor row; again to stop |
| Alt+N | Turn hearing each note as you type it on or off: "Note preview on" / "Note preview off" (on at start) |

The machine is heard only if it is connected to Master (machine view, Ctrl+T). F5 plays the song, and a pattern
plays there only where it is placed in the sequence (F4). A new machine gets pattern "00" at bar 1, but
patterns made with Ctrl+Enter are not placed.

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
| Enter | Edit the pattern under the cursor (an Envelope Block pattern opens the [envelope editor](#envelope-editor-envelope-block); "Edit Pattern" in the menu still opens the pattern editor) |
| Ctrl+M / Ctrl+L | Mute / solo the track |
| Shift+arrows | Select; says the cursor, then the selection ("Selected bars 1 to 3, tracks 1 to 2") |
| Ctrl+X / Ctrl+C / Ctrl+V | Cut / copy / paste the selection; says what, or why not ("Nothing selected", "Paste only into track 2, the track it was copied from") |
| Ctrl+Z / Ctrl+Y | Undo / redo ("Undo", "Nothing to undo") |
| Ctrl+B | Loop start at the cursor |
| Ctrl+E | Loop end at the end of the bar; when the loop end is already there, the song end |
| Ctrl+T | Time signature: a box for the bar length in ticks (4 to 512) |
| Ctrl+Up / Ctrl+Down | Move the track up / down; says its new place, or that it is already the first / last (Ctrl+Left / Ctrl+Right when tracks are columns) |
| Ctrl+Delete | Delete the track; says which one, and which one the cursor is on now |
| **Applications key**, Shift+F10, Ctrl+Enter | Menu with every action and its key: Place Pattern (lists the track's patterns with their keys), Add Track, Delete Track, Set Start / End (the loop start and end), time signature, copy and paste... |
| Tab | Editor, Add track, Steps, Zoom, Patterns list, and back to the editor |

Shift+Enter used to switch to the sequence view; F4 does that.

## Envelope editor (Envelope Block)

Envelope Block automates parameters of other machines with envelopes drawn over its patterns in the
sequence editor. Each pattern has six envelope **slots**; each slot drives one parameter (of one track).
The keyboard editor is a window of its own. It opens with:

- **Enter** on an Envelope Block pattern in the sequence editor (or "Edit Envelopes" in its menu),
- the **Edit envelopes...** button in the machine's own window.

The window has three panes, **Patterns**, **Envelope slots** and **Points**; **Ctrl+Tab** /
Ctrl+Shift+Tab switch between them. The menu bar (Pattern, Slot, Point) and the Applications key in each
pane list every action with its key. Changes show at once in the envelopes drawn in the sequence editor,
and mouse changes there show up here. **Ctrl+Z** / **Ctrl+Y** (or Ctrl+Shift+Z) undo and redo every change made in this
window (points, assignments, settings, copies). **Escape** goes from the points back to the slots, and
from the slots or patterns closes the window.

Slots ("Slot 1, Filter, Cutoff, track 0, 5 points"; "Slot 2, unassigned"):

| Key / menu | Action |
|---|---|
| Enter | Edit the points; on an empty slot: assign a parameter (searchable list of every machine's parameters) |
| Slot menu | Assign parameter, Choose track (track parameters of machines with several tracks), Enabled (plays), Curves (smooth instead of straight lines), Logarithmic values, Shown in the sequence editor, Reset points, Unassign, Freeze / Unfreeze all points |
| Ctrl+Shift+Space | Unfreeze all points of the slot |
| Ctrl+I | Speak the slot's settings |

Pattern menu: disable the pattern's envelopes, copy assignments or everything from another pattern, show
or hide all envelopes in the sequence editor, mouse snapping to tick or beat.

Points. Times are counted from the pattern start, beats from 1 ("beat 2, tick 3"); values are spoken the
way the parameter describes them. The first point is at the start and the last at the end of the pattern;
they can't be moved in time or deleted.

| Key | Action |
|---|---|
| Left / Right, Home / End | Previous / next, first / last point |
| Up / Down | Change the value by a step (about 1%; a small step at least goes to the next spoken value) |
| Shift+Up / Shift+Down | Smallest step |
| Page Up / Page Down | Big step (10%) |
| Ctrl+Up / Ctrl+Down | Maximum / minimum |
| Shift+Left / Shift+Right | Move the point a tick earlier / later (it can't pass its neighbours) |
| Ctrl+Shift+Left / Right | Move the point a beat |
| Enter | Type the time (ticks from the start, or beat:tick such as 2:3) and the value (the parameter's number; 0x or $ for hexadecimal) |
| Shift+Enter | Add a point halfway to the next one, on a tick, with the value the line already has there |
| Delete, Shift+Backspace | Delete the point |
| Ctrl+Space | Freeze / unfreeze the point |
| Ctrl+Shift+Space | Unfreeze all points |
| Ctrl+I | Everything about the point, with the exact time in ticks and seconds |

**Frozen points**: Envelope Block loads points frozen (locked) unless "Start unfreezed" is on in its
settings. A frozen point is spoken as "frozen", and changing it says so and names the keys that unfreeze it.

## Audio Block envelopes

Audio Block plays waves from the wavetable as patterns in the sequence editor; each pattern's audio has a
**volume** and a **pan** envelope. The keyboard editor opens with Enter on an Audio Block pattern in the
sequence editor ("Edit Envelopes" in its menu) or the **Edit envelopes...** button in the machine's window.
The machine's window can now be used with Tab, the arrows, Space and Enter (other keys stay blocked there,
so letters don't play notes); it is where a pattern gets its wave.

### The machine window's rows

The window has 16 rows; each row is one audio pattern. Tab goes through a row's five boxes and on to the
next row; each says its row: "Row 1 pattern", "Row 1 wave", "Row 1 offset seconds", "Row 1 offset
milliseconds", "Row 1 gain".

| Box | Keys |
|---|---|
| Pattern, wave | Up or Down opens the list (choosing does a lot, so arrows don't choose at once); arrows move, Enter chooses, Escape closes the list. The blank choice is read "none". Applications key: the pattern menu (new pattern, delete, color) or the wave menu (resample, pitch, tempo, rate, BPM, noise suppression). |
| Offset seconds, offset milliseconds | Up and Down: 1 second, 0.1 ms. Where playback starts in the wave. |
| Gain | Spoken in dB. Up / Down 1 dB (Right / Left too), Shift 0.1 dB, Page Up / Down 6 dB, Home silence, End the most (+13.1 dB). |

After a wave is chosen the keyboard stays on the wave box.

Three panes, **Patterns** ("Audio 00, kick, 2.5 seconds"; "00, no audio"), **Envelopes** ("Volume, off,
2 points") and **Points**, switched with Ctrl+Tab, as in the [Envelope Block editor](#envelope-editor-envelope-block),
with the same point keys and the same frozen points (Ctrl+Shift+Space unfreezes all). Differences:

- Volume is spoken in dB, "silent" at the bottom. Up/Down change it by 1 dB, Shift+Up/Down by 0.1 dB,
  Page Up/Down by 6 dB; below -60 dB is silence. Enter types dB ("-6", or "silent").
- Pan is spoken "left 40%", "centre", "right 100%"; Up goes right. Enter types -100 (left) to 100 (right).
- Times are beat and tick, or seconds: **Speak times in seconds** in the Pattern menu switches (it is
  remembered). In seconds, Shift+Left/Right move 10 ms and Ctrl+Shift+Left/Right 100 ms. Ctrl+I always
  says both.
- An envelope is off until turned on: **Ctrl+E** in the envelope list (Enabled in the Envelope menu).

Envelope menu: Edit points, Enabled (Ctrl+E), Curves, Shown in the machine window and sequence editor,
Volume up to +6 dB, Reset points, Unfreeze / Freeze all points, Undo, Redo, Speak envelope details (Ctrl+I).
Ctrl+Z / Ctrl+Y undo and redo every change made in the window.

## Wavetable

F9 opens it with the keyboard in the wave list. Six panes: **Waves**, **Files**, **Layers**,
**Editor** (the waveform editor, see below), **Parameters** (volume, loop mode, player machine) and
**Envelope** (see [Wave envelope](#wave-envelope)).
Wave numbers are hex, as in the pattern editor.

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

Copy and paste of waves (Ctrl+C / Ctrl+V in the wave list) work again: .NET no longer reads ReBuzz's
own wave format back from the Windows clipboard, so ReBuzz keeps the copied wave itself (the clipboard
still gets the audio for other programs).

### Wave envelope

The machine that plays a wave (Matilde Tracker, for example) can shape it with envelopes (volume, and
others depending on the machine). Choose that machine in **Player machine** and the envelope in **Envelope**
in the wave parameters. Then **Ctrl+Tab** to the Envelope pane (or "Go to wave envelope" in the Wave menu):

- An envelope that is off lands on **Envelope enabled** ("Wave 01, Volume envelope, off"): Space turns it
  on, Enter goes into the envelope.
- Positions and values are percentages: the machine decides how long the envelope lasts.
  "point 2 of 3, position 60%, value 50%, sustain".

The keys are the same as in the [envelope editor](#envelope-editor-envelope-block) points, with these differences:

| Key | Action |
|---|---|
| Shift+Left / Shift+Right | Move the point by 1% |
| Ctrl+Shift+Left / Right | Move the point to the next 10% |
| Enter | Type the position and value in percent |
| Ctrl+Space | Make this point the sustain point (the envelope holds there while the note is held), or no sustain point |
| Ctrl+Z / Ctrl+Y | Undo / redo envelope edits (the wave's own undo is not affected) |
| Escape | Back to the wave list |

Its menu (Applications key, and "Wave envelope" in the Wave menu) also has **Invert**, **Mirror** and **Reset**.

## Waveform editor (chopping and editing samples)

In the wavetable, Ctrl+Tab to the **Editor** pane (or Wave menu, Go to waveform editor). It works
with a cursor and a selection moved by keys, and **hits**: the attacks of drums and notes, found
automatically. Chopping a loop is: Ctrl+Shift+Right (select to the next hit), listen with Space,
Enter (save as a new wave). After Enter the next piece is already selected, so Enter, Enter, Enter
chops a whole loop. Or use Slice at hits (Ctrl+Shift+Enter) for everything at once.

All commands are in the Applications key menu and in the Wave menu (Waveform editor), with their keys.
Only arrows, Home/End, Page Up/Down, Space, Enter, Delete and Escape work without Ctrl; no single letters
and no symbol keys are used, so every key is the same on every keyboard layout.

| Key | Action |
|---|---|
| Left / Right | Move the cursor one step (positions are spoken) |
| Up / Down | Larger / smaller step ("Step 10 milliseconds") |
| Page Up / Page Down | Ten steps |
| Home / End | Start / end of the wave |
| Ctrl+Left / Ctrl+Right | Previous / next hit ("0.25, hit 3 of 12") |
| Shift + any of the above | Select instead of moving ("0.5, selected 0.25") |
| Ctrl+Home / Ctrl+End | Go to the selection start / end; Shift+arrows then move that edge |
| Ctrl+A | Select all |
| Escape | Clear the selection; with nothing selected, back to the wave list |
| Space / Shift+Space | Play the selection (or from the cursor) / stop |
| Ctrl+J / Ctrl+K | Play the second before / after the cursor |
| Ctrl+Shift+Space | Preview the loop seam: the end of the loop straight into its start |
| Enter | Save the selection (or cursor to next hit) as a new wave in the next free slot |
| Ctrl+Shift+Enter | Slice at hits: every hit-to-hit piece of the selection (or wave) to its own new wave |
| Ctrl+I | Speak cursor, selection, wave length, number of hits and step |
| Ctrl+Shift+P | Speak peak and average level of the selection (or wave), and clipping |
| Delete | Delete the selection |
| Ctrl+T | Trim to the selection |
| Ctrl+M | Silence the selection |
| Ctrl+R | Reverse the selection |
| Ctrl+Shift+N | Normalize the selection ("Peak now 0.0 dB") |
| Ctrl+G | Gain... |
| Ctrl+Shift+I / Ctrl+Shift+O | Fade in / fade out |
| Ctrl+L / Ctrl+Shift+L | Set the loop to the selection / select the loop |
| Ctrl+0 | Snap the selection to zero crossings |
| Ctrl+Z / Ctrl+Y | Undo / redo (the cursor and selection stay where they were) |

The menu also has insert silence, phase invert, DC removal, resample, pitch, tempo, rate, noise
suppression and BPM detection (these open the existing dialogs).

Choices (Wave menu, Waveform editor, Editor settings; also on the Accessibility page, View, Accessibility...):

| Setting | Choices |
|---|---|
| Speak positions in | Seconds, Milliseconds, Samples, Beats and ticks (song tempo), Hex offset (0000-FFFE across the wave, as sample offset commands use) |
| Snippet when moving | Off, or play 50, 100 or 250 ms from the cursor after every move |
| Hit sensitivity | Low (main hits only), Medium, High (also ghost notes and hi-hats) |
| Chop names | Source and number ("amen 1", "amen 2"), Source_part, Ask each time |
| After a chop | Select up to the next hit, Cursor at the end, Keep the selection |

## Machine windows

Ctrl+W on a machine in the machine list opens its window.

**The standard parameter window** (machines without a window of their own) is a column of sliders. Each is
named after its parameter and speaks the machine's value text. Sub-parameters, whose names in the machine
begin with a dash, are spoken with the parameter they belong to: "Amp Env, Decay". Track parameters say their
track: "Track 2 Volume". Keys on a slider:

| Key | Does |
|---|---|
| Up / Down, Right / Left | One step |
| Page Up / Page Down | A sixteenth of the range |
| Home / End | Minimum / maximum |
| A digit (0 to 9) | Type the exact number: a box opens with that digit ("Value, 1 to 240"); Enter sets it, Escape cancels. A number out of range is refused with "Not a value from 1 to 240". The number is the machine's own value, as in a pattern, not the text the slider speaks. |
| Shift+F10, Applications key | The parameter's menu: Bind to MIDI Controller, Unbind All, Attributes, Copy Preset, Paste Preset, Unlock All, Invert Locks, Add Track, Delete Last Track, Settings... |

The first slider has the focus when the window opens. Tab goes through the sliders, then the page tab, the
preset box and the buttons (Presets..., Help, Edit >>). The same number box opens from the parameter's menu
(Attributes, then an attribute, then Other...).

**Machine GUIs that give screen readers nothing** (DAW Control, Jeskola Note Matrix, Loop Recorder,
GuitarChordBox and others) are named at runtime. Each unnamed box, button or list gets a name from, in
order:
1. the data it is bound to;
2. its tooltip;
3. its command;
4. a list's own name in the program;
5. the text next to it.

Shift+F10 where nothing has a menu says "No menu here" (Windows would otherwise open the window's
system menu: Restore, Move, Minimize...). Alt+Space still opens the system menu. A machine's menu bar is
reached with Alt, as in any Windows program, and is not a Tab stop. An empty list is a Tab stop of its own
("Midi outs, list, empty") until it has items. Scroll bar buttons are named ("Scroll up", "Page down").

In a table, with a label at the start of each row and a heading over each column, the name is "row, column":
DAW Control's boxes are "Play, Channel", "Play, Note", "Play, CC", "Play, Auto". A label that names several
controls gets numbers ("Length 1", "Length 2"). This happens for every machine window, so a new machine's
GUI gets the same treatment.

### Connection Mixer

Each strip's controls start with the strip number; the connection ("Drums to Master") is in each control's
description, which NVDA reads after the name when object descriptions are on.

| Control | Name | Keys |
|---|---|---|
| Mute, Solo | "Strip 1 mute", "Strip 1 solo" | Space |
| Pan | "Strip 1 pan", spoken as "left 40%", "centre" | Arrows, Page Up / Page Down |
| P1 to P4 | "Strip 1 P1, Cutoff" (the parameter chosen for it) | Arrows, Page Up / Page Down |
| Volume | "Strip 1 volume", spoken in dB | Up / Down 1 dB, Shift+Up / Shift+Down 0.1 dB, Page Up / Page Down 6 dB, Home silence, End the most |

These are in the mixer's own window (Ctrl+W on it in the machine list); the Parameters pane of the machine
view shows the same volumes and pans as plain sliders, without menus.

Tab goes through a strip, then on to the next. **Shift+F10** (or the Applications key) opens the strip's
menu: on P1 to P4 that slider's menu (Reset, Open, Select Param, Track, Flip); anywhere else the connection
menu (Reset Connection, Reset All, Clear MIDI bindings, Select Connection). The small menus above the
sliders are not Tab stops; they took the focus and gave it straight back. Choosing another connection
renames the strip's controls straight away.

**MIDI binding**: the same menu ends with **Bind to MIDI...** and **Unbind MIDI** for the focused control
(mute, solo, pan, volume, P1 to P4; with the mouse it is Ctrl+right-click). Bind to MIDI opens a box with
"MIDI channel, 1 to 16" and "MIDI CC, 0 to 127"; moving the controller fills both in and says "Channel 1,
CC 74". Enter binds, Escape cancels.

The mixer's menu bar (**File**: load and save MIDI mappings; **Other**: clear all MIDI bindings, soft
takeover, mouse wheel, MIDI feedback, number of mixer controls) is hidden until Alt is pressed: Alt, then F
or O. It has not been checked with a screen reader yet.

## Settings (View, Accessibility)

View menu (Alt, then V), **Accessibility...** opens the settings window at its Accessibility page. Each
setting is a list box named after it, with spaces ("Speak Solo Pattern Name"); its description says what it
does. Opening the window focuses the page's tab; Tab goes through the settings, Ctrl+Tab to the next page. The other pages (General, Engine,
MIDI, the editors) are under View, Settings... Changes are saved when the window closes.

| Setting | Default | Meaning |
|---|---|---|
| ScreenReaderAnnouncements | true | Spoken status messages on/off. |
| AccessibleMachineView | Automatic | Automatic = machine list when Windows reports a running screen reader. Always / Never to force. |
| SpeakNotePreviewToggle | true | Alt+N in the pattern editor says "Note preview on" / "Note preview off". |
| SpeakSoloPatternName | true | Space and Shift+Space in the pattern editor say "Playing pattern 03, Infector"; off, they say "Play". |
| StartPatternOnNoteColumn | true | A pattern opens with the cursor on the first Note column (track 0) of a machine that plays notes. Off: on the first column, which for most synths is a global setting where note keys type digits. |
| PlainPatternColumnNames | true | The machine's own columns are spoken "OSC1 Wave, global settings" and "Note, track 0". Off: as on screen, "OSC1 Wave, Infector, Global". Another machine's columns keep its name. |
| WaveEditorPositionUnit, WaveEditorSnippetWhenMoving, WaveEditorHitSensitivity, WaveEditorChopNames, WaveEditorAfterChop | Seconds, Off, Medium, SourceAndNumber, SelectToNextHit | Waveform editor choices, see above. |

These were on the General page before; values changed there are taken over once. **AllowNetworkAccess**
(default **false**: ReBuzz makes no network connections, no update check, machine database download or online
machine search) stays on the General page (View, Settings...).

## Logs and crashes

Everything here stays on your computer: ReBuzz sends nothing, and it takes itself and its machine engines out of
Windows Error Reporting (for your Windows user), so Windows doesn't send their crashes to Microsoft either.

- **Spoken:** "Rout 909 crashed", or "Rout 909 stopped responding" when a machine gives no answer for 2 seconds
  while making sound. "X error" means that a .NET machine failed for a moment and ReBuzz went on.
- **Help menu** (Alt, then H): **Open Log Folder** opens `%APPDATA%\ReBuzz\Logs` in Explorer. **Copy Last Crash
  Details** puts the latest crash record on the clipboard as text and says which crash it is.
- `ReBuzz <date>.log`: one per session, the last 10 are kept. It has ReBuzz's and the engines' messages, machines
  being created and deleted, songs being opened, and every DLL of a machine scan before it is tried. Each line is
  written at once.
- `Crash <date> <machine>.txt`: one per crash, the last 20 are kept. It has the machine, its DLL, 32 or 64-bit, the
  error in words ("access violation"), the DLL and place where it happened, the call stack, what the machine was
  last asked to do and the last log lines. For an error in ReBuzz itself it has the full stack trace. If the
  session before ended without closing (a hard crash, or ReBuzz was killed), the next start records that.
- `Crash <date> <machine>.dmp`: the engine's memory dump, for a debugger. Heap corruption, and abort() in a machine
  with its C runtime built in, end the process at once; then there is a record but no dump and no call stack.

A machine DLL that crashes the engine during a scan, or doesn't answer for 30 seconds, is recorded and skipped, and
the scan goes on. ReBuzz then says which ones could not be scanned. They are left out of later scans until the file
changes; the list is `%APPDATA%\ReBuzz\ScanSkip.txt`. **Rescan machines**, in the Machine menu,
always scans everything again and retries them.

## Building

ReBuzz itself is x64 only. The 32-bit engine (`bin32\ReBuzzEngine32.exe`) is built too: ReBuzz starts it
to run 32-bit Buzz machines, which is what most old machines are.

Needs Visual Studio 2022 or newer with the "C++ MFC for latest build tools" component.

```
msbuild ReBuzz.x64.slnf -restore -p:Configuration=Release -p:Platform=x64
```

Or run `.\build-dist.ps1`: it builds the same way and keeps the latest runnable build in
`dist\` (not in git). Start ReBuzz from `dist\ReBuzz.exe`; `dist\BUILD-INFO.txt` says which
commit it was built from. `.\build-dist.ps1 -NoBuild` only refreshes `dist` from the last build.

If `bin32\ReBuzzEngine32.exe` is missing, 32-bit machines are skipped; ReBuzz logs a warning and keeps running.
With the default rescan setting, ReBuzz rescans the machines by itself when the engine has been added or removed.

`ReBuzz.x64.slnf` leaves out `ReBuzzPatternXP` (optional native pattern editor; its submodule uses `std::tr1`, which the newest MSVC no longer has).

## Developing and testing without a screen reader

Set `REBUZZ_SPEECH_LOG` to a file path before starting ReBuzz and every announcement is
appended to that file with a timestamp:

```
set REBUZZ_SPEECH_LOG=%TEMP%\rebuzz-speech.log
ReBuzz.exe
```

`REBUZZ_FOCUS_LOG` does the same for keyboard focus. Every focus change is written with the element's type,
x:Name, what a screen reader is told (or `peer=none` when it is told nothing) and its parents.

**Machine audit.** `tools/accessibility-audit/Run-MachineAudit.ps1` creates every machine in the catalogue on
a hidden desktop. It reads each machine's parameters and window as UI Automation sees them, Tabs through the
window, and writes a report. See `tools/accessibility-audit/README.md`. Probe scripts in
`tools/accessibility-audit/probes/` check one machine's window in depth (the Connection Mixer's menus and dB
keys, the standard parameter window's menu and number box) or the pattern and sequence editors
(`pattern-and-sequence.ps1`), using `-Only` and `-Probe`.

**Unit tests** for the shared logic (envelope point keys, hit detection, dB steps), after a build:

```
dotnet test build\Release\x64\ReBuzzTests\bin\x64\Release\net10.0-windows10.0.26100.0\ReBuzzTests.dll --filter "FullyQualifiedName~EnvelopePointEditorTests|FullyQualifiedName~WaveAnalysisTests|FullyQualifiedName~DecibelStepsTests"
```

`Native32BitMachineTests` runs 32-bit machines from `RunTime\Gear` in the 32-bit engine and checks that they can
be heard.

Code:
- `ReBuzzGUI/BuzzGUI.Common/Accessibility/ScreenReader.cs`: `ScreenReader.Announce(text)`, usable from any GUI project.
- `ReBuzzGUI/BuzzGUI.Common/Accessibility/DescribedSlider.cs`: slider that tells the screen reader a text value.
- `ReBuzzGUI/BuzzGUI.Common/Accessibility/AutomationNaming.cs`: names icon-only controls in theme XAML.
- `ReBuzz/Accessibility/`: announcer, machine list view, wavetable support (`AccessibleWavetable.cs` fixes up the theme's wavetable view at runtime).
- `ModernPatternEditor/ModernPatternEditor.NET/PatternCursorSpeech.cs`: pattern editor speech.
- `ReBuzzGUI/BuzzGUI.WaveformControl/WaveformEditorAccessibility.cs`: waveform editor keys, speech, chopping and its command table.
- `ReBuzzGUI/BuzzGUI.Common/WaveAnalysis.cs`: hit detection and levels (unit tests in `ReBuzzTests/WaveAnalysisTests.cs`).
- `ReBuzzGUI/BuzzGUI.Common/Accessibility/ViewCommand.cs`: the command table behind menus, context menus and keys.
- `ReBuzzGUI/BuzzGUI.Common/Accessibility/EnvelopePointEditor.cs` (keys and speech for any envelope, with undo; unit tests in `ReBuzzTests/EnvelopePointEditorTests.cs`), `EnvelopeEditorElement.cs` (the focusable, drawn editor), `PatternEnvelopeEditing.cs` (lets a machine take over Enter in the sequence editors), `ChooserWindow.cs` (searchable list dialog), `TextPrompt.cs`.
- `Machines/EnvelopeBlock/Accessibility/`: the Envelope Block window and the adapter between its slots and the shared editor.
- `Machines/AudioBlock/Accessibility/`: the Audio Block envelope window and its adapter; `BeatTickTime.cs` in BuzzGUI.Common is the shared "beat 2, tick 3" time, `DecibelSteps.cs` the shared dB speech and steps. The row boxes are named in `AudioBlockUIItem.cs`; `Knob` (BuzzGUI.Common) is now a keyboard slider with a spoken value, and `NumericUpDown` keeps its inner parts out of the Tab order.
- Machine windows:
  - `ReBuzzGUI/BuzzGUI.Common/ParameterSlider.cs`: keys and the automation peer.
  - `Accessibility/ParameterNames.cs`: spoken parameter names.
  - `Accessibility/IDescribedValue.cs`: how a view model gives its name and value text.
  - `Accessibility/RuntimeLabeler.cs`: names GUIs at runtime.
  - `BuzzGUI.ParameterWindow/ParameterWindow.cs`: focus on opening, Tab order.
  - `ParameterValueEditor.xaml.cs` (BuzzGUI.Common): the number box.
  - `Accessibility/SystemMenuGuard.cs`: "No menu here" instead of the system menu on Shift+F10.
  - `Accessibility/AutomationNaming.cs`: also names scroll bar buttons.
  - `Machines/ConnectionMixer/MixerControlAccessibility.cs`: the mixer strips. dB steps are unit tested in `ReBuzzTests/DecibelStepsTests.cs`.
- `ReBuzzGUI/BuzzGUI.EnvelopeControl/WaveEnvelopeSource.cs`: the wave envelope seen by the shared editor; `EnvelopeControl` puts the editor on top of the drawn envelope.

## Not yet accessible

- The ADSR button in the wave parameters (it does nothing in ReBuzz yet).
- Native plugin windows the plugin draws itself (they expose nothing to screen readers).
- The dialogs some waveform edits open (gain, pitch, tempo, rate, noise suppression) are ReBuzz's own and not yet checked with a screen reader.

Not planned: VST plugins (hosted by Polac VST machines) and their windows. This fork is about Buzz machines;
use a host such as REAPER for VST plugins.

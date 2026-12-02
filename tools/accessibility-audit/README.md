# Machine accessibility audit

Checks every machine in ReBuzz's "New machine" catalogue for what a screen reader gets from it. The audit runs
on a hidden desktop, so it never touches your screen, keyboard or NVDA.

```powershell
.\tools\accessibility-audit\Run-MachineAudit.ps1                       # everything, roughly 30 minutes
.\tools\accessibility-audit\Run-MachineAudit.ps1 -Only "Pedal*,FSM*"  # some machines (wildcards, comma-separated)
.\tools\accessibility-audit\Run-MachineAudit.ps1 -Resume               # carry on after an interrupted run
```

Build ReBuzz first (x64 Release); `-Exe` points at another ReBuzz.exe, such as the one in `dist\`.

For each machine the audit:

1. Creates it through the New machine dialog.
2. Reads its **Parameters pane** in the machine view: every parameter's name and value text.
3. Opens its **window** (Ctrl+W) and reads the UI Automation tree. That is the information NVDA gets. It
   records:
   - controls without a name;
   - list items named after a program type, such as `BuzzGUI.ParameterWindow.ParameterVM`;
   - focusable things with no name;
   - values that are bare numbers;
   - the text on the window, which could name the controls.
4. **Tabs** through the window. It records the Tab order, the stops a screen reader can't see, the controls
   Tab never reaches, and whether Tab wraps around, gets stuck or leaves the window.
5. Records any message box, crash or hang. If ReBuzz crashes or hangs, it restarts ReBuzz and goes on.
6. Deletes the machine.

The results go to `build\accessibility-audit\`:

| File | What it holds |
|---|---|
| `report.md` | A summary, problems shared by many machines, a table and details for each machine. |
| `results.jsonl` | One JSON line per machine; `Write-AuditReport.ps1` rebuilds the report from it. |
| `catalogue.txt` | The machines the New machine dialog offers. |
| `runner.log` | Progress, dialogs and errors. |
| `focus.log` | Every keyboard focus change in ReBuzz (`REBUZZ_FOCUS_LOG`), including what a screen reader is told; names the Tab stops UI Automation can't see. |
| `speech.log` | Everything ReBuzz announced (`REBUZZ_SPEECH_LOG`). |

The catalogue holds only the machines the x64 build can load: 64-bit native machines and the managed
(".NET") ones. The 32-bit DLLs in `Gear` are not offered.

`-Probe script.ps1` dot-sources a script in each machine window after the audit, to try keys there: it gets
`$h` (the window), `Press`, `Log`, `Last-Focus` and the rest of `AuditRunner.ps1`. Menus and other popups
can't take the keyboard focus on the hidden desktop, but their items can be found and used through UI
Automation. `probes\connection-mixer.ps1` connects a machine to Master, picks it from a mixer strip's
Shift+F10 menu, steps the volume, opens Bind to MIDI... from a strip's menu and logs the values (`runner.log`)
and announcements (`speech.log`):

```powershell
.\tools\accessibility-audit\Run-MachineAudit.ps1 -Only "Connection Mixer*" -Probe .\tools\accessibility-audit\probes\connection-mixer.ps1 -OutDir build\audit-probe
```

`probes\parameter-window.ps1` tries the standard parameter window of a machine without a window of its own:
Shift+F10 on a slider (the parameter's menu, no system menu), and a digit (the number box: its name, an
out-of-range value refused, a value set):

```powershell
.\tools\accessibility-audit\Run-MachineAudit.ps1 -Only "FSM KickXP*" -Probe .\tools\accessibility-audit\probes\parameter-window.ps1 -OutDir build\audit-probe
```

`probes\pattern-and-sequence.ps1` closes the machine window and tries the pattern and sequence editors:
selections, clipboard, new / copy / delete pattern, the pattern properties dialog, deleting a track and undoing
it, moving a track, loop markers and the time signature box. It logs what was said after each key:

```powershell
.\tools\accessibility-audit\Run-MachineAudit.ps1 -Only "FSM KickXP*" -Probe .\tools\accessibility-audit\probes\pattern-and-sequence.ps1 -OutDir build\audit-probe
```

Files: `Run-MachineAudit.ps1` (launcher and hidden desktop), `AuditRunner.ps1` (runs on the hidden desktop),
`AuditNative.cs` (Win32 key posting, windows, message boxes), `Write-AuditReport.ps1`.

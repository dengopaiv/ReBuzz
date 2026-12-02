# Dot-sourced by AuditRunner in a machine's window ($h, machine $name): closes it, then tries the pattern editor
# and the sequence editor with that machine's pattern: selections, clipboard, pattern commands, the pattern
# properties dialog, loop markers, the time signature box. Logs what was said after each key (speech.log).
#   Run-MachineAudit.ps1 -Only "FSM KickXP*" -Probe .\tools\accessibility-audit\probes\pattern-and-sequence.ps1 -OutDir build\audit-probe
function P([string]$s) { Log "  PROBE $s" }
$script:spoken = 0
function Said {
    $lines = @(try { Get-Content $SpeechLogPath -ErrorAction Stop } catch { @() })
    $new = if ($lines.Count -gt $script:spoken) { $lines[$script:spoken..($lines.Count - 1)] } else { @() }
    $script:spoken = $lines.Count
    return (($new | ForEach-Object { ($_ -split ' ', 2)[1] }) -join ' | ')
}
function Key([string]$label, $vk, [switch]$Ctrl, [switch]$Shift, [int]$wait = 700) {
    [void](Said)
    Press $vk -Ctrl:$Ctrl -Shift:$Shift; Start-Sleep -Milliseconds $wait
    P "$label -> $(Said)"
}
function Window-Like([string]$like) { foreach ($w in $N::ProcessWindows($script:main)) { if ($N::TextOf($w) -like $like) { return $w } }; return [IntPtr]::Zero }

$N::Close($h); Start-Sleep -Milliseconds 800
$item = Machine-ListItem $name
if (-not $item) { P "machine '$name' not in the list"; return }
(Pattern $item ([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select(); $item.SetFocus(); Start-Sleep -Milliseconds 500

# ---- Pattern editor
Key 'Ctrl+E (edit patterns)' 0x45 -Ctrl -wait 1500
P "focus: $(Last-Focus)"
Key 'Shift+Down' 0x28 -Shift
Key 'Shift+Down' 0x28 -Shift
Key 'Shift+Right' 0x27 -Shift
Key 'Ctrl+C' 0x43 -Ctrl
Key 'Down (drops the selection)' 0x28
Key 'Ctrl+V' 0x56 -Ctrl
Key 'Ctrl+A' 0x41 -Ctrl
Key 'Ctrl+A again' 0x41 -Ctrl
Key 'Ctrl+U' 0x55 -Ctrl
Key 'Ctrl+R (randomize the cell)' 0x52 -Ctrl
Key 'Ctrl+I without a selection' 0x49 -Ctrl
Key 'Ctrl+Enter (new pattern)' 0x0D -Ctrl -wait 1200
Key 'Ctrl+Shift+Enter (copy pattern)' 0x0D -Ctrl -Shift -wait 1200
Key 'Ctrl+Delete (delete pattern)' 0x2E -Ctrl -wait 1200
Key 'Ctrl+Backspace (pattern properties)' 0x08 -Ctrl -wait 1500
$props = Window-Like 'Pattern Properties'
if ($props -ne [IntPtr]::Zero) {
    $el = [System.Windows.Automation.AutomationElement]::FromHandle($props)
    $named = $el.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object { $_.Current.IsKeyboardFocusable } | ForEach-Object { "$(TypeName $_.Current.ControlType) '$($_.Current.Name)'" }
    P "properties: focus $(Last-Focus)"
    P "properties focusable: $($named -join '; ')"
    $tree = $el.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Tree))
    $first = if ($tree) { $tree.FindFirst($TS::Children, (Cond $AE::ControlTypeProperty $CT::TreeItem)) } else { $null }
    if ($first) {
        $first.SetFocus(); Start-Sleep -Milliseconds 400
        (Pattern $first ([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select(); Start-Sleep -Milliseconds 300
        P "first tree item: '$($first.Current.Name)'"
        Key 'Space on it' 0x20
        P "first tree item now: '$($first.Current.Name)'"
        Key 'Space again' 0x20
    }
    $N::Close($props); Start-Sleep -Milliseconds 800
} else { P 'no Pattern Properties window' }

# ---- The sequence pane of the pattern view (Ctrl+Tab)
Key 'Ctrl+Tab (sequence pane)' 0x09 -Ctrl -wait 1200
P "focus: $(Last-Focus)"
Key 'Shift+Right' 0x27 -Shift
Key 'Ctrl+C' 0x43 -Ctrl
Key 'Right' 0x27
Key 'Ctrl+V' 0x56 -Ctrl
Key 'Ctrl+Delete (delete track)' 0x2E -Ctrl -wait 1200
P "focus: $(Last-Focus)"
Key 'Ctrl+Z' 0x5A -Ctrl -wait 1200
Key 'Ctrl+Up (move track; only one)' 0x26 -Ctrl

# ---- Sequence editor (F4)
Key 'F4' 0x73 -wait 1500
P "focus: $(Last-Focus)"
Key 'Shift+Right/Down (select)' $(if ((Last-Focus) -match 'Horizontal') { 0x27 } else { 0x28 }) -Shift
Key 'Ctrl+C' 0x43 -Ctrl
Key 'Down (drops the selection)' $(if ((Last-Focus) -match 'Horizontal') { 0x27 } else { 0x28 })
Key 'Ctrl+X with nothing selected' 0x58 -Ctrl
Key 'Ctrl+Z' 0x5A -Ctrl
Key 'Ctrl+V' 0x56 -Ctrl
Key 'Ctrl+B (loop start)' 0x42 -Ctrl
Key 'Ctrl+E (loop end)' 0x45 -Ctrl
Key 'Ctrl+E again (song end)' 0x45 -Ctrl
Key 'Ctrl+Y' 0x59 -Ctrl
Key 'Ctrl+T (time signature)' 0x54 -Ctrl -wait 1200
$sig = Window-Like 'Bar length*'
if ($sig -ne [IntPtr]::Zero) {
    P "time signature box: '$($N::TextOf($sig))'; focus $(Last-Focus)"
    Key 'type 3, Enter' 0x33
    Press 0x0D; Start-Sleep -Milliseconds 600; P "Enter on 3 (too short) -> $(Said)"
    Press 0x1B; Start-Sleep -Milliseconds 600
} else { P 'no time signature box' }

# ---- Move a track: a second one comes from the menu's Add Track (last, as popups stay open here)
Press 0x0D -Ctrl; Start-Sleep -Milliseconds 1200
function Find-Item([string]$like) {
    foreach ($w in $N::ProcessWindows($script:main)) {
        $el = try { $AE::FromHandle($w) } catch { $null }
        if (-not $el) { continue }
        foreach ($i in $el.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::MenuItem))) { if ($i.Current.Name -like $like) { return $i } }
    }
}
$add = Find-Item 'Add Track*'
if ($add) {
    try { (Pattern $add ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand(); Start-Sleep -Milliseconds 900 } catch { P "expand: $_" }
    $kick = Find-Item 'KickXP*'
    if ($kick) { (Pattern $kick ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke(); Start-Sleep -Milliseconds 900; P "Add Track -> $(Said)" } else { P 'no KickXP item under Add Track' }
} else { P 'no Add Track item' }
P "focus: $(Last-Focus)"
Key 'Ctrl+Down (move track)' 0x28 -Ctrl
Key 'Ctrl+Down again' 0x28 -Ctrl
Key 'Ctrl+Up (move track)' 0x26 -Ctrl
Key 'Ctrl+Right (vertical editor)' 0x27 -Ctrl
Key 'Ctrl+Left (vertical editor)' 0x25 -Ctrl

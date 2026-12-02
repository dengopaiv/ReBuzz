# Dot-sourced by AuditRunner in the Connection Mixer window ($h): a real connection, the strip menus, keyboard volume.
$mixer = [System.Windows.Automation.AutomationElement]::FromHandle($h)
function P([string]$s) { Log "  PROBE $s" }
function InMixer($n) { $mixer.FindFirst($TS::Descendants, (Cond $AE::NameProperty $n)) }
function PopupItem([string]$like) {
    foreach ($w in $N::ProcessWindows($script:main)) {
        if ($N::TextOf($w) -ne '') { continue }     # popups have no title
        $el = [System.Windows.Automation.AutomationElement]::FromHandle($w)
        foreach ($mi in $el.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::MenuItem))) { if ($mi.Current.Name -like $like) { return $mi } }
    }
    return $null
}
function PopupNames { $all = @(); foreach ($w in $N::ProcessWindows($script:main)) { if ($N::TextOf($w) -ne '') { continue }; $el = [System.Windows.Automation.AutomationElement]::FromHandle($w); $m = $el.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Menu)); if ($m) { $all += "[$($m.Current.Name)] " + (($m.FindAll($TS::Children, (Cond $AE::ControlTypeProperty $CT::MenuItem)) | % { $_.Current.Name }) -join ', ') } }; return $all -join ' || ' }
function SystemMenuOpen { foreach ($w in $N::ProcessWindows($script:main)) { if ($N::ClassOf($w) -eq '#32768') { return $true } }; return $false }
function VolValue { (InMixer 'Strip 1 volume').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }

# 1. A generator connected to Master.
$kick = New-Machine 'FSM KickXP, Other Machines'
P "created '$kick'"
$item = Machine-ListItem $kick
(Pattern $item ([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select(); $item.SetFocus(); Start-Sleep -Milliseconds 500
Press 0x54 -Ctrl     # Ctrl+T: connect output to
$dlg = Find-Window "Connect $kick to"
if (-not $dlg) { P 'no connect dialog'; return }
$list = $dlg.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::List))
$first = $list.FindFirst($TS::Children, (Cond $AE::ControlTypeProperty $CT::ListItem))
P "connect to: $($first.Current.Name)"
(Pattern $first ([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
$ok = $dlg.FindFirst($TS::Descendants, (AndCond (Cond $AE::NameProperty 'OK') (Cond $AE::ControlTypeProperty $CT::Button)))
(Pattern $ok ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
Start-Sleep -Seconds 2

# 2. The strip's connection menu by Shift+F10 on the volume box.
$vol = InMixer 'Strip 1 volume'
$vol.SetFocus(); Start-Sleep -Milliseconds 500
P "volume before a connection: '$(VolValue)'"
Press 0x79 -Shift; Start-Sleep -Milliseconds 1000
P "Shift+F10 on volume: popups: $(PopupNames); system menu open: $(SystemMenuOpen)"
$sel = PopupItem 'Select Connection*'
if (-not $sel) { P 'no Select Connection item'; return }
(Pattern $sel ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)).Expand(); Start-Sleep -Milliseconds 1000
P "after expanding Select Connection: $(PopupNames)"
$conn = PopupItem "*$kick*"
if (-not $conn) { P 'no connection item'; return }
P "choosing '$($conn.Current.Name)'"
(Pattern $conn ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke(); Start-Sleep -Milliseconds 1200
P "popups after choosing: '$(PopupNames)'"
P "focus after the menu closed: $(Last-Focus)"
$vol = InMixer 'Strip 1 volume'
P "volume help: $($vol.Current.HelpText)"
$mi = $mixer.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::MenuItem))
P "first strip menu item now: $($mi.Current.Name)"

# 3. Keyboard volume.
$vol.SetFocus(); Start-Sleep -Milliseconds 400
P "volume: '$(VolValue)'"
foreach ($k in @(@('Up',0x26,$false), @('Up',0x26,$false), @('Shift+Up',0x26,$true), @('PageDown',0x22,$false), @("Down",0x28,$false), @('Home',0x24,$false), @('End',0x23,$false), @('PageDown',0x22,$false))) {
    if ($k[2]) { Press $k[1] -Shift } else { Press $k[1] }
    Start-Sleep -Milliseconds 400
    P "$($k[0]) -> '$(VolValue)'"
}

# 4. P1's menu by the Applications key.
(InMixer 'Strip 1 P1, no parameter').SetFocus(); Start-Sleep -Milliseconds 400
Press 0x5D; Start-Sleep -Milliseconds 1000
P "Apps on P1: popups: $(PopupNames)"
Press 0x1B; Press 0x1B; Start-Sleep -Milliseconds 500
(InMixer 'Strip 1 P2, no parameter').SetFocus(); Start-Sleep -Milliseconds 400
Press 0x79 -Shift; Start-Sleep -Milliseconds 1000
P "Shift+F10 on P2: popups: $(PopupNames); system menu open: $(SystemMenuOpen)"

# 5. Shift+F10 where nothing has a menu (a slider in the main window's Parameters pane): "No menu here", no system menu.
$group = Param-GroupName
$slider = if ($group) { $group.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Slider)) } else { $null }
if ($slider) {
    $slider.SetFocus(); Start-Sleep -Milliseconds 500
    Press 0x79 -Shift; Start-Sleep -Milliseconds 1000
    $said = try { (Get-Content $SpeechLogPath -Tail 1 -ErrorAction Stop) } catch { '' }
    P "Shift+F10 on parameter '$($slider.Current.Name)': last announcement '$said'; system menu open: $(SystemMenuOpen)"
} else { P 'no parameter slider found' }

# 6. MIDI binding from the keyboard: Shift+F10 on mute has Bind to MIDI..., which opens the named channel / CC dialog.
Press 0x1B; Start-Sleep -Milliseconds 400
$mute = InMixer 'Strip 1 mute'
$mute.SetFocus(); Start-Sleep -Milliseconds 400
Press 0x79 -Shift; Start-Sleep -Milliseconds 1000
P "Shift+F10 on mute: popups: $(PopupNames)"
$bind = PopupItem 'Bind to MIDI*'
if (-not $bind) { P 'no Bind to MIDI item'; return }
(Pattern $bind ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke(); Start-Sleep -Milliseconds 1500
$midi = $null
foreach ($w in $N::ProcessWindows($script:main)) { if ($N::TextOf($w) -like 'Bind MIDI to*') { $midi = $w } }
if (-not $midi) { P 'no MIDI dialog'; return }
$edits = [System.Windows.Automation.AutomationElement]::FromHandle($midi).FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Edit))
P "MIDI dialog '$($N::TextOf($midi))': boxes $(($edits | % { "'" + $_.Current.Name + "'" }) -join ', '); help '$($edits[0].Current.HelpText)'; focus $(Last-Focus)"
$N::Close($midi); Start-Sleep -Milliseconds 600

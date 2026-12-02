# Dot-sourced by AuditRunner in a machine's standard parameter window ($h): the per-parameter menu (Shift+F10)
# and the value box a digit key opens. Use with a machine that has no window of its own, e.g.
#   Run-MachineAudit.ps1 -Only "FSM KickXP*" -Probe .\tools\accessibility-audit\probes\parameter-window.ps1
$win = [System.Windows.Automation.AutomationElement]::FromHandle($h)
function P([string]$s) { Log "  PROBE $s" }
function PopupNames { $all = @(); foreach ($w in $N::ProcessWindows($script:main)) { if ($N::TextOf($w) -ne '') { continue }; $el = [System.Windows.Automation.AutomationElement]::FromHandle($w); $m = $el.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Menu)); if ($m) { $all += (($m.FindAll($TS::Children, (Cond $AE::ControlTypeProperty $CT::MenuItem)) | % { $_.Current.Name }) -join ', ') } }; return $all -join ' || ' }
function SystemMenuOpen { foreach ($w in $N::ProcessWindows($script:main)) { if ($N::ClassOf($w) -eq '#32768') { return $true } }; return $false }
function LastSaid { try { (Get-Content $SpeechLogPath -Tail 1 -ErrorAction Stop) } catch { '' } }
function ValueBox { foreach ($w in $N::ProcessWindows($script:main)) { if ($N::TextOf($w) -like 'Type a value*') { return $w } }; return [IntPtr]::Zero }

$slider = $win.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Slider))
if (-not $slider) { P 'no slider'; return }
$name = $slider.Current.Name
P "first slider: '$name'"

# 1. Shift+F10 on a slider: the parameter's menu.
$slider.SetFocus(); Start-Sleep -Milliseconds 500
Press 0x79 -Shift; Start-Sleep -Milliseconds 1000
P "Shift+F10: popups: $(PopupNames); system menu open: $(SystemMenuOpen); last said '$(LastSaid)'"
Press 0x1B; Start-Sleep -Milliseconds 500

# 2. A digit opens the value box.
$slider.SetFocus(); Start-Sleep -Milliseconds 500
Press 0x31; Start-Sleep -Milliseconds 1200       # 1
$box = ValueBox
if ($box -eq [IntPtr]::Zero) { P 'digit opened no value box'; return }
$edit = [System.Windows.Automation.AutomationElement]::FromHandle($box).FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Edit))
P "value box: title '$($N::TextOf($box))', edit '$($edit.Current.Name)', help '$($edit.Current.HelpText)'; focus $(Last-Focus)"
foreach ($k in 0x39, 0x39, 0x39, 0x39) { Press $k; Start-Sleep -Milliseconds 150 }     # 19999: out of range
Press 0x0D; Start-Sleep -Milliseconds 600
P "Enter on 19999: last said '$(LastSaid)'; box still open: $($N::IsWindow($box) -and $N::IsWindowVisible($box))"
foreach ($k in 1..4) { Press 0x08; Start-Sleep -Milliseconds 150 }                     # back to 1
Press 0x0D; Start-Sleep -Milliseconds 800
$value = (Pattern $slider ([System.Windows.Automation.RangeValuePattern]::Pattern)).Current.Value
P "Enter on 1: box open: $($N::IsWindow($box) -and $N::IsWindowVisible($box)); slider value $value; focus $(Last-Focus)"

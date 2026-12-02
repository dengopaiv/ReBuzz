# Machine accessibility audit: the part that runs ON THE HIDDEN DESKTOP (started by Run-MachineAudit.ps1).
# For every machine in ReBuzz's "New machine" catalogue it creates the machine, reads its Parameters pane in
# the machine view, opens its window (Ctrl+W), reads that window's UI Automation tree (what a screen reader
# gets), Tabs through it, records dialogs and crashes, then deletes the machine. One JSON line per machine.
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Only = "*",          # wildcards on the catalogue entry, comma-separated ("Jeskola*,FSM*")
    [switch]$Resume,              # keep results.jsonl and skip machines already in it
    [int]$MaxTabs = 150,
    [int]$Limit = 0,              # audit at most this many machines (0: all)
    [switch]$TraceTab,            # log every Tab step (diagnosing the walk)
    [string]$Probe = ''           # script dot-sourced in each machine window after the audit ($h, $result, Press, Log...)
)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$ResultsPath = Join-Path $OutDir 'results.jsonl'
$LogPath = Join-Path $OutDir 'runner.log'
$CataloguePath = Join-Path $OutDir 'catalogue.txt'
if (-not $Resume) { Remove-Item $ResultsPath, $LogPath -ErrorAction SilentlyContinue }
Remove-Item (Join-Path $OutDir 'done.txt') -ErrorAction SilentlyContinue
# ReBuzz writes every keyboard focus change here (App.xaml.cs): names the Tab stops UI Automation can't see.
$FocusLogPath = Join-Path $OutDir 'focus.log'
Remove-Item $FocusLogPath -ErrorAction SilentlyContinue
$env:REBUZZ_FOCUS_LOG = $FocusLogPath
# And every spoken announcement here (ScreenReader.Announce).
$SpeechLogPath = Join-Path $OutDir 'speech.log'
Remove-Item $SpeechLogPath -ErrorAction SilentlyContinue
$env:REBUZZ_SPEECH_LOG = $SpeechLogPath
function Last-Focus { try { $l = Get-Content $FocusLogPath -Tail 1 -ErrorAction Stop; return (($l -split "`t") | Select-Object -Skip 1) -join ' ' } catch { return '' } }
function Log([string]$s) { Add-Content -Path $LogPath -Value ("{0:HH:mm:ss} {1}" -f (Get-Date), $s) }

Add-Type -Path (Join-Path $PSScriptRoot 'AuditNative.cs')
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$N = [AuditNative]
$VK = @{ Tab = 0x09; Del = 0x2E; W = 0x57; F3 = 0x72 }

function Cond($prop, $value) { New-Object System.Windows.Automation.PropertyCondition($prop, $value) }
function AndCond($a, $b) { New-Object System.Windows.Automation.AndCondition($a, $b) }
function Pattern($el, $p) { try { return $el.GetCurrentPattern($p) } catch { return $null } }
function Rid($el) { if (-not $el) { return '' }; try { return ($el.GetRuntimeId() -join '.') } catch { return '' } }
# The element with the keyboard focus inside $root. (AutomationElement.FocusedElement follows the input
# desktop's focus, which is wrong on the hidden desktop.)
$HasFocusCond = $null
function Focused($root) {
    if (-not $script:HasFocusCond) { $script:HasFocusCond = Cond $AE::HasKeyboardFocusProperty $true }
    try { return $root.FindFirst($TS::Descendants, $script:HasFocusCond) } catch { return $null }
}
function TypeName($ct) { if ($ct) { return $ct.ProgrammaticName.Replace('ControlType.', '') }; return '?' }

$script:proc = $null
$script:main = [IntPtr]::Zero
$script:mainEl = $null

# ------------------------------------------------------------------ ReBuzz process

function Stop-ReBuzz {
    if (-not $script:proc) { return }
    $kids = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($script:proc.Id)" -ErrorAction SilentlyContinue
    Stop-Process -Id $script:proc.Id -Force -ErrorAction SilentlyContinue
    foreach ($k in $kids) { Stop-Process -Id $k.ProcessId -Force -ErrorAction SilentlyContinue }
    Start-Sleep 2
    $script:proc = $null
}

function Start-ReBuzz {
    Log "starting ReBuzz"
    $script:proc = Start-Process -FilePath $Exe -WorkingDirectory (Split-Path $Exe) -PassThru
    $deadline = (Get-Date).AddSeconds(150)
    while ((Get-Date) -lt $deadline) {
        $script:proc.Refresh()
        if ($script:proc.HasExited) { throw "ReBuzz exited during start-up" }
        if ($script:proc.MainWindowTitle -like '*ReBuzz Digital Audio Workstation*') { break }
        Start-Sleep 1
    }
    Start-Sleep 4
    $script:main = $script:proc.MainWindowHandle
    [void]$N::SetForegroundWindow($script:main)
    $script:mainEl = $AE::FromHandle($script:main)
    Ensure-MachineView
    Log "ReBuzz up, pid $($script:proc.Id)"
}

function Alive {
    if (-not $script:proc) { return $false }
    $script:proc.Refresh()
    if ($script:proc.HasExited) { return $false }
    return $N::Responding($script:main, 8000)
}

function Press($vk, [switch]$Ctrl, [switch]$Shift) {
    $N::Press($N::FocusWindow($script:main), $vk, $Ctrl.IsPresent, $Shift.IsPresent, $(if ($Ctrl -or $Shift) { 300 } else { 60 }))
}

function Ensure-MachineView {
    if ($N::TextOf($script:main) -notlike '*[[]Machines]*') { $N::Press($script:main, $VK.F3, $false, $false, 0); Start-Sleep 1 }
}

# ------------------------------------------------------------------ dialogs

# Message boxes (#32770) that machines or ReBuzz open: recorded, then answered No / Cancel / OK.
# "No" first: ReBuzz's unhandled-exception box asks whether to terminate.
function Handle-Dialogs($result, [string]$phase) {
    for ($round = 0; $round -lt 6; $round++) {
        $found = $false
        foreach ($h in $N::ProcessWindows($script:main)) {
            if ($N::ClassOf($h) -ne '#32770') { continue }
            $found = $true
            $text = ("[" + $N::TextOf($h) + "] " + $N::ChildTexts($h)) -replace '\s+', ' '
            if ($text.Length -gt 3000) { $text = $text.Substring(0, 3000) + '...' }
            Log "  dialog ($phase): $text"
            if ($result) { [void]$result.dialogs.Add("${phase}: $text") }
            if (-not $N::ClickButton($h, [string[]]@('No', 'Cancel', 'OK', 'Close', 'Ignore', 'Continue'))) { $N::Close($h) }
            Start-Sleep -Milliseconds 900
        }
        if (-not $found) { return }
    }
}

function Find-Window([string]$title, [int]$seconds = 6) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        foreach ($h in $N::ThreadWindows($script:main)) { if ($N::TextOf($h) -eq $title) { return $AE::FromHandle($h) } }
        Start-Sleep -Milliseconds 300
    }
    return $null
}

# ------------------------------------------------------------------ catalogue and machines

function Open-NewMachineDialog {
    Ensure-MachineView
    $btn = $script:mainEl.FindFirst($TS::Descendants, (AndCond (Cond $AE::NameProperty 'New machine...') (Cond $AE::ControlTypeProperty $CT::Button)))
    if (-not $btn) { throw "no 'New machine...' button" }
    (Pattern $btn ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
    $dlg = Find-Window 'New machine'
    if (-not $dlg) { throw "the New machine dialog did not open" }
    return $dlg
}

function Close-Dialog($dlg) {
    try { $N::Close([IntPtr]$dlg.Current.NativeWindowHandle) } catch {}
    Start-Sleep -Milliseconds 600
}

function Get-Catalogue {
    $dlg = Open-NewMachineDialog
    $list = $dlg.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::List))
    $ic = Pattern $list ([System.Windows.Automation.ItemContainerPattern]::Pattern)
    $names = New-Object System.Collections.Generic.List[string]
    $item = $ic.FindItemByProperty($null, $null, $null)
    while ($item -ne $null) {
        $names.Add($item.Current.Name)
        $item = $ic.FindItemByProperty($item, $null, $null)
    }
    Close-Dialog $dlg
    return $names
}

function Param-GroupName {
    foreach ($e in $script:mainEl.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Group))) {
        if ($e.Current.Name -like 'Parameters of *') { return $e }
    }
    return $null
}

function New-Machine([string]$choice) {
    $before = Param-GroupName
    $beforeName = if ($before) { $before.Current.Name } else { '' }
    $dlg = Open-NewMachineDialog
    $search = $dlg.FindFirst($TS::Descendants, (AndCond (Cond $AE::NameProperty 'Search') (Cond $AE::ControlTypeProperty $CT::Edit)))
    (Pattern $search ([System.Windows.Automation.ValuePattern]::Pattern)).SetValue($choice)
    Start-Sleep -Milliseconds 700
    $list = $dlg.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::List))
    $ic = Pattern $list ([System.Windows.Automation.ItemContainerPattern]::Pattern)
    $item = $ic.FindItemByProperty($null, $AE::NameProperty, $choice)
    if (-not $item) { Close-Dialog $dlg; throw "not in the list after searching" }
    $vi = Pattern $item ([System.Windows.Automation.VirtualizedItemPattern]::Pattern)
    if ($vi) { try { $vi.Realize() } catch {} }
    (Pattern $item ([System.Windows.Automation.SelectionItemPattern]::Pattern)).Select()
    Start-Sleep -Milliseconds 300
    $ok = $dlg.FindFirst($TS::Descendants, (AndCond (Cond $AE::NameProperty 'OK') (Cond $AE::ControlTypeProperty $CT::Button)))
    (Pattern $ok ([System.Windows.Automation.InvokePattern]::Pattern)).Invoke()
    # The new machine gets selected, so the parameters group changes to its name.
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
        Handle-Dialogs $script:current 'create'
        if (-not (Alive)) { return $null }
        $g = Param-GroupName
        if ($g -and $g.Current.Name -ne $beforeName) { return $g.Current.Name.Substring('Parameters of '.Length) }
    }
    return $null
}

function Machine-ListItem([string]$name) {
    foreach ($e in $script:mainEl.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::ListItem))) {
        $n = $e.Current.Name
        if ($n -eq $name -or $n.StartsWith("$name, ")) { return $e }
    }
    return $null
}

function Remove-Machine([string]$name, $result) {
    $item = Machine-ListItem $name
    if (-not $item) { [void]$result.errors.Add("delete: machine not found in the list"); return }
    # Posted keys are sometimes dropped: try twice.
    for ($try = 0; $try -lt 2 -and $item; $try++) {
        # Delete removes the selected machine; focusing an item doesn't select it.
        $sel = Pattern $item ([System.Windows.Automation.SelectionItemPattern]::Pattern); if ($sel) { try { $sel.Select() } catch {} }
        try { $item.SetFocus() } catch {}
        Start-Sleep -Milliseconds 500
        Press $VK.Del
        Start-Sleep -Milliseconds 1500
        Handle-Dialogs $result 'delete'
        $item = Machine-ListItem $name
    }
    if ($item) { [void]$result.errors.Add("delete: machine still there") }
}

# ------------------------------------------------------------------ parameters pane

function Audit-Parameters($result) {
    $g = Param-GroupName
    if (-not $g) { [void]$result.errors.Add("parameters: no 'Parameters of' group"); return }
    $names = @{}
    foreach ($s in $g.FindAll($TS::Descendants, (Cond $AE::ControlTypeProperty $CT::Slider))) {
        $c = $s.Current
        $v = ''
        $vp = Pattern $s ([System.Windows.Automation.ValuePattern]::Pattern)
        if ($vp) { $v = $vp.Current.Value }
        $p = [ordered]@{ name = $c.Name; value = $v; help = $c.HelpText }
        [void]$result.parameters.Add($p)
        if ([string]::IsNullOrWhiteSpace($c.Name)) { [void]$result.parameterIssues.Add("unnamed parameter (value '$v')") }
        elseif ($names.ContainsKey($c.Name)) { [void]$result.parameterIssues.Add("two parameters named '$($c.Name)'") }
        $names[$c.Name] = 1
        if ($v -match '^\s*-?\d+([.,]\d+)?\s*$') { $result.parametersBareNumbers++ }
    }
}

# ------------------------------------------------------------------ machine window

$InteractiveTypes = @('Button', 'CheckBox', 'ComboBox', 'Edit', 'Slider', 'Spinner', 'RadioButton', 'Hyperlink', 'MenuItem',
    'TabItem', 'ListItem', 'TreeItem', 'DataItem', 'SplitButton', 'List', 'Tree', 'DataGrid', 'Table', 'Document')
# Items inside lists / menus / tabs are reached with arrows, not Tab.
$ArrowReachedTypes = @('ListItem', 'TreeItem', 'DataItem', 'MenuItem', 'TabItem', 'RadioButton')

function Snapshot-Tree($root) {
    $cr = New-Object System.Windows.Automation.CacheRequest
    $cr.TreeScope = $TS::Subtree
    $cr.TreeFilter = [System.Windows.Automation.Automation]::ControlViewCondition
    foreach ($p in @($AE::NameProperty, $AE::ControlTypeProperty, $AE::IsKeyboardFocusableProperty, $AE::IsEnabledProperty,
            $AE::IsOffscreenProperty, $AE::AutomationIdProperty, $AE::ClassNameProperty, $AE::HelpTextProperty, $AE::RuntimeIdProperty,
            $AE::LabeledByProperty, [System.Windows.Automation.ValuePattern]::ValueProperty, [System.Windows.Automation.RangeValuePattern]::ValueProperty)) {
        $cr.Add($p)
    }
    return $root.GetUpdatedCache($cr)
}

function Audit-Window([IntPtr]$h, $result) {
    $cls = $N::ClassOf($h)
    $w = [ordered]@{
        title = $N::TextOf($h); kind = $(if ($cls -like 'HwndWrapper*') { 'WPF' } else { "native ($cls)" })
        elements = 0; interactive = 0; texts = 0; textSamples = (New-Object System.Collections.ArrayList)
        unnamed = (New-Object System.Collections.ArrayList); classNamed = (New-Object System.Collections.ArrayList)
        unnamedFocusable = (New-Object System.Collections.ArrayList); bareNumberValues = (New-Object System.Collections.ArrayList)
        focusOnOpen = ''; tabStops = 0; invisibleTabStops = 0; invisibleWhat = (New-Object System.Collections.ArrayList); tabUnnamed = (New-Object System.Collections.ArrayList); tabEnd = ''; notReachedByTab = (New-Object System.Collections.ArrayList)
        tabOrder = (New-Object System.Collections.ArrayList)
    }
    $root = $AE::FromHandle($h)
    $snap = Snapshot-Tree $root
    $focusables = @{}      # rid -> description, interactive controls Tab should reach
    $first = $null; $anyFocusable = $null
    $stack = New-Object System.Collections.Stack
    $stack.Push($snap)
    while ($stack.Count -gt 0 -and $w.elements -lt 5000) {
        $e = $stack.Pop()
        $w.elements++
        $c = $e.Cached
        $type = TypeName $c.ControlType
        $name = $c.Name
        $desc = "$type" + $(if ($c.AutomationId) { " #$($c.AutomationId)" } else { '' }) + $(if ($c.ClassName) { " ($($c.ClassName))" } else { '' })
        $visible = $c.IsEnabled -and -not $c.IsOffscreen
        if ($type -eq 'Text' -and $name) { $w.texts++; if ($w.textSamples.Count -lt 12) { [void]$w.textSamples.Add($name) } }
        if ($InteractiveTypes -contains $type) {
            $w.interactive++
            if ([string]::IsNullOrWhiteSpace($name)) { [void]$w.unnamed.Add($desc + $(if (-not $visible) { ' [hidden/disabled]' } else { '' })) }
            elseif ($name -match '^[A-Za-z_][\w`]*(\.[A-Za-z_][\w`]*){2,}$') { [void]$w.classNamed.Add("$desc '$name'") }
            if ($type -eq 'Slider' -or $type -eq 'Spinner') {
                $v = $e.GetCachedPropertyValue([System.Windows.Automation.ValuePattern]::ValueProperty, $true)
                if ($v -eq $AE::NotSupported -or $v -eq $null) { $v = $e.GetCachedPropertyValue([System.Windows.Automation.RangeValuePattern]::ValueProperty, $true) }
                if ($v -ne $AE::NotSupported -and $v -ne $null -and "$v" -match '^\s*-?\d+([.,]\d+)?\s*$') { [void]$w.bareNumberValues.Add("$desc '$name' = $v") }
            }
            if ($c.IsKeyboardFocusable -and $visible -and ($ArrowReachedTypes -notcontains $type)) {
                $focusables[(($e.GetCachedPropertyValue($AE::RuntimeIdProperty)) -join '.')] = "$desc '$name'"
            }
        }
        elseif ($c.IsKeyboardFocusable -and $visible -and [string]::IsNullOrWhiteSpace($name) -and $type -ne 'Window') {
            [void]$w.unnamedFocusable.Add($desc)
        }
        if (-not $first -and $c.IsKeyboardFocusable -and $visible -and ($InteractiveTypes -contains $type) -and ($ArrowReachedTypes -notcontains $type)) { $first = $e }
        if (-not $anyFocusable -and $c.IsKeyboardFocusable -and $visible -and $type -ne 'Window') { $anyFocusable = $e }
        $kids = $e.CachedChildren
        for ($i = $kids.Count - 1; $i -ge 0; $i--) { $stack.Push($kids[$i]) }
    }

    # Tab walk: from where the window puts the focus when it opens (what a user gets), or else from the first
    # control (not a menu, list or tab item: those are entered with arrows or Alt).
    $natural = Focused $root
    $w.focusOnOpen = $(if ($natural) { "$(TypeName $natural.Current.ControlType) '$($natural.Current.Name)'" } else { 'nothing' })
    if (-not $first) { $first = $anyFocusable }
    if (-not $first -and -not $natural) { $w.tabEnd = 'nothing to focus' }
    else {
        if (-not $natural) { try { $first.SetFocus() } catch { } }
        Start-Sleep -Milliseconds 400
        $seen = @{}
        $start = Rid (Focused $root)
        if ($TraceTab) { $sf = Focused $root; Log "    first: $(TypeName $first.Cached.ControlType) '$($first.Cached.Name)'; focused: $(TypeName $sf.Current.ControlType) '$($sf.Current.Name)' rid=$start" }
        $prev = $start; $stuck = 0; $invisibleRun = 0
        if ($start) { $seen[$start] = 1 }
        $w.tabEnd = "stopped after $MaxTabs presses"
        for ($i = 0; $i -lt $MaxTabs; $i++) {
            Press $VK.Tab
            Start-Sleep -Milliseconds 180
            $f = Focused $root
            $rid = Rid $f
            $fw = $N::FocusWindow($script:main)
            if ($TraceTab) { Log "    tab $i -> $(TypeName $f.Current.ControlType) '$($f.Current.Name)' rid=$rid focuswin=$($N::ClassOf($fw)) '$($N::TextOf($fw))' (window $h, fw $fw)" }
            if (-not $f) {
                if ($fw -ne $h) { $w.tabEnd = "Tab left the window"; break }
                # Focus is in the window on something with no UI Automation element: a screen reader says nothing.
                $w.invisibleTabStops++; $invisibleRun++
                $lf = Last-Focus; if ($lf -and $w.invisibleWhat.Count -lt 30 -and -not $w.invisibleWhat.Contains($lf)) { [void]$w.invisibleWhat.Add($lf) }
                if ($invisibleRun -ge 40) { $w.tabEnd = "Tab stays on things a screen reader cannot see"; break }
                $prev = ''; continue
            }
            $invisibleRun = 0
            if ($rid -eq $prev) { $stuck++; if ($stuck -ge 3) { $w.tabEnd = $(if ($root.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.OrCondition((Cond $AE::ControlTypeProperty ([System.Windows.Automation.ControlType]::MenuBar)), (Cond $AE::ControlTypeProperty ([System.Windows.Automation.ControlType]::Menu)))))) { "Tab stops before a menu (menus cant take the focus on the hidden desktop; check with a screen reader)" } else { "Tab is stuck" }); break }; continue }
            $stuck = 0; $prev = $rid
            if ($rid -eq $start) { $w.tabEnd = 'Tab wraps around'; break }
            if ($seen.ContainsKey($rid) -and $seen[$rid] -eq 1) { $w.tabEnd = 'Tab loops without returning to the start'; break }
            $seen[$rid] = 1
            # A list is reached when Tab lands on one of its items.
            try { $up = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($f); for ($k = 0; $up -and $k -lt 3; $k++) { $ur = Rid $up; if ($ur -and -not $seen.ContainsKey($ur)) { $seen[$ur] = 2 }; $up = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($up) } } catch {}
            $fc = $f.Current
            $d = "$(TypeName $fc.ControlType) '$($fc.Name)'"
            if ($w.tabOrder.Count -lt 40) { [void]$w.tabOrder.Add($d) }
            if ([string]::IsNullOrWhiteSpace($fc.Name)) { [void]$w.tabUnnamed.Add("$(TypeName $fc.ControlType) ($($fc.ClassName))") }
        }
        $w.tabStops = $seen.Count
        foreach ($k in $focusables.Keys) { if (-not $seen.ContainsKey($k)) { [void]$w.notReachedByTab.Add($focusables[$k]) } }
    }
    [void]$result.windows.Add($w)
}

function Audit-MachineWindow([string]$name, $result) {
    $item = Machine-ListItem $name
    if (-not $item) { [void]$result.errors.Add("window: machine not found in the list"); return }
    $before = @($N::ThreadWindows($script:main))
    $new = @()
    for ($try = 0; $try -lt 2 -and $new.Count -eq 0; $try++) {    # posted keys are sometimes dropped
        try { $item.SetFocus() } catch {}
        Start-Sleep -Milliseconds 500
        Press $VK.W -Ctrl
        Start-Sleep -Milliseconds 2500
        Handle-Dialogs $result 'window'
        if (-not (Alive)) { return }
        $new = @($N::ThreadWindows($script:main) | Where-Object { $before -notcontains $_ -and $_ -ne $script:main -and $N::ClassOf($_) -ne '#32770' -and $N::TextOf($_) -ne '' })   # untitled: tooltips and popups
    }
    if ($new.Count -eq 0) { $result.windowNote = 'Ctrl+W opened no window'; return }
    foreach ($h in $new) {
        try { Audit-Window $h $result } catch { [void]$result.errors.Add("window audit: $($_.Exception.Message)") }
        if ($Probe) { try { . $Probe } catch { [void]$result.errors.Add("probe: $($_.Exception.Message)") } }
        Handle-Dialogs $result 'window keys'
        if (-not (Alive)) { return }
    }
    foreach ($h in $new) { if ($N::IsWindow($h) -and $N::IsWindowVisible($h)) { $N::Close($h) } }
    Start-Sleep -Milliseconds 800
    Handle-Dialogs $result 'window close'
}

# ------------------------------------------------------------------ one machine

function Audit-Machine([string]$choice) {
    $result = [ordered]@{
        choice = $choice; machine = ''; created = $false; seconds = 0
        parameters = (New-Object System.Collections.ArrayList); parameterIssues = (New-Object System.Collections.ArrayList); parametersBareNumbers = 0
        windows = (New-Object System.Collections.ArrayList); windowNote = ''
        dialogs = (New-Object System.Collections.ArrayList); errors = (New-Object System.Collections.ArrayList); crashed = $false
    }
    $script:current = $result
    $t0 = Get-Date
    try {
        $name = New-Machine $choice
        if (-not (Alive)) { $result.crashed = $true; throw "ReBuzz stopped responding or exited while creating it" }
        if (-not $name) { throw "the machine was not created" }
        $result.machine = $name; $result.created = $true
        Start-Sleep -Milliseconds 600
        Audit-Parameters $result
        Audit-MachineWindow $name $result
        if (-not (Alive)) { $result.crashed = $true; throw "ReBuzz stopped responding or exited with the machine window open" }
        Ensure-MachineView
        Remove-Machine $name $result
        if (-not (Alive)) { $result.crashed = $true; throw "ReBuzz stopped responding or exited when deleting it" }
    }
    catch {
        [void]$result.errors.Add($_.Exception.Message); Log "  error: $($_.Exception.Message)"
        # UI Automation timing out means ReBuzz's window thread is blocked (a modal window we can't see).
        if ($_.Exception.Message -match 'timed out') { $result.crashed = $true; [void]$result.errors.Add('ReBuzz stopped answering (UI Automation timed out)') }
    }
    $result.seconds = [int]((Get-Date) - $t0).TotalSeconds
    return $result
}

# ------------------------------------------------------------------ main

$OnlyPatterns = @($Only -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$done = @{}
if ($Resume -and (Test-Path $ResultsPath)) {
    foreach ($line in Get-Content $ResultsPath) { try { $done[($line | ConvertFrom-Json).choice] = 1 } catch {} }
}
try {
    Start-ReBuzz
    Handle-Dialogs $null 'start-up'
    $catalogue = Get-Catalogue
    $catalogue | Set-Content -Path $CataloguePath -Encoding UTF8
    Log "catalogue: $($catalogue.Count) machines"
    $count = 0
    foreach ($choice in $catalogue) {
        if (-not ($OnlyPatterns | Where-Object { $choice -like $_ }) -or $done.ContainsKey($choice)) { continue }
        if ($choice -like 'Open...,*') {
            # Polac VST's "Open..." entries open a file picker to choose a VST plugin; they are not machines.
            Add-Content -Path $ResultsPath -Value ([ordered]@{ choice = $choice; machine = ''; created = $false; skipped = 'opens a file picker to choose a VST plugin file' } | ConvertTo-Json -Compress) -Encoding UTF8
            continue
        }
        if ($Limit -gt 0 -and $count -ge $Limit) { break }
        $count++
        Log "[$count] $choice"
        if (-not (Alive)) { Log "  restarting ReBuzz"; Stop-ReBuzz; Start-ReBuzz; Handle-Dialogs $null 'start-up' }
        $r = Audit-Machine $choice
        Add-Content -Path $ResultsPath -Value ($r | ConvertTo-Json -Depth 8 -Compress) -Encoding UTF8
        if ($r.crashed -or -not (Alive)) { Log "  ReBuzz is gone or hung: restarting"; Stop-ReBuzz; Start-ReBuzz; Handle-Dialogs $null 'start-up' }
    }
}
catch { Log "FATAL: $($_.Exception.Message) $($_.ScriptStackTrace)" }
finally {
    Stop-ReBuzz
    Set-Content -Path (Join-Path $OutDir 'done.txt') -Value (Get-Date)
    Log "finished"
}

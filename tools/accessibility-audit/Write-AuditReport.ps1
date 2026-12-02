# Turns the audit's results.jsonl into report.md: a summary, problems grouped across machines (many machines
# share ReBuzz's standard parameter window, so its problems are listed once), and a section per machine.
param([string]$OutDir = (Join-Path $PSScriptRoot '..\..\build\accessibility-audit'))
$ErrorActionPreference = 'Stop'
$results = @(Get-Content (Join-Path $OutDir 'results.jsonl') -Encoding UTF8 | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json })
$md = New-Object System.Collections.Generic.List[string]
function W([string]$s = '') { $md.Add($s) }
function Esc([string]$s) { if ($null -eq $s) { return '' }; return ($s -replace '\|', '\|' -replace '\r?\n', ' ') }
function Uniq($items) { @($items | Where-Object { $_ } | Group-Object | Sort-Object Count -Descending | ForEach-Object { if ($_.Count -gt 1) { "$($_.Name) (x$($_.Count))" } else { $_.Name } }) }
function Label($r) { if ($r.machine) { $r.machine } else { $r.choice } }

$created = @($results | Where-Object { $_.created })
$crashed = @($results | Where-Object { $_.crashed })
$skipped = @($results | Where-Object { $_.skipped })
$withErrors = @($results | Where-Object { $_.errors.Count -gt 0 })
$withDialogs = @($results | Where-Object { $_.dialogs.Count -gt 0 })
$windows = @($results | Where-Object { $_.windows } | ForEach-Object { $r = $_; $_.windows | Where-Object { $_ } | ForEach-Object { [pscustomobject]@{ r = $r; w = $_ } } })

W "# Machine accessibility audit"
W
W "Generated $(Get-Date -Format 'yyyy-MM-dd HH:mm') by ``tools/accessibility-audit``. What a screen reader gets from each machine:"
W "its Parameters pane in the machine view, and the window Ctrl+W opens (UI Automation tree plus a Tab walk)."
W
W "| | |"
W "|---|---|"
W "| Catalogue entries audited | $($results.Count) |"
W "| Created | $($created.Count) |"
W "| Skipped | $($skipped.Count) $(if ($skipped.Count) { '(' + (($skipped | ForEach-Object { $_.choice + ': ' + $_.skipped }) -join '; ') + ')' }) |"
W "| Crashed or hung ReBuzz | $($crashed.Count) |"
W "| Other errors | $($withErrors.Count - $crashed.Count) |"
W "| Showed a message box | $($withDialogs.Count) |"
W "| Windows audited | $($windows.Count) (WPF $(@($windows | Where-Object { $_.w.kind -eq 'WPF' }).Count), native $(@($windows | Where-Object { $_.w.kind -ne 'WPF' }).Count)) |"
W "| Ctrl+W opened no window | $(@($results | Where-Object { $_.windowNote }).Count) |"
W

if ($crashed.Count -or $withErrors.Count) {
    W "## Crashes and errors"
    W
    foreach ($r in $withErrors) { W "- **$(Esc (Label $r))**$(if ($r.crashed) { ' (crashed/hung)' }): $(Esc (($r.errors) -join '; '))" }
    W
}
if ($withDialogs.Count) {
    W "## Message boxes"
    W
    foreach ($r in $withDialogs) { foreach ($d in $r.dialogs) { $t = $d; if ($t.Length -gt 300) { $t = $t.Substring(0, 300) + '...' }; W "- **$(Esc (Label $r))**: $(Esc $t)" } }
    W
}

W "## Parameters pane (machine view)"
W
W "Each parameter is a slider named after the parameter. A value that is a bare number means the machine gives"
W "no text for it (64 instead of 50 % or Saw); that is the machine's own description, not a ReBuzz problem."
W
$pIssues = @($created | Where-Object { $_.parameterIssues.Count })
if ($pIssues.Count) { W "Naming problems:"; W; foreach ($r in $pIssues) { W "- **$(Esc (Label $r))**: $(Esc ((Uniq $r.parameterIssues) -join '; '))" }; W }
else { W "No unnamed or duplicate parameter names."; W }
W "| Machine | Parameters | Values as bare numbers |"
W "|---|---|---|"
foreach ($r in ($created | Sort-Object { -$_.parametersBareNumbers })) { W "| $(Esc (Label $r)) | $($r.parameters.Count) | $($r.parametersBareNumbers) |" }
W

W "## Machine windows: problems shared by several machines"
W
W "Windows with the same set of problems are grouped (ReBuzz's standard parameter window looks the same for every"
W "machine without a window of its own)."
W
$sig = $windows | ForEach-Object {
    $w = $_.w
    # Same kinds of problems, whatever the counts (the standard window has one slider per parameter).
    $key = @($w.kind, ((@($w.unnamed) | Sort-Object -Unique) -join ','), ((@($w.unnamedFocusable) | Sort-Object -Unique) -join ','), $w.tabEnd, [math]::Sign($w.invisibleTabStops)) -join ' / '
    [pscustomobject]@{ key = $key; x = $_ }
} | Group-Object key | Sort-Object Count -Descending
foreach ($g in ($sig | Where-Object { $_.Count -gt 1 })) {
    $w = $g.Group[0].x.w
    W "### $($g.Count) machines: $(Esc $w.kind) window"
    W
    W "Machines: $(Esc (($g.Group | ForEach-Object { Label $_.x.r }) -join ', '))"
    W
    if ($w.unnamed.Count) { W "- Controls without a name: $(Esc ((Uniq $w.unnamed) -join '; '))" }
    if ($w.unnamedFocusable.Count) { W "- Focusable, no name, not a control: $(Esc ((Uniq $w.unnamedFocusable) -join '; '))" }
    $inv = @($g.Group | ForEach-Object { $_.x.w.invisibleTabStops } | Measure-Object -Minimum -Maximum)
    W "- Tab: $(Esc $w.tabEnd); stops a screen reader cannot see: $($inv.Minimum) to $($inv.Maximum) (about one per parameter slider; counts above are for $(Esc (Label $g.Group[0].x.r)))"
    W
}

W "## Each machine"
W
W "| Machine | Window | Controls | Unnamed | Focusable, unnamed | Not reached by Tab | Invisible Tab stops | Tab | Text labels |"
W "|---|---|---|---|---|---|---|---|---|"
foreach ($r in ($results | Where-Object { -not $_.skipped })) {
    if ($r.windows.Count -eq 0) { W "| $(Esc (Label $r)) | $(Esc $(if ($r.windowNote) { $r.windowNote } elseif (-not $r.created) { 'not created' } else { '-' })) | | | | | | | |"; continue }
    foreach ($w in $r.windows) {
        W "| $(Esc (Label $r)) | $(Esc $w.kind) | $($w.interactive) | $($w.unnamed.Count) | $($w.unnamedFocusable.Count) | $($w.notReachedByTab.Count) | $($w.invisibleTabStops) | $($w.tabStops), $(Esc $w.tabEnd) | $($w.texts) |"
    }
}
W

W "## Details"
W
foreach ($r in $results) {
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($w in $r.windows) {
        $p = "Window ""$(Esc $w.title)"" ($(Esc $w.kind))"
        if ($w.unnamed.Count) { $lines.Add("$p - controls without a name: $(Esc ((Uniq $w.unnamed) -join '; '))") }
        if ($w.classNamed.Count) { $lines.Add("$p - named after a program type: $(Esc ((Uniq $w.classNamed) -join '; '))") }
        if ($w.unnamedFocusable.Count) { $lines.Add("$p - focusable, no name: $(Esc ((Uniq $w.unnamedFocusable) -join '; '))") }
        if ($w.notReachedByTab.Count) { $lines.Add("$p - not reached by Tab: $(Esc ((Uniq $w.notReachedByTab) -join '; '))") }
        if ($w.invisibleTabStops) { $lines.Add("$p - $($w.invisibleTabStops) Tab stops a screen reader cannot see (focus goes to something with no UI Automation element)$(if ($w.invisibleWhat.Count) { ': ' + (Esc (($w.invisibleWhat | Select-Object -First 6) -join '; ')) })") }
        if ($w.tabUnnamed.Count) { $lines.Add("$p - unnamed Tab stops: $(Esc ((Uniq $w.tabUnnamed) -join '; '))") }
        if ($w.bareNumberValues.Count) { $lines.Add("$p - values as bare numbers: $(Esc ((Uniq $w.bareNumberValues | Select-Object -First 12) -join '; '))") }
        if ($w.interactive -eq 0 -and $w.kind -ne 'WPF') { $lines.Add("$p - nothing readable: the plugin draws its window itself") }
        if ($w.focusOnOpen) { $lines.Add("$p - focus when it opens: $(Esc $w.focusOnOpen)") }
        if ($w.tabOrder.Count) { $lines.Add("$p - Tab order: $(Esc (($w.tabOrder | Select-Object -First 25) -join ' > '))") }
        if ($w.textSamples.Count -and ($w.unnamed.Count -or $w.unnamedFocusable.Count)) { $lines.Add("$p - text on the window (labels that could name the controls): $(Esc (($w.textSamples) -join ', '))") }
    }
    if ($r.parameterIssues.Count) { $lines.Add("Parameters: $(Esc ((Uniq $r.parameterIssues) -join '; '))") }
    foreach ($e in $r.errors) { $lines.Add("Error: $(Esc $e)") }
    if ($lines.Count -eq 0) { continue }
    W "### $(Esc (Label $r))"
    W
    W "Catalogue: $(Esc $r.choice). $($r.parameters.Count) parameters."
    W
    foreach ($l in $lines) { W "- $l" }
    W
}

$path = Join-Path $OutDir 'report.md'
[System.IO.File]::WriteAllLines($path, $md, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Report: $path ($($results.Count) machines)"

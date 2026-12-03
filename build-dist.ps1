<#
  Builds ReBuzz (x64, Release, with the 32-bit engine for old machines) and puts the runnable result in .\dist.

  .\build-dist.ps1            build, then refresh dist
  .\build-dist.ps1 -NoBuild   only refresh dist from the last build

  dist is a mirror of the build output: files that are no longer built are removed.
  dist\BUILD-INFO.txt records the commit and time of the build.
  Run ReBuzz from dist\ReBuzz.exe.
#>
param([switch]$NoBuild)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$out = Join-Path $root "bin\Release\x64\net10.0-windows10.0.26100.0"
$dist = Join-Path $root "dist"

if (-not $NoBuild) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\amd64\MSBuild.exe" | Select-Object -First 1
    if (-not $msbuild) { throw "MSBuild not found. Install Visual Studio with C++ and MFC." }

    # The build stamps ReBuzz\BuildDate.txt; don't leave that as a change in git if it was clean.
    $stampFile = "ReBuzz/BuildDate.txt"
    Push-Location $root
    $stampWasClean = -not (git status --porcelain -- $stampFile)
    try {
        & $msbuild (Join-Path $root "ReBuzz.x64.slnf") -restore -p:Configuration=Release -p:Platform=x64 -v:minimal -nologo
        if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE)." }
    }
    finally {
        if ($stampWasClean) { git checkout -- $stampFile 2>$null }
        Pop-Location
    }
}

if (-not (Test-Path (Join-Path $out "ReBuzz.exe"))) { throw "No build found in $out" }

# Mirror build output into dist (robocopy exit codes below 8 mean success).
robocopy $out $dist /MIR /NFL /NDL /NJH /NJS /NP /XF BUILD-INFO.txt | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying to dist failed (robocopy exit $LASTEXITCODE)." }

$commit = (git -C $root log -1 --format="%h %s").Trim()
$dirty = if (git -C $root status --porcelain --untracked-files=no) { " (plus uncommitted changes)" } else { "" }
@(
    "ReBuzz screen reader accessible build, x64 Release"
    "Built:  $((Get-Item (Join-Path $out 'ReBuzz.exe')).LastWriteTime.ToString('yyyy-MM-dd HH:mm'))"
    "Commit: $commit$dirty"
) | Set-Content -Encoding utf8 (Join-Path $dist "BUILD-INFO.txt")

Get-Content (Join-Path $dist "BUILD-INFO.txt")
"dist: $dist"

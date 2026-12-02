<#
.SYNOPSIS
  Audits every machine in ReBuzz's catalogue for screen reader accessibility, on a hidden desktop.

.DESCRIPTION
  Starts AuditRunner.ps1 on a separate, invisible desktop (it never touches your screen or keyboard), waits
  for it, then writes report.md from the results. For each machine the runner creates it, reads its
  Parameters pane, opens its window (Ctrl+W), reads what a screen reader would get from that window and Tabs
  through it, notes any dialogs or crashes, and deletes it.

  Output folder (default build\accessibility-audit): results.jsonl (one line per machine), catalogue.txt,
  runner.log and report.md. A full run takes roughly 30-60 minutes.

.EXAMPLE
  .\tools\accessibility-audit\Run-MachineAudit.ps1
.EXAMPLE
  .\tools\accessibility-audit\Run-MachineAudit.ps1 -Only "Jeskola*" -Limit 5
.EXAMPLE
  .\tools\accessibility-audit\Run-MachineAudit.ps1 -Resume      # carry on after an interrupted run
#>
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\..\bin\Release\x64\net10.0-windows10.0.26100.0\ReBuzz.exe'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\..\build\accessibility-audit'),
    [string]$Only = '*',
    [int]$Limit = 0,
    [switch]$Resume,
    [switch]$TraceTab,
    [string]$Probe = '',            # script run in each machine window after the audit (gets the window handle)
    [int]$TimeoutMinutes = 180
)
$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
Remove-Item (Join-Path $OutDir 'done.txt') -ErrorAction SilentlyContinue

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class HiddenDesktopLauncher {
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  public struct STARTUPINFO {
    public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
    public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
    public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
  }
  [StructLayout(LayoutKind.Sequential)]
  public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
  static extern IntPtr CreateDesktop(string name, IntPtr dev, IntPtr devmode, int flags, uint access, IntPtr sa);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
  static extern bool CreateProcess(string app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  static IntPtr desktop = IntPtr.Zero;
  public static int Start(string desktopName, string cmd) {
    if (desktop == IntPtr.Zero) desktop = CreateDesktop(desktopName, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
    if (desktop == IntPtr.Zero) throw new Exception("CreateDesktop failed: " + Marshal.GetLastWin32Error());
    var si = new STARTUPINFO(); si.cb = Marshal.SizeOf(si); si.lpDesktop = "WinSta0\\" + desktopName;
    PROCESS_INFORMATION pi;
    if (!CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, null, ref si, out pi))
      throw new Exception("CreateProcess failed: " + Marshal.GetLastWin32Error());
    CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
    return pi.dwProcessId;
  }
}
"@

$runner = Join-Path $PSScriptRoot 'AuditRunner.ps1'
$cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -Exe `"$Exe`" -OutDir `"$OutDir`" -Only `"$Only`" -Limit $Limit"
if ($Resume) { $cmd += ' -Resume' }
if ($TraceTab) { $cmd += ' -TraceTab' }
if ($Probe) { $cmd += " -Probe `"$((Resolve-Path $Probe).Path)`"" }
$runnerPid = [HiddenDesktopLauncher]::Start('ReBuzzAudit', $cmd)
Write-Host "Audit running on a hidden desktop (runner pid $runnerPid). Progress: $OutDir\runner.log"

$deadline = (Get-Date).AddMinutes($TimeoutMinutes)
while (-not (Test-Path (Join-Path $OutDir 'done.txt'))) {
    if ((Get-Date) -gt $deadline) { Write-Warning "Timed out; stopping the runner."; Stop-Process -Id $runnerPid -Force -ErrorAction SilentlyContinue; break }
    if (-not (Get-Process -Id $runnerPid -ErrorAction SilentlyContinue)) { Write-Warning "The runner exited early; see runner.log."; break }
    Start-Sleep 10
}

& (Join-Path $PSScriptRoot 'Write-AuditReport.ps1') -OutDir $OutDir

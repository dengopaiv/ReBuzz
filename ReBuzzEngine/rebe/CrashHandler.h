#pragma once

// Writes a crash dump and a short text report when a machine takes the engine down, then ends the process.
// Everything stays on this computer: the engine never hands a crash to Windows Error Reporting.
namespace CrashHandler
{
	// Call first thing in WinMain. The reports go to the folder in the environment variable REBUZZ_CRASH_DIR,
	// as "Engine <process id>.dmp" and ".txt". Without it the engine just ends with the exception code.
	void Install();

	// Call after loading or creating a machine: machine DLLs (and the C runtimes they bring along) install
	// handlers of their own.
	void Refresh();
}

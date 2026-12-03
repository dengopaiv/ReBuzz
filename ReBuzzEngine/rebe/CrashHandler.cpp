#include "stdafx.h"
#include "CrashHandler.h"
#include <dbghelp.h>
#include <stdio.h>
#include <signal.h>

// Runs in a process that has just gone wrong, so: no heap, no CRT file functions, and nothing that takes the
// loader lock (the crash may have happened inside a DllMain). The work is done on a thread made beforehand,
// because the crashed thread may be out of stack.

namespace
{
	typedef BOOL (WINAPI *MiniDumpWriteDumpFunc)(HANDLE, DWORD, HANDLE, MINIDUMP_TYPE,
		PMINIDUMP_EXCEPTION_INFORMATION, PMINIDUMP_USER_STREAM_INFORMATION, PMINIDUMP_CALLBACK_INFORMATION);
	typedef DWORD (WINAPI *GetMappedFileNameFunc)(HANDLE, LPVOID, LPWSTR, DWORD);

	MiniDumpWriteDumpFunc writeDump = NULL;
	GetMappedFileNameFunc getMappedFileName = NULL;

	const DWORD AbortCode = 0x40000015;             // STATUS_FATAL_APP_EXIT
	const DWORD InvalidParameterCode = 0xC0000417;  // STATUS_INVALID_CRUNTIME_PARAMETER
	const DWORD PureCallCode = 0xC0000025;          // STATUS_NONCONTINUABLE_EXCEPTION
	const int SigAbrt = 22;                         // the same in every Microsoft C runtime

	wchar_t dumpPath[MAX_PATH + 40];
	wchar_t textPath[MAX_PATH + 40];
	bool enabled = false;

	HANDLE startEvent = NULL;
	HANDLE doneEvent = NULL;
	DWORD dumpThreadId = 0;
	volatile LONG handling = 0;

	EXCEPTION_POINTERS *crashInfo = NULL;
	DWORD crashThreadId = 0;
	char const *crashReason = NULL;

	CONTEXT abortContext;
	EXCEPTION_RECORD abortRecord;
	EXCEPTION_POINTERS abortPointers = { &abortRecord, &abortContext };

	char line[1024];

	void WriteLine(HANDLE file, char const *fmt, ...)
	{
		va_list ap;
		va_start(ap, fmt);
		int n = _vsnprintf_s(line, sizeof(line), _TRUNCATE, fmt, ap);
		va_end(ap);
		if (n < 0) n = (int)strlen(line);
		DWORD written;
		::WriteFile(file, line, n, &written, NULL);
		::WriteFile(file, "\r\n", 2, &written, NULL);
	}

	// "rout909.dll+0x1234". Asks the memory manager instead of the loader.
	void DescribeAddress(void const *address, char *out, int size)
	{
		MEMORY_BASIC_INFORMATION mbi;
		if (::VirtualQuery(address, &mbi, sizeof(mbi)) == sizeof(mbi) && mbi.Type == MEM_IMAGE && getMappedFileName != NULL)
		{
			static wchar_t path[MAX_PATH * 2];
			DWORD n = getMappedFileName(::GetCurrentProcess(), mbi.AllocationBase, path, MAX_PATH * 2 - 1);
			if (n > 0)
			{
				path[n] = 0;
				wchar_t *name = wcsrchr(path, L'\\');
				name = name != NULL ? name + 1 : path;
				static char utf8[MAX_PATH * 3];
				if (::WideCharToMultiByte(CP_UTF8, 0, name, -1, utf8, sizeof(utf8), NULL, NULL) > 0)
				{
					_snprintf_s(out, size, _TRUNCATE, "%s+0x%IX", utf8, (UINT_PTR)address - (UINT_PTR)mbi.AllocationBase);
					return;
				}
			}
		}
		_snprintf_s(out, size, _TRUNCATE, "0x%p (not in any DLL)", address);
	}

	void WriteFrame(HANDLE file, int index, void const *address)
	{
		char where[MAX_PATH * 3 + 40];
		DescribeAddress(address, where, sizeof(where));
		WriteLine(file, "Frame %d: %s", index, where);
	}

	void WriteStack(HANDLE file, CONTEXT const *context)
	{
		const int MaxFrames = 32;
		__try
		{
#ifdef _WIN64
			static CONTEXT c;
			c = *context;
			for (int i = 0; i < MaxFrames && c.Rip != 0; i++)
			{
				WriteFrame(file, i, (void *)c.Rip);
				DWORD64 base = 0;
				PRUNTIME_FUNCTION f = ::RtlLookupFunctionEntry(c.Rip, &base, NULL);
				if (f == NULL)
				{
					// A leaf function, or a jump to nowhere: the return address is on top of the stack.
					c.Rip = *(DWORD64 *)c.Rsp;
					c.Rsp += 8;
				}
				else
				{
					void *handlerData;
					DWORD64 frame;
					::RtlVirtualUnwind(UNW_FLAG_NHANDLER, base, c.Rip, f, &c, &handlerData, &frame, NULL);
				}
			}
#else
			WriteFrame(file, 0, (void *)context->Eip);
			DWORD *ebp = (DWORD *)context->Ebp;
			for (int i = 1; i < MaxFrames && ebp != NULL; i++)
			{
				DWORD next = ebp[0];
				DWORD ret = ebp[1];
				if (ret == 0) break;
				WriteFrame(file, i, (void *)ret);
				if (next <= (DWORD)ebp) break;
				ebp = (DWORD *)next;
			}
#endif
		}
		__except (EXCEPTION_EXECUTE_HANDLER)
		{
		}
	}

	void WriteReport()
	{
		HANDLE file = ::CreateFileW(textPath, GENERIC_WRITE, FILE_SHARE_READ, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
		if (file != INVALID_HANDLE_VALUE)
		{
			EXCEPTION_RECORD const *r = crashInfo->ExceptionRecord;
			char where[MAX_PATH * 3 + 40];
			DescribeAddress(r->ExceptionAddress, where, sizeof(where));

			WriteLine(file, "Code: 0x%08X", r->ExceptionCode);
			if (crashReason != NULL)
				WriteLine(file, "Reason: %s", crashReason);
			WriteLine(file, "Where: %s", where);
			if (r->ExceptionCode == EXCEPTION_ACCESS_VIOLATION && r->NumberParameters >= 2)
			{
				ULONG_PTR kind = r->ExceptionInformation[0];
				WriteLine(file, "Access: tried to %s address 0x%p", kind == 0 ? "read" : kind == 1 ? "write" : "run code at",
					(void *)r->ExceptionInformation[1]);
			}
			WriteLine(file, "Thread: %u", crashThreadId);
			WriteStack(file, crashInfo->ContextRecord);
			::CloseHandle(file);
		}

		if (writeDump == NULL)
			return;

		file = ::CreateFileW(dumpPath, GENERIC_WRITE, FILE_SHARE_READ, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
		if (file == INVALID_HANDLE_VALUE)
			return;

		MINIDUMP_EXCEPTION_INFORMATION info = { crashThreadId, crashInfo, FALSE };
		BOOL ok = writeDump(::GetCurrentProcess(), ::GetCurrentProcessId(), file,
			(MINIDUMP_TYPE)(MiniDumpWithIndirectlyReferencedMemory | MiniDumpWithThreadInfo | MiniDumpWithUnloadedModules),
			&info, NULL, NULL);
		::CloseHandle(file);
		if (!ok)
			::DeleteFileW(dumpPath);
	}

	DWORD WINAPI DumpThread(void *)
	{
		::WaitForSingleObject(startEvent, INFINITE);
		__try
		{
			WriteReport();
		}
		__except (EXCEPTION_EXECUTE_HANDLER)
		{
		}
		::SetEvent(doneEvent);
		return 0;
	}

	void Crash(EXCEPTION_POINTERS *info, char const *reason)
	{
		DWORD code = info->ExceptionRecord->ExceptionCode;

		if (::InterlockedExchange(&handling, 1) != 0)
		{
			// Another thread crashed first (its report is being written), or writing the report crashed.
			if (::GetCurrentThreadId() == dumpThreadId)
				::TerminateProcess(::GetCurrentProcess(), code);
			::Sleep(INFINITE);
		}

		if (enabled)
		{
			crashInfo = info;
			crashThreadId = ::GetCurrentThreadId();
			crashReason = reason;
			::SetEvent(startEvent);
			::WaitForSingleObject(doneEvent, 10000);
		}

		::TerminateProcess(::GetCurrentProcess(), code);
	}

	LONG WINAPI OnUnhandledException(EXCEPTION_POINTERS *info)
	{
		Crash(info, NULL);
		return EXCEPTION_EXECUTE_HANDLER;
	}

	void CrashHere(DWORD code, char const *reason, void *address)
	{
		::RtlCaptureContext(&abortContext);
		abortRecord.ExceptionCode = code;
		abortRecord.ExceptionAddress = address;
		Crash(&abortPointers, reason);
	}

	void __cdecl OnAbort(int)
	{
		CrashHere(AbortCode, "the machine called abort()", _ReturnAddress());
	}

	void __cdecl OnInvalidParameter(wchar_t const *, wchar_t const *, wchar_t const *, unsigned int, uintptr_t)
	{
		CrashHere(InvalidParameterCode, "invalid parameter passed to a C runtime function", _ReturnAddress());
	}

	void __cdecl OnPureCall()
	{
		CrashHere(PureCallCode, "pure virtual function call", _ReturnAddress());
	}

	// Machines bring their own C runtimes, each with its own abort(). A machine that has the runtime built
	// into its DLL can't be reached this way; then the exit code is all there is.
	void HookRuntime(HMODULE h)
	{
		typedef void (__cdecl *SignalHandler)(int);
		typedef SignalHandler (__cdecl *SignalFunc)(int, SignalHandler);
		typedef int (__cdecl *SetErrorModeFunc)(int);

		SignalFunc sig = (SignalFunc)::GetProcAddress(h, "signal");
		if (sig != NULL)
			sig(SigAbrt, &OnAbort);

		// Old runtimes show a message box before they raise SIGABRT. Nobody could answer it.
		SetErrorModeFunc mode = (SetErrorModeFunc)::GetProcAddress(h, "_set_error_mode");
		if (mode != NULL)
			mode(_OUT_TO_STDERR);
	}
}

void CrashHandler::Install()
{
	static const wchar_t *libraries[] = { L"dbghelp.dll", L"dbgcore.dll" };
	for (int i = 0; i < 2; i++)
	{
		HMODULE h = ::LoadLibraryExW(libraries[i], NULL, LOAD_LIBRARY_SEARCH_SYSTEM32);
		if (h != NULL && writeDump == NULL)
			writeDump = (MiniDumpWriteDumpFunc)::GetProcAddress(h, "MiniDumpWriteDump");
	}
	getMappedFileName = (GetMappedFileNameFunc)::GetProcAddress(::GetModuleHandleW(L"kernel32.dll"), "K32GetMappedFileNameW");

	wchar_t folder[MAX_PATH];
	DWORD n = ::GetEnvironmentVariableW(L"REBUZZ_CRASH_DIR", folder, MAX_PATH);
	if (n > 0 && n < MAX_PATH)
	{
		swprintf_s(dumpPath, L"%s\\Engine %u.dmp", folder, ::GetCurrentProcessId());
		swprintf_s(textPath, L"%s\\Engine %u.txt", folder, ::GetCurrentProcessId());
		startEvent = ::CreateEvent(NULL, TRUE, FALSE, NULL);
		doneEvent = ::CreateEvent(NULL, TRUE, FALSE, NULL);
		HANDLE thread = ::CreateThread(NULL, 0, &DumpThread, NULL, 0, &dumpThreadId);
		if (thread != NULL)
		{
			::CloseHandle(thread);
			enabled = true;
		}
	}

	Refresh();
}

void CrashHandler::Refresh()
{
	// No "can't find auxbus.dll" boxes and no Windows Error Reporting.
	::SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);

	::SetUnhandledExceptionFilter(&OnUnhandledException);

	// Room for the handler after a stack overflow.
	ULONG guarantee = 32 * 1024;
	::SetThreadStackGuarantee(&guarantee);

	_set_invalid_parameter_handler(&OnInvalidParameter);
	_set_purecall_handler(&OnPureCall);

	static const wchar_t *runtimes[] = {
		L"ucrtbase.dll", L"msvcrt.dll", L"msvcr120.dll", L"msvcr110.dll", L"msvcr100.dll", L"msvcr90.dll",
		L"msvcr80.dll", L"msvcr71.dll", L"msvcr70.dll", L"msvcrt40.dll", L"msvcrt20.dll", L"crtdll.dll" };
	for (int i = 0; i < _countof(runtimes); i++)
	{
		HMODULE h = ::GetModuleHandleW(runtimes[i]);
		if (h != NULL)
			HookRuntime(h);
	}
}

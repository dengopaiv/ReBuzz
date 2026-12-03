namespace ReBuzz.Diagnostics
{
    /// <summary>Process exit codes and exception codes in words.</summary>
    internal static class ExitCodes
    {
        public static string Describe(int exitCode)
        {
            var words = Words(exitCode);
            return words != null ? $"{words} (0x{(uint)exitCode:X8})" : $"exit code {exitCode} (0x{(uint)exitCode:X8})";
        }

        public static string Words(int exitCode)
        {
            switch ((uint)exitCode)
            {
                case 0: return "it closed itself";
                case 3: return "the machine called abort()";
                case 0xFFFFFFFF: return "it was ended from outside";
                case 0x40000015: return "the machine called abort()";
                case 0x80000003: return "breakpoint";
                case 0x80000004: return "single step";
                case 0xC0000005: return "access violation";
                case 0xC0000006: return "disk or network read error";
                case 0xC000001D: return "illegal instruction";
                case 0xC0000025: return "pure virtual function call or noncontinuable exception";
                case 0xC000008C: return "array bounds exceeded";
                case 0xC000008D: return "floating point denormal operand";
                case 0xC000008E: return "floating point division by zero";
                case 0xC000008F: return "floating point inexact result";
                case 0xC0000090: return "floating point invalid operation";
                case 0xC0000091: return "floating point overflow";
                case 0xC0000092: return "floating point stack check";
                case 0xC0000093: return "floating point underflow";
                case 0xC0000094: return "division by zero";
                case 0xC0000095: return "integer overflow";
                case 0xC0000096: return "privileged instruction";
                case 0xC00000FD: return "stack overflow";
                case 0xC0000135: return "a needed DLL is missing";
                case 0xC0000139: return "a needed function is missing from a DLL";
                case 0xC0000142: return "a DLL failed to start";
                case 0xC0000374: return "heap corruption";
                case 0xC0000409: return "fail-fast: abort() or a corrupted stack";
                case 0xC0000417: return "invalid parameter in a C runtime function";
                case 0xC0000420: return "assertion failure";
                case 0xC06D007E: return "a delay-loaded DLL is missing";
                case 0xC06D007F: return "a delay-loaded function is missing";
                case 0xE06D7363: return "uncaught C++ exception";
                case 0xE0434352: return "uncaught .NET exception";
                case 0x0EEDFADE: return "uncaught Delphi exception";
                default: return null;
            }
        }
    }
}

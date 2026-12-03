using BuzzGUI.Common.Accessibility;
using ReBuzz.Core;
using ReBuzz.NativeMachine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ReBuzz.Diagnostics
{
    /// <summary>A machine did not answer in time.</summary>
    internal sealed class EngineHangException(string message) : Exception(message);

    /// <summary>
    /// Records what went wrong: one "Crash ....txt" file per crash in the log folder, a line in the session log
    /// and a spoken message.
    /// </summary>
    internal static class CrashLog
    {
        /// <summary>In the session log when ReBuzz itself, not a machine, had an unhandled error.</summary>
        internal const string ReBuzzCrashMark = "CRASH in ReBuzz";

        static readonly Lock sync = new();

        // Machines already reported, so that one crash is not told several times (a crash usually shows up as a
        // dead process and as one failed message per channel).
        sealed class Reported { public bool Crash; public bool Pending; }
        static readonly ConditionalWeakTable<MachineCore, Reported> reported = new();

        /// <summary>Raised with the spoken text of every crash.</summary>
        internal static event Action<string> Spoken;

        // ------------------------------------------------------------------ machines

        /// <summary>The engine process has ended without being asked to.</summary>
        public static void EngineExited(NativeMachineHost host, int exitCode, IReadOnlyList<MachineCore> machines)
        {
            try
            {
                foreach (var m in machines)
                {
                    lock (sync)
                        reported.GetOrCreateValue(m).Crash = true;
                }

                var names = machines.Select(m => MachineName(m, host)).Distinct().ToList();
                if (names.Count == 0)
                    names.Add(host.CurrentLibrary != null ? Path.GetFileNameWithoutExtension(host.CurrentLibrary) : "Machine engine");
                var subject = string.Join(", ", names);

                var (report, dumpPath) = TakeEngineReport(host);

                var details = new List<string>();
                if (machines.Count == 0 && host.CurrentLibrary != null)
                    details.Add("DLL: " + host.CurrentLibrary);
                foreach (var m in machines)
                    details.AddRange(MachineDetails(m, host));
                details.Add($"Engine: {(host.Host64 ? "64" : "32")}-bit, process {host.ProcessId}, {ExitCodes.Describe(exitCode)}");
                details.AddRange(report.Length > 0 ? report : [NoReport]);
                details.AddRange(host.DescribeMessages());

                Record(DateTime.Now, subject, $"{subject} crashed: {ExitCodes.Words(exitCode) ?? ExitCodes.Describe(exitCode)}",
                    details, dumpPath, SessionLog.RecentLines());
                Speak($"{subject} crashed");
            }
            catch (Exception e)
            {
                SessionLog.Error("Could not record a crash: " + e);
            }
        }

        /// <summary>A message to the machine failed.</summary>
        public static void MachineFailed(MachineCore machine, NativeMessage channel, Exception error)
        {
            try
            {
                var host = channel.NativeHost;
                var name = MachineName(machine, host);
                var last = channel.DescribeLastMessage();

                SessionLog.Error($"{name}: {error.GetType().Name}: {error.Message} ({last})");

                // The scan makes its own records.
                if (host.IsScanHost)
                    return;

                lock (sync)
                {
                    var r = reported.GetOrCreateValue(machine);
                    if (r.Crash || r.Pending)
                        return;
                    r.Pending = true;
                }

                // The engine may be busy writing its crash report, in which case EngineExited tells the story better.
                bool hang = error is EngineHangException;
                var recent = SessionLog.RecentLines();
                Task.Delay(hang ? 2500 : 500).ContinueWith(_ => RecordMachineFailure(machine, host, name, last, error, hang, recent));
            }
            catch (Exception e)
            {
                SessionLog.Error("Could not record a crash: " + e);
            }
        }

        static void RecordMachineFailure(MachineCore machine, NativeMachineHost host, string name, string lastMessage,
            Exception error, bool hang, string[] recent)
        {
            try
            {
                lock (sync)
                {
                    var r = reported.GetOrCreateValue(machine);
                    r.Pending = false;
                    if (r.Crash)
                        return;
                    r.Crash = true;
                }

                var details = MachineDetails(machine, host).ToList();
                details.Add($"Engine: {(host.Host64 ? "64" : "32")}-bit, process {host.ProcessId}");
                details.Add(lastMessage);
                details.Add(hang ? "ReBuzz has stopped using the machine. Its engine may still be running." : error.ToString());

                Record(DateTime.Now, name, hang ? $"{name} stopped responding" : $"{name} failed: {error.Message}", details, null, recent);
                Speak(hang ? $"{name} stopped responding" : $"{name} crashed");
            }
            catch (Exception e)
            {
                SessionLog.Error("Could not record a crash: " + e);
            }
        }

        static readonly HashSet<string> managedFaults = new();

        /// <summary>A .NET machine threw an exception while making sound. ReBuzz carries on, so it is told once.</summary>
        public static void ManagedMachineFault(string name, Exception error)
        {
            name ??= "A machine";
            var key = name + error.GetType().FullName + error.StackTrace?.Split('\n').FirstOrDefault();
            lock (sync)
            {
                if (managedFaults.Count > 200 || !managedFaults.Add(key))
                    return;
            }

            // Called on the audio thread.
            var recent = SessionLog.RecentLines();
            Task.Run(() =>
            {
                Record(DateTime.Now, name, $"{name} error: {error.GetType().Name}: {error.Message}",
                    ["The machine threw an exception while making sound. ReBuzz went on without it for a moment.", error.ToString()], null, recent);
                Speak($"{name} error");
            });
        }

        // ------------------------------------------------------------------ scan

        /// <summary>A DLL crashed or hung the engine while ReBuzz looked for machines.</summary>
        public static void ScanFailed(string path, bool is64, string why, NativeMachineHost host)
        {
            try
            {
                var (report, dumpPath) = TakeEngineReport(host);
                var details = new List<string> { "DLL: " + path, $"Engine: {(is64 ? "64" : "32")}-bit, process {host.ProcessId}" };
                details.AddRange(report.Length > 0 ? report : [NoReport]);
                details.AddRange(host.DescribeMessages());
                details.Add("The DLL is skipped from now on, until it changes or you choose Rescan machines.");
                var name = Path.GetFileName(path);
                Record(DateTime.Now, "scan " + name, $"{name} could not be scanned: {why}", details, dumpPath, SessionLog.RecentLines());
            }
            catch (Exception e)
            {
                SessionLog.Error("Could not record a crash: " + e);
            }
        }

        // ------------------------------------------------------------------ ReBuzz itself

        public static void ReBuzzFailed(Exception error, string where)
        {
            SessionLog.Write("FTL", $"{ReBuzzCrashMark}: {where}");
            Record(DateTime.Now, "ReBuzz", $"ReBuzz error: {error.GetType().Name}: {error.Message}",
                [where, FullText(error)], null, SessionLog.RecentLines());
        }

        internal static void RecordUnfinishedSession(DateTime time, string logName, IEnumerable<string> lastLines)
        {
            Record(time, "ReBuzz", "ReBuzz ended without closing",
                ["It crashed without leaving a record, or it was ended from outside, or the computer went off.", "Log: " + logName],
                null, lastLines.ToArray());
        }

        static string FullText(Exception ex)
        {
            var sb = new StringBuilder();
            for (; ex != null; ex = ex.InnerException)
                sb.AppendLine($"{ex.GetType().FullName}: {ex.Message}").AppendLine(ex.StackTrace).AppendLine();
            return sb.ToString();
        }

        // ------------------------------------------------------------------ writing

        static void Record(DateTime time, string subject, string title, IEnumerable<string> details, string dumpPath, string[] logLines)
        {
            try
            {
                SessionLog.Write("FTL", "CRASH: " + title);

                var folder = SessionLog.Folder;
                if (folder == null)
                    return;

                var safe = string.Concat(subject.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                if (safe.Length > 60)
                    safe = safe.Substring(0, 60);
                var name = $"Crash {time:yyyy-MM-dd HH.mm.ss} {safe}".TrimEnd(' ', '.');

                lock (sync)
                {
                    var path = Path.Combine(folder, name + ".txt");
                    for (int i = 2; File.Exists(path); i++)
                        path = Path.Combine(folder, $"{name} ({i}).txt");

                    if (dumpPath != null)
                    {
                        var target = path.Substring(0, path.Length - 4) + ".dmp";
                        try
                        {
                            File.Move(dumpPath, target);
                            dumpPath = target;
                        }
                        catch (Exception)
                        {
                        }
                    }

                    var sb = new StringBuilder();
                    sb.AppendLine(title);
                    sb.AppendLine($"Time: {time:yyyy-MM-dd HH:mm:ss}");
                    foreach (var d in details)
                        sb.AppendLine(d);
                    if (dumpPath != null)
                        sb.AppendLine("Dump: " + dumpPath);
                    sb.AppendLine();
                    sb.AppendLine("Last log lines:");
                    foreach (var l in logLines)
                        sb.AppendLine(l);
                    File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                    // "Last crash" goes by this; an unfinished session is found later than it happened.
                    File.SetLastWriteTime(path, time);
                }
            }
            catch (Exception e)
            {
                SessionLog.Error("Could not write a crash record: " + e);
            }
        }

        /// <summary>The text of the latest crash record (of this or an earlier session), or null.</summary>
        public static string LastCrashText()
        {
            try
            {
                var folder = SessionLog.Folder ?? SessionLog.DefaultFolder;
                if (!Directory.Exists(folder))
                    return null;
                var file = new DirectoryInfo(folder).GetFiles("Crash *.txt").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                return file == null ? null : File.ReadAllText(file.FullName);
            }
            catch (Exception)
            {
                return null;
            }
        }

        const string NoReport = "The engine could not write a report about this.";

        public static void DiscardEngineReport(NativeMachineHost host)
        {
            var (_, dumpPath) = TakeEngineReport(host);
            try
            {
                if (dumpPath != null)
                    File.Delete(dumpPath);
            }
            catch (Exception)
            {
            }
        }

        // What the engine wrote about its own crash. The dump keeps its name until Record gives it a better one.
        static (string[] Lines, string DumpPath) TakeEngineReport(NativeMachineHost host)
        {
            var folder = host.CrashFolder;
            if (folder == null)
                return (Array.Empty<string>(), null);

            var text = Path.Combine(folder, $"Engine {host.ProcessId}.txt");
            var dump = Path.Combine(folder, $"Engine {host.ProcessId}.dmp");
            var lines = Array.Empty<string>();
            try
            {
                if (File.Exists(text))
                {
                    lines = File.ReadAllLines(text);
                    File.Delete(text);
                }
            }
            catch (Exception)
            {
            }
            return (lines, File.Exists(dump) ? dump : null);
        }

        static string MachineName(MachineCore m, NativeMachineHost host)
        {
            if (!string.IsNullOrEmpty(m?.Name))
                return m.Name;
            if (!string.IsNullOrEmpty(m?.DLL?.Name))
                return m.DLL.Name;
            return host?.CurrentLibrary != null ? Path.GetFileNameWithoutExtension(host.CurrentLibrary) : "Machine";
        }

        static IEnumerable<string> MachineDetails(MachineCore m, NativeMachineHost host)
        {
            yield return $"Machine: {MachineName(m, host)}" + (string.IsNullOrEmpty(m.DLL?.Name) ? "" : $" ({m.DLL.Name})");
            var path = m.DLL?.Path ?? host?.CurrentLibrary;
            if (!string.IsNullOrEmpty(path))
                yield return "DLL: " + path;
        }

        static void Speak(string text)
        {
            Spoken?.Invoke(text);
            // Queued after anything else ReBuzz is saying.
            ScreenReader.Announce(text, false);
        }

        // ------------------------------------------------------------------ Windows Error Reporting

        [DllImport("wer.dll", CharSet = CharSet.Unicode)]
        static extern int WerAddExcludedApplication(string exeName, [MarshalAs(UnmanagedType.Bool)] bool allUsers);

        /// <summary>
        /// Takes ReBuzz and its engines out of Windows Error Reporting for this user, so that Windows doesn't
        /// send their crashes to Microsoft.
        /// </summary>
        public static void ExcludeFromErrorReporting()
        {
            foreach (var exe in new[] { "ReBuzz.exe", "ReBuzzEngine32.exe", "ReBuzzEngine64.exe" })
            {
                try
                {
                    int hr = WerAddExcludedApplication(exe, false);
                    if (hr < 0)
                        SessionLog.Warning($"{exe} could not be taken out of Windows Error Reporting: 0x{hr:X8}");
                }
                catch (Exception e)
                {
                    SessionLog.Warning($"{exe} could not be taken out of Windows Error Reporting: {e.Message}");
                }
            }
        }
    }
}

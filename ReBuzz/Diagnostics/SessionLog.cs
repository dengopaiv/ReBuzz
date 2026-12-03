using Serilog;
using Serilog.Core;
using Serilog.Events;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ReBuzz.Diagnostics
{
    /// <summary>
    /// The log file of this session, in %APPDATA%\ReBuzz\Logs. Every line reaches Windows at once, so the log
    /// is complete up to the moment of a crash. Nothing is ever sent anywhere.
    /// Until Start is called (as in the unit tests) nothing is written.
    /// </summary>
    internal static class SessionLog
    {
        const int LogsToKeep = 10;
        const int CrashFilesToKeep = 20;
        const int RecentLineCount = 60;
        const long MaxLogBytes = 20 * 1024 * 1024;
        const string EndMark = "Session ended";

        static readonly Lock sync = new();
        static readonly Queue<string> recent = new();
        static StreamWriter writer;
        static long written;

        /// <summary>The log folder, or null when no log is being kept.</summary>
        public static string Folder { get; private set; }

        public static string FilePath { get; private set; }

        public static bool IsStarted => Folder != null;

        public static string DefaultFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Core.ReBuzzCore.AppDataPath, "Logs");

        public static void Start(string folder, string about)
        {
            try
            {
                lock (sync)
                {
                    if (writer != null)
                        return;

                    Directory.CreateDirectory(folder);
                    var previous = LogFiles(folder).FirstOrDefault();

                    var name = $"ReBuzz {DateTime.Now:yyyy-MM-dd HH.mm.ss}";
                    var path = Path.Combine(folder, name + ".log");
                    for (int i = 2; File.Exists(path); i++)
                        path = Path.Combine(folder, $"{name} ({i}).log");

                    var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                    written = 0;
                    Folder = folder;
                    FilePath = path;

                    WriteLine("INF", $"{about}, process {Environment.ProcessId}, {DateTime.Now:yyyy-MM-dd}, {Environment.OSVersion.VersionString}");
                    ReportUnfinished(previous);
                    Prune(LogFiles(folder), LogsToKeep);
                    Prune(Files(folder, "Crash *.txt"), CrashFilesToKeep);
                    Prune(Files(folder, "Crash *.dmp"), CrashFilesToKeep);
                    // Left behind when ReBuzz and an engine went down together.
                    Prune(Files(folder, "Engine *.*"), CrashFilesToKeep);
                }
            }
            catch (Exception)
            {
                // Without a log ReBuzz works as before.
                writer = null;
                Folder = null;
            }
        }

        /// <summary>Marks the log as ended properly. Anything after this is not written.</summary>
        public static void Stop()
        {
            lock (sync)
            {
                if (writer == null)
                    return;
                WriteLine("END", EndMark);
                try { writer.Dispose(); } catch { }
                writer = null;
            }
        }

        // For tests: forgets the folder too.
        internal static void Reset()
        {
            lock (sync)
            {
                Stop();
                Folder = null;
                FilePath = null;
                recent.Clear();
            }
        }

        public static void Info(string text) => Write("INF", text);
        public static void Warning(string text) => Write("WRN", text);
        public static void Error(string text) => Write("ERR", text);

        public static void Write(string level, string text)
        {
            lock (sync)
                WriteLine(level, text);
        }

        /// <summary>The last lines written, for crash records.</summary>
        public static string[] RecentLines()
        {
            lock (sync)
                return recent.ToArray();
        }

        static void WriteLine(string level, string text)
        {
            if (writer == null || text == null)
                return;

            var line = $"{DateTime.Now:HH:mm:ss.fff} {level} {text.TrimEnd()}";
            recent.Enqueue(line);
            if (recent.Count > RecentLineCount)
                recent.Dequeue();

            // A machine that writes to the debug console all the time must not fill the disk.
            if (written > MaxLogBytes && level is "VRB" or "DBG" or "INF")
                return;
            if (written <= MaxLogBytes && written + line.Length > MaxLogBytes)
                line += Environment.NewLine + "The log is full. Only problems are written from here on.";
            written += line.Length + 2;

            try
            {
                writer.WriteLine(line);
            }
            catch (Exception)
            {
            }
        }

        static FileInfo[] Files(string folder, string pattern) =>
            new DirectoryInfo(folder).GetFiles(pattern).OrderByDescending(f => f.LastWriteTimeUtc).ToArray();

        static FileInfo[] LogFiles(string folder) =>
            new DirectoryInfo(folder).GetFiles("ReBuzz *.log").OrderByDescending(f => f.Name).ToArray();

        static void Prune(FileInfo[] newestFirst, int keep)
        {
            foreach (var f in newestFirst.Skip(keep))
            {
                try { f.Delete(); } catch { }   // another ReBuzz may be using it
            }
        }

        // The previous session has no end mark: ReBuzz itself crashed so hard that nothing could be recorded
        // (or it was killed, or the power went).
        static void ReportUnfinished(FileInfo previous)
        {
            try
            {
                if (previous == null)
                    return;

                string[] lines;
                using (var fs = new FileStream(previous.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(fs))
                    lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

                if (lines.Length == 0 || lines.Any(l => l.EndsWith(EndMark)))
                    return;

                var pid = Regex.Match(lines[0], @"process (\d+)");
                if (pid.Success && IsReBuzzRunning(int.Parse(pid.Groups[1].Value)))
                    return;

                var time = previous.LastWriteTime;
                File.AppendAllText(previous.FullName, $"(found unfinished at the next start) {EndMark}{Environment.NewLine}");
                previous.LastWriteTime = time;

                // Already explained by a crash record of ReBuzz itself.
                if (lines.Any(l => l.Contains(CrashLog.ReBuzzCrashMark)))
                    return;

                WriteLine("WRN", $"The previous session ({previous.Name}) did not end properly.");
                CrashLog.RecordUnfinishedSession(time, previous.Name, lines.TakeLast(RecentLineCount));
            }
            catch (Exception)
            {
            }
        }

        static bool IsReBuzzRunning(int pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                using var me = Process.GetCurrentProcess();
                return p.ProcessName == me.ProcessName;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Makes a Serilog logger write to the session log too, engine messages (Debug) included.</summary>
        public static LoggerConfiguration WithSessionLog(this LoggerConfiguration configuration) =>
            IsStarted ? configuration.MinimumLevel.Debug().WriteTo.Sink(new Sink()) : configuration;

        sealed class Sink : ILogEventSink
        {
            public void Emit(LogEvent e)
            {
                var text = e.RenderMessage();
                if (e.Exception != null)
                    text += Environment.NewLine + e.Exception;
                Write(e.Level switch
                {
                    LogEventLevel.Verbose => "VRB",
                    LogEventLevel.Debug => "DBG",
                    LogEventLevel.Warning => "WRN",
                    LogEventLevel.Error => "ERR",
                    LogEventLevel.Fatal => "FTL",
                    _ => "INF"
                }, text);
            }
        }
    }
}

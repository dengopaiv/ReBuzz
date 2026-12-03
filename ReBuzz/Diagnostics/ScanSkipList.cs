using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ReBuzz.Diagnostics
{
    /// <summary>
    /// DLLs that crashed or hung the engine (or ReBuzz itself) during a scan. They are left alone until the file
    /// changes or the user asks for a rescan. Kept as plain text, one DLL per line: path, size, time, reason.
    /// </summary>
    internal sealed class ScanSkipList
    {
        sealed record Entry(string Path, long Size, long Time, string Reason);

        readonly Dictionary<string, Entry> entries = new(StringComparer.OrdinalIgnoreCase);
        readonly string listPath;
        readonly string markPath;

        public ScanSkipList(string folder)
        {
            listPath = Path.Combine(folder, "ScanSkip.txt");
            markPath = Path.Combine(folder, "ScanNow.txt");
            Load();
            TakeMark();
        }

        void Load()
        {
            try
            {
                if (!File.Exists(listPath))
                    return;
                foreach (var line in File.ReadLines(listPath))
                {
                    var f = line.Split('\t');
                    if (f.Length >= 4 && long.TryParse(f[1], out var size) && long.TryParse(f[2], out var time))
                        entries[f[0]] = new Entry(f[0], size, time, f[3]);
                }
            }
            catch (Exception e)
            {
                SessionLog.Warning("The list of DLLs to skip could not be read: " + e.Message);
            }
        }

        void Save()
        {
            try
            {
                File.WriteAllLines(listPath, entries.Values.Select(e => $"{e.Path}\t{e.Size}\t{e.Time}\t{e.Reason}"), Encoding.UTF8);
            }
            catch (Exception e)
            {
                SessionLog.Warning("The list of DLLs to skip could not be saved: " + e.Message);
            }
        }

        /// <summary>Why the DLL is skipped, or null.</summary>
        public string Reason(FileInfo file) =>
            entries.TryGetValue(file.FullName, out var e) && e.Size == file.Length && e.Time == file.LastWriteTimeUtc.Ticks ? e.Reason : null;

        public void Add(FileInfo file, string reason)
        {
            entries[file.FullName] = new Entry(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks,
                reason.Replace('\t', ' ').Replace("\r", "").Replace('\n', ' '));
            Save();
        }

        public void Clear()
        {
            if (entries.Count == 0)
                return;
            entries.Clear();
            Save();
        }

        // .NET machines are loaded into ReBuzz itself, so a bad one takes ReBuzz with it. What is being loaded
        // is written down first, and found at the next scan.

        public void Mark(FileInfo file)
        {
            try { File.WriteAllText(markPath, file.FullName); } catch { }
        }

        public void Unmark()
        {
            try { File.Delete(markPath); } catch { }
        }

        void TakeMark()
        {
            try
            {
                if (!File.Exists(markPath))
                    return;
                var file = new FileInfo(File.ReadAllText(markPath).Trim());
                Unmark();
                if (file.Exists)
                {
                    Add(file, "ReBuzz ended while loading it");
                    SessionLog.Warning($"Scan: ReBuzz ended last time while loading {file.FullName}. It is skipped from now on.");
                }
            }
            catch (Exception)
            {
            }
        }
    }
}

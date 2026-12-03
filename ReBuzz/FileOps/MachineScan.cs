using BuzzGUI.Common;
using BuzzGUI.Common.Settings;
using ReBuzz.Core;
using ReBuzz.Diagnostics;
using ReBuzz.NativeMachine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace ReBuzz.FileOps
{
    /// <summary>
    /// One scan of the machine folders. A DLL that crashes the engine or never answers is recorded and skipped
    /// the next time, and the scan carries on with a new engine.
    /// </summary>
    internal sealed class MachineScan : IDisposable
    {
        // Long enough for slow DLLs and for answering a message box, short enough to get through a bad collection.
        internal const int DefaultTimeout = 30000;

        // The DLLs stay loaded. A fresh engine now and then keeps a large collection from filling up the 2 GB
        // of the 32-bit one, and keeps the DLLs from disturbing each other.
        const int MachinesPerEngine = 40;

        readonly ReBuzzCore buzz;
        readonly string buzzPath;
        readonly IUiDispatcher dispatcher;
        readonly EngineSettings engineSettings;
        readonly ScanSkipList skipList;
        readonly int timeout;

        NativeMachineHost host32;
        NativeMachineHost host64;
        int loaded32;
        int loaded64;

        /// <summary>Names of the DLLs that crashed or hung during this scan.</summary>
        public List<string> Failed { get; } = new();

        /// <summary>Names of the DLLs left out because they crashed or hung during an earlier scan.</summary>
        public List<string> Skipped { get; } = new();

        public MachineScan(ReBuzzCore buzz, string buzzPath, IUiDispatcher dispatcher, EngineSettings engineSettings,
            ScanSkipList skipList, int timeout = DefaultTimeout)
        {
            this.buzz = buzz;
            this.buzzPath = buzzPath;
            this.dispatcher = dispatcher;
            this.engineSettings = engineSettings;
            this.skipList = skipList;
            this.timeout = timeout;
        }

        public List<XMLMachineDLL> ValidateAll(List<FileInfo> files)
        {
            var result = new List<XMLMachineDLL>();
            for (int i = 0; i < files.Count; i++)
            {
                var file = files[i];
                // Written before trying, so the log shows what was being loaded if everything stops here.
                buzz.DCWriteLine($"Scan {i + 1} of {files.Count}: {file.FullName}");
                try
                {
                    var dll = Validate(file);
                    if (dll != null)
                        result.Add(dll);
                }
                catch (Exception e)
                {
                    buzz.DCWriteLine($"Scan: {file.Name}: {e}", BuzzGUI.Interfaces.DCLogLevel.Error);
                }
            }
            return result;
        }

        public XMLMachineDLL Validate(FileInfo file)
        {
            var reason = skipList.Reason(file);
            if (reason != null)
            {
                buzz.DCWriteLine($"Scan: {file.Name} skipped: {reason}", BuzzGUI.Interfaces.DCLogLevel.Warning);
                Skipped.Add(file.Name);
                return null;
            }

            if (MachineDLLScanner.IsIgnored(buzz, file.Name))
                return null;

            if (file.Name.EndsWith("NET.dll"))
            {
                skipList.Mark(file);
                try
                {
                    return MachineDLLScanner.ValidateManaged(file.Name, file.FullName, dispatcher);
                }
                finally
                {
                    // Not reached when the DLL takes ReBuzz down.
                    skipList.Unmark();
                }
            }

            return ValidateNative(file, file.Name.EndsWith("x64.dll"));
        }

        XMLMachineDLL ValidateNative(FileInfo file, bool is64)
        {
            // Second round: in an engine of its own, when the engine that ended had other DLLs in it.
            while (true)
            {
                var host = GetHost(is64, out bool isFresh);
                if (host.IsHostMissing)
                    return null;

                XMLMachineDLL dll = null;
                bool timedOut = false;
                using (new Timer(_ => { timedOut = true; host.KillEngine(); }, null, timeout, Timeout.Infinite))
                {
                    try
                    {
                        dll = MachineDLLScanner.ValidateNative(buzz, file.Name, file.FullName, is64, host.UIMessage, buzzPath, dispatcher, engineSettings);
                    }
                    catch (Exception e) when (host.EngineEnded)
                    {
                        buzz.DCWriteLine($"Scan: {file.Name}: {e.Message}", BuzzGUI.Interfaces.DCLogLevel.Error);
                    }
                }

                if (!host.EngineEnded)
                    return dll;

                var why = timedOut ? $"no answer in {timeout / 1000} seconds"
                    : host.ExitCode == 0 ? "engine closed itself"
                    : "engine crashed, " + ExitCodes.Describe(host.ExitCode);
                DropHost(is64);

                if (isFresh)
                {
                    skipList.Add(file, why);
                    Failed.Add(file.Name);
                    CrashLog.ScanFailed(file.FullName, is64, why, host);
                    return null;
                }

                CrashLog.DiscardEngineReport(host);
                buzz.DCWriteLine($"Scan: {file.Name}: {why}. Trying again in a new engine.", BuzzGUI.Interfaces.DCLogLevel.Warning);
            }
        }

        NativeMachineHost GetHost(bool is64, out bool isFresh)
        {
            var host = is64 ? host64 : host32;
            if (host != null && !host.IsHostMissing && (host.EngineEnded || (is64 ? loaded64 : loaded32) >= MachinesPerEngine))
            {
                DropHost(is64);
                host = null;
            }

            if (host == null)
            {
                host = new NativeMachineHost(is64 ? "ScanDLLs64" : "ScanDLLs", buzzPath, dispatcher, engineSettings) { IsScanHost = true };
                host.InitHost(buzz, is64);
                if (is64)
                    host64 = host;
                else
                    host32 = host;
            }

            isFresh = (is64 ? loaded64++ : loaded32++) == 0;
            return host;
        }

        void DropHost(bool is64)
        {
            if (is64)
            {
                host64?.Dispose();
                host64 = null;
                loaded64 = 0;
            }
            else
            {
                host32?.Dispose();
                host32 = null;
                loaded32 = 0;
            }
        }

        public void Dispose()
        {
            DropHost(false);
            DropHost(true);
        }
    }
}

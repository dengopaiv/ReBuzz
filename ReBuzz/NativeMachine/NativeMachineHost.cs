using BuzzGUI.Common;
using BuzzGUI.Common.Settings;
using ReBuzz.Common;
using ReBuzz.Core;
using ReBuzz.Diagnostics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Threading;
using BuzzGUI.Interfaces;
using System.Runtime.InteropServices;

namespace ReBuzz.NativeMachine
{
    internal class NativeMachineHost : IDisposable
    {
        private readonly string sharedId;
        internal Process childProcess;
        private MemoryMappedFile mappedFile;
        private MemoryMappedViewAccessor accessor;
        private ChannelListener channelListenerAudio;
        private ChannelListener channelListenerMIDI;
        private ChannelListener channelListenerUI;
        private ChannelListener channelListenerHost;
        private readonly string buzzPath;
        private readonly IUiDispatcher dispatcher;
        private readonly EngineSettings engineSettings;

        public bool Host64 { get; private set; }
        public HostMessage HostMessage { get; private set; }
        public UIMessage UIMessage { get; private set; }
        public AudioMessage AudioMessage { get; private set; }
        public MidiMessage MidiMessage { get; private set; }

        public event EventHandler<EventArgs> Connected;

        public bool IsConnected { get; set; }

        /// <summary>True when the host executable (bin32\ReBuzzEngine32.exe or bin64\ReBuzzEngine64.exe) does not exist.</summary>
        public bool IsHostMissing { get; private set; }

        /// <summary>Used for finding machines. The scan handles a crash itself.</summary>
        public bool IsScanHost { get; init; }

        /// <summary>The DLL loaded last, for crash records.</summary>
        public string CurrentLibrary { get; set; }

        /// <summary>The machine that is being created in this host, which the machine manager doesn't know yet.</summary>
        public MachineCore CurrentMachine { get; set; }

        /// <summary>True when the engine process has ended without being asked to.</summary>
        public bool EngineEnded { get; private set; }
        public int ExitCode { get; private set; }
        public int ProcessId { get; private set; }

        /// <summary>Where the engine writes its crash report, or null.</summary>
        public string CrashFolder { get; private set; }

        int disposeStarted;

        public NativeMachineHost(
            string sharedId,
            string buzzPath,
            IUiDispatcher dispatcher,
            EngineSettings engineSettings)
        {
            this.sharedId = sharedId + DateTime.Now.Ticks;
            this.buzzPath = buzzPath;
            this.dispatcher = dispatcher;
            this.engineSettings = engineSettings;
        }

        static string HostPath(string buzzPath, bool host64) =>
            buzzPath + (host64 ? "\\bin64\\ReBuzzEngine64.exe" : "\\bin32\\ReBuzzEngine32.exe");

        public static bool HostExists(string buzzPath, bool host64) => System.IO.File.Exists(HostPath(buzzPath, host64));

        public void InitHost(ReBuzzCore buzz, bool host64)
        {
            if (IsConnected)
                return;

            Host64 = host64;
            string path = HostPath(buzzPath, host64);

            // A build without the 32-bit engine: leave the host unconnected (UIMessage stays null)
            // so callers can skip 32-bit machines instead of failing.
            if (!HostExists(buzzPath, host64))
            {
                IsHostMissing = true;
                buzz.DCWriteLine("Native machine host not found, " + (host64 ? "64" : "32") + "-bit machines are unavailable: " + path, DCLogLevel.Warning);
                return;
            }

            int mapSize = IPC.GetSharedPageSize();
            mappedFile = MemoryMappedFile.CreateNew(sharedId, mapSize);
            accessor = mappedFile.CreateViewAccessor();

            HostMessage = new HostMessage(ChannelType.HostChannel, accessor, this, engineSettings);
            UIMessage = new UIMessage(ChannelType.UIChannel, accessor, this, dispatcher, engineSettings);
            AudioMessage = new AudioMessage(ChannelType.AudioChannel, accessor, this, engineSettings);
            MidiMessage = new MidiMessage(ChannelType.MidiChannel, accessor, this, engineSettings);

            // Host messages. Only this one listens to incoming messages from native machine.
            channelListenerHost = new ChannelListener(ChannelType.HostChannel,
                ThreadPriority.Normal, "Host" + sharedId, HostMessage, buzz);
            HostMessage.ChannelListener = channelListenerHost;
            channelListenerHost.Start();

            channelListenerMIDI = new ChannelListener(ChannelType.MidiChannel,
                ThreadPriority.Normal, "MIDI" + sharedId, null, buzz);
            MidiMessage.ChannelListener = channelListenerMIDI;

            // Audio messages
            channelListenerAudio = new ChannelListener(ChannelType.AudioChannel,
                ThreadPriority.Normal, "Audio" + sharedId, AudioMessage, buzz);
            AudioMessage.ChannelListener = channelListenerAudio;

            // UI Messages
            channelListenerUI = new ChannelListener(ChannelType.UIChannel,
                ThreadPriority.Normal, "UI" + sharedId, UIMessage, buzz);
            UIMessage.ChannelListener = channelListenerUI;

            ProcessStartInfo processInfo = new ProcessStartInfo(path, sharedId);

            CrashFolder = SessionLog.Folder;
            if (CrashFolder != null)
                processInfo.Environment["REBUZZ_CRASH_DIR"] = CrashFolder;

            childProcess = Process.Start(processInfo);
            ProcessId = childProcess.Id;
            childProcess.PriorityClass = ProcessAndThreadProfile.ProcessPriorityClassNativeHostProcess;
            childProcess.EnableRaisingEvents = true;

            childProcess.WaitForInputIdle(); // Wait for the process to be ready for input
            IsConnected = true;

            childProcess.Exited += (sender, e) => OnEngineExited(buzz);

            // Track child processes and close them is main app crashes/closes
            ChildProcessTracker.AddProcess(childProcess);

            UIMessage.SendMessageBuzzInitSync(buzz.MainWindowHandle, host64);
            UIMessage.UIDSPInitSync(ReBuzzCore.masterInfo.SamplesPerSec);
        }

        void OnEngineExited(ReBuzzCore buzz)
        {
            int exitCode;
            try
            {
                // Ended by Dispose?
                if (Volatile.Read(ref disposeStarted) != 0)
                    return;
                exitCode = childProcess.ExitCode;
            }
            catch (InvalidOperationException)
            {
                return;
            }

            // Before anyone waiting for an answer is let go.
            ExitCode = exitCode;
            EngineEnded = true;

            if (IsScanHost)
            {
                Dispose();
                return;
            }

            List<MachineCore> machines;
            var manager = buzz.MachineManager;
            if (manager != null && manager.IsSingleProcessMode)
            {
                machines = buzz.Song.Machines.OfType<MachineCore>().Where(m => !m.DLL.IsManaged).ToList();
            }
            else
            {
                machines = manager?.NativeMachines.ToArray().Where(nm => nm.Value == this).Select(nm => nm.Key).ToList() ?? new List<MachineCore>();
            }

            var crashed = machines.ToList();
            if (CurrentMachine != null && !crashed.Contains(CurrentMachine))
                crashed.Add(CurrentMachine);
            CrashLog.EngineExited(this, exitCode, crashed);

            foreach (var machine in machines)
            {
                machine.MachineDLL.IsCrashed = true;
                machine.Ready = false;
            }

            Dispose();
        }

        /// <summary>Ends an engine that doesn't answer. What was waiting for it is let go.</summary>
        public void KillEngine()
        {
            try
            {
                childProcess.Kill();
            }
            catch (Exception)
            {
                // Already gone.
            }
        }

        /// <summary>What ReBuzz was asking the engine, and what it has been told, on each channel.</summary>
        public IEnumerable<string> DescribeMessages() =>
            new NativeMessage[] { UIMessage, AudioMessage, MidiMessage, HostMessage }
                .Where(m => m != null && m.HasMessages)
                .Select(m => m.DescribeLastMessage());

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposeStarted, 1) != 0)
                return;

            if (IsConnected)
            {
                channelListenerUI.StopAndJoin();
                channelListenerMIDI.StopAndJoin();
                channelListenerAudio.StopAndJoin();
                channelListenerHost.StopAndJoin();

                try
                {
                    childProcess.Kill();
                }
                catch { }

                childProcess.Dispose();
                accessor.Dispose();
                mappedFile.Dispose();
                IsConnected = false;
            }
        }
    }
}

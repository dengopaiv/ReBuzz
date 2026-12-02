namespace BuzzGUI.Common.Settings
{
    public enum SequenceEditorType { ModernVertical, ModernHorizontal };
    public enum SongLoadWaitTime { Seconds_10 = 10, Seconds_30 = 30, Minutes_1 = 60, Minutes_5 = 5*60 };
    public enum DpiScalingType { System = -1, Scale_100 = 100, Scale_125 = 125, Scale_150 = 150, Scale_175 = 175,
        Scale_200 = 200, Scale_225 = 225, Scale_250 = 250, Scale_275 = 275, Scale_300 = 300,
        Scale_325 = 325, Scale_350 = 350, Scale_375 = 375, Scale_400 = 400 };
    public enum WorkingModeType { Normal, Play };

    public enum PluginRescanStrategyType { WhenChanged, Always, Never };
    public enum AccessibleMachineViewMode { Automatic, Always, Never };

    // Waveform editor (keyboard and screen reader use)
    public enum WaveEditorUnit { Seconds, Milliseconds, Samples, BeatsAndTicks, HexOffset };
    public enum WaveEditorSnippet { Off, Short, Medium, Long };
    public enum WaveEditorHitSensitivity { Low, Medium, High };
    public enum WaveEditorChopNames { SourceAndNumber, SourcePart, AskEachTime };
    public enum WaveEditorAfterChop { SelectToNextHit, CursorAtEnd, KeepSelection };
    public class GeneralSettings : Settings
    {
        [BuzzSetting(true, Description = "Rename previous version to <songname>.backup when saving a song.")]
        public bool AutomaticBackups { get; set; }

        [BuzzSetting(false, Description = "Keep song backups.")]
        public bool KeepBackups { get; internal set; }

        [BuzzSetting(true, Description = "Check jeskola.net for updates at startup.")]
        public bool CheckForUpdates { get; set; }

        [BuzzSetting(true, Description = "Use TextFormattingMode.Ideal for UI text rendering. Usually looks better if Windows text scaling is set to >100%. Restart required.")]
        public bool WPFIdealFontMetrics { get; set; }

        [BuzzSetting(false, Description = "Disable hardware accelerated (GPU) graphics rendering. Not recommended unless your GPU/drivers suck. Restart required.")]
        public bool WPFSoftwareRendering { get; set; }

        [BuzzSetting(PluginRescanStrategyType.WhenChanged, Description = "Plugin rescan strategy: Rescan when DLL count changes, Always, Never.")]
        public PluginRescanStrategyType PluginRescanStrategy { get; set; }

        [BuzzSetting(SequenceEditorType.ModernVertical, Description = "Sequence View Type.")]
        public SequenceEditorType SequenceView { get; set; }

        [BuzzSetting(SongLoadWaitTime.Seconds_30, Description = "Maximum time to wait a song to load. If the song is not loaded within this time user can choose further actions.")]
        public SongLoadWaitTime SongLoadWait { get; set; }

        //[BuzzSetting(true, Description = "Use multiple threads to initialize machines when loading a song.")]
        //public bool MultithreadSongLoading { get; set; }

        [BuzzSetting(4, Minimum = 2, Maximum = 6, Description = "Default machine base octave.")]
        public int DefaultMachineBaseOctave { get; set; }

        [BuzzSetting(16, Minimum = 1, Maximum = 512, Description = "Default Pattern Length.")]
        public int PatternLength { get; internal set; }

        [BuzzSetting(false, Description = "Make PianoKeyboard topmost.")]
        public bool PianoKeyboardTopmost { get; internal set; }

        [BuzzSetting(DpiScalingType.System, Description = "DPI scaling.")]
        public DpiScalingType DpiScaling { get; internal set; }

        [BuzzSetting(WorkingModeType.Normal, Description = "Working mode: Normal, Play only (recording disabled).")]
        public WorkingModeType WorkingMode { get; internal set; }

        [BuzzSetting(AccessibleMachineViewMode.Automatic, Description = "Show the screen reader friendly machine list (F3) instead of the graphical machine view. Automatic: only when a screen reader is running. Shift+F3 switches between them.")]
        public AccessibleMachineViewMode AccessibleMachineView { get; internal set; }

        [BuzzSetting(false, Description = "Allow ReBuzz to use the internet: update check at startup, machine database download and online machine search. When off, ReBuzz never opens network connections.")]
        public bool AllowNetworkAccess { get; internal set; }

        [BuzzSetting(true, Description = "Speak status changes (view, play, stop, machines added, pattern cursor...) through the running screen reader.")]
        public bool ScreenReaderAnnouncements { get; internal set; }

        [BuzzSetting(WaveEditorUnit.Seconds, Description = "Waveform editor: unit for spoken positions. Seconds, Milliseconds, Samples, BeatsAndTicks (at the song tempo) or HexOffset (0000-FFFE across the wave, as sample offset commands use).")]
        public WaveEditorUnit WaveEditorPositionUnit { get; internal set; }

        [BuzzSetting(WaveEditorSnippet.Off, Description = "Waveform editor: play a short piece of sound after every cursor move. Off, Short (50 ms), Medium (100 ms), Long (250 ms).")]
        public WaveEditorSnippet WaveEditorSnippetWhenMoving { get; internal set; }

        [BuzzSetting(WaveEditorHitSensitivity.Medium, Description = "Waveform editor: how easily a jump in loudness counts as a hit (Ctrl+Left/Right, Slice at hits). Use High for quiet or soft material.")]
        public WaveEditorHitSensitivity WaveEditorHitSensitivity { get; internal set; }

        [BuzzSetting(WaveEditorChopNames.SourceAndNumber, Description = "Waveform editor: names of chops saved to new waves. SourceAndNumber (\"amen 1\", \"amen 2\"), SourcePart (\"amen_part\") or AskEachTime.")]
        public WaveEditorChopNames WaveEditorChopNames { get; internal set; }

        [BuzzSetting(WaveEditorAfterChop.SelectToNextHit, Description = "Waveform editor: what happens after a chop is saved. SelectToNextHit (ready for the next chop), CursorAtEnd or KeepSelection.")]
        public WaveEditorAfterChop WaveEditorAfterChop { get; internal set; }
    }
}

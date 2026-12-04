using Microsoft.Win32;

namespace BuzzGUI.Common.Settings
{
    /// <summary>
    /// Screen reader and keyboard options, on their own page of the settings window (View, Accessibility...).
    /// The first six used to be on the General page; values saved there are taken over once.
    /// </summary>
    public class AccessibilitySettings : Settings
    {
        [BuzzSetting(true, Description = "Speak status changes (view, play, stop, machines added, pattern cursor...) through the running screen reader.")]
        public bool ScreenReaderAnnouncements { get; internal set; }

        [BuzzSetting(AccessibleMachineViewMode.Automatic, Description = "Show the screen reader friendly machine list (F3) instead of the graphical machine view. Automatic: only when a screen reader is running. Shift+F3 switches between them.")]
        public AccessibleMachineViewMode AccessibleMachineView { get; internal set; }

        [BuzzSetting(true, Description = "Pattern editor: Alt+N says \"Note preview on\" or \"Note preview off\" (whether notes sound as you type them).")]
        public bool SpeakNotePreviewToggle { get; internal set; }

        [BuzzSetting(true, Description = "Pattern editor: Space and Shift+Space say which pattern plays alone (\"Playing pattern 03, Infector\") instead of \"Play\".")]
        public bool SpeakSoloPatternName { get; internal set; }

        [BuzzSetting(true, Description = "Pattern editor: a pattern opens with the cursor on the first Note column (track 0) of a machine that plays notes, instead of on its first global setting, where note keys would type digits.")]
        public bool StartPatternOnNoteColumn { get; internal set; }

        [BuzzSetting(true, Description = "Pattern editor: name the machine's own columns plainly, \"OSC1 Wave, global settings\" and \"Note, track 0\". Off: as on screen, \"OSC1 Wave, Infector, Global\".")]
        public bool PlainPatternColumnNames { get; internal set; }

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

        public AccessibilitySettings()
        {
            TakeOverFromGeneral();
        }

        /// <summary>Copies values the user set on the General page before these settings had a page of their own.</summary>
        void TakeOverFromGeneral()
        {
            try
            {
                using var mine = Registry.CurrentUser.OpenSubKey(Global.RegistryRoot + "BuzzGUI\\" + nameof(AccessibilitySettings));
                using var old = Registry.CurrentUser.OpenSubKey(Global.RegistryRoot + "BuzzGUI\\" + nameof(GeneralSettings));
                if (old == null)
                    return;

                bool any = false;
                foreach (var s in List)
                {
                    if (mine?.GetValue(s.Name) != null)
                        continue;
                    var v = old.GetValue(s.Name);
                    if (v == null)
                        continue;
                    try { s.Value = v.ToString(); any = true; }
                    catch { }
                }
                if (any)
                    Save();
            }
            catch { }
        }
    }
}

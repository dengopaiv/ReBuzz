using BuzzGUI.Common;
using BuzzGUI.Common.Accessibility;
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace WDE.ConnectionMixer
{
    /// <summary>
    /// Screen reader and keyboard use of one mixer strip. Controls are named by strip number ("Strip 2 pan",
    /// "Strip 2 P1, Cutoff"); the connection ("Kick to Master") is in each control's help text. The volume box
    /// is the keyboard volume control (the fader is drawn and dragged with the mouse).
    /// </summary>
    public partial class MixerControl
    {
        void SetUpScreenReader()
        {
            // Volume: the read-only box under the fader takes the keys.
            textBlockVol.IsTabStop = true;
            textBlockVol.PreviewKeyDown += VolumeBox_PreviewKeyDown;
            // The pan box repeats the pan slider's value.
            textBlockPan.IsTabStop = false;
            textBlockPan.Focusable = false;

            if (sliderPan is DescribedSlider pan)
                pan.Describer = v => SelectedConnection == null ? "no connection" : PanSpeech((int)Math.Round(v));
            for (int i = 0; i < ConnectionMixer.NUM_PARAMS; i++)
            {
                int n = i;
                if (ParamSliders[i] is DescribedSlider ds)
                    ds.Describer = v => ParamSpeech(n, v);
            }

            // The strip's small menus trapped Tab (a menu takes the focus and hands it back). They are left out of the
            // Tab order; Shift+F10 or the Applications key opens the one that belongs to the focused control.
            foreach (var m in new[] { mConnection, menuPar1, menuPar2, menuPar3, menuPar4 })
            {
                m.IsTabStop = false;
                KeyboardNavigation.SetTabNavigation(m, KeyboardNavigationMode.None);
            }
            PreviewKeyDown += Strip_PreviewKeyDown;
            PreviewKeyUp += Strip_PreviewKeyUp;

            // Names change with the connection, the chosen parameters and the strip's place: refresh them when the
            // keyboard comes into the strip, before the screen reader asks.
            PreviewGotKeyboardFocus += (s, e) => RefreshAccessibleNames();
            RefreshAccessibleNames();
        }

        bool nameRefreshPending;

        /// <summary>The connection, a P slider's parameter or the strip's place changed: names follow (once, after the change).</summary>
        void ScheduleNameRefresh()
        {
            if (nameRefreshPending || textBlockVol == null) return;     // textBlockVol: before InitializeComponent
            nameRefreshPending = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                nameRefreshPending = false;
                RefreshAccessibleNames();
            }));
        }

        string StripName => $"Strip {MixerNumber}";

        string ConnectionText => SelectedConnection == null
            ? "No connection. The connection menu chooses one."
            : $"{SelectedConnection.Source.Name} to {SelectedConnection.Destination.Name}";

        public void RefreshAccessibleNames()
        {
            string strip = StripName, conn = ConnectionText;
            void Name(UIElement e, string name, string help = null)
            {
                AutomationProperties.SetName(e, name);
                AutomationProperties.SetHelpText(e, help == null ? conn : conn + ". " + help);
            }

            Name(mConnection, $"{strip} connection menu");
            if (mConnection.Items.Count > 0 && mConnection.Items[0] is MenuItem miConnect)
                Name(miConnect, $"{strip} connection: {(SelectedConnection == null ? "none" : conn)}", "Opens the list of connections to show in this strip.");
            const string menuHelp = "Shift+F10 opens the strip's connection menu and MIDI binding.";
            Name(tbMute, $"{strip} mute", menuHelp);
            Name(tbSolo, $"{strip} solo", menuHelp);
            Name(sliderPan, $"{strip} pan", "Left and Right or Up and Down move it, Page Up and Page Down in big steps. " + menuHelp);
            Name(textBlockVol, $"{strip} volume", "Up and Down change it by 1 dB, Shift by 0.1 dB, Page Up and Page Down by 6 dB. Home is silence, End the most. " + menuHelp);
            for (int i = 0; i < ConnectionMixer.NUM_PARAMS; i++)
            {
                var par = MachineParameters[i];
                string what = par == null ? "no parameter" : par.Name;
                Name(ParamSliders[i], $"{strip} P{i + 1}, {what}", (par == null ? "No parameter chosen. " : "") + $"Shift+F10 opens the P{i + 1} menu: reset, open the machine, choose the parameter, MIDI binding.");
                if (ParamMenus[i] != null)
                {
                    Name(ParamMenus[i], $"{strip} P{i + 1} menu");
                    if (ParamMenus[i].Items.Count > 0 && ParamMenus[i].Items[0] is MenuItem miPar)
                        Name(miPar, $"{strip} P{i + 1}: {what}", "Reset, open the machine, or choose the parameter.");
                }
            }
        }

        bool menuKeyDown;

        static Key RealKey(KeyEventArgs e) => e.Key == Key.System ? e.SystemKey : e.Key;

        // Shift+F10 and the Applications key open the menu when they are released, as WPF's own context menus do:
        // Windows opens the window's system menu for an F10 key-up nobody handled.
        void Strip_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool menuKey = (RealKey(e) == Key.Apps && Keyboard.Modifiers == ModifierKeys.None)
                || (RealKey(e) == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift);
            if (!menuKey) return;
            menuKeyDown = true;
            e.Handled = true;
        }

        void Strip_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            var key = RealKey(e);
            if (!menuKeyDown || (key != Key.F10 && key != Key.Apps)) return;
            menuKeyDown = false;
            e.Handled = true;           // Shift may already be up: the F10 key-up is still ours
            if (Keyboard.FocusedElement is not UIElement target) return;
            var menu = mConnection;
            for (int i = 0; i < ConnectionMixer.NUM_PARAMS; i++)
                if (ReferenceEquals(target, ParamSliders[i]) && ParamMenus[i] != null) menu = ParamMenus[i];
            if (menu.Items.Count == 0 || menu.Items[0] is not MenuItem top || !top.IsEnabled) return;
            RefreshAccessibleNames();
            OpenAsContextMenu(top, target, MidiControlOf(target));
        }

        /// <summary>The control a MIDI controller can be bound to (Ctrl+right-click with the mouse), if the target is one.</summary>
        EMIDIControlType? MidiControlOf(UIElement target)
        {
            if (ReferenceEquals(target, tbMute)) return EMIDIControlType.Mute;
            if (ReferenceEquals(target, tbSolo)) return EMIDIControlType.Solo;
            if (ReferenceEquals(target, sliderPan)) return EMIDIControlType.Pan;
            if (ReferenceEquals(target, textBlockVol)) return EMIDIControlType.Volume;
            for (int i = 0; i < ConnectionMixer.NUM_PARAMS; i++)
                if (ReferenceEquals(target, ParamSliders[i])) return (EMIDIControlType)((int)EMIDIControlType.P1 + i);
            return null;
        }

        /// <summary>
        /// Shows a strip menu's items as a context menu on the focused control. The strip's own little menus don't
        /// take the keyboard focus; a context menu does, and gives it back when it closes. The items are lent to the
        /// context menu and returned afterwards; the menu's own "opened" and "closed" handlers still run.
        /// </summary>
        void OpenAsContextMenu(MenuItem top, UIElement target, EMIDIControlType? midi)
        {
            top.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, top));
            var items = new System.Collections.Generic.List<object>();
            foreach (var item in top.Items) items.Add(item);
            top.Items.Clear();
            var cm = new ContextMenu
            {
                PlacementTarget = target,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            };
            AutomationProperties.SetName(cm, AutomationProperties.GetName(top));
            foreach (var item in items) cm.Items.Add(item);
            if (midi != null)
            {
                // Bind to MIDI... / Unbind MIDI for the focused control, made fresh as the mouse's menu is.
                var bind = CreateContextMenu(midi.Value);
                var bindItems = new System.Collections.Generic.List<object>();
                foreach (var item in bind.Items) bindItems.Add(item);
                bind.Items.Clear();
                cm.Items.Add(new Separator());
                foreach (var item in bindItems) cm.Items.Add(item);
            }
            cm.Closed += (s, e) =>
            {
                cm.Items.Clear();
                foreach (var item in items) top.Items.Add(item);
                top.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuClosedEvent, top));
                if (target.IsVisible) target.Focus();
            };
            cm.IsOpen = true;
        }

        static string PanSpeech(int v)
        {
            int pct = (int)Math.Round((v - PanCenter) * 100.0 / PanCenter);
            return pct == 0 ? "centre" : pct < 0 ? $"left {-pct}%" : $"right {pct}%";
        }

        string ParamSpeech(int num, double v)
        {
            var par = MachineParameters[num];
            if (par == null) return "no parameter";
            int value = (int)Math.Round(v);
            try
            {
                var text = par.DescribeValue(value);
                if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
            }
            catch { }
            return value.ToString();
        }

        const double AmpUnity = 0x4000;     // 0 dB
        const int AmpMax = 0xfffe;

        void VolumeBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (SelectedConnection == null) return;
            var mods = Keyboard.Modifiers;
            if (mods != ModifierKeys.None && mods != ModifierKeys.Shift) return;
            var step = mods == ModifierKeys.Shift ? EnvelopeValueStep.Fine : EnvelopeValueStep.Normal;
            double amp = SelectedConnection.Amp / AmpUnity, max = AmpMax / AmpUnity;
            switch (e.Key)
            {
                case Key.Up: amp = DecibelSteps.Next(amp, +1, step, max); break;
                case Key.Down: amp = DecibelSteps.Next(amp, -1, step, max); break;
                case Key.PageUp when mods == ModifierKeys.None: amp = DecibelSteps.Next(amp, +1, EnvelopeValueStep.Coarse, max); break;
                case Key.PageDown when mods == ModifierKeys.None: amp = DecibelSteps.Next(amp, -1, EnvelopeValueStep.Coarse, max); break;
                case Key.Home when mods == ModifierKeys.None: amp = 0; break;
                case Key.End when mods == ModifierKeys.None: amp = max; break;
                default: return;
            }
            e.Handled = true;
            SelectedConnection.Amp = (int)Math.Round(Math.Min(max, amp) * AmpUnity);
            cmm.UpdateVol(MixerNumber - 1, SelectedConnection);
            UpdateConnectionVolume();
            textBlockVol.Text = UpdateVolText();
            ScreenReader.Announce(DecibelSteps.Describe(SelectedConnection.Amp / AmpUnity));
        }
    }
}

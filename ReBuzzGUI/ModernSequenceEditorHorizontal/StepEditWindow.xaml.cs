using BuzzGUI.Common;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WDE.ModernSequenceEditorHorizontal
{
    public partial class StepEditWindow : Window
    {
        bool invalid;
        int step = 0;

        public int Step { get { return step; } }

        public StepEditWindow(int val)
        {
            InitializeComponent();
            textBox.KeyDown += new KeyEventHandler(textBox_KeyDown);
            textBox.TextChanged += new TextChangedEventHandler(textBox_TextChanged);

            ContextMenuDpiBehavior.UpdateWindowDpi(this);

            if (val > 0)
            {
                textBox.Text = val.ToString();
                textBox.SelectAll();
                invalid = false;
            }
            else
            {
                invalid = true;
            }


            // Screen readers: the window is only this box (the bar length in ticks the time signature sets).
            Title = "Bar length in ticks, 4 to 512";
            System.Windows.Automation.AutomationProperties.SetName(textBox, "Bar length in ticks, 4 to 512");
            System.Windows.Automation.AutomationProperties.SetHelpText(textBox, "16 is a 4/4 bar at 4 ticks per beat. Enter sets it, Escape cancels.");

            textBox.Focus();
        }

        void textBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            invalid = !Int32.TryParse(textBox.Text, out step) || step < 4 || step > 512;
            textBox.Foreground = invalid ? Brushes.Red : Brushes.Black;
        }

        void textBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                this.DialogResult = false;
                this.Close();
                e.Handled = true;
            }

            if (e.Key == Key.Return && invalid)
            {
                BuzzGUI.Common.Accessibility.ScreenReader.Announce("Not a bar length from 4 to 512");
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Return && !invalid)
            {
                this.DialogResult = true;
                this.Close();
                e.Handled = true;
            }

        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace BuzzGUI.ParameterWindow
{
    public class ParameterWindow : Window
    {
        #region Properties

        public TabItem SelectedTabItem
        {
            get { return (TabItem)GetValue(SelectedTabItemProperty); }
            set { SetValue(SelectedTabItemProperty, value); }
        }
        public static readonly DependencyProperty SelectedTabItemProperty =
            DependencyProperty.Register("SelectedTabItem", typeof(TabItem), typeof(ParameterWindow),
                new UIPropertyMetadata());

        public double MaxAutoWidth
        {
            get { return (double)GetValue(MaxAutoWidthProperty); }
            set { SetValue(MaxAutoWidthProperty, value); }
        }
        public static readonly DependencyProperty MaxAutoWidthProperty =
            DependencyProperty.Register("MaxAutoWidth", typeof(double), typeof(ParameterWindow),
                new UIPropertyMetadata(double.PositiveInfinity));

        public double MaxAutoHeight
        {
            get { return (double)GetValue(MaxAutoHeightProperty); }
            set { SetValue(MaxAutoHeightProperty, value); }
        }
        public static readonly DependencyProperty MaxAutoHeightProperty =
            DependencyProperty.Register("MaxAutoHeight", typeof(double), typeof(ParameterWindow),
                new UIPropertyMetadata(double.PositiveInfinity));

        public static readonly DependencyProperty TabSizeModeProperty =
            DependencyProperty.RegisterAttached("TabSizeMode", typeof(SizeToContent), typeof(ParameterWindow),
                new UIPropertyMetadata(SizeToContent.Height));
        public static SizeToContent GetTabSizeMode(DependencyObject obj) { return (SizeToContent)obj.GetValue(TabSizeModeProperty); }
        public static void SetTabSizeMode(DependencyObject obj, SizeToContent value) { obj.SetValue(TabSizeModeProperty, value); }

        #endregion

        public ParameterWindow()
        {
            // Screen readers: names for the theme's controls and for machine GUIs shown in this window (most exist
            // only as DLLs), and the keyboard in the window when it opens.
            BuzzGUI.Common.Accessibility.RuntimeLabeler.Attach(this);
            Loaded += (s, e) => TidyForKeyboard();
            IsVisibleChanged += (s, e) => { if (IsVisible) Dispatcher.BeginInvoke(new Action(FocusFirstControl), System.Windows.Threading.DispatcherPriority.Input); };
            Activated += (s, e) => Dispatcher.BeginInvoke(new Action(FocusFirstControl), System.Windows.Threading.DispatcherPriority.Input);
        }

        /// <summary>The parameter list's scroll area took a Tab stop of its own, with nothing to say: it scrolls to the focused slider anyway.</summary>
        void TidyForKeyboard()
        {
            foreach (var sv in Descendants(this).OfType<ScrollViewer>())
                if (sv.TemplatedParent == null) sv.Focusable = false;
            // Plain content hosts (the machine GUI's place, the Editor tab) are Tab stops by default, with nothing to say.
            foreach (var c in Descendants(this).OfType<Control>())
                if (c.TemplatedParent == null && (c.GetType() == typeof(ContentControl) || c.GetType() == typeof(Control)))
                    c.Focusable = false;
            foreach (var ic in Descendants(this).OfType<ItemsControl>())
                if (ic.TemplatedParent == null && !(ic is Selector) && !(ic is MenuBase) && string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(ic)))
                    System.Windows.Automation.AutomationProperties.SetName(ic, "Parameters");
        }

        /// <summary>Puts the keyboard on the first parameter (or else the first control) unless something in the window has it.</summary>
        void FocusFirstControl()
        {
            if (!IsVisible || IsKeyboardFocusWithin && !(Keyboard.FocusedElement is Window)) return;
            var first = Descendants(this).OfType<BuzzGUI.Common.ParameterSlider>().FirstOrDefault(c => c.IsVisible && c.Focusable)
                ?? (UIElement)Descendants(this).OfType<Control>().FirstOrDefault(c => c.IsVisible && c.Focusable && c.IsEnabled && c.IsTabStop && !(c is TabItem) && !(c is TabControl) && !(c is UserControl) && !(c is ScrollViewer) && !(c is MenuBase) && !(c is MenuItem) && c.TemplatedParent == null && !(c is Window));
            first?.Focus();
        }

        static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var d in Descendants(child)) yield return d;
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            bool stw = true, sth = true;

            if (SelectedTabItem != null)
            {
                SizeToContent stc = GetTabSizeMode(SelectedTabItem);
                stw = (stc == SizeToContent.Width || stc == SizeToContent.WidthAndHeight);
                sth = (stc == SizeToContent.Height || stc == SizeToContent.WidthAndHeight);
            }

            if (!stw) availableSize.Width = Width;
            if (!sth) availableSize.Height = Height;

            double maxw = MaxAutoWidth;
            if (maxw <= 1.0) maxw *= SystemParameters.PrimaryScreenWidth;
            double maxh = MaxAutoHeight;
            if (maxh <= 1.0) maxh *= SystemParameters.PrimaryScreenHeight;

            if (availableSize.Width > maxw) availableSize.Width = maxw;
            if (availableSize.Height > maxh) availableSize.Height = maxh;

            Size s = base.MeasureOverride(availableSize);
            System.Diagnostics.Trace.WriteLine(string.Format("Measure: {0}", s));

            if (!stw) s.Width = Width;
            if (!sth) s.Height = Height;

            if (s.Width > maxw) s.Width = maxw;
            if (s.Height > maxh) s.Height = maxh;
            
            return s;
        }

        protected override Size ArrangeOverride(Size arrangeBounds)
        {
            Size s = base.ArrangeOverride(arrangeBounds);
            System.Diagnostics.Trace.WriteLine(string.Format("Arrange: {0}", s));
            return s;
        }

    }
}

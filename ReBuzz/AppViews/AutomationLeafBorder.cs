using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace ReBuzz
{
    /// <summary>
    /// A Border that hosts one of the main views. While the view is hidden it shows up in the UI
    /// Automation tree as a single pane without children; while it is showing, its contents are
    /// reported as usual so a screen reader can work in it.
    /// </summary>
    /// <remarks>
    /// When a UI Automation client is attached (a screen reader, or on a touch screen PC the Windows
    /// touch keyboard), WPF walks the automation tree of every window after each layout pass and
    /// builds the list of children of each element again. The machine view, the pattern editor and
    /// the sequence editor stay in the main window while hidden, and between them hold thousands of
    /// elements. Leaving the hidden ones out of that walk saves most of the GUI thread garbage during
    /// playback (upstream measured about half of it with a large song).
    ///
    /// Upstream hides the views' contents even while they are showing. This fork does not: the
    /// pattern editor, the sequence editor and the accessible machine list are read by screen readers.
    /// </remarks>
    public class AutomationLeafBorder : Border
    {
        public AutomationLeafBorder()
        {
            // The children appear or go away with the view: tell automation clients the tree changed.
            IsVisibleChanged += (s, e) =>
            {
                var peer = UIElementAutomationPeer.FromElement(this);
                if (peer != null)
                {
                    peer.ResetChildrenCache();
                    peer.RaiseAutomationEvent(AutomationEvents.StructureChanged);
                }
            };
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new LeafPeer(this);
        }

        sealed class LeafPeer : FrameworkElementAutomationPeer
        {
            public LeafPeer(FrameworkElement owner) : base(owner) { }

            protected override List<AutomationPeer> GetChildrenCore()
            {
                return Owner.IsVisible ? base.GetChildrenCore() : null;
            }

            protected override AutomationControlType GetAutomationControlTypeCore()
            {
                return AutomationControlType.Pane;
            }

            protected override string GetClassNameCore()
            {
                return "Pane";
            }
        }
    }
}

using System;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// A standard WPF Slider that tells screen readers a human readable value
    /// ("12.5 kHz", "C-4", "-6.0 dB") instead of the raw number.
    ///
    /// The slider exposes both the UIA RangeValue pattern (so it still behaves like a slider)
    /// and the Value pattern (a string). NVDA, JAWS and Narrator speak the Value pattern string
    /// when it is present.
    /// </summary>
    public class DescribedSlider : Slider
    {
        /// <summary>Converts the current slider value to the text a screen reader should speak.</summary>
        public Func<double, string>? Describer { get; set; }

        public string DescribeCurrentValue()
        {
            try
            {
                return Describer?.Invoke(Value) ?? Value.ToString("0.##");
            }
            catch
            {
                return Value.ToString("0.##");
            }
        }

        string lastDescription = string.Empty;

        protected override void OnValueChanged(double oldValue, double newValue)
        {
            base.OnValueChanged(oldValue, newValue);

            var description = DescribeCurrentValue();
            if (description == lastDescription)
                return;

            var old = lastDescription;
            lastDescription = description;

            if (AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged))
            {
                var peer = UIElementAutomationPeer.FromElement(this) as DescribedSliderAutomationPeer;
                peer?.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, old, description);
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new DescribedSliderAutomationPeer(this);
    }

    public class DescribedSliderAutomationPeer : SliderAutomationPeer, IValueProvider
    {
        public DescribedSliderAutomationPeer(DescribedSlider owner) : base(owner) { }

        DescribedSlider Slider => (DescribedSlider)Owner;

        // The thumb and the page buttons of the template are not separate controls for a screen reader.
        protected override System.Collections.Generic.List<AutomationPeer>? GetChildrenCore() => null;

        public override object GetPattern(PatternInterface patternInterface)
        {
            if (patternInterface == PatternInterface.Value)
                return this;
            return base.GetPattern(patternInterface);
        }

        string IValueProvider.Value => Slider.DescribeCurrentValue();

        bool IValueProvider.IsReadOnly => !Slider.IsEnabled;

        void IValueProvider.SetValue(string value)
        {
            // Allow typing a raw number through the screen reader (e.g. NVDA's "set value").
            if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var d) ||
                double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
            {
                Slider.Value = Math.Max(Slider.Minimum, Math.Min(Slider.Maximum, d));
            }
            else
            {
                throw new ArgumentException("Enter a number between " + Slider.Minimum + " and " + Slider.Maximum);
            }
        }
    }
}

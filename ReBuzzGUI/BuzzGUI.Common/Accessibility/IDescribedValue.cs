namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// Data behind a control that knows what to call itself and how to say its value: a machine parameter
    /// ("Cutoff", "1200 Hz"). Controls bound to it (ParameterSlider, the runtime labeler) use it for screen readers.
    /// </summary>
    public interface IDescribedValue
    {
        string Name { get; }
        string Description { get; }
        string ValueDescription { get; }
    }
}

using BuzzGUI.Interfaces;

namespace BuzzGUI.Common.Accessibility
{
    /// <summary>
    /// A managed machine whose patterns are envelopes rather than rows (Envelope Block) implements this,
    /// so the sequence editors can open its keyboard envelope editor instead of the pattern editor.
    /// </summary>
    public interface IPatternEnvelopeEditor
    {
        bool CanEditEnvelopes(IPattern pattern);
        void EditEnvelopes(IPattern pattern);
    }

    public static class PatternEnvelopeEditing
    {
        public static bool CanEdit(IPattern? pattern) =>
            pattern?.Machine?.ManagedMachine is IPatternEnvelopeEditor e && e.CanEditEnvelopes(pattern);

        /// <summary>Opens the envelope editor for the pattern if its machine has one. Returns false otherwise.</summary>
        public static bool TryEdit(IPattern? pattern)
        {
            if (pattern?.Machine?.ManagedMachine is IPatternEnvelopeEditor e && e.CanEditEnvelopes(pattern))
            {
                e.EditEnvelopes(pattern);
                return true;
            }
            return false;
        }
    }
}

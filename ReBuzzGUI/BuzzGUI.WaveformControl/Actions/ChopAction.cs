using BuzzGUI.Common;
using System.Collections.Generic;

namespace BuzzGUI.WaveformControl.Actions
{
    /// <summary>
    /// Copies pieces of the edited layer to new wave slots (one chop, or every slice of "Slice at hits").
    /// The source is not changed. Undo clears the new slots.
    /// </summary>
    internal class ChopAction : WaveAction
    {
        public readonly struct Piece
        {
            public Piece(int start, int end, string name, int slot) { Start = start; End = end; Name = name; Slot = slot; }
            public int Start { get; }
            public int End { get; }
            public string Name { get; }   // null: ReBuzz's default name ("source_part")
            public int Slot { get; }
        }

        readonly IReadOnlyList<Piece> pieces;

        public ChopAction(WaveformVM waveformVm, object x, IReadOnlyList<Piece> pieces) : base(waveformVm)
        {
            SaveState(x, false);
            this.pieces = pieces;
        }

        protected override void DoAction()
        {
            foreach (var p in pieces)
                WaveCommandHelpers.CopySelectionToNewSlot(Wavetable, selectedSlotIndex, selectedLayerIndex, p.Slot, 0, p.Start, p.End, p.Name);
        }

        protected override void UndoAction()
        {
            foreach (var p in pieces)
                Wavetable.LoadWave(p.Slot, null, null, false);
        }
    }
}

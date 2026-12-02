using BuzzGUI.Common;
using BuzzGUI.Common.Actions;
using System.Collections.Generic;
using System.Windows;

namespace BuzzGUI.WavetableView.Actions
{
    internal class PasteAction : BuzzAction
    {
        private readonly WavetableVM wt;

        public int SelectedWaveIndex { get; }
        readonly int sourceLayerIndex = 0;
        readonly int targetIndex;

        private readonly IEnumerable<WavetableVM.LoadWaveRef> wavesToLoad;
        private readonly List<TemporaryWave> layersInClipboard;
        private readonly List<TemporaryWave> layersToBackup;

        public PasteAction(WavetableVM wt, int index)
        {
            this.targetIndex = index;
            this.wt = wt;
            this.SelectedWaveIndex = wt.SelectedWaveIndex;
            if (wt.Wavetable.Waves[targetIndex] != null)
            {
                layersToBackup = WaveCommandHelpers.BackupLayersInSlot(wt.Wavetable.Waves[targetIndex].Layers);
            }

            // A wave or layer copied in ReBuzz, else audio copied in another program (see WaveCommandHelpers.CopyToClipboard).
            layersInClipboard = WaveCommandHelpers.LayersToPaste();
            if (layersInClipboard == null || layersInClipboard.Count == 0)
                throw new System.InvalidOperationException("Nothing to paste.");
        }

        protected override void DoAction()
        {
            WaveCommandHelpers.ReplaceSlot(wt.Wavetable, layersInClipboard, targetIndex);
            wt.SelectedItem = wt.Waves[targetIndex]; //need to set this again otherwise there's an exception when editing in the wave editor
            wt.SelectedItem.SelectedLayer = wt.Waves[targetIndex].Layers[sourceLayerIndex]; //switch to the same layer that was selected in the original
        }

        protected override void UndoAction()
        {
            if (layersToBackup != null)
            {
                WaveCommandHelpers.ReplaceSlot(wt.Wavetable, layersToBackup, targetIndex);
            }
            else
            {
                wt.Wavetable.LoadWave(targetIndex, null, null, false);
            }
        }
    }
}

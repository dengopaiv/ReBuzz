using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace BuzzGUI.Interfaces
{
    [Flags]
    public enum WaveFlags { Loop = 1, Not16Bit = 4, Stereo = 8, BidirectionalLoop = 16 };

    [Flags]
    public enum LoopType { None, Unidirectional, Bidirectional };

    public interface IWave : INotifyPropertyChanged
    {
        int Index { get; }
        string Name { get; }
        WaveFlags Flags { get; set; }
        float Volume { get; set; }
        ReadOnlyCollection<IWaveLayer> Layers { get; }

        /// <summary>
        /// The returned envelope is associated with machine 'm'. The association is needed for CMachineInterface::GetWaveEnvPlayPos calls.
        /// </summary>
        IEnvelope GetEnvelope(int index, IMachine m);

        void Play(IMachine m, int start = 0, int end = -1, LoopType looptype = LoopType.None, int layer = -1);

        /// <summary>
        /// Plays pieces of a layer one after another, each up to exactly its end (previews such as a loop seam:
        /// the end of the loop followed by its start). Implementations without support play the first piece.
        /// </summary>
        void PlaySegments(IMachine m, IReadOnlyList<(int Start, int End)> segments, int layer = -1)
        {
            if (segments != null && segments.Count > 0)
                Play(m, segments[0].Start, segments[0].End, LoopType.None, layer);
        }
        void Stop(IMachine m);
    }
}

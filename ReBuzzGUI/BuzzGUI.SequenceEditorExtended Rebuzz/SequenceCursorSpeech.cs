using BuzzGUI.Common.Accessibility;
using BuzzGUI.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;

namespace BuzzGUI.SequenceEditor
{
    /// <summary>
    /// Speaks the sequence editor cursor through the screen reader. Shared by the vertical and
    /// horizontal Modern Sequence Editors (they differ only in layout).
    ///
    /// Positions are spoken as "bar 3, tick 32" (bars counted from 1). Moving in time within a
    /// track says position and contents; moving to another track also names the track.
    /// Nothing is spoken by itself during playback.
    /// </summary>
    public sealed class SequenceCursorSpeech
    {
        readonly UIElement control;
        readonly Func<ISong> song;
        readonly Func<TimeSignatureList> timeSignatures;

        int lastTrack = -1;
        int lastTime = -1;
        int suppressCount;

        public SequenceCursorSpeech(UIElement control, Func<ISong> song, Func<TimeSignatureList> timeSignatures)
        {
            this.control = control;
            this.song = song;
            this.timeSignatures = timeSignatures;
            AutomationProperties.SetName(control, "Sequence editor");
            AutomationProperties.SetHelpText(control,
                "Arrow keys move between bars and tracks. Type a pattern's key to place it, comma for break, minus for mute, period to clear. " +
                "Enter opens the pattern. Shift+Enter inserts a bar, Shift+Backspace deletes one. Applications key for the menu.");
        }

        /// <summary>While the returned scope is alive, cursor moves are not spoken.</summary>
        public IDisposable Suppress()
        {
            suppressCount++;
            return new Releaser(() => suppressCount--);
        }

        public void Reset() => lastTrack = lastTime = -1;

        string lastSpoken = "";
        DateTime lastSpokenAt = DateTime.MinValue;

        /// <summary>Speaks, but skips an identical message repeated within a moment (focus bouncing through menus).</summary>
        void Say(string text)
        {
            if (text == lastSpoken && (DateTime.Now - lastSpokenAt).TotalSeconds < 2)
                return;
            lastSpoken = text;
            lastSpokenAt = DateTime.Now;
            ScreenReader.Announce(text);
        }

        /// <summary>Speaks every time: a command's result, which the user asked for.</summary>
        void Tell(string text)
        {
            lastSpoken = text;
            lastSpokenAt = DateTime.Now;
            ScreenReader.Announce(text);
        }

        /// <summary>Call after every cursor move.</summary>
        public void CursorMoved(int track, int time)
        {
            bool trackChanged = track != lastTrack;
            bool timeChanged = time != lastTime;
            if (!trackChanged && !timeChanged)
                return;

            lastTrack = track;
            lastTime = time;

            if (suppressCount > 0 || !control.IsKeyboardFocusWithin)
                return;

            var s = song();
            if (s == null || s.Sequences.Count == 0)
            {
                Say(NoTracksText);
                return;
            }

            var cell = DescribeCell(track, time);
            Say(trackChanged
                ? $"{DescribeTrack(track)}, {Position(time)}, {cell}"
                : $"{Position(time)}, {cell}");
        }

        /// <summary>After typing a pattern key, comma, minus etc.: what was written, and where the cursor is now.</summary>
        public void Entered(int track, int editedTime, int newTime)
        {
            lastTrack = track;
            lastTime = newTime;
            if (!control.IsKeyboardFocusWithin)
                return;

            var written = DescribeCell(track, editedTime);
            Say(newTime == editedTime ? written : $"{written}, now {Position(newTime)}");
        }

        /// <summary>
        /// After Shift+arrows: the cursor as usual, then what the selection covers ("selected bars 2 to 4, tracks 1 to 2").
        /// Times are ticks (end exclusive), tracks counted from 0.
        /// </summary>
        public void Selected(int track, int time, int startTime, int endTime, int firstTrack, int trackCount)
        {
            bool trackChanged = track != lastTrack;
            lastTrack = track;
            lastTime = time;
            if (suppressCount > 0 || !control.IsKeyboardFocusWithin)
                return;
            var cursor = trackChanged ? $"{DescribeTrack(track)}, {Position(time)}" : Position(time);
            Say($"{cursor}, {DescribeCell(track, time)}. Selected {SelectionText(startTime, endTime, firstTrack, trackCount)}");
        }

        /// <summary>"bars 2 to 4, tracks 1 to 2" or "bar 3, track 1".</summary>
        public string SelectionText(int startTime, int endTime, int firstTrack, int trackCount)
        {
            var tsl = timeSignatures();
            int first = BarOf(tsl, startTime), last = BarOf(tsl, Math.Max(startTime, endTime - 1));
            var bars = first == last ? $"bar {first}" : $"bars {first} to {last}";
            var tracks = trackCount <= 1 ? $"track {firstTrack + 1}" : $"tracks {firstTrack + 1} to {firstTrack + trackCount}";
            return $"{bars}, {tracks}";
        }

        /// <summary>The result of a command the user gave (keys or menu): spoken even while a menu has the focus.</summary>
        public void Announce(string text) => Tell(text);

        public void CutOrCopied(bool cut, int startTime, int endTime, int firstTrack, int trackCount) =>
            Tell($"{(cut ? "Cut" : "Copied")} {SelectionText(startTime, endTime, firstTrack, trackCount)}");

        public void CannotCutOrCopy() => Tell("Nothing selected. Shift and the arrow keys select.");

        public void Pasted(int track, int time) => Tell($"Pasted at {Position(time)}, now {DescribeCell(track, time)}");

        public void CannotPaste(bool hasData, int firstTrack) =>
            Tell(hasData ? $"Paste only into track {firstTrack + 1}, the track it was copied from" : "Nothing copied");

        /// <summary>Loop start, loop end or song end set.</summary>
        public void MarkerSet(string what, int time) => Tell($"{what} {Position(time)}");

        /// <summary>After Backspace cleared the bar before the cursor.</summary>
        public void Cleared(int track, int time)
        {
            lastTrack = track;
            lastTime = time;
            if (control.IsKeyboardFocusWithin)
                Say($"Cleared, {Position(time)}");
        }

        /// <summary>After inserting or deleting time in a track.</summary>
        public void InsertedOrDeleted(int track, int time, bool deleted, bool allTracks)
        {
            if (!control.IsKeyboardFocusWithin)
                return;
            var what = (deleted ? "Deleted bar" : "Inserted bar") + (allTracks ? " in all tracks" : "");
            Say($"{what}, now {DescribeCell(track, time)}");
        }

        /// <summary>Full description, used when the editor gets focus.</summary>
        public void SpeakFull(int track, int time, string prefix = "Sequence editor. ")
        {
            lastTrack = track;
            lastTime = time;

            // Switching views can pass focus through this editor for a moment (the pattern view
            // contains one). Only introduce it once focus has settled here.
            control.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (control.IsKeyboardFocusWithin)
                    SpeakFullNow(track, time, prefix);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        void SpeakFullNow(int track, int time, string prefix)
        {
            var s = song();
            if (s == null || s.Sequences.Count == 0)
            {
                Say(prefix + NoTracksText);
                return;
            }
            Say($"{prefix}{Describe.Count(s.Sequences.Count, "track")}. {DescribeTrack(track)}, {Position(time)}, {DescribeCell(track, time)}");
        }

        const string NoTracksText = "No tracks. Applications key opens the menu, Add Track is there.";

        public string Position(int time) => PositionText(timeSignatures(), time);

        /// <summary>"bar 3, tick 32": bars counted from 1, using the song's time signatures.</summary>
        public static string PositionText(TimeSignatureList? tsl, int time) => $"bar {BarOf(tsl, time)}, tick {time}";

        /// <summary>The bar <paramref name="time"/> is in, counted from 1.</summary>
        public static int BarOf(TimeSignatureList? tsl, int time)
        {
            int bar = 1;
            if (tsl != null)
            {
                // GetBars yields (start, length); count the bars that start at or before the cursor.
                bar = 0;
                foreach (var b in tsl.GetBars(time + 1))
                {
                    if (b.Item1 > time) break;
                    bar++;
                }
                bar = Math.Max(1, bar);
            }
            return bar;
        }

        public string DescribeTrack(int track)
        {
            var s = song();
            if (s == null || track < 0 || track >= s.Sequences.Count)
                return "no track";

            var seq = s.Sequences[track];
            var m = seq.Machine;
            var parts = new List<string> { $"track {track + 1}", m?.Name ?? "?" };
            if (m != null)
            {
                if (m.IsMuted) parts.Add("muted");
                if (m.IsSoloed) parts.Add("solo");
            }
            if (seq.IsDisabled) parts.Add("disabled");
            return string.Join(", ", parts);
        }

        /// <summary>What is in one cell (one bar of one track): events that start in it, or the pattern still playing.</summary>
        public string DescribeCell(int track, int time)
        {
            var s = song();
            if (s == null || track < 0 || track >= s.Sequences.Count)
                return "";

            var seq = s.Sequences[track];
            var tsl = timeSignatures();
            int span = tsl != null ? tsl.GetBarLengthAt(time) : 16;

            var parts = new List<string>();

            // A pattern that started before this bar and is still playing.
            var running = seq.Events
                .Where(e => e.Key < time && e.Value.Type == SequenceEventType.PlayPattern && e.Key + e.Value.Span > time)
                .OrderByDescending(e => e.Key)
                .FirstOrDefault();
            if (running.Value != null && running.Value.Pattern != null)
                parts.Add($"{running.Value.Pattern.Name} continues");

            foreach (var e in seq.Events.Where(e => e.Key >= time && e.Key < time + span).OrderBy(e => e.Key))
            {
                var text = DescribeEvent(e.Value);
                parts.Add(e.Key == time ? text : $"at tick {e.Key}, {text}");
            }

            return parts.Count == 0 ? "empty" : string.Join(", ", parts);
        }

        static string DescribeEvent(SequenceEvent e) => e.Type switch
        {
            SequenceEventType.PlayPattern => e.Pattern != null ? $"pattern {e.Pattern.Name}, {e.Pattern.Length} ticks" : "pattern",
            SequenceEventType.Break => "break",
            SequenceEventType.Mute => "mute",
            SequenceEventType.Thru => "thru",
            SequenceEventType.Off => "off",
            _ => e.Type.ToString()
        };

        static class Describe
        {
            public static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
        }

        sealed class Releaser : IDisposable
        {
            Action? release;
            public Releaser(Action release) { this.release = release; }
            public void Dispose()
            {
                release?.Invoke();
                release = null;
            }
        }
    }
}

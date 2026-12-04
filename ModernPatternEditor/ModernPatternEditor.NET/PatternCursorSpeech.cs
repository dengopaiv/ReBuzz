using BuzzGUI.Common.Accessibility;
using System;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace WDE.ModernPatternEditor
{
    /// <summary>
    /// Speaks the pattern editor cursor position and cell values through the screen reader.
    ///
    /// Moving within a column says only what changed ("row 12, C 4"); moving to another column
    /// also says the column and track ("Cutoff, Track 2, row 12, 40, 1.2 kHz"). Entering a value
    /// speaks the value that was written rather than the cell the cursor jumped to afterwards.
    /// </summary>
    internal sealed class PatternCursorSpeech
    {
        readonly PatternControl control;

        Digit lastPosition;
        bool hasLastPosition;
        object? lastPattern;
        int suppressCount;

        public PatternCursorSpeech(PatternControl control)
        {
            this.control = control;
        }

        /// <summary>While disposed-of scope is alive, cursor moves are not spoken.</summary>
        public IDisposable Suppress()
        {
            suppressCount++;
            return new Releaser(() => suppressCount--);
        }

        /// <summary>Forget the last spoken position so the next move gives full context.</summary>
        public void Reset() => hasLastPosition = false;

        public void CursorMoved(PatternVM pattern, Digit p)
        {
            if (pattern == null || pattern.ColumnSets.Count == 0)
                return;

            UpdateAutomationName(pattern);

            if (suppressCount > 0 || !control.IsKeyboardFocusWithin)
            {
                Remember(pattern, p);
                return;
            }

            bool sameCell = hasLastPosition && lastPattern == pattern &&
                            lastPosition.ColumnSet == p.ColumnSet && lastPosition.Column == p.Column &&
                            lastPosition.Beat == p.Beat && lastPosition.RowInBeat == p.RowInBeat;

            if (sameCell && lastPosition.Index == p.Index)
                return;     // UpdateCursor is called several times for one move

            string text;
            if (sameCell)
            {
                text = "digit " + (p.Index + 1);
            }
            else
            {
                bool sameColumn = hasLastPosition && lastPattern == pattern &&
                                  lastPosition.ColumnSet == p.ColumnSet && lastPosition.Column == p.Column;
                text = sameColumn
                    ? $"row {Row(pattern, p)}, {Value(pattern, p)}"
                    : $"{ColumnName(pattern, p)}, row {Row(pattern, p)}, {Value(pattern, p)}";
            }

            Remember(pattern, p);
            ScreenReader.Announce(text);
        }

        /// <summary>
        /// After Shift+arrows: the cursor as usual, then what the selection covers ("Selected rows 0 to 7, Cutoff, Track 1").
        /// <paramref name="before"/> is where the cursor was, so a move into another column still names it.
        /// </summary>
        public void Selected(PatternVM pattern, Digit before, Digit p, Selection s)
        {
            if (pattern == null || pattern.ColumnSets.Count == 0)
                return;
            UpdateAutomationName(pattern);
            Remember(pattern, p);
            if (suppressCount > 0 || !control.IsKeyboardFocusWithin)
                return;
            bool sameColumn = before.ColumnSet == p.ColumnSet && before.Column == p.Column;
            var cursor = sameColumn
                ? $"row {Row(pattern, p)}, {Value(pattern, p)}"
                : $"{ColumnName(pattern, p)}, row {Row(pattern, p)}, {Value(pattern, p)}";
            ScreenReader.Announce(s.Active ? $"{cursor}. Selected {SelectionText(pattern, s)}" : cursor);
        }

        /// <summary>"rows 0 to 7, Cutoff, Track 1" or "rows 0 to 7, 3 columns, Note, Track 1 to Volume, Track 2".</summary>
        public static string SelectionText(PatternVM pattern, Selection s)
        {
            var tl = s.Bounds.Item1;
            var br = s.Bounds.Item2;
            int r1 = Row(pattern, tl), r2 = Row(pattern, br);
            var rows = r1 == r2 ? $"row {r1}" : $"rows {r1} to {r2}";
            int columns = 1;
            var cd = tl;
            while (!(cd.ColumnSet == br.ColumnSet && cd.Column == br.Column) && columns < 10000)
            {
                var next = cd.RightColumn;
                if (next.ColumnSet == cd.ColumnSet && next.Column == cd.Column)
                    break;      // the last column
                cd = next;
                columns++;
            }
            return columns == 1
                ? $"{rows}, {ColumnName(pattern, tl)}"
                : $"{rows}, {columns} columns, {ColumnName(pattern, tl)} to {ColumnName(pattern, br)}";
        }

        /// <summary>The result of a command the user gave (keys or menu): spoken even while a menu has the focus.</summary>
        public void Tell(string text) => ScreenReader.Announce(text);

        /// <summary>Row number as spoken (from 0, as in the editor).</summary>
        public static int RowOf(PatternVM pattern, Digit p) => Row(pattern, p);

        /// <summary>Speak the value written at <paramref name="p"/> (after an edit).</summary>
        public void ValueEntered(PatternVM pattern, Digit p)
        {
            if (pattern == null || !control.IsKeyboardFocusWithin)
                return;

            // Read the value once the edit (an undoable action group) has fully completed.
            control.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    ScreenReader.Announce(Value(pattern, p));
                }
                catch
                {
                    // The pattern may have changed under us (e.g. undo); nothing to say then.
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>After Insert/Delete (or Shift+Enter / Shift+Backspace): say what happened and what is now under the cursor.</summary>
        public void RowInsertedOrDeleted(PatternVM pattern, bool deleted, bool wholeTrack)
        {
            if (pattern == null || !control.IsKeyboardFocusWithin)
                return;
            var what = (deleted ? "Deleted row" : "Inserted row") + (wholeTrack ? "" : " in column");
            control.Dispatcher.BeginInvoke(new Action(() =>
            {
                try { ScreenReader.Announce($"{what}, now {Value(pattern, pattern.CursorPosition)}"); }
                catch { }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>Full description of the cell under the cursor, used when the editor gets focus.</summary>
        public void SpeakFull(PatternVM pattern, string prefix)
        {
            if (pattern == null || pattern.ColumnSets.Count == 0)
            {
                ScreenReader.Announce(prefix);
                return;
            }

            var p = pattern.CursorPosition;
            Remember(pattern, p);
            ScreenReader.Announce($"{prefix}{ColumnName(pattern, p)}, row {Row(pattern, p)}, {Value(pattern, p)}");
        }

        void Remember(PatternVM pattern, Digit p)
        {
            lastPattern = pattern;
            lastPosition = p;
            hasLastPosition = true;
        }

        void UpdateAutomationName(PatternVM pattern)
        {
            var name = pattern.Pattern?.Name;
            var machine = pattern.Pattern?.Machine?.Name;
            AutomationProperties.SetName(control, $"Pattern {name}, {machine}");
        }

        static int Row(PatternVM pattern, Digit p)
        {
            int rowsInBeat = pattern.GetBeat(p).Rows.Count;
            return p.Beat * rowsInBeat + p.RowInBeat;
        }

        static string ColumnName(PatternVM pattern, Digit p)
        {
            var column = pattern.GetColumn(p);
            var columnName = !string.IsNullOrEmpty(column.Label) ? column.Label : column.Description;
            var setName = PlainSetName(pattern, p) ??
                // Track labels are drawn on two lines ("Machine\nTrack 0"); speak them as one phrase.
                Regex.Replace(pattern.GetColumnSet(p).Label ?? string.Empty, @"\s*[\r\n]+\s*", ", ").Trim(' ', ',');
            if (string.IsNullOrEmpty(setName))
                return columnName ?? "column";
            return string.IsNullOrEmpty(columnName) ? setName : $"{columnName}, {setName}";
        }

        /// <summary>
        /// "global settings" or "track 0" for the pattern's own machine; another machine's columns keep its name in front.
        /// Null when the setting is off or the column is not a global or track parameter: the screen label is used.
        /// </summary>
        static string? PlainSetName(PatternVM pattern, Digit p)
        {
            if (!BuzzGUI.Common.Global.AccessibilitySettings.PlainPatternColumnNames)
                return null;
            var column = p.ParameterColumn?.PatternColumn;
            var group = column?.Parameter?.Group;
            if (column == null || group == null)
                return null;
            string? part = group.Type switch
            {
                BuzzGUI.Interfaces.ParameterGroupType.Global => "global settings",
                BuzzGUI.Interfaces.ParameterGroupType.Track => "track " + column.Track,
                _ => null
            };
            if (part == null)
                return null;
            var machine = group.Machine;
            return machine == null || machine == pattern.Pattern?.Machine ? part : machine.Name + ", " + part;
        }

        static readonly Regex NoteRegex = new Regex(@"^([A-G])([-#b])(-?\d+)$", RegexOptions.Compiled);

        static string Value(PatternVM pattern, Digit p)
        {
            var type = pattern.GetValueType(p);
            if (type == ColumnRenderer.BeatValueType.NoValue)
                return "empty";

            var valueString = (pattern.GetValueString(p) ?? string.Empty).Trim();

            if (type == ColumnRenderer.BeatValueType.Note)
            {
                var m = NoteRegex.Match(valueString);
                if (m.Success)
                {
                    var accidental = m.Groups[2].Value switch { "#" => " sharp", "b" => " flat", _ => "" };
                    return $"{m.Groups[1].Value}{accidental} {m.Groups[3].Value}";
                }
                if (valueString.Equals("off", StringComparison.OrdinalIgnoreCase))
                    return "note off";
                return valueString;
            }

            string? description = null;
            try
            {
                var parameter = p.ParameterColumn?.PatternColumn?.Parameter;
                description = parameter?.DescribeValue(pattern.GetValue(p));
            }
            catch
            {
                // Some machines throw for values they don't expect; the raw value is still useful.
            }

            if (string.IsNullOrWhiteSpace(description) || description.Trim() == valueString)
                return valueString;
            return $"{valueString}, {description.Trim()}";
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

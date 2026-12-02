using BuzzGUI.Common;
using BuzzGUI.Common.Actions;
using BuzzGUI.Common.Actions.MachineActions;
using BuzzGUI.Common.Actions.PatternActions;
using BuzzGUI.Common.Actions.SequenceActions;
using BuzzGUI.Common.Actions.SongActions;
using BuzzGUI.Common.InterfaceExtensions;
using BuzzGUI.Interfaces;
using BuzzGUI.SequenceEditor.Actions;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using static BuzzGUI.SequenceEditor.TrackHeaderControl;

namespace BuzzGUI.SequenceEditor
{
    /// <summary>
    /// Interaction logic for UserControl1.xaml
    /// </summary>
    public partial class SequenceEditor : UserControl, INotifyPropertyChanged
	{
        public static SequenceEditor SequenceEditorInstance { get; set; }

		public bool TimeSignatureListInit { get; }
		public bool TimeSignatureListDelete { get; }

        public CursorElement CursorElement { get; private set; }

        ISong song;
		public ISong Song
		{
			get { return song; }
			set
			{
				if (song != null)
				{
					song.SequenceAdded -= song_SequenceAdded;
					song.SequenceRemoved -= song_SequenceRemoved;
					song.SequenceChanged -= song_SequenceChanged;
					song.PropertyChanged -= song_PropertyChanged;
					song.MachineAdded -= song_MachineAdded;
					song.MachineRemoved -= song_MachineRemoved;
					song.Buzz.PropertyChanged -= Buzz_PropertyChanged;
					song.Buzz.PatternEditorActivated -= Buzz_PatternEditorActivated;

					if (viewSettings.TimeSignatureList != null)
					{
                        viewSettings.TimeSignatureList.Changed -= TimeSignatureListChanged;
                        PropertyChanged.Raise(this, "TimeSignatureListDelete");
                    }
				}

				PatternElement.InvalidateResources();

				song = value;

				if (song != null)
				{
					song.SequenceAdded += song_SequenceAdded;
					song.SequenceRemoved += song_SequenceRemoved;
					song.SequenceChanged += song_SequenceChanged;
					song.PropertyChanged += song_PropertyChanged;
					song.MachineAdded += song_MachineAdded;
					song.MachineRemoved += song_MachineRemoved;
					song.Buzz.PropertyChanged += Buzz_PropertyChanged;
					song.Buzz.PatternEditorActivated += Buzz_PatternEditorActivated;

					if (song.Associations.ContainsKey("SequenceEditorViewSettings"))
						viewSettings = (ViewSettings)song.Associations["SequenceEditorViewSettings"];
					else
					{
						viewSettings = new ViewSettings(this);
						song.Associations["SequenceEditorViewSettings"] = viewSettings;
					}
                    viewSettings.TimeSignatureList.Changed += TimeSignatureListChanged;

                    trackSV.ScrollToHorizontalOffset(0);
					trackSV.ScrollToVerticalOffset(0);
					AddAllSequences();
					UpdateWidth();
					cursorElement.Time = 0;
					cursorElement.Row = 0;
					cursorElement.IsActive = false;
					selectionLayer.KillSelection();
					PropertyChanged.RaiseAll(this);
                    PropertyChanged.Raise(this, "TimeSignatureListInit");
                }
			}
		}

		void song_MachineAdded(IMachine m)
		{
			PropertyChanged.Raise(this, "MachineList");

			m.PropertyChanged += Machine_PropertyChanged;
		}

		void song_MachineRemoved(IMachine m)
		{
			PropertyChanged.Raise(this, "MachineList");

			m.PropertyChanged -= Machine_PropertyChanged;
			viewSettings.PatternAssociations.Remove(k => k.Machine == m);
			//viewSettings.PatternAssociationsList.Remove(m);
		}

		void song_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case "SongEnd":
					UpdateWidth();
					break;

				case "LoopStart":
					UpdateWidth();
					break;

				case "LoopEnd":
					UpdateWidth();
					break;

				case "PlayPosition":
					PlayPositionChanged();
					break;

			}
		}

		void Buzz_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case "ActiveView":
					if (Buzz.ActiveView != BuzzView.PatternView)
					{
						ClearEditContext();
					}
					else if (Buzz.ActiveView == BuzzView.PatternView)
					{
                        UpdateWidth();
                        cursorElement.BringIntoView();
                        UpdateSelectedRow();

                        Global.Buzz.ActivatePatternEditor(); // Always focus pattern editor
                    }
					break;
			}
		}

		void Machine_PropertyChanged(object sender, PropertyChangedEventArgs e)
		{
			var m = sender as IMachine;

			if (e.PropertyName == "Patterns")
			{
				viewSettings.PatternAssociations.Remove(k => k.Machine == m && !m.Patterns.Contains(k));
			}
		}

		void Buzz_PatternEditorActivated()
		{
			ClearEditContext();
		}

		void AddAllSequences()
		{
			trackStack.Children.Clear();
			trackHeaderStack.Children.Clear();
			for (int i = 0; i < song.Sequences.Count; i++) AddSequence(i);
			TrackCountChanged();
		}

		void AddSequence(int i)
		{
			trackStack.Children.Insert(i, new TrackControl(this) { ViewSettings = viewSettings, Height = viewSettings.TrackHeight, HorizontalAlignment = HorizontalAlignment.Left, Sequence = song.Sequences[i] });
			trackHeaderStack.Children.Insert(i, new TrackHeaderControl(this) { ViewSettings = viewSettings, Height = viewSettings.TrackHeight, HorizontalAlignment = HorizontalAlignment.Left, Resources = this.Resources, Sequence = song.Sequences[i] });

		}

		void song_SequenceAdded(int i, ISequence seq)
		{
			AddSequence(i);
			TrackCountChanged();
		}

		void song_SequenceRemoved(int i, ISequence seq)
		{
			trackStack.Children.RemoveAt(i);
			(trackHeaderStack.Children[i] as TrackHeaderControl).Sequence = null;
			trackHeaderStack.Children.RemoveAt(i);
			TrackCountChanged();
		}

		void song_SequenceChanged(int i, ISequence seq)
		{
            (trackStack.Children[i] as TrackControl).Sequence = seq;
			(trackHeaderStack.Children[i] as TrackHeaderControl).Sequence = seq;
		}

		// Said after the closing menu has given the focus back, which speaks the cursor.
		void AnnounceAddedTrack() => Dispatcher.BeginInvoke(new Action(() =>
		    speech?.Announce($"Added {speech.DescribeTrack(song.Sequences.Count - 1)}")), System.Windows.Threading.DispatcherPriority.ContextIdle);

		void TrackCountChanged()
		{
			viewSettings.TrackCount = trackStack.Children.Count;
			int tc = trackStack.Children.Count;
			tc = Math.Min(tc, (int)(SystemParameters.FullPrimaryScreenHeight / viewSettings.TrackHeight * 2 / 3));		// limit to 2/3 of screen height

			double mh = viewSettings.TrackHeight * tc + SystemParameters.HorizontalScrollBarHeight + 3;
			double th = mh + 20 + 5;

			resizeGrid.RowDefinitions[0].MaxHeight = th;

			if (resizeGrid.RowDefinitions[0].Height.Value != 0)		// resize if view is not hidden by the user
				resizeGrid.RowDefinitions[0].Height = new GridLength(th);

			double vh = viewSettings.TrackHeight * trackStack.Children.Count + 1;
			trackViewGrid.Height = vh;
			trackHeaderStack.Height = vh;

			selectionLayer.KillSelection();
			clipboard.Clear();

			if (cursorElement.Row >= viewSettings.TrackCount)
				cursorElement.Row = viewSettings.TrackCount - 1;
			else if (cursorElement.Row < 0 && viewSettings.TrackCount > 0)
			    cursorElement.Row = 0;       // the last track was deleted and one came back (undo): the keyboard was dead
		}

		void SetMarkerPosition(MarkerControl m, int p)
		{
			Canvas.SetLeft(m, p * viewSettings.TickWidth - Math.Floor(playPosMarker.ActualWidth / 2));
		}

		void PlayPositionChanged()
		{
			SetMarkerPosition(playPosMarker, song.PlayPosition);
		}

		void UpdateWidth()
		{
			viewSettings.SongEnd = song.SongEnd;
			SetMarkerPosition(songEndMarker, song.SongEnd);

			SetMarkerPosition(loopStartMarker, song.LoopStart);
			loopStartMarker.Visibility = song.LoopStart != 0 ? Visibility.Visible : Visibility.Hidden;

			SetMarkerPosition(loopEndMarker, song.LoopEnd);

			int maxt = Math.Max(song.SongEnd, CursorRightTime);
			double w = viewSettings.TickWidth * maxt + 1;

			timeLineElement.Width = w;
			trackStack.Width = w;
			markerCanvas.Width = w;

			selectionLayer.UpdateVisual();

			timeLineElement.InvalidateVisual();
		}

		TrackHeaderControl SelectedTrackHeader
		{
			get
			{
				if (trackHeaderStack.Children.Count == 0 || cursorElement.Row < 0 || cursorElement.Row >= trackHeaderStack.Children.Count) return null;
				return trackHeaderStack.Children[cursorElement.Row] as TrackHeaderControl;
			}
		}

		ISequence SelectedSequence { get { return SelectedTrackHeader != null ? SelectedTrackHeader.Sequence : null; } }

		int CursorRow { get { return cursorElement.Row; } }
		int CursorTime { get { return cursorElement.Time; } }
		int CursorSpan { get { return viewSettings.TimeSignatureList.GetBarLengthAt(cursorElement.Time); } }
		int CursorRightTime { get { return CursorTime + CursorSpan; } }

		IPattern GetPatternAt(int time, int row)
		{
			if (row >= song.Sequences.Count) return null;
			return song.Sequences[row].Events.Where(e => time >= e.Key && time < e.Key + e.Value.Span).Select(e => e.Value.Pattern).FirstOrDefault();
		}

		IPattern CursorPattern { get { return GetPatternAt(cursorElement.Time, cursorElement.Row); } }

		// ---- Screen reader support (see SequenceCursorSpeech). Same as in the Modern Sequence Editors.
        SequenceCursorSpeech speech = null!;
        DateTime focusLeftAt = DateTime.MinValue;

        public ICommand PlaceEventCommand { get; private set; } = null!;
        public ICommand InsertBarCommand { get; private set; } = null!;
        public ICommand DeleteBarCommand { get; private set; } = null!;
        public ICommand EditPatternCommand { get; private set; } = null!;
        public ICommand EditEnvelopesCommand { get; private set; } = null!;
        public ICommand MuteTrackCommand { get; private set; } = null!;
        public ICommand SoloTrackCommand { get; private set; } = null!;

        /// <summary>"Place Pattern" submenu: the selected track's patterns with the key that places them.</summary>
        public IEnumerable<MenuItemVM> PlacePatternMenuItems
        {
            get
            {
                if (SelectedTrackHeader == null)
                    return Enumerable.Empty<MenuItemVM>();
                return SelectedTrackHeader.PatternList
                    .Select(i => new MenuItemVM { Text = i.Pattern.Name, GestureText = i.Char.ToString(), Command = PlaceEventCommand, CommandParameter = i.Pattern })
                    .ToList();
            }
        }

        void PlaceEvent(object what)
        {
            if (SelectedSequence == null)
                return;

            int editTime = CursorTime, editTrack = CursorRow;
            using (speech.Suppress())
            {
                switch (what)
                {
                    case IPattern p:
                        Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.PlayPattern, p)));
                        MoveCursor(CursorTime + p.Length, CursorRow);
                        break;
                    case "Break":
                        Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.Break)));
                        MoveCursorDelta(1, 0, int.MaxValue, false);
                        break;
                    case "Mute":
                        Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.Mute)));
                        MoveCursorDelta(1, 0, int.MaxValue, false);
                        break;
                    case "Thru":
                        Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.Thru)));
                        MoveCursorDelta(1, 0, int.MaxValue, false);
                        break;
                    case "Clear":
                        Do(new ClearAction(SelectedSequence, CursorTime, CursorSpan));
                        MoveCursorDelta(1, 0, int.MaxValue, false);
                        break;
                }
            }
            speech.Entered(editTrack, editTime, CursorTime);
        }

        void InitScreenReaderSupport()
        {
            PlaceEventCommand = new SimpleCommand { CanExecuteDelegate = x => SelectedSequence != null, ExecuteDelegate = PlaceEvent };
            InsertBarCommand = new SimpleCommand
            {
                CanExecuteDelegate = x => SelectedSequence != null,
                ExecuteDelegate = x =>
                {
                    Do(new InsertOrDeleteAction(SelectedSequence, CursorTime, CursorSpan, true));
                    speech.InsertedOrDeleted(CursorRow, CursorTime, false, false);
                }
            };
            DeleteBarCommand = new SimpleCommand
            {
                CanExecuteDelegate = x => SelectedSequence != null,
                ExecuteDelegate = x =>
                {
                    Do(new InsertOrDeleteAction(SelectedSequence, CursorTime, CursorSpan, false));
                    speech.InsertedOrDeleted(CursorRow, CursorTime, true, false);
                }
            };
            EditPatternCommand = new SimpleCommand
            {
                CanExecuteDelegate = x => SelectedSequence != null && SelectPatternCommand.CanExecute(null),
                ExecuteDelegate = x => SelectPatternCommand.Execute(false)   // false: always the pattern editor
            };
            EditEnvelopesCommand = new SimpleCommand
            {
                CanExecuteDelegate = x => BuzzGUI.Common.Accessibility.PatternEnvelopeEditing.CanEdit(CursorPattern),
                ExecuteDelegate = x => BuzzGUI.Common.Accessibility.PatternEnvelopeEditing.TryEdit(CursorPattern)
            };
            MuteTrackCommand = new SimpleCommand { CanExecuteDelegate = x => SelectedSequence != null, ExecuteDelegate = x => SelectedSequence.Machine.IsMuted ^= true };
            SoloTrackCommand = new SimpleCommand { CanExecuteDelegate = x => SelectedSequence != null, ExecuteDelegate = x => SelectedSequence.Machine.IsSoloed ^= true };
            mainGrid.ContextMenu.Opened += (sender, e) => PropertyChanged.Raise(this, "PlacePatternMenuItems");

            speech = new SequenceCursorSpeech(this, () => song, () => viewSettings?.TimeSignatureList);

            // Tab goes editor -> Add track -> Zoom (-> Patterns) and wraps back to the editor.
            this.PreviewKeyDown += (sender, e) =>
            {
                if (e.Key != Key.Tab || (Keyboard.Modifiers != ModifierKeys.None && Keyboard.Modifiers != ModifierKeys.Shift))
                    return;

                bool back = Keyboard.Modifiers == ModifierKeys.Shift;
                if (Keyboard.FocusedElement == this)
                {
                    MoveFocus(new TraversalRequest(back ? FocusNavigationDirection.Last : FocusNavigationDirection.First));
                }
                else if (Keyboard.FocusedElement is UIElement current)
                {
                    current.MoveFocus(new TraversalRequest(back ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
                    if (!IsKeyboardFocusWithin || Keyboard.FocusedElement == current)
                        Focus();
                }
                e.Handled = true;
            };

            this.GotKeyboardFocus += (sender, e) =>
            {
                if (e.NewFocus == this && e.OldFocus is DependencyObject old && old != this && IsAncestorOf(old))
                {
                    speech.Reset();
                    speech.CursorMoved(CursorRow, CursorTime);
                }
            };

            this.IsKeyboardFocusWithinChanged += (sender, e) =>
            {
                if ((bool)e.NewValue)
                {
                    if ((DateTime.Now - focusLeftAt).TotalSeconds < 5)
                    {
                        speech.Reset();
                        speech.CursorMoved(CursorRow, CursorTime);
                    }
                    else
                    {
                        speech.SpeakFull(CursorRow, CursorTime);
                    }
                }
                else
                {
                    focusLeftAt = DateTime.Now;
                }
            };
        }

        static ViewSettings viewSettings;
		public static ViewSettings ViewSettings
		{
			get 
			{
				return viewSettings; 
			}
		}

		public void SetVisibility(bool visible)
		{
			// only hide the grid that contains PatternElements to keep layout working
			trackViewGrid.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
		}

		public void PlayCursor()
		{
			song.PlayPosition = CursorTime;
			song.Buzz.Playing = true;
		}

		public IBuzz Buzz { get; set; }

		public ResourceDictionary ResourceDictionary { get; private set; }
		SequenceClipboard clipboard = new SequenceClipboard();

		void GeneralSettings_PropertyChanged(object sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case "WPFIdealFontMetrics":
					PropertyChanged.Raise(this, "TextFormattingMode");
					break;
			}

		}

		public static SequenceEditorSettings Settings = new SequenceEditorSettings();
		public SequenceEditorSettings BindableSettings { get { return Settings; } }

		void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case "PatternBoxLook":
					PatternElement.InvalidateResources();
					foreach (TrackControl tc in trackStack.Children) tc.EventsChanged();
					break;

				case "PatternBoxColors":
					PatternElement.InvalidateResources();
					foreach (TrackControl tc in trackStack.Children) tc.EventsChanged();
					break;

				case "TimelineNumbers":
					timeLineElement.InvalidateVisual();
					break;

				case "HideEditor":
					if (Settings.HideEditor)
						resizeGrid.RowDefinitions[0].Height = new GridLength(0);
					else if (resizeGrid.RowDefinitions[0].Height.Value == 0)
						resizeGrid.RowDefinitions[0].Height = new GridLength(resizeGrid.RowDefinitions[0].MaxHeight);

					break;
			}
		}

		public ICommand AddTrackCommand { get; private set; }
		public ICommand DeleteTrackCommand { get; private set; }
		public ICommand MoveTrackUpCommand { get; private set; }
		public ICommand MoveTrackDownCommand { get; private set; }
		public ICommand SetStartCommand { get; private set; }
		public ICommand SetEndCommand { get; private set; }
		public ICommand SetTimeSignatureCommand { get; private set; }
		public ICommand SelectPatternCommand { get; private set; }
		public ICommand InsertAllCommand { get; private set; }
		public ICommand DeleteAllCommand { get; private set; }
		public ICommand CutCommand { get; private set; }
		public ICommand CopyCommand { get; private set; }
		public ICommand PasteCommand { get; private set; }
		public ICommand UndoCommand { get; private set; }
		public ICommand RedoCommand { get; private set; }
		public ICommand SettingsCommand { get; private set; }
		public ICommand SetPatternColorCommand { get; private set; }
		public ICommand ExportTrackMIDICommand { get; private set; }
		public ICommand ExportSongMIDICommand { get; private set; }
        public ICommand ImportMIDITrackCommand { get; private set; }

        DispatcherTimer DispatcherTimerHold { get; set; }
        HoldDragHelper HoldSequenceEventHelper { get; set; }

        public bool ControlPressed { get; }


        public SequenceEditor(IBuzz buzz, ResourceDictionary rd)
		{
			Buzz = buzz;
			Global.GeneralSettings.PropertyChanged += new PropertyChangedEventHandler(GeneralSettings_PropertyChanged);
			Settings.PropertyChanged += Settings_PropertyChanged;
			SettingsWindow.AddSettings("Sequence Editor", Settings);
			Buzz.OpenSong += Buzz_OpenSong;
			Buzz.SaveSong += Buzz_SaveSong;
			ResourceDictionary = rd;
			this.DataContext = this;
			if (rd != null) this.Resources.MergedDictionaries.Add(rd);
			InitializeComponent();
            InitScreenReaderSupport();

			SequenceEditorInstance = this;
			CursorElement = cursorElement;

            loopStartMarker.rectangle.Style = TryFindResource("LoopStartMarkerRectangleStyle") as Style;
			loopEndMarker.rectangle.Style = TryFindResource("LoopEndMarkerRectangleStyle") as Style;
			songEndMarker.rectangle.Style = TryFindResource("SongEndMarkerRectangleStyle") as Style;
			playPosMarker.rectangle.Style = TryFindResource("PlayPositionMarkerRectangleStyle") as Style;

			trackViewGrid.Visibility = Visibility.Collapsed;

            DispatcherTimerHold = new DispatcherTimer();
            DispatcherTimerHold.Interval = TimeSpan.FromMilliseconds(500);
            DispatcherTimerHold.Tick += (sender, e) =>
            {
                DispatcherTimerHold.Stop();

                Point p = Mouse.GetPosition(trackStack);
                int row = GetRowAt(p.Y);
                int time = GetTimeAt(p.X);
                int snapTime = SequenceEditor.ViewSettings.TimeSignatureList.Snap(time, int.MaxValue);

                while (snapTime >= 0)
                {
                    snapTime = SequenceEditor.ViewSettings.TimeSignatureList.Snap(snapTime, int.MaxValue);
                    if (SelectedSequence.Events.ContainsKey(snapTime))
                        break;

                    snapTime--;
                }

                if (snapTime >= 0)
                {
                    HoldSequenceEventHelper.Reset(SelectedSequence, row, Song);
                    HoldSequenceEventHelper.IsHolding = true;
                    HoldSequenceEventHelper.SetDraggedSequenceEvent(snapTime);
                    HoldSequenceEventHelper.SetDragOffset(time - snapTime);
                    Mouse.OverrideCursor = Cursors.Hand;
                    selectionLayer.EndSelect();
                }
            };

            HoldSequenceEventHelper = new HoldDragHelper();
            PatResizeHelper = new PatternResizeHelper();

            // Animate PatResizeHelper
            var myDoubleAnimation = new DoubleAnimation();
            myDoubleAnimation.From = 0.0;
            myDoubleAnimation.To = 1000.0;
            myDoubleAnimation.Duration = new Duration(TimeSpan.FromSeconds(60));
            myDoubleAnimation.AutoReverse = true;
            Storyboard myStoryboard = new Storyboard();
            myStoryboard.Children.Add(myDoubleAnimation);
            Storyboard.SetTargetName(myDoubleAnimation, resizeRect.Name);
            Storyboard.SetTargetProperty(myDoubleAnimation, new PropertyPath(Rectangle.StrokeDashOffsetProperty));
            myStoryboard.Begin(resizeRect);

            trackSV.ScrollChanged += (sender, e) => 
			{
				timelineSV.ScrollToHorizontalOffset(e.HorizontalOffset);
				markerSV.ScrollToHorizontalOffset(e.HorizontalOffset);
				trackHeaderSV.ScrollToVerticalOffset(e.VerticalOffset);
			};

            trackHeaderSV.ScrollChanged += (sender, e) =>
            {
                if (e.VerticalOffset != trackSV.VerticalOffset)
                    trackSV.ScrollToVerticalOffset(e.VerticalOffset);
            };

            timelineSV.PreviewMouseWheel += (sender, e) =>
            {
                trackSV.ScrollToVerticalOffset(trackSV.VerticalOffset + e.Delta / -7.0);
                e.Handled = true;
            };

            this.GotKeyboardFocus += (sender, e) =>
			{
				Buzz.EditContext = viewSettings.EditContext;
				buzz.NewSequenceEditorActivated();
				cursorElement.IsActive = true;
				e.Handled = true;
			};

			this.LostKeyboardFocus += (sender, e) =>
			{
				//Buzz.EditContext = null;
				cursorElement.IsActive = false;
				e.Handled = true;
			};

			this.PreviewKeyDown += (sender, e) =>
            {
                // Context menu from the keyboard; before the "no track" check so an empty song can get a track.
                if (e.Key == Key.Apps ||
                    (e.Key == Key.System && e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) ||
                    (e.Key == Key.Return && Keyboard.Modifiers == ModifierKeys.Control))
                {
                    mainGrid.ContextMenu.DataContext = this;
                    mainGrid.ContextMenu.PlacementTarget = cursorElement;
                    mainGrid.ContextMenu.IsOpen = true;
                    e.Handled = true;
                    return;
                }

                if (SelectedSequence == null) return;

                if (e.Key == Key.LeftCtrl || e.Key == Key.LeftCtrl)
                {
                    PropertyChanged.Raise(this, "ControlPressed");
                }

                if (Keyboard.Modifiers == ModifierKeys.None || Keyboard.Modifiers == ModifierKeys.Shift)
				{
					if (e.Key == Key.Right)
					{
						MoveCursorDelta(1, 0, int.MaxValue, Keyboard.Modifiers == ModifierKeys.Shift);
						e.Handled = true;
					}
					else if (e.Key == Key.Left)
					{
						MoveCursorDelta(-1, 0, int.MaxValue, Keyboard.Modifiers == ModifierKeys.Shift);
						e.Handled = true;
					}
					else if (e.Key == Key.Down)
					{
						MoveCursorDelta(0, 1, int.MaxValue, Keyboard.Modifiers == ModifierKeys.Shift);
						e.Handled = true;
					}
					else if (e.Key == Key.Up)
					{
						MoveCursorDelta(0, -1, int.MaxValue, Keyboard.Modifiers == ModifierKeys.Shift);
						e.Handled = true;
					}
					else if (e.Key == Key.PageDown)
					{
						MoveCursorDelta(16, 0, int.MaxValue, Keyboard.Modifiers == ModifierKeys.Shift);
						e.Handled = true;
					}
					else if (e.Key == Key.PageUp)
					{
						MoveCursorDelta(-16, 0, int.MaxValue, Keyboard.Modifiers == ModifierKeys.Shift);
						e.Handled = true;
					}
					else if (e.Key == Key.Home)
					{
						if (CursorTime > 0)
							MoveCursorDelta(-int.MaxValue, 0, int.MaxValue, Keyboard.Modifiers == ModifierKeys.Shift);
						else
							MoveCursorDelta(0, -int.MaxValue, int.MaxValue, Keyboard.Modifiers == ModifierKeys.Shift);

						e.Handled = true;
					}
					else if (e.Key == Key.End)
					{
						if (CursorTime != viewSettings.LastCellTime)
							MoveCursorDelta(int.MaxValue, 0, song.SongEnd, Keyboard.Modifiers == ModifierKeys.Shift);
						else
							MoveCursorDelta(0, int.MaxValue, song.SongEnd, Keyboard.Modifiers == ModifierKeys.Shift);

						e.Handled = true;
					}

				}

				if (Keyboard.Modifiers == ModifierKeys.None)
				{
					if (e.Key == Key.Insert)
					{
						Do(new InsertOrDeleteAction(SelectedSequence, CursorTime, CursorSpan, true));
                        speech.InsertedOrDeleted(CursorRow, CursorTime, false, false);
						e.Handled = true;
					}
					else if (e.Key == Key.Delete)
					{
						Do(new InsertOrDeleteAction(SelectedSequence, CursorTime, CursorSpan, false));
                        speech.InsertedOrDeleted(CursorRow, CursorTime, true, false);
						e.Handled = true;
					}
					else if (e.Key == Key.Return)
					{
						if (SelectPatternCommand.CanExecute(null)) SelectPatternCommand.Execute(null);
						e.Handled = true;
					}
					else if (e.Key == Key.Back)
                    {
                        int oldct = CursorTime;
                        using (speech.Suppress())
                        {
                            MoveCursorDelta(-1, 0, int.MaxValue, false);
                            if (CursorTime < oldct) Do(new ClearAction(SelectedSequence, CursorTime, CursorSpan));
                        }
                        if (CursorTime < oldct) speech.Cleared(CursorRow, CursorTime);
                        e.Handled = true;
                    }
				}
				else if (Keyboard.Modifiers == ModifierKeys.Shift)
				{
					if (e.Key == Key.Return)
                    {
                        // Screen reader safe twin of Insert (the NVDA and JAWS key). F4 opens the sequence view.
                        Do(new InsertOrDeleteAction(SelectedSequence, CursorTime, CursorSpan, true));
                        speech.InsertedOrDeleted(CursorRow, CursorTime, false, false);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.Back)
                    {
                        Do(new InsertOrDeleteAction(SelectedSequence, CursorTime, CursorSpan, false));
                        speech.InsertedOrDeleted(CursorRow, CursorTime, true, false);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.OemComma)
                    {
                        Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.Off)));
                        MoveCursorDelta(1, 0, int.MaxValue, false);
                    }
                }
				else if (Keyboard.Modifiers == ModifierKeys.Control)
				{
					if (e.Key == Key.M)
					{
						SelectedSequence.Machine.IsMuted ^= true;
						e.Handled = true;
					}
					else if (e.Key == Key.L)
					{
						SelectedSequence.Machine.IsSoloed ^= true;
						e.Handled = true;
					}
					else if (e.Key == Key.Return)
					{
						mainGrid.ContextMenu.DataContext = this;
						mainGrid.ContextMenu.IsOpen = true;
						e.Handled = true;
					}
					else if (e.Key == Key.Up)
					{
						if (MoveTrackUpCommand.CanExecute(null)) MoveTrackUpCommand.Execute(null); else speech?.Announce("Already the first track");
						e.Handled = true;
					}
					else if (e.Key == Key.Down)
					{
						if (MoveTrackDownCommand.CanExecute(null)) MoveTrackDownCommand.Execute(null); else speech?.Announce("Already the last track");
						e.Handled = true;
					}
                }
			};

			this.PreviewTextInput += (sender, e) =>
			{
                int editTime = CursorTime, editTrack = CursorRow;
                using (speech.Suppress())
                {
				if (e.Text.Length == 1 && SelectedTrackHeader != null)
				{
					var p = SelectedTrackHeader.GetPatternByChar(e.Text[0]);
					if (p != null)
					{
						Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.PlayPattern, p)));
						MoveCursor(CursorTime + CursorPattern.Length, CursorRow);
					}
					else if (e.Text[0] == ',')
					{
						Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.Break)));
						MoveCursorDelta(1, 0, int.MaxValue, false);
					}
					else if (e.Text[0] == '-')
					{
						Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.Mute)));
						MoveCursorDelta(1, 0, int.MaxValue, false);
					}
					else if (e.Text[0] == '_')
					{
						Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.Thru)));
						MoveCursorDelta(1, 0, int.MaxValue, false);
					}
                    else if (e.Text[0] == '.')
					{
						Do(new ClearAction(SelectedSequence, CursorTime, CursorSpan));
						MoveCursorDelta(1, 0, int.MaxValue, false);
					}
				}
                }
                if (CursorTime != editTime)
                    speech.Entered(editTrack, editTime, CursorTime);
            };

			AddTrackCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => true,
				ExecuteDelegate = machine => { Do(new AddSequenceAction(machine as IMachine)); AnnounceAddedTrack(); }
			};

			DeleteTrackCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => SelectedSequence != null,
				ExecuteDelegate = x => 
				{
					//if (MessageBox.Show("Sure?", "Delete Track " + SelectedSequence.Machine.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
					{
						var gone = speech?.DescribeTrack(CursorRow);
                        Do(new DeleteSequenceAction(SelectedSequence));
                        using (speech?.Suppress()) MoveCursor(CursorTime, 0);
                        speech?.Announce($"Deleted {gone}. Now {speech?.DescribeTrack(CursorRow)}");
					}
					Focus();
				}
			};

			MoveTrackUpCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => SelectedSequence != null && CursorRow > 0,
				ExecuteDelegate = x =>
				{
					Do(new SwapSequencesAction(SelectedSequence, song.Sequences[CursorRow - 1]));
					using (speech?.Suppress()) MoveCursorDelta(0, -1, int.MaxValue, false); speech?.Announce($"Moved, now {speech.DescribeTrack(CursorRow)}");
				}
			};

			MoveTrackDownCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => song != null && SelectedSequence != null && CursorRow < song.Sequences.Count - 1,
				ExecuteDelegate = x =>
				{
					Do(new SwapSequencesAction(SelectedSequence, song.Sequences[CursorRow + 1]));
					using (speech?.Suppress()) MoveCursorDelta(0, 1, int.MaxValue, false); speech?.Announce($"Moved, now {speech.DescribeTrack(CursorRow)}");
				}
			};

			SetStartCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => true,
				ExecuteDelegate = x =>
				{
					Do(new SetMarkerAction(song, SongMarkers.LoopStart, CursorTime)); speech?.MarkerSet("Loop start", CursorTime);
				}
			};

			SetEndCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => true,
				ExecuteDelegate = x =>
				{
					int t = CursorRightTime;

					using (new ActionGroup(viewSettings.EditContext.ActionStack))
					{
						if (song.LoopEnd != t)
							{ Do(new SetMarkerAction(song, SongMarkers.LoopEnd, t)); speech?.MarkerSet("Loop end", t); }
						else
							{ Do(new SetMarkerAction(song, SongMarkers.SongEnd, t)); speech?.MarkerSet("Song end", t); }
					}

					timeLineElement.InvalidateVisual();

				}
			};

			SetTimeSignatureCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => CursorTime < viewSettings.SongEnd,
				ExecuteDelegate = x =>
				{
					Point p = cursorCanvas.PointToScreen(new Point(Canvas.GetLeft(cursorElement), Canvas.GetTop(cursorElement)));

                    var dpi = VisualTreeHelper.GetDpi(this);
                    StepEditWindow hw = new StepEditWindow(CursorSpan)
                    {
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Left = p.X / dpi.DpiScaleX,
                        Top = p.Y / dpi.DpiScaleY
                    };

                    new WindowInteropHelper(hw).Owner = ((HwndSource)PresentationSource.FromVisual(this)).Handle;

                    if ((bool)hw.ShowDialog())
					{
						Do(new SetTimeSignatureAction(viewSettings.TimeSignatureList, CursorTime, hw.Step));
						cursorElement.Update();
						cursorElement.SetBlinkAnimation(true, false);
					}

					this.Focus();
				}
			};

			SelectPatternCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => SelectedSequence != null,
				ExecuteDelegate = noswitch =>
				{
				    // Envelope Block patterns are envelopes, not rows: Enter opens their envelope editor.
				    if (noswitch == null && BuzzGUI.Common.Accessibility.PatternEnvelopeEditing.TryEdit(CursorPattern))
				        return;

                    //Don't change the pattern editor if the setting is turned off
                    if (Settings.AutoSelectPattern)
                    {
                        var p = CursorPattern;
                        if (p != null)
                            song.Buzz.SetPatternEditorPattern(p);
                        else if (SelectedSequence != null)
                            song.Buzz.SetPatternEditorMachine(SelectedSequence.Machine);
                    }

					if (noswitch == null || !(bool)noswitch)
						song.Buzz.ActivatePatternEditor();
					else
						this.Focus();
				}
			};

			InsertAllCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => SelectedSequence != null,
				ExecuteDelegate = x =>
				{
					using (new ActionGroup(viewSettings.EditContext.ActionStack))
					{
						Do(new TSLInsertOrDeleteAction(viewSettings.TimeSignatureList, CursorTime, CursorSpan, true));

						foreach (var s in song.Sequences)
							Do(new InsertOrDeleteAction(s, CursorTime, CursorSpan, true));

						if (song.SongEnd >= CursorRightTime) Do(new SetMarkerAction(song, SongMarkers.SongEnd, song.SongEnd + CursorSpan));
						if (song.LoopEnd >= CursorRightTime) Do(new SetMarkerAction(song, SongMarkers.LoopEnd, song.LoopEnd + CursorSpan));
						if (song.LoopStart >= CursorRightTime) Do(new SetMarkerAction(song, SongMarkers.LoopStart, song.LoopStart + CursorSpan));
					}

					speech.InsertedOrDeleted(CursorRow, CursorTime, false, true);
                    cursorElement.Update();
				}
			};

			DeleteAllCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => SelectedSequence != null,
				ExecuteDelegate = x =>
				{
					using (new ActionGroup(viewSettings.EditContext.ActionStack))
					{
						Do(new TSLInsertOrDeleteAction(viewSettings.TimeSignatureList, CursorTime, CursorSpan, false));

						foreach (var s in song.Sequences)
							Do(new InsertOrDeleteAction(s, CursorTime, CursorSpan, false));

						if (song.LoopEnd > CursorRightTime) Do(new SetMarkerAction(song, SongMarkers.LoopEnd, song.LoopEnd - CursorSpan));
						if (song.SongEnd > CursorRightTime) Do(new SetMarkerAction(song, SongMarkers.SongEnd, song.SongEnd - CursorSpan));
						if (song.LoopStart > CursorRightTime) Do(new SetMarkerAction(song, SongMarkers.LoopStart, song.LoopStart - CursorSpan));
					}

					speech.InsertedOrDeleted(CursorRow, CursorTime, true, true);
                    cursorElement.Update();
				}
			};

			CutCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => selectionLayer.SelectionNotEmpty,
				ExecuteDelegate = x =>
				{
					{ var sp = SelectionSpan(); Do(new CutOrCopySequenceEventsAction(song, selectionLayer.Rect, clipboard, true)); speech?.CutOrCopied(true, sp.start, sp.end, sp.track, sp.count); }
				}
			};

			CopyCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => selectionLayer.SelectionNotEmpty,
				ExecuteDelegate = x =>
				{
					{ var sp = SelectionSpan(); Do(new CutOrCopySequenceEventsAction(song, selectionLayer.Rect, clipboard, false)); speech?.CutOrCopied(false, sp.start, sp.end, sp.track, sp.count); }
				}
			};

			PasteCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => clipboard.ContainsData && CursorRow == clipboard.FirstTrack,
				ExecuteDelegate = x =>
				{
					Do(new PasteSequenceEventsAction(song, CursorTime, clipboard)); speech?.Pasted(CursorRow, CursorTime);
				}
			};

			UndoCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => viewSettings.EditContext.ActionStack.CanUndo,
				ExecuteDelegate = x => viewSettings.EditContext.ActionStack.Undo()
			};

			RedoCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => viewSettings.EditContext.ActionStack.CanRedo,
				ExecuteDelegate = x => viewSettings.EditContext.ActionStack.Redo()
			};

			SettingsCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => true,
				ExecuteDelegate = x =>
				{
					SettingsWindow.Show(this, "Sequence Editor");
				}
			};

			SetPatternColorCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => true,
				ExecuteDelegate = index =>
				{
					if (CursorPattern == null) return;

					if (!viewSettings.PatternAssociations.ContainsKey(CursorPattern))
						viewSettings.PatternAssociations[CursorPattern] = new PatternEx();

					viewSettings.PatternAssociations[CursorPattern].ColorIndex = (int)index;

					foreach (TrackControl tc in trackStack.Children) tc.EventsChanged();

					PropertyChanged.Raise(this, "PatternAssociations");
				}
			};

			ExportTrackMIDICommand = new SimpleCommand
			{
				CanExecuteDelegate = x => SelectedSequence != null,
				ExecuteDelegate = x => MIDIExporter.ExportMIDI(SelectedSequence)
			};

			ExportSongMIDICommand = new SimpleCommand
			{
				CanExecuteDelegate = x => Song != null,
				ExecuteDelegate = x => MIDIExporter.ExportMIDI(Song)
			};

			ImportMIDITrackCommand = new SimpleCommand
			{
				CanExecuteDelegate = x => SelectedSequence != null,
				ExecuteDelegate = x =>
				{
                    using (new ActionGroup(viewSettings.EditContext.ActionStack))
                    {
                        string pname = SelectedSequence.Machine.GetNewPatternName();
                        Do(new CreatePatternAction(SelectedSequence.Machine, pname, 16));
						var pattern = SelectedSequence.Machine.Patterns.First(p => p.Name == pname);
                        Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.PlayPattern, pattern)));
                        MIDIImporter.ImportMIDISequence(SelectedSequence, pattern);
                    }
                }
			};


            this.InputBindings.Add(new InputBinding(DeleteTrackCommand, new KeyGesture(Key.Delete, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(SetStartCommand, new KeyGesture(Key.B, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(SetEndCommand, new KeyGesture(Key.E, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(SetTimeSignatureCommand, new KeyGesture(Key.T, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(InsertAllCommand, new KeyGesture(Key.I, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(DeleteAllCommand, new KeyGesture(Key.D, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(CutCommand, new KeyGesture(Key.X, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(CopyCommand, new KeyGesture(Key.C, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(PasteCommand, new KeyGesture(Key.V, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(UndoCommand, new KeyGesture(Key.Z, ModifierKeys.Control)));
			this.InputBindings.Add(new InputBinding(RedoCommand, new KeyGesture(Key.Y, ModifierKeys.Control)));

            new Dragger
            {
                Element = trackViewGrid,
                Gesture = new DragMouseGesture { Button = MouseButton.Left },
                Mode = DraggerMode.Absolute,
                BeginDrag = (p, alt, cc) =>
                {
                    trackViewGrid.Focus();
                    int row = GetRowAt(p.Y);
                    int time = GetTimeAt(p.X);
                    MoveCursor(time, row);
                    selectionLayer.BeginSelect(new Point(time, row));

                    HoldSequenceEventHelper.IsHolding = false;
                    if (GetSequenceEventAt(time, row) != null)
                        DispatcherTimerHold.Start();
                },
                Drag = p =>
                {
                    DispatcherTimerHold.Stop();

                    int row = GetRowAt(p.Y);
                    int time = GetTimeAt(p.X);

                    if (HoldSequenceEventHelper.IsHolding)
                    {
                        HoldSequenceEventHelper.Update(time, row);
                        Point po = Mouse.GetPosition(trackSV);
                        if (po.Y > trackSV.ActualHeight - SystemParameters.HorizontalScrollBarHeight && PatResizeHelper.DelayCompleted)
                        {
                            trackSV.ScrollToVerticalOffset(trackSV.VerticalOffset + viewSettings.TickWidth * Settings.ResizeSnap);
                            UpdateWidth();
                            PatResizeHelper.StartDelay();
                        }
                        else if (po.Y < 0 && PatResizeHelper.DelayCompleted)
                        {

                            trackSV.ScrollToVerticalOffset(trackSV.VerticalOffset - viewSettings.TickWidth * Settings.ResizeSnap);
                            UpdateWidth();
                            PatResizeHelper.StartDelay();
                        }
                    }
                    else
                    {
                        selectionLayer.UpdateSelect(new Point(time, row));
                    }
                },
                EndDrag = p =>
                {
                    selectionLayer.EndSelect();
                    DispatcherTimerHold.Stop();
                    HoldSequenceEventHelper.IsHolding = false;
                    Mouse.OverrideCursor = null;
                }
            };

            trackViewGrid.MouseLeftButtonDown += (sender, e) =>
            {
                if (CursorRow < 0) return;

                if (e.ClickCount == 2 && Keyboard.Modifiers != ModifierKeys.Shift && Keyboard.Modifiers != ModifierKeys.Control)
                {
                    if (CursorPattern != null)
                    {
                        Buzz.ActiveView = BuzzView.PatternView;
                        Buzz.ActivatePatternEditor();
                    }
                    if (CursorPattern == null)
                    {
                        using (new ActionGroup(viewSettings.EditContext.ActionStack))
                        {
                            string pname = SelectedSequence.Machine.GetNewPatternName();
                            Do(new CreatePatternAction(SelectedSequence.Machine, pname, Global.GeneralSettings.PatternLength));
                            Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.PlayPattern, SelectedSequence.Machine.Patterns.First(p => p.Name == pname))));
                        }
                    }
                    else if (!Settings.AutoSelectPattern)
                    {
                        if (SelectPatternCommand.CanExecute(null)) SelectPatternCommand.Execute(null);
                    }

                    e.Handled = true;
                }
            };

            trackViewGrid.MouseRightButtonDown += (sender, e) =>
            {

                var p = e.GetPosition(trackViewGrid);
                trackViewGrid.Focus();
                int row = GetRowAt(p.Y);
                int time = GetTimeAt(p.X);
                MoveCursor(time, row);

                //UpdateMenu();
            };

            trackViewGrid.PreviewMouseMove += (sender, e) =>
            {
                if (PatResizeHelper.Resizing)
                {
                    if (Mouse.LeftButton == MouseButtonState.Pressed)
                    {
                        PatResizeHelper.Update(resizeRect, e.GetPosition(trackViewGrid));
                        Mouse.OverrideCursor = Cursors.SizeWE;

                        // Scroll down if mouse goes below visible area. Not working.
                        Point p = e.GetPosition(trackSV);
                        if (p.Y > trackSV.ActualHeight - SystemParameters.HorizontalScrollBarHeight && PatResizeHelper.DelayCompleted)
                        {

                            trackSV.ScrollToVerticalOffset(trackSV.VerticalOffset + viewSettings.TickWidth * Settings.ResizeSnap);
                            UpdateWidth();
                            PatResizeHelper.StartDelay();
                        }
                        else if (p.Y < 0 && PatResizeHelper.DelayCompleted)
                        {

                            trackSV.ScrollToVerticalOffset(trackSV.VerticalOffset - viewSettings.TickWidth * Settings.ResizeSnap);
                            UpdateWidth();
                            PatResizeHelper.StartDelay();
                        }

                        double w = Canvas.GetLeft(resizeRect) + resizeRect.ActualWidth;
                        int time = GetTimeAt(w);
                        if (time > Song.SongEnd)
                            Song.SongEnd = time;
                    }
                    else
                    {
                        Mouse.OverrideCursor = null;
                        PatResizeHelper.Stop();
                    }
                }
            };

            trackViewGrid.PreviewMouseLeftButtonUp += (sender, e) =>
            {
                if (PatResizeHelper.Resizing)
                {
                    Mouse.OverrideCursor = null;
                    trackViewGrid.ReleaseMouseCapture();
                    PatResizeHelper.Stop();

                    if (PatResizeHelper.PatternResizeMode == PatternResizeMode.Right)
                    {
                        Do(new SetLengthAction(PatResizeHelper.SequenceEvent.Pattern, (int)(resizeRect.Width / ViewSettings.TickWidth)));
                    }
                    else if (PatResizeHelper.PatternResizeMode == PatternResizeMode.Left)
                    {
                        int time = PatResizeHelper.OriginalSnapTime;
                        int newTime = (int)(Canvas.GetLeft(resizeRect) / ViewSettings.TickWidth);
                        newTime = newTime < 0 ? 0 : newTime;

                        SequenceEditor.ViewSettings.EditContext.ActionStack.BeginActionGroup();
                        Do(new ClearAction(PatResizeHelper.TrackControl.Sequence, time, PatResizeHelper.SequenceEvent.Span));
                        Do(new SetEventAction(PatResizeHelper.TrackControl.Sequence, newTime, PatResizeHelper.SequenceEvent));
                        Do(new SetLengthAction(PatResizeHelper.SequenceEvent.Pattern, (int)(resizeRect.Width / ViewSettings.TickWidth)));
                        SequenceEditor.ViewSettings.EditContext.ActionStack.EndActionGroup();
                    }
                }
            };

            this.SizeChanged += (sender, e) =>
			{
				double mh = Math.Max(0, mainGrid.RowDefinitions[0].ActualHeight + mainGrid.RowDefinitions[1].ActualHeight - SystemParameters.HorizontalScrollBarHeight - 6);
				markerSV.Height = mh;
				songEndMarker.Height = mh;
				loopStartMarker.Height = mh;
				loopEndMarker.Height = mh;
				playPosMarker.Height = mh;

				double mw = Math.Max(0, mainGrid.ColumnDefinitions[1].ActualWidth - SystemParameters.VerticalScrollBarWidth - 10);
				markerSV.Width = mw;

			};

			resizeGrid.SizeChanged += (sender, e) =>
			{
				Settings.Set("HideEditor", resizeGrid.RowDefinitions[0].Height.Value == 0);
				Settings.Save();
			};

			if (Settings.HideEditor)
				resizeGrid.RowDefinitions[0].Height = new GridLength(0);

			zoomSlider.ValueChanged += (sender, e) =>
			{
				UpdateZoomSlider();
			};

            patternListBox.RemoveHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(patternListBox_MouseLeftButtonDown));
            patternListBox.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(patternListBox_MouseLeftButtonDown), true);

            timelineSV.PreviewMouseLeftButtonDown += (sender, e) =>
			{
				int t = (int)(e.GetPosition(timeLineElement).X / viewSettings.TickWidth);
				song.PlayPosition = viewSettings.TimeSignatureList.Snap(t, int.MaxValue);
			};
        }

        SequenceEvent GetSequenceEventAt(int time, int row)
        {
            SequenceEvent se = null;
            if (row >= song.Sequences.Count || row < 0) return null;
            se = song.Sequences[row].Events.Where(e => time >= e.Key && time < e.Key + e.Value.Span).FirstOrDefault().Value;

            if (se == null)
                se = song.Sequences[row].Events.Where(e => time >= e.Key && time < e.Key + viewSettings.NonPlayPattenSpan).FirstOrDefault().Value;

            return se;
        }

        public void Release()
		{
			Global.GeneralSettings.PropertyChanged -= GeneralSettings_PropertyChanged;
			Settings.PropertyChanged -= Settings_PropertyChanged;

            patternListBox.RemoveHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(patternListBox_MouseLeftButtonDown));

            Buzz.OpenSong -= Buzz_OpenSong;
			Buzz.SaveSong -= Buzz_SaveSong;
		}

		int DataVersion = 2;

		void Buzz_OpenSong(IOpenSong os)
		{
			Stream s = os.GetSubSection("SequenceEditor");
			if (s == null) return;
			var br = new BinaryReader(s);
			int ver = br.ReadInt32();
			if (ver > DataVersion) return;

			zoomSlider.Value = br.ReadDouble();
			if (viewSettings.TimeSignatureList != null)
			{
                viewSettings.TimeSignatureList.Changed -= TimeSignatureListChanged;
                PropertyChanged.Raise(this, "TimeSignatureListDelete");
            }
			viewSettings.TimeSignatureList = new TimeSignatureList(br);
			viewSettings.TimeSignatureList.Changed += TimeSignatureListChanged;

			PropertyChanged.Raise(this, "TimeSignatureListInit");

            if (ver >= 2)
			{
				int count = br.ReadInt32();
				for (int i = 0; i < count; i++)
				{
					string mname = br.ReadString();
					string pname = br.ReadString();
					int ci = br.ReadInt32();

					var mac = song.Machines.Where(m => m.Name == mname).FirstOrDefault();
					if (mac != null)
					{
						var pat = mac.Patterns.FirstOrDefault(p => p.Name == pname);
						//if (pat != null) viewSettings.PatternAssociationsList.PatternAssociations[pat] = new PatternEx() { ColorIndex = ci };
						if (pat != null) viewSettings.PatternAssociations[pat] = new PatternEx() { ColorIndex = ci };
					}
				}
			}

			UpdateZoomSlider();
			timeLineElement.InvalidateVisual();
			UpdateWidth();

		}

		void Buzz_SaveSong(ISaveSong ss)
		{
			Stream s = ss.CreateSubSection("SequenceEditor");
			var bw = new BinaryWriter(s);
			bw.Write(DataVersion);
			bw.Write(zoomSlider.Value);
			viewSettings.TimeSignatureList.Write(bw);

			bw.Write(viewSettings.PatternAssociations.Count());
			
			foreach (var pa in viewSettings.PatternAssociations)
			{
				bw.Write(pa.Key.Machine.Name);
				bw.Write(pa.Key.Name);
				bw.Write(pa.Value.ColorIndex);
			}
		}

		void UpdateZoomSlider()
		{
			ViewSettings.TickWidth = zoomSlider.Value;
			UpdateWidth();
			foreach (TrackControl tc in trackStack.Children)
				tc.EventsChanged();

			cursorElement.Update();
		}

		public bool CursorMoved { get; }
        public void MoveCursorMain(int time, int row)
        {
            cursorElement.Row = Math.Min(row, trackHeaderStack.Children.Count - 1);
            cursorElement.Time = viewSettings.TimeSignatureList.Snap(time, int.MaxValue);

            PropertyChanged.Raise(this, "CursorMoved");
        }

        void MoveCursor(int time, int row)
		{
			cursorElement.Row = Math.Min(row, trackHeaderStack.Children.Count - 1);
			cursorElement.Time = viewSettings.TimeSignatureList.Snap(time, int.MaxValue);
			UpdateWidth();
			cursorElement.BringIntoView();

			UpdateSelectedRow();
			PropertyChanged.Raise(this, "CursorMoved");
            speech?.CursorMoved(CursorRow, CursorTime);
        }

		void MoveCursorDelta(int dx, int dy, int maxx, bool select)
		{
			if (select)
			{
				if (!selectionLayer.Selecting)
					selectionLayer.BeginSelect(new Point(CursorTime, CursorRow));
			}
			else
			{
				selectionLayer.KillSelection();
			}

			cursorElement.Move(dx, dy, maxx);
			UpdateWidth();
			UpdateSelectedRow();

			if (select)
				selectionLayer.UpdateSelect(new Point(CursorTime, CursorRow));

            PropertyChanged.Raise(this, "MoveCursor");
            SpeakMove(select);
        }

        // ---- Screen reader: selection and command results (see SequenceCursorSpeech).

        /// <summary>The selection as ticks (end exclusive) and tracks.</summary>
        (int start, int end, int track, int count) SelectionSpan()
        {
            var r = selectionLayer.Rect;
            return ((int)r.X, (int)(r.X + r.Width), (int)r.Y, (int)r.Height);
        }

        void SpeakMove(bool select)
        {
            if (select && selectionLayer.SelectionNotEmpty)
            {
                var s = SelectionSpan();
                speech?.Selected(CursorRow, CursorTime, s.start, s.end, s.track, s.count);
            }
            else
                speech?.CursorMoved(CursorRow, CursorTime);
        }

        /// <summary>
        /// Copy, cut, paste, undo and redo from the main window (Ctrl+C... and the Edit menu): done when possible, and
        /// either way the screen reader hears what happened or why not.
        /// </summary>
        public void RunCommand(BuzzCommand cmd)
        {
            switch (cmd)
            {
                case BuzzCommand.Copy:
                case BuzzCommand.Cut:
                    var c = cmd == BuzzCommand.Cut ? CutCommand : CopyCommand;
                    if (c.CanExecute(null)) c.Execute(null);
                    else speech?.CannotCutOrCopy();
                    break;
                case BuzzCommand.Paste:
                    if (PasteCommand.CanExecute(null)) PasteCommand.Execute(null);
                    else speech?.CannotPaste(clipboard.ContainsData, clipboard.ContainsData ? clipboard.FirstTrack : 0);
                    break;
                case BuzzCommand.Undo:
                    if (UndoCommand.CanExecute(null)) { UndoCommand.Execute(null); speech?.Announce("Undo"); }
                    else speech?.Announce("Nothing to undo");
                    break;
                case BuzzCommand.Redo:
                    if (RedoCommand.CanExecute(null)) { RedoCommand.Execute(null); speech?.Announce("Redo"); }
                    else speech?.Announce("Nothing to redo");
                    break;
            }
        }

        public void UpdateSelectedRow()
		{
			if (cursorElement.Row < 0 || cursorElement.Row >= trackHeaderStack.Children.Count) return;

			for (int i = 0; i < trackHeaderStack.Children.Count; i++)
				(trackHeaderStack.Children[i] as TrackHeaderControl).IsSelected = i == cursorElement.Row;

			patternListBox.SetBinding(ListBox.ItemsSourceProperty, new Binding("PatternList") { Source = SelectedTrackHeader });

			var m = SelectedSequence.Machine;

			if (m != null && m.DLL.Info.Type == MachineType.Generator || m.IsControlMachine)
				Buzz.MIDIFocusMachine = m;

			if (Settings.AutoSelectPattern && SelectPatternCommand.CanExecute(null))
				SelectPatternCommand.Execute(true);

		}

		int GetTimeAt(double x)
		{
			return Math.Max(0, (int)(x / viewSettings.TickWidth));
		}

		int GetRowAt(double y)
		{
			return Math.Max(0, Math.Min(trackStack.Children.Count - 1, (int)(y / viewSettings.TrackHeight)));
		}

		internal void SelectRow(TrackHeaderControl tc)
		{
			MoveCursor(CursorTime, trackHeaderStack.Children.IndexOf(tc));
		}

		public IEnumerable<MenuItemVM> MachineList { get { return song.Machines.Select(m => new MenuItemVM() { Text = m.Name, Command = AddTrackCommand, CommandParameter = m }).OrderBy(m => m.Text); } }

		public double ZoomLevel
		{
			get { return viewSettings != null ? viewSettings.TickWidth : 2; }
			set
			{
				viewSettings.TickWidth = value;
				PropertyChanged.Raise(this, "ZoomLevel");
			}
		}

		void Do(IAction a)
		{
			ViewSettings.EditContext.ActionStack.Do(a);
		}

		void TimeSignatureListChanged()
		{
			timeLineElement.InvalidateVisual();
		}

		void ClearEditContext()
		{
			if (Buzz.EditContext == viewSettings.EditContext)
			{
				Buzz.EditContext = null;
			}
		}

		public class ColorMenuVM
		{
			public string Name { get; set; }
			public Brush Brush { get; set; }
			public ICommand Command { get; set; }
			public object CommandParameter { get; set; }
			public bool IsSeparator { get; set; }
		}

		List<ColorMenuVM> colorMenuItems;
		public IEnumerable<ColorMenuVM> ColorMenuItems
		{
			get
			{
				if (colorMenuItems == null)
				{
					colorMenuItems = new List<ColorMenuVM>();
					if (PatternElement.PatternBrushes != null)
					{
						colorMenuItems = PatternElement.PatternBrushes.Select((b, index) => new ColorMenuVM() 
						{ 
							Name = b.Item1, Brush = b.Item2.Brush, 
							Command = SetPatternColorCommand, CommandParameter = index,
						}).Concat(new []
						{
							new ColorMenuVM() { IsSeparator = true },
							new ColorMenuVM() { Name = "Default", Command = SetPatternColorCommand, CommandParameter = -1 }
						}).ToList();
					}

				}

				return colorMenuItems;
			}
		}

		public bool EnableColorMenu { get { return CursorPattern != null; } }


		#region INotifyPropertyChanged Members

		public event PropertyChangedEventHandler PropertyChanged;

		#endregion

		private void AddTrackButtonClick(object sender, RoutedEventArgs e)
		{
			addTrackButtonContextMenu.PlacementTarget = this;
			addTrackButtonContextMenu.IsOpen = true;
		}

		public void UpdatePatternBoxes()
		{
            foreach (TrackControl tc in trackStack.Children) tc.EventsChanged();
			PropertyChanged.Raise(this, "PatternAssociations");
        }

        internal void PatternBottomDragStart(TrackControl tc, SequenceEvent se, ISequence sequence, PatternResizeMode mode)
        {
            int column = trackStack.Children.IndexOf(tc);
            PatResizeHelper.StartResize(tc, se, SelectedSequence, column, mode, resizeRect);
            Mouse.Capture(trackViewGrid);
        }
        private void patternListBox_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (CursorRow < 0) return;

            if (e.ClickCount == 2 && Keyboard.Modifiers != ModifierKeys.Shift && Keyboard.Modifiers != ModifierKeys.Control)
            {
                ListBox lb = (ListBox)sender;

                if (lb.SelectedItems.Count == 1)
                {
                    PatternListItem pli = (PatternListItem)lb.SelectedItem;
                    Do(new SetEventAction(SelectedSequence, CursorTime, new SequenceEvent(SequenceEventType.PlayPattern, pli.Pattern)));
                    MoveCursor(CursorTime + CursorPattern.Length, CursorRow);
                    trackViewGrid.Focus();
                }
                e.Handled = true;
            }
        }

        public TextFormattingMode TextFormattingMode { get { return Global.GeneralSettings.WPFIdealFontMetrics ? TextFormattingMode.Ideal : TextFormattingMode.Display;	} }
        public PatternResizeHelper PatResizeHelper { get; private set; }
    }
}

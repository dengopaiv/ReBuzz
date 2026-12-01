using BuzzGUI.Common;
using BuzzGUI.Common.Accessibility;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BuzzGUI.FileBrowser
{
    /// <summary>
    /// Interaction logic for UserControl1.xaml
    /// </summary>
    public partial class FileBrowser : UserControl, INotifyPropertyChanged
    {

        public static readonly DependencyProperty ExtensionFilterProperty = DependencyProperty.Register("ExtensionFilter", typeof(List<string>), typeof(FileBrowser), new FrameworkPropertyMetadata(new List<string>(), new PropertyChangedCallback(OnExtensionFilterChanged)));

        public List<string> ExtensionFilter
        {
            get { return (List<string>)GetValue(FileBrowser.ExtensionFilterProperty); }
            set { SetValue(FileBrowser.ExtensionFilterProperty, value); }
        }

        static void OnExtensionFilterChanged(DependencyObject controlInstance, DependencyPropertyChangedEventArgs args)
        {
            var x = (FileBrowser)controlInstance;
        }

        public static readonly DependencyProperty ItemDoubleClickCommandProperty = DependencyProperty.Register("ItemDoubleClickCommand", typeof(ICommand), typeof(FileBrowser), new FrameworkPropertyMetadata(null));
        public ICommand ItemDoubleClickCommand { get { return (ICommand)GetValue(FileBrowser.ItemDoubleClickCommandProperty); } set { SetValue(FileBrowser.ItemDoubleClickCommandProperty, value); } }

        public static readonly DependencyProperty ItemKeyDownCommandProperty = DependencyProperty.Register("ItemKeyDownCommand", typeof(ICommand), typeof(FileBrowser), new FrameworkPropertyMetadata(null));
        public ICommand ItemKeyDownCommand { get { return (ICommand)GetValue(FileBrowser.ItemKeyDownCommandProperty); } set { SetValue(FileBrowser.ItemKeyDownCommandProperty, value); } }

        public static readonly DependencyProperty SelectedItemProperty =
            DependencyProperty.Register(
                nameof(SelectedItem),
                typeof(string), // replace with your file type
                typeof(FileBrowser),
                new FrameworkPropertyMetadata(null,
                    FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

        public string SelectedItem
        {
            get => (string)GetValue(SelectedItemProperty);
            set => SetValue(SelectedItemProperty, value);
        }

        public ListView ListView { get { return listView; } }


        ObservableCollection<FSItemVM> items;
        public ObservableCollection<FSItemVM> Items
        {
            get { return items; }
            set
            {
                items = value;
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Items"));
                if (listView.Items.Count > 0)
                {
                    listView.ScrollIntoView(listView.Items[0]);
                    listView.SelectedIndex = 0;
                    var lvi = (ListViewItem)listView.ItemContainerGenerator.ContainerFromItem(listView.Items[0]);
                    if (lvi != null) lvi.Focus();
                }
            }
        }

        string currentPath = "";
        public string CurrentPath
        {
            get
            {
                return currentPath;
            }
            set
            {
                currentPath = value;
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("CurrentPath"));
                pathControl.Path = currentPath;
            }
        }

        readonly List<FSItemVM> resultList = new List<FSItemVM>();

        void CancelSearch()
        {
            FSItemVM.CancelSearch();
            lock (resultList)
            {
                resultList.Clear();
            }

        }

        void NavigateTo(string path)
        {
            if (path == null) path = "";
            bool hadFocus = IsKeyboardFocusWithin;
            Mouse.OverrideCursor = Cursors.Wait;
            CancelSearch();
            searchBox.Text = "";
            searchText.Visibility = Visibility.Visible;

            if (path == "" || (Directory.Exists(path) && System.IO.Path.IsPathRooted(path)))
            {
                Items = FSItemVM.GetItemsFromPath(path != "" ? new DirectoryInfo(path) : null, ExtensionFilter, true);
                CurrentPath = path;
                RegistryEx.Write(LastFolderKey, path, LastFolderPath);
            }
            SetValue(ListViewDragBehavior.IsSourceProperty, true);
            Mouse.OverrideCursor = null;

            if (hadFocus)
            {
                // Keep the keyboard in the list and say where we are (after the screen reader has read the focused item).
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    FocusSelectedItem();
                    ScreenReader.Announce(DescribeFolder(), false);
                }), DispatcherPriority.Loaded);
            }
        }

        const string LastFolderKey = "LastFolder";
        const string LastFolderPath = "BuzzGUI\\FileBrowser";

        /// <summary>Shows the folder path box for typing a path (Ctrl+L / Alt+D, as in Explorer). Enter goes there, Escape cancels.</summary>
        public void EditPath()
        {
            pathControl.Visibility = Visibility.Collapsed;
            textBox.Visibility = Visibility.Visible;
            textBox.Text = currentPath;
            textBox.SelectAll();
            textBox.Focus();
        }

        /// <summary>"Drums, 24 items" / "Computer, 4 items" / "Drums, empty".</summary>
        public string DescribeFolder()
        {
            string name = currentPath.Length == 0 ? "Computer" : System.IO.Path.GetFileName(currentPath.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(name)) name = currentPath;
            int n = items != null ? items.Count : 0;
            return name + ", " + (n == 0 ? "empty" : n == 1 ? "1 item" : n + " items");
        }

        /// <summary>Puts the keyboard focus on the selected file (or the first one).</summary>
        public void FocusSelectedItem()
        {
            if (listView.Items.Count == 0)
            {
                listView.Focus();
                return;
            }
            if (listView.SelectedIndex < 0)
                listView.SelectedIndex = 0;
            listView.UpdateLayout();
            listView.ScrollIntoView(listView.SelectedItem);
            if (listView.ItemContainerGenerator.ContainerFromIndex(listView.SelectedIndex) is ListViewItem lvi)
                lvi.Focus();
            else
                listView.Focus();
        }

        public void NavigateToParent()
        {
            if (currentPath.Length > 0)
            {
                // Land on the folder we came from, as Explorer does.
                var child = currentPath.TrimEnd('\\', '/');
                NavigateTo(System.IO.Path.GetDirectoryName(CurrentPath));
                var item = items?.FirstOrDefault(i => string.Equals(i.FullPath.TrimEnd('\\', '/'), child, StringComparison.OrdinalIgnoreCase));
                if (item != null)
                    listView.SelectedItem = item;
            }
        }



        public FileBrowser()
        {
            InitializeComponent();
            grid.DataContext = this;

            // Screen reader names (the search box only has a faint "Search" text drawn over it).
            AutomationProperties.SetName(listView, "Files");
            AutomationProperties.SetName(searchBox, "Search files");
            AutomationProperties.SetHelpText(searchBox, "Type part of a file name and press Enter to search the folders below this one.");
            AutomationProperties.SetName(textBox, "Folder path");
            AutomationProperties.SetName(OpenFileLocation, "Open location in Explorer");

            // The clickable path bar has two Tab stops per folder level; keyboard users have Left (up a folder),
            // Ctrl+L / Alt+D (type a path) and the spoken folder name instead.
            KeyboardNavigation.SetTabNavigation(pathControl, KeyboardNavigationMode.None);
            pathControl.IsTabStop = false;

            Global.GeneralSettings.PropertyChanged += new PropertyChangedEventHandler(GeneralSettings_PropertyChanged);

            this.Loaded += (sender, e) =>
            {
                SetSortColumn((listView.View as GridView).Columns[0].Header as GridViewColumnHeader);

                // Start where the user left off last time.
                var last = RegistryEx.Read(LastFolderKey, "", LastFolderPath);
                NavigateTo(!string.IsNullOrEmpty(last) && Directory.Exists(last) ? last : "");
            };

            listView.PreviewMouseLeftButtonDown += (sender, e) =>
            {
                var item = (sender as ListView).SelectedItem;
                if (item != null)
                {
                    if (e.ClickCount == 1)
                    {
                        var fileItem = (item as FSItemVM);
                        if (!fileItem.IsFile)
                            SetValue(ListViewDragBehavior.IsItemSourceProperty, false);
                    }
                    else if (e.ClickCount == 2)
                    {
                        this.OnDoubleClickItem(item, e);
                    }
                }
            };

            listView.SelectionChanged += (sender, e) =>
            {
                var item = (sender as ListView).SelectedItem;
                if (item != null)
                {
                    var fileItem = (item as FSItemVM);
                    if (fileItem.IsFile)
                    {
                        SelectedItem = fileItem.FullPath;
                        PropertyChanged.Raise(this, "SelectedItem");
                    }
                }
            };

            listView.PreviewKeyDown += (sender, e) =>
            {
                OnPreviewKeyDown(sender, e);

            };

            textBox.PreviewKeyDown += (sender, e) =>
            {
                if (e.Key == Key.Return)
                {
                    var target = (textBox.Text ?? "").Trim().Trim('"');
                    if (target.Length > 0 && !(Directory.Exists(target) && System.IO.Path.IsPathRooted(target)))
                    {
                        ScreenReader.Announce("Folder not found: " + target);
                        e.Handled = true;
                        return;
                    }
                    NavigateTo(target);
                    FocusSelectedItem();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    FocusSelectedItem();
                    e.Handled = true;
                }
            };

            textBox.LostFocus += (sender, e) =>
            {
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("CurrentPath"));
                textBox.Visibility = Visibility.Collapsed;
                pathControl.Visibility = Visibility.Visible;
            };

            pathControl.NavigateTo += (path) =>
            {
                NavigateTo(path);
            };

            pathControl.ActivateTextBox += () =>
            {
                pathControl.Visibility = Visibility.Collapsed;
                textBox.Visibility = Visibility.Visible;
                textBox.SelectAll();
                textBox.Focus();

            };

            searchBox.PreviewKeyDown += (sender, e) =>
            {
                if (e.Key == Key.Return)
                {
                    listView.Focus();
                    CancelSearch();

                    if (searchBox.Text.Length > 0)
                    {
                        var si = Items;
                        Items = new ObservableCollection<FSItemVM>();

                        FSItemVM.Search(si.Where(x => x.IsDirectory), searchBox.Text, ExtensionFilter,
                            (item) =>
                            {
                                lock (resultList)
                                {
                                    resultList.Add(item);
                                }
                            });
                    }

                }
                else if (e.Key == Key.Escape)
                {
                    searchBox.Text = null;
                    FSItemVM.CancelSearch();
                    listView.Focus();
                }
            };

            var dt = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(1.0) };
            dt.Tick += (sender, e) =>
            {
                lock (resultList)
                {
                    foreach (var x in resultList)
                        items.Add(x);

                    resultList.Clear();
                }
            };
            dt.Start();

            this.Unloaded += (sender, e) =>
            {
                Global.GeneralSettings.PropertyChanged -= new PropertyChangedEventHandler(GeneralSettings_PropertyChanged);
                dt.Stop();
            };

            searchBox.GotFocus += (sender, e) =>
            {
                searchText.Visibility = Visibility.Collapsed;
            };

            searchBox.LostFocus += (sender, e) =>
            {
                if (searchBox.Text.Length == 0)
                    searchText.Visibility = Visibility.Visible;
            };


            this.KeyDown += (sender, e) =>
            {
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
                {
                    searchBox.Focus();
                    e.Handled = true;
                }
            };

            listView.MouseDown += (sender, e) =>
            {
                // click on background
                if (e.ChangedButton == MouseButton.Left)
                {
                    listView.Focus();
                    NavigateToParent();
                }
            };
        }

        void GeneralSettings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case "WPFIdealFontMetrics":
                    PropertyChanged.Raise(this, "TextFormattingMode");
                    break;
            }
        }

        public void OnDoubleClickItem(object sender, RoutedEventArgs e)
        {
            var x = sender as FSItemVM;
            if (x.IsDirectory)
            {
                NavigateTo(x.FullPath);
            }
            else
            {
                if (ItemDoubleClickCommand != null && ItemDoubleClickCommand.CanExecute(x))
                    ItemDoubleClickCommand.Execute(x);
            }
        }

        public void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // var x = (sender as ListViewItem).DataContext as FSItemVM;
            var x = (sender as ListView).SelectedItem as FSItemVM;

            if (Keyboard.Modifiers == ModifierKeys.None)
            {
                if (e.Key == Key.Enter || e.Key == Key.Right)
                {
                    if (x == null)
                    {
                        e.Handled = true;
                    }
                    else if (x.IsDirectory)
                    {
                        NavigateTo(x.FullPath);
                        e.Handled = true;
                    }
                }
                else if (e.Key == Key.Left)
                {
                    NavigateToParent();
                    e.Handled = true;
                }

                if (!e.Handled)
                {
                    if (e.Key == Key.Space)
                    {
                        //listView.SelectedItem = listView.Items[listView.SelectedIndex + 1];
                        //e.Handled = true;
                    }


                    if (x != null && ItemKeyDownCommand != null && ItemKeyDownCommand.CanExecute(x))
                    {
                        ItemKeyDownCommand.Execute(Tuple.Create(x, e));
                    }

                }
            }
        }

        #region INotifyPropertyChanged Members

        public event PropertyChangedEventHandler PropertyChanged;

        #endregion

        #region Sorting
        SortAdorner sortAdorner;
        GridViewColumnHeader sortColumn;

        private void SortClick(object sender, RoutedEventArgs e)
        {
            SetSortColumn(sender as GridViewColumnHeader);
        }

        void SetSortColumn(GridViewColumnHeader column)
        {
            var field = column.Tag as string;

            if (sortColumn != null)
            {
                AdornerLayer.GetAdornerLayer(sortColumn).Remove(sortAdorner);
                listView.Items.SortDescriptions.Clear();
            }

            var newDir = ListSortDirection.Ascending;
            if (sortColumn == column && sortAdorner.Direction == newDir)
                newDir = ListSortDirection.Descending;

            sortColumn = column;
            sortAdorner = new SortAdorner(sortColumn, newDir);
            AdornerLayer.GetAdornerLayer(sortColumn).Add(sortAdorner);
            listView.Items.SortDescriptions.Add(new SortDescription(field, newDir));

        }

        public class SortAdorner : Adorner
        {
            private readonly static Geometry _AscGeometry = Geometry.Parse("M 0,5 L 10,5 L 5,0 Z");
            private readonly static Geometry _DescGeometry = Geometry.Parse("M 0,0 L 10,0 L 5,5 Z");

            public ListSortDirection Direction { get; private set; }

            public SortAdorner(UIElement element, ListSortDirection dir) : base(element) { Direction = dir; }

            protected override void OnRender(DrawingContext drawingContext)
            {
                base.OnRender(drawingContext);
                if (AdornedElement.RenderSize.Width < 20) return;
                drawingContext.PushTransform(new TranslateTransform(AdornedElement.RenderSize.Width - 15, (AdornedElement.RenderSize.Height - 5) / 2));
                drawingContext.DrawGeometry(Brushes.Black, null, Direction == ListSortDirection.Ascending ? _AscGeometry : _DescGeometry);
                drawingContext.Pop();
            }
        }
        #endregion

        private void OpenFileLocation_Click(object sender, RoutedEventArgs e)
        {
            if (currentPath != "")
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = currentPath,
                    UseShellExecute = true
                });
            }
        }

        public TextFormattingMode TextFormattingMode { get { return Global.GeneralSettings.WPFIdealFontMetrics ? TextFormattingMode.Ideal : TextFormattingMode.Display; } }

    }
}

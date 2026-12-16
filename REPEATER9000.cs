#region Using declarations
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Tools;
using NinjaTrader.NinjaScript;
#endregion

//This namespace holds Add ons in this folder and is required. Do not change it.
namespace NinjaTrader.NinjaScript.AddOns
{
    #region Data Models

    [Serializable]
    public class FollowerAccountData : INotifyPropertyChanged
    {
        private string _accountName;
        private string _groupName;
        private string _status;

        public string AccountName
        {
            get { return _accountName; }
            set { _accountName = value; OnPropertyChanged("AccountName"); }
        }

        public string GroupName
        {
            get { return string.IsNullOrEmpty(_groupName) || _groupName == "—" ? "Ungrouped" : _groupName; }
            set { _groupName = value; OnPropertyChanged("GroupName"); OnPropertyChanged("HasGroup"); }
        }

        public bool HasGroup
        {
            get { return GroupName != "Ungrouped"; }
        }

        public string Status
        {
            get { return string.IsNullOrEmpty(_status) ? "Disabled" : _status; }
            set { _status = value; OnPropertyChanged("Status"); }
        }

        [field: NonSerialized]
        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(propertyName));
        }

        public FollowerAccountData()
        {
            _status = "Copying Disabled";
            _groupName = "Ungrouped";
        }

        public FollowerAccountData(string accountName) : this()
        {
            _accountName = accountName;
        }
    }

    [Serializable]
    public class FollowerGroupData : INotifyPropertyChanged
    {
        private string _groupName;
        private string _leaderAccountName;

        public string GroupName
        {
            get { return _groupName; }
            set { _groupName = value; OnPropertyChanged("GroupName"); }
        }

        public string LeaderAccountName
        {
            get { return _leaderAccountName; }
            set { _leaderAccountName = value; OnPropertyChanged("LeaderAccountName"); }
        }

        [field: NonSerialized]
        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(propertyName));
        }

        public FollowerGroupData() { }

        public FollowerGroupData(string groupName) : this()
        {
            _groupName = groupName;
        }
    }

    [Serializable]
    public class Repeater9000Settings
    {
        private static readonly string SettingsFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "NinjaTrader 8", "Repeater9000Settings.xml");

        public bool LatencyProbeEnabled { get; set; }
        public List<FollowerAccountData> Followers { get; set; }
        public List<FollowerGroupData> Groups { get; set; }

        public Repeater9000Settings()
        {
            LatencyProbeEnabled = false;
            Followers = new List<FollowerAccountData>();
            Groups = new List<FollowerGroupData>();
        }

        // False when nothing was saved yet. A file holding a nil root loads as null.
        public static bool TryLoad(out Repeater9000Settings settings)
        {
            settings = null;
            if (!File.Exists(SettingsFilePath))
                return false;

            XmlSerializer serializer = new XmlSerializer(typeof(Repeater9000Settings));
            using (StreamReader reader = new StreamReader(SettingsFilePath))
            {
                settings = (Repeater9000Settings)serializer.Deserialize(reader);
            }
            return true;
        }

        // Written to a temporary file first, then swapped in for the saved one.
        public void Save()
        {
            string directory = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string temporaryPath = SettingsFilePath + ".tmp";
            XmlSerializer serializer = new XmlSerializer(typeof(Repeater9000Settings));
            using (StreamWriter writer = new StreamWriter(temporaryPath))
            {
                serializer.Serialize(writer, this);
            }
            if (File.Exists(SettingsFilePath))
                File.Replace(temporaryPath, SettingsFilePath, null);
            else
                File.Move(temporaryPath, SettingsFilePath);
        }
    }

    #endregion

    #region Add-on

    public class Repeater9000Addon : AddOnBase
    {
        private NTMenuItem _menuItem;
        private NTMenuItem _parentMenuItem;
        private Repeater9000Window _window;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description = "REPEATER9000 - Group-based trade copier";
                Name = "REPEATER9000";
            }
            else if (State == State.Terminated)
            {
                Repeater9000Window window = _window;
                if (window != null)
                    window.Dispatcher.InvokeAsync(() => window.Shutdown());
                RemoveMenuItem();
            }
        }

        protected override void OnWindowCreated(Window window)
        {
            ControlCenter controlCenter = window as ControlCenter;
            if (controlCenter == null)
                return;

            AddMenuItem(controlCenter);
        }

        protected override void OnWindowDestroyed(Window window)
        {
            ControlCenter controlCenter = window as ControlCenter;
            if (controlCenter == null)
                return;

            RemoveMenuItem();
        }

        private void AddMenuItem(ControlCenter controlCenter)
        {
            _parentMenuItem = controlCenter.FindFirst("ControlCenterMenuItemNew") as NTMenuItem;
            
            if (_parentMenuItem == null)
            {
                foreach (object item in controlCenter.MainMenu)
                {
                    NTMenuItem menuItem = item as NTMenuItem;
                    if (menuItem != null && menuItem.Header != null && menuItem.Header.ToString() == "New")
                    {
                        _parentMenuItem = menuItem;
                        break;
                    }
                }
            }

            if (_parentMenuItem != null && _menuItem == null)
            {
                _menuItem = new NTMenuItem
                {
                    Header = "REPEATER9000",
                    Style = Application.Current.TryFindResource("MainMenuItem") as Style
                };
                _menuItem.Click += OnMenuItemClick;
                _parentMenuItem.Items.Add(_menuItem);
            }
        }

        private void RemoveMenuItem()
        {
            if (_menuItem != null && _parentMenuItem != null)
            {
                Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (_parentMenuItem.Items.Contains(_menuItem))
                    {
                        _parentMenuItem.Items.Remove(_menuItem);
                    }
                });
            }
            _menuItem = null;
            _parentMenuItem = null;
        }

        private void OnMenuItemClick(object sender, RoutedEventArgs e)
        {
            Core.Globals.RandomDispatcher.InvokeAsync(() =>
            {
                if (_window == null)
                {
                    _window = new Repeater9000Window();
                    _window.Closed += (s, args) => _window = null;
                }

                if (!_window.IsVisible)
                    _window.Show();
                _window.WindowState = WindowState.Normal;
                _window.Activate();
            });
        }
    }

    #endregion

    #region Window

    // Layout, dialogs, edit rules and status text. Everything that runs on order
    // events belongs to the copier; the window only configures it.
    public class Repeater9000Window : Window
    {
        #region Fields

        private readonly Repeater9000Copier _copier;
        private ObservableCollection<FollowerAccountData> _followers;
        private ObservableCollection<FollowerGroupData> _groups;

        // UI Elements
        private Button _enableCopyingButton;
        private CheckBox _latencyProbeCheckBox;
        private DataGrid _followerDataGrid;
        private DataGrid _groupDataGrid;
        private TextBlock _selectionTextBlock;
        private TextBlock _statusTextBlock;

        private bool _isLoadingSettings;
        private bool _isShuttingDown;

        #endregion

        #region Constructor

        public Repeater9000Window()
        {
            Title = "REPEATER9000 - Advanced Trade Copier";
            Width = 1500;
            Height = 750;
            MinWidth = 1200;
            MinHeight = 600;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.Black;

            _followers = new ObservableCollection<FollowerAccountData>();
            _groups = new ObservableCollection<FollowerGroupData>();
            _copier = new Repeater9000Copier(message => Dispatcher.InvokeAsync(() => UpdateStatus(message)));

            InitializeUI();
            LoadSettings();
            try
            {
                _copier.RefreshAccounts();
                _copier.Configure(_followers, _groups);
                if (_copier.LatencyProbeEnabled)
                {
                    _copier.LatencyProbeEnabled = true; // turning the probe on creates its CSV; a probe that cannot write fails the window
                    UpdateStatus("Latency probe on");
                }
                else
                {
                    UpdateStatus("Latency probe off");
                }
            }
            catch
            {
                // A window that fails to open must not leave the copier subscribed or
                // its workers running: nothing would ever close it.
                _copier.Close();
                throw;
            }
        }

        #endregion

        #region UI Initialization

        private void InitializeUI()
        {
            Grid page = new Grid { Margin = new Thickness(28, 20, 28, 16) };
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            page.Children.Add(new TextBlock
            {
                Text = "REPEATER9000",
                FontSize = 28,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            });

            _enableCopyingButton = ActionButton("COPYING DISABLED", new SolidColorBrush(Color.FromRgb(145, 48, 48)));
            _enableCopyingButton.FontSize = 18;
            _enableCopyingButton.FontWeight = FontWeights.Bold;
            _enableCopyingButton.Height = 54;
            _enableCopyingButton.Width = 330;
            _enableCopyingButton.HorizontalAlignment = HorizontalAlignment.Center;
            _enableCopyingButton.Click += OnCopyingButtonClick;
            Grid.SetRow(_enableCopyingButton, 1);
            page.Children.Add(_enableCopyingButton);

            Grid columns = new Grid { MaxWidth = 1300, Margin = new Thickness(0, 22, 0, 18), HorizontalAlignment = HorizontalAlignment.Center };
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(columns, 2);
            page.Children.Add(columns);

            Border followers = CreateFollowerSection();
            Grid.SetColumn(followers, 0);
            columns.Children.Add(followers);
            Border groups = CreateGroupManagerSection();
            Grid.SetColumn(groups, 2);
            columns.Children.Add(groups);

            StackPanel advanced = new StackPanel { Orientation = Orientation.Horizontal, MaxWidth = 1300, HorizontalAlignment = HorizontalAlignment.Center };
            _latencyProbeCheckBox = new CheckBox
            {
                Content = "Latency Probe",
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 40, 0)
            };
            _latencyProbeCheckBox.Checked += (s, e) => { _copier.LatencyProbeEnabled = true; if (!_isLoadingSettings) SaveSettings(); };
            _latencyProbeCheckBox.Unchecked += (s, e) => { _copier.LatencyProbeEnabled = false; if (!_isLoadingSettings) SaveSettings(); };
            advanced.Children.Add(_latencyProbeCheckBox);
            Button flatten = ActionButton("Flatten ALL", new SolidColorBrush(Color.FromRgb(175, 70, 35)));
            flatten.Click += OnFlattenAllClick;
            advanced.Children.Add(flatten);
            Grid.SetRow(advanced, 3);
            page.Children.Add(advanced);

            _statusTextBlock = new TextBlock { Foreground = Brushes.LightGray, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetRow(_statusTextBlock, 4);
            page.Children.Add(_statusTextBlock);

            Content = page;
        }

        private Border CreateFollowerSection()
        {
            _followerDataGrid = CreateGrid(_followers, DataGridSelectionMode.Extended);
            _followerDataGrid.Columns.Add(new DataGridTextColumn { Header = "Account Name", Binding = new Binding("AccountName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), IsReadOnly = true });
            _followerDataGrid.Columns.Add(new DataGridTextColumn { Header = "Group", Binding = new Binding("GroupName"), Width = new DataGridLength(100), IsReadOnly = true });
            _followerDataGrid.Columns.Add(new DataGridTextColumn { Header = "Status", Binding = new Binding("Status"), Width = new DataGridLength(125), IsReadOnly = true });
            _followerDataGrid.SelectionChanged += (s, e) => UpdateSelectionText();

            _selectionTextBlock = new TextBlock { Foreground = Brushes.LightSkyBlue, Text = "Selected: none", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
            StackPanel body = new StackPanel();
            body.Children.Add(_followerDataGrid);
            body.Children.Add(_selectionTextBlock);
            body.Children.Add(ButtonRow(
                new Button[] {
                    Wire(ActionButton("Add Follower", new SolidColorBrush(Color.FromRgb(44, 112, 77))), OnAddFollowerClick),
                    Wire(ActionButton("Remove Follower", new SolidColorBrush(Color.FromRgb(145, 48, 48))), OnRemoveFollowerClick),
                    Wire(ActionButton("Add to Group", new SolidColorBrush(Color.FromRgb(48, 94, 145))), OnAddToGroupClick)
                }));
            return Section("Follower Accounts", body);
        }

        private Border CreateGroupManagerSection()
        {
            _groupDataGrid = CreateGrid(_groups, DataGridSelectionMode.Single);
            _groupDataGrid.Columns.Add(new DataGridTextColumn { Header = "Group Name", Binding = new Binding("GroupName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), IsReadOnly = true });
            _groupDataGrid.Columns.Add(new DataGridTextColumn { Header = "Leader Account", Binding = new Binding("LeaderAccountName"), Width = new DataGridLength(150), IsReadOnly = true });

            StackPanel body = new StackPanel();
            body.Children.Add(_groupDataGrid);
            body.Children.Add(new TextBlock { Text = "Select a group to edit or remove it.", Foreground = Brushes.LightGray, Margin = new Thickness(0, 8, 0, 8) });
            body.Children.Add(ButtonRow(
                new Button[] {
                    Wire(ActionButton("Create Group", new SolidColorBrush(Color.FromRgb(44, 112, 77))), OnCreateGroupClick),
                    Wire(ActionButton("Edit Group", new SolidColorBrush(Color.FromRgb(48, 94, 145))), OnEditGroupClick),
                    Wire(ActionButton("Remove Group", new SolidColorBrush(Color.FromRgb(145, 48, 48))), OnDeleteGroupButtonClick)
                }));
            return Section("Group Management", body);
        }

        private DataGrid CreateGrid(System.Collections.IEnumerable source, DataGridSelectionMode selectionMode)
        {
            Style headerStyle = new Style(typeof(DataGridColumnHeader));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.BackgroundProperty, new SolidColorBrush(Color.FromRgb(31, 41, 55))));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.ForegroundProperty, Brushes.White));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.FontWeightProperty, FontWeights.SemiBold));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(76, 84, 96))));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
            headerStyle.Setters.Add(new Setter(DataGridColumnHeader.PaddingProperty, new Thickness(10, 8, 10, 8)));
            Style rowStyle = new Style(typeof(DataGridRow));
            rowStyle.Setters.Add(new Setter(DataGridRow.ForegroundProperty, Brushes.White));
            rowStyle.Setters.Add(new Setter(DataGridRow.BackgroundProperty, new SolidColorBrush(Color.FromRgb(42, 46, 54))));
            Trigger selected = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(DataGridRow.BackgroundProperty, new SolidColorBrush(Color.FromRgb(38, 110, 165))));
            selected.Setters.Add(new Setter(DataGridRow.ForegroundProperty, Brushes.White));
            rowStyle.Triggers.Add(selected);
            return new DataGrid
            {
                ItemsSource = source,
                AutoGenerateColumns = false,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                IsReadOnly = true,
                SelectionMode = selectionMode,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                RowStyle = rowStyle,
                ColumnHeaderStyle = headerStyle,
                Background = new SolidColorBrush(Color.FromRgb(30, 33, 39)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(76, 84, 96)),
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(66, 72, 82)),
                MinHeight = 270
            };
        }

        private static Button ActionButton(string text, Brush background)
        {
            return new Button { Content = text, Background = background, Foreground = Brushes.White, BorderThickness = new Thickness(0), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0) };
        }

        private static Button Wire(Button button, RoutedEventHandler handler)
        {
            button.Click += handler;
            return button;
        }

        private static WrapPanel ButtonRow(IEnumerable<Button> buttons)
        {
            WrapPanel row = new WrapPanel();
            foreach (Button button in buttons) row.Children.Add(button);
            return row;
        }

        private static Border Section(string title, UIElement content)
        {
            StackPanel panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 12) });
            panel.Children.Add(content);
            return new Border { Child = panel, Padding = new Thickness(16), BorderBrush = new SolidColorBrush(Color.FromRgb(76, 84, 96)), BorderThickness = new Thickness(1), Background = new SolidColorBrush(Color.FromRgb(35, 38, 45)) };
        }

        private void OnCopyingButtonClick(object sender, RoutedEventArgs e)
        {
            _copier.CopyingEnabled = !_copier.CopyingEnabled;
            UpdateAllStatuses();
            SaveSettings();
        }

        private void UpdateSelectionText()
        {
            List<string> names = new List<string>();
            foreach (object item in _followerDataGrid.SelectedItems)
            {
                FollowerAccountData follower = item as FollowerAccountData;
                if (follower != null) names.Add(follower.AccountName);
            }
            _selectionTextBlock.Text = names.Count == 0 ? "Selected: none" : "Selected (" + names.Count + "): " + string.Join(", ", names);
        }

        #endregion


        #region Account Management

        private void RefreshAccountCache()
        {
            _copier.RefreshAccounts();
            _copier.Configure(_followers, _groups);
        }

        private List<string> GetNonFollowerAccounts()
        {
            HashSet<string> followerNames = new HashSet<string>();
            foreach (FollowerAccountData f in _followers)
            {
                followerNames.Add(f.AccountName);
            }

            List<string> result = new List<string>();
            foreach (string name in _copier.AccountNames)
            {
                if (!followerNames.Contains(name))
                    result.Add(name);
            }
            return result;
        }

        private List<string> GetAvailableFollowerAccounts()
        {
            HashSet<string> existingFollowers = new HashSet<string>();
            foreach (FollowerAccountData f in _followers)
            {
                existingFollowers.Add(f.AccountName);
            }

            HashSet<string> leaderAccounts = new HashSet<string>();
            foreach (FollowerGroupData group in _groups)
            {
                if (!string.IsNullOrEmpty(group.LeaderAccountName))
                    leaderAccounts.Add(group.LeaderAccountName);
            }

            List<string> result = new List<string>();
            foreach (string name in _copier.AccountNames)
            {
                if (!existingFollowers.Contains(name) && !leaderAccounts.Contains(name))
                    result.Add(name);
            }
            return result;
        }

        #endregion

        #region UI Commands and Status

        private List<FollowerAccountData> SelectedFollowers()
        {
            List<FollowerAccountData> selected = new List<FollowerAccountData>();
            foreach (object item in _followerDataGrid.SelectedItems)
            {
                FollowerAccountData follower = item as FollowerAccountData;
                if (follower != null) selected.Add(follower);
            }
            return selected;
        }

        private bool CanChangeRoutes()
        {
            if (!_copier.HasActiveCopies)
                return true;

            MessageBox.Show("Wait for copied orders to reach a terminal state before changing follower routes.",
                "Active ATM Orders", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        private void OnAddFollowerClick(object sender, RoutedEventArgs e)
        {
            if (!CanChangeRoutes()) return;
            RefreshAccountCache();
            List<string> available = GetAvailableFollowerAccounts();
            if (available.Count == 0)
            {
                MessageBox.Show("No accounts are available to add.", "Add Follower", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            MultiAccountSelectionDialog dialog = new MultiAccountSelectionDialog(available, "Add Followers");
            dialog.Owner = this;
            if (dialog.ShowDialog() != true) return;
            foreach (string name in dialog.SelectedAccounts)
                _followers.Add(new FollowerAccountData(name));
            UpdateAllStatuses();
            SaveSettings();
            UpdateStatus("Added " + dialog.SelectedAccounts.Count + " follower account(s)");
        }

        private void OnRemoveFollowerClick(object sender, RoutedEventArgs e)
        {
            if (!CanChangeRoutes()) return;
            List<FollowerAccountData> selected = SelectedFollowers();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select one or more followers first.", "Remove Follower", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show("Remove " + selected.Count + " follower account(s)?", "Remove Follower", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            foreach (FollowerAccountData follower in selected) _followers.Remove(follower);
            SaveSettings();
            UpdateSelectionText();
            UpdateStatus("Removed " + selected.Count + " follower account(s)");
        }

        private void OnAddToGroupClick(object sender, RoutedEventArgs e)
        {
            if (!CanChangeRoutes()) return;
            List<FollowerAccountData> selected = SelectedFollowers();
            if (selected.Count == 0)
            {
                MessageBox.Show("Select one or more followers first.", "Add to Group", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            List<string> names = new List<string>();
            foreach (FollowerGroupData group in _groups) names.Add(group.GroupName);
            if (names.Count == 0)
            {
                MessageBox.Show("Create a group first.", "Add to Group", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            AccountSelectionDialog dialog = new AccountSelectionDialog(names, "Choose Group", "Select group:");
            dialog.Owner = this;
            if (dialog.ShowDialog() != true) return;
            foreach (FollowerAccountData follower in selected) follower.GroupName = dialog.SelectedAccount;
            SaveSettings();
            UpdateStatus("Added " + selected.Count + " follower account(s) to " + dialog.SelectedAccount);
        }

        private void OnCreateGroupClick(object sender, RoutedEventArgs e)
        {
            if (!CanChangeRoutes()) return;
            RefreshAccountCache();
            GroupEditorDialog dialog = new GroupEditorDialog(GetNonFollowerAccounts(), "Create Group", null, null);
            dialog.Owner = this;
            if (dialog.ShowDialog() != true) return;
            if (FindGroup(dialog.GroupName) != null)
            {
                MessageBox.Show("That group name already exists.", "Create Group", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _groups.Add(new FollowerGroupData(dialog.GroupName) { LeaderAccountName = dialog.LeaderAccountName });
            SaveSettings();
            UpdateStatus("Created group " + dialog.GroupName);
        }

        private void OnEditGroupClick(object sender, RoutedEventArgs e)
        {
            if (!CanChangeRoutes()) return;
            RefreshAccountCache();
            FollowerGroupData group = _groupDataGrid.SelectedItem as FollowerGroupData;
            if (group == null)
            {
                MessageBox.Show("Select a group first.", "Edit Group", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            GroupEditorDialog dialog = new GroupEditorDialog(GetNonFollowerAccounts(), "Edit Group", group.GroupName, group.LeaderAccountName);
            dialog.Owner = this;
            if (dialog.ShowDialog() != true) return;
            FollowerGroupData duplicate = FindGroup(dialog.GroupName);
            if (duplicate != null && !ReferenceEquals(duplicate, group))
            {
                MessageBox.Show("That group name already exists.", "Edit Group", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string oldName = group.GroupName;
            group.GroupName = dialog.GroupName;
            group.LeaderAccountName = dialog.LeaderAccountName;
            foreach (FollowerAccountData follower in _followers)
                if (follower.GroupName == oldName) follower.GroupName = group.GroupName;
            SaveSettings();
            UpdateStatus("Updated group " + group.GroupName);
        }

        private void OnDeleteGroupButtonClick(object sender, RoutedEventArgs e)
        {
            if (!CanChangeRoutes()) return;
            FollowerGroupData group = _groupDataGrid.SelectedItem as FollowerGroupData;
            if (group == null)
            {
                MessageBox.Show("Select a group first.", "Remove Group", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show("Do you really want to delete \"" + group.GroupName + "\"?", "Remove Group", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            foreach (FollowerAccountData follower in _followers)
                if (follower.GroupName == group.GroupName) follower.GroupName = "Ungrouped";
            _groups.Remove(group);
            SaveSettings();
            UpdateStatus("Deleted group " + group.GroupName);
        }

        private FollowerGroupData FindGroup(string name)
        {
            foreach (FollowerGroupData group in _groups)
                if (string.Equals(group.GroupName, name, StringComparison.OrdinalIgnoreCase)) return group;
            return null;
        }

        private void OnFlattenAllClick(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("Flatten open positions on every configured follower account and disable copying?", "Flatten ALL", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            _copier.CopyingEnabled = false;
            UpdateAllStatuses();
            SaveSettings();
            int flattened = _copier.Flatten(_followers);
            UpdateStatus("Copying disabled; flatten requested for " + flattened + " follower account(s)");
        }

        private void UpdateAllStatuses()
        {
            foreach (FollowerAccountData follower in _followers)
                follower.Status = _copier.CopyingEnabled ? "Copying Enabled" : "Copying Disabled";
            if (_enableCopyingButton != null)
            {
                _enableCopyingButton.Content = _copier.CopyingEnabled ? "COPYING ENABLED" : "COPYING DISABLED";
                _enableCopyingButton.Background = _copier.CopyingEnabled
                    ? new SolidColorBrush(Color.FromRgb(34, 211, 238))
                    : new SolidColorBrush(Color.FromRgb(145, 48, 48));
            }
        }

        private void UpdateStatus(string message)
        {
            if (_statusTextBlock != null)
                _statusTextBlock.Text = message;
        }

        #endregion


        #region Settings Persistence

        private void SaveSettings()
        {
            try
            {
                Repeater9000Settings settings = new Repeater9000Settings
                {
                    LatencyProbeEnabled = _copier.LatencyProbeEnabled,
                    Followers = new List<FollowerAccountData>(_followers),
                    Groups = new List<FollowerGroupData>(_groups)
                };
                settings.Save();

                // Routes change only once the settings that hold them are saved.
                _copier.Configure(_followers, _groups);
            }
            catch (Exception ex)
            {
                UpdateStatus(string.Format("Error saving settings: {0}", ex.Message));
            }
        }

        private void LoadSettings()
        {
            _isLoadingSettings = true;
            try
            {
                Repeater9000Settings settings;
                if (!Repeater9000Settings.TryLoad(out settings)) return;

                // The Checked handler turns the probe on. Copying is not a setting:
                // the copier starts disabled, so a saved layout never resumes live
                // copying on startup.
                _latencyProbeCheckBox.IsChecked = settings.LatencyProbeEnabled;

                _followers.Clear();
                if (settings.Followers != null)
                {
                    foreach (FollowerAccountData follower in settings.Followers)
                    {
                        _followers.Add(follower);
                    }
                }

                _groups.Clear();
                if (settings.Groups != null)
                {
                    foreach (FollowerGroupData group in settings.Groups)
                    {
                        _groups.Add(group);
                    }
                }

                _copier.Configure(_followers, _groups);
                UpdateAllStatuses();
                UpdateStatus("Settings loaded");
            }
            catch (Exception ex)
            {
                UpdateStatus(string.Format("Error loading settings: {0}", ex.Message));
            }
            finally
            {
                _isLoadingSettings = false;
            }
        }

        #endregion

        #region Window Lifecycle

        internal void Shutdown()
        {
            if (_isShuttingDown) return;
            _isShuttingDown = true;
            Close();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_isShuttingDown)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _copier.Close();
            SaveSettings();

            base.OnClosed(e);
        }

        #endregion

        #region Dialog Windows

        private sealed class AccountSelectionDialog : Window
        {
            public string SelectedAccount { get; private set; }
            private ComboBox _accountComboBox;

            public AccountSelectionDialog(List<string> accounts, string title, string prompt = "Select Account:")
            {
                Title = title;
                Width = 320;
                Height = 160;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                Background = new SolidColorBrush(Color.FromRgb(40, 40, 40));
                ResizeMode = ResizeMode.NoResize;

                StackPanel stack = new StackPanel { Margin = new Thickness(20) };

                TextBlock label = new TextBlock
                {
                    Text = prompt,
                    Foreground = Brushes.White,
                    Margin = new Thickness(0, 0, 0, 10)
                };
                stack.Children.Add(label);

                _accountComboBox = new ComboBox
                {
                    ItemsSource = accounts,
                    SelectedIndex = accounts.Count > 0 ? 0 : -1,
                    Margin = new Thickness(0, 0, 0, 20),
                    Height = 26
                };
                stack.Children.Add(_accountComboBox);

                StackPanel buttonPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right
                };

                Button okButton = new Button
                {
                    Content = "OK",
                    Width = 75,
                    Height = 26,
                    Margin = new Thickness(0, 0, 10, 0)
                };
                okButton.Click += (s, e) =>
                {
                    SelectedAccount = _accountComboBox.SelectedItem as string;
                    DialogResult = true;
                };
                buttonPanel.Children.Add(okButton);

                Button cancelButton = new Button
                {
                    Content = "Cancel",
                    Width = 75,
                    Height = 26
                };
                cancelButton.Click += (s, e) => DialogResult = false;
                buttonPanel.Children.Add(cancelButton);

                stack.Children.Add(buttonPanel);
                Content = stack;
            }
        }

        private sealed class MultiAccountSelectionDialog : Window
        {
            public List<string> SelectedAccounts { get; private set; }
            private ListBox _accounts;

            public MultiAccountSelectionDialog(List<string> accounts, string title)
            {
                Title = title;
                Width = 360;
                Height = 420;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                Background = new SolidColorBrush(Color.FromRgb(40, 40, 40));

                Grid page = new Grid { Margin = new Thickness(20) };
                page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                page.Children.Add(new TextBlock { Text = "Select one or more accounts:", Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 8) });
                _accounts = new ListBox { ItemsSource = accounts, SelectionMode = SelectionMode.Extended };
                Grid.SetRow(_accounts, 1);
                page.Children.Add(_accounts);
                StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
                Button add = new Button { Content = "Add Selected", Width = 105, Margin = new Thickness(0, 0, 8, 0) };
                add.Click += (s, e) =>
                {
                    SelectedAccounts = new List<string>();
                    foreach (object item in _accounts.SelectedItems) SelectedAccounts.Add(item.ToString());
                    if (SelectedAccounts.Count == 0) return;
                    DialogResult = true;
                };
                buttons.Children.Add(add);
                Button cancel = new Button { Content = "Cancel", Width = 75 };
                cancel.Click += (s, e) => DialogResult = false;
                buttons.Children.Add(cancel);
                Grid.SetRow(buttons, 2);
                page.Children.Add(buttons);
                Content = page;
            }
        }

        private sealed class GroupEditorDialog : Window
        {
            public string GroupName { get; private set; }
            public string LeaderAccountName { get; private set; }
            private TextBox _name;
            private ComboBox _leader;

            public GroupEditorDialog(List<string> leaders, string title, string groupName, string leaderName)
            {
                Title = title;
                Width = 360;
                Height = 220;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                Background = new SolidColorBrush(Color.FromRgb(40, 40, 40));
                ResizeMode = ResizeMode.NoResize;
                StackPanel page = new StackPanel { Margin = new Thickness(20) };
                page.Children.Add(new TextBlock { Text = "Group name", Foreground = Brushes.White });
                _name = new TextBox { Text = groupName ?? string.Empty, Height = 25, Margin = new Thickness(0, 4, 0, 12) };
                page.Children.Add(_name);
                page.Children.Add(new TextBlock { Text = "Leader account", Foreground = Brushes.White });
                _leader = new ComboBox { ItemsSource = leaders, SelectedItem = leaderName, Height = 26, Margin = new Thickness(0, 4, 0, 18) };
                if (_leader.SelectedIndex < 0 && leaders.Count > 0) _leader.SelectedIndex = 0;
                page.Children.Add(_leader);
                StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                Button save = new Button { Content = "Save", Width = 75, Margin = new Thickness(0, 0, 8, 0) };
                save.Click += (s, e) =>
                {
                    GroupName = _name.Text.Trim();
                    LeaderAccountName = _leader.SelectedItem as string;
                    if (string.IsNullOrWhiteSpace(GroupName) || string.IsNullOrWhiteSpace(LeaderAccountName))
                    {
                        MessageBox.Show("A group name and leader account are required.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    DialogResult = true;
                };
                buttons.Children.Add(save);
                Button cancel = new Button { Content = "Cancel", Width = 75 };
                cancel.Click += (s, e) => DialogResult = false;
                buttons.Children.Add(cancel);
                page.Children.Add(buttons);
                Content = page;
            }
        }

        #endregion
    }

    #endregion

    #region Copier

    // The copy engine: mirrors every leader order to the followers routed to that
    // leader and keeps each follower order converged with its master. No WPF:
    // tools/bench compiles this region as it is.
    public sealed class Repeater9000Copier
    {
        #region Fields

        private readonly Action<string> _reportStatus; // status line sink, any thread
        private readonly Dictionary<string, Account> _accountCache =
            new Dictionary<string, Account>(StringComparer.Ordinal);
        private Dictionary<string, Account> _subscribedAccounts =
            new Dictionary<string, Account>(StringComparer.Ordinal);  // accounts OnOrderUpdate is attached to; configuring thread only

        // _copiedLeaderOrders only deduplicates the initial copy of a master order.
        // It never suppresses later change/cancel/fill mirroring - that flows
        // through the link maps in _links.
        private readonly ConcurrentDictionary<long, byte> _copiedLeaderOrders =
            new ConcurrentDictionary<long, byte>();
        private readonly ConcurrentDictionary<string, int> _activeEntryLinks =
            new ConcurrentDictionary<string, int>(StringComparer.Ordinal);  // followerName|instrument -> live copied entry count
        private readonly ConcurrentDictionary<string, long> _recentEntryFills =
            new ConcurrentDictionary<string, long>(StringComparer.Ordinal); // followerName|instrument -> last entry fill ticks

        private volatile Dictionary<string, FollowerCopyRoute[]> _leaderRoutesByName =
            new Dictionary<string, FollowerCopyRoute[]>(StringComparer.Ordinal);

        private readonly OrderLinks _links = new OrderLinks();
        private readonly SubmitWorkers _workers;
        private readonly LatencyProbe _probe = new LatencyProbe();
        private readonly Action<OrderLink> _cancelIfOrphaned; // the exit sweep's visitor, allocated once
        private bool _isCopyingEnabled;

        #endregion

        #region Interface

        public Repeater9000Copier(Action<string> reportStatus)
        {
            _reportStatus = reportStatus;
            _workers = new SubmitWorkers(RunRequest);
            _cancelIfOrphaned = CancelIfOrphaned;

            ThreadPool.QueueUserWorkItem(delegate
            {
                // Best effort: anything not prepared just JITs on its first call.
                try
                {
                    PrepareEventPath();
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 warm-up failed: " + ex);
                }
            });
        }

        // Starts false and is never saved, so copying never resumes on startup.
        public bool CopyingEnabled
        {
            get { return _isCopyingEnabled; }
            set { _isCopyingEnabled = value; }
        }

        // Turning the probe on creates its CSV file and throws if it cannot.
        public bool LatencyProbeEnabled
        {
            get { return _probe.Enabled; }
            set { _probe.Enabled = value; }
        }

        // True while any copied order is still mapped to its master.
        public bool HasActiveCopies
        {
            get { return !_links.IsEmpty; }
        }

        // The connected accounts, live, in cache order. Configuring thread only.
        public IEnumerable<string> AccountNames
        {
            get { return _accountCache.Keys; }
        }

        // No follower worker holds or awaits a request. tools/bench waits on it between events.
        internal bool IsIdle
        {
            get { return _workers.IsIdle; }
        }

        // Subscriptions outlive the cache: the next Configure reconciles them.
        public void RefreshAccounts()
        {
            _accountCache.Clear();
            lock (Account.All)
            {
                foreach (Account account in Account.All)
                {
                    if (account.Connection != null && account.Connection.Status == ConnectionStatus.Connected)
                    {
                        _accountCache[account.Name] = account;
                    }
                }
            }
        }

        // Rebuilds the leader -> follower routes and the account event subscriptions.
        public void Configure(IEnumerable<FollowerAccountData> followers, IEnumerable<FollowerGroupData> groups)
        {
            if (_workers.IsClosed)
                return;

            Dictionary<string, List<FollowerCopyRoute>> routeLists =
                new Dictionary<string, List<FollowerCopyRoute>>(StringComparer.Ordinal);
            HashSet<string> followerNames = new HashSet<string>(StringComparer.Ordinal);

            foreach (FollowerAccountData follower in followers)
            {
                if (string.IsNullOrEmpty(follower.AccountName)) continue;
                followerNames.Add(follower.AccountName);

                string leader = LeaderOf(follower, groups);
                if (string.IsNullOrEmpty(leader)) continue;

                Account followerAccount;
                if (!_accountCache.TryGetValue(follower.AccountName, out followerAccount))
                    continue;

                // Workers start with their route, not on the first copy, so the
                // first trade of the session never waits for thread startup.
                FollowerCopyRoute route = new FollowerCopyRoute(follower.AccountName, followerAccount,
                    _workers.For(follower.AccountName));

                List<FollowerCopyRoute> routesForLeader;
                if (!routeLists.TryGetValue(leader, out routesForLeader))
                {
                    routesForLeader = new List<FollowerCopyRoute>();
                    routeLists[leader] = routesForLeader;
                }

                routesForLeader.Add(route);
            }

            Dictionary<string, FollowerCopyRoute[]> routesByLeader =
                new Dictionary<string, FollowerCopyRoute[]>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, List<FollowerCopyRoute>> pair in routeLists)
                routesByLeader[pair.Key] = pair.Value.ToArray();

            // Before the routes: every event they admit finds its leader's OCO tracking.
            _links.TrackLeaders(routesByLeader.Keys);
            _leaderRoutesByName = routesByLeader;
            SyncAccountEventSubscriptions(followerNames);
        }

        // Flattens every follower account that holds a position; returns how many.
        public int Flatten(IEnumerable<FollowerAccountData> followers)
        {
            int flattened = 0;
            foreach (FollowerAccountData follower in followers)
            {
                if (string.IsNullOrEmpty(follower.AccountName)) continue;
                Account account;
                if (!_accountCache.TryGetValue(follower.AccountName, out account)) continue;
                try
                {
                    List<Instrument> instruments = new List<Instrument>();
                    lock (account.Positions)
                        foreach (Position position in account.Positions)
                            if (position.MarketPosition != MarketPosition.Flat) instruments.Add(position.Instrument);
                    if (instruments.Count > 0)
                    {
                        account.Flatten(instruments);
                        flattened++;
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 flatten failed: " + ex);
                }
            }
            return flattened;
        }

        // Fences off every follower account call, stops the workers and drops the
        // event subscriptions. Configure does nothing afterwards.
        public void Close()
        {
            _workers.Close();
            UnsubscribeFromAccountEvents();
            _links.TrackLeaders(new string[0]);
        }

        #endregion

        #region Account Events and Routes

        // The leader of the first group named like the follower's group.
        private static string LeaderOf(FollowerAccountData follower, IEnumerable<FollowerGroupData> groups)
        {
            if (!follower.HasGroup) return null;

            foreach (FollowerGroupData group in groups)
            {
                if (group.GroupName == follower.GroupName)
                    return string.IsNullOrEmpty(group.LeaderAccountName) ? null : group.LeaderAccountName;
            }
            return null;
        }

        // Attaches OnOrderUpdate to exactly the cached leader and follower accounts. An
        // account that stays keeps its handler throughout, so none of its events is lost.
        // Dispatch goes by account name, so a replaced account instance loses its handler
        // before the new one gets it: the two never both feed the copier.
        private void SyncAccountEventSubscriptions(HashSet<string> followerNames)
        {
            Dictionary<string, Account> subscribed = new Dictionary<string, Account>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, Account> pair in _accountCache)
            {
                if (_leaderRoutesByName.ContainsKey(pair.Key) || followerNames.Contains(pair.Key))
                    subscribed[pair.Key] = pair.Value;
            }
            foreach (KeyValuePair<string, Account> pair in _subscribedAccounts)
            {
                Account kept;
                if (!subscribed.TryGetValue(pair.Key, out kept) || !ReferenceEquals(kept, pair.Value))
                    Unsubscribe(pair.Value);
            }
            foreach (KeyValuePair<string, Account> pair in subscribed)
            {
                Account current;
                if (!_subscribedAccounts.TryGetValue(pair.Key, out current) || !ReferenceEquals(current, pair.Value))
                    pair.Value.OrderUpdate += OnOrderUpdate;
            }
            _subscribedAccounts = subscribed;
        }

        private void UnsubscribeFromAccountEvents()
        {
            foreach (Account account in _subscribedAccounts.Values)
                Unsubscribe(account);
            _subscribedAccounts.Clear();
        }

        private void Unsubscribe(Account account)
        {
            try
            {
                account.OrderUpdate -= OnOrderUpdate;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 unsubscribe failed: " + ex);
            }
        }

        #endregion

        #region Event Handlers - Order Updates

        private void CopyLeaderOrderToFollowers(Account account, Order order,
            long masterReceivedTicks, DateTime masterReceivedUtc)
        {
            if (!_isCopyingEnabled || _workers.IsClosed) return;
            if (!_copiedLeaderOrders.TryAdd(order.Id, 0)) return;

            FollowerCopyRoute[] routes;
            if (!_leaderRoutesByName.TryGetValue(account.Name, out routes) || routes.Length == 0)
                return;

            Instrument instrument = order.Instrument;
            bool isExit = IsExitOrder(account, order);
            string masterOco = order.Oco ?? string.Empty;
            double limitPrice = order.LimitPrice;
            double stopPrice = order.StopPrice;
            int leaderQuantity = order.Quantity;

            // Pass 1: build and register every link before any submit can run,
            // so master change/cancel events always find the mapping. The hand-off
            // storage is reserved first: nothing follower-sized may be allocated
            // between registering a link and posting its create.
            List<OrderLink> links = new List<OrderLink>(routes.Length);
            OrderLink[] toPost = new OrderLink[routes.Length];
            int count = 0;
            WorkBatch batch = new WorkBatch(routes.Length);
            for (int i = 0; i < routes.Length; i++)
            {
                try
                {
                    FollowerCopyRoute route = routes[i];
                    string followerName = route.FollowerName;
                    string scopeKey = route.ScopeKey(instrument);

                    // Exits are copied whenever the follower has copied exposure to protect.
                    bool copyable = !isExit || CanCopyExitToFollower(route, instrument, scopeKey);
                    if (!copyable)
                        continue;

                    int quantity = leaderQuantity;
                    if (quantity <= 0)
                        continue;

                    // Sibling stop/target copies share one follower OCO id, so the
                    // venue's own OCO handling protects the bracket even if the copier lags.
                    string followerOco = _links.FollowerOco(masterOco, followerName);

                    OrderLink link = new OrderLink(account, order.Id, masterOco, route, scopeKey,
                        instrument, order.OrderAction, order.OrderType, order.TimeInForce,
                        followerOco, isExit, quantity, limitPrice, stopPrice);

                    // At most one link per master order per follower account.
                    if (!_links.TryAdd(link))
                        continue;
                    links.Add(link);
                    toPost[count++] = link;
                    _links.JoinOcoGroup(link);

                    if (!isExit)
                        AddActiveEntryLink(scopeKey);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 route copy failed: " + ex);
                }
            }

            if (count == 0)
                return;

            _links.AddMaster(order.Id, links);

            // Pass 2: hand off to the per-follower submit workers. Iterate the private
            // array: once published, `links` shrinks as follower orders finish.
            try
            {
                for (int i = 0; i < count; i++)
                    batch.Add(toPost[i].Queue, new CopyRequest(toPost[i], masterReceivedTicks, masterReceivedUtc));
            }
            finally
            {
                batch.Wake(); // whatever was queued gets its wake, even if a later Add failed
            }
        }

        private void OnOrderUpdate(object sender, OrderEventArgs e)
        {
            long nowTicks = Stopwatch.GetTimestamp();

            if (_workers.IsClosed) return;

            Order order = e.Order;
            if (order == null) return;

            Account account = sender as Account;
            if (account == null) return;

            // Safety-critical mirroring runs first. Latency probe/UI work runs
            // strictly afterwards so it can never delay an order action.
            if (_leaderRoutesByName.ContainsKey(account.Name))
                HandleMasterOrderUpdate(account, order, e, nowTicks);
            else
                HandleFollowerOrderUpdate(order, e);

            _probe.OnOrderUpdate(order, e.OrderState, nowTicks);
        }

        private void HandleMasterOrderUpdate(Account account, Order order, OrderEventArgs e,
            long masterReceivedTicks)
        {
            OrderState orderState = e.OrderState;
            long masterOrderId = order.Id;

            // Before any handling, so a sibling's cancel finds this order's fill.
            bool ocoSiblingFilled = _links.TrackMasterOrder(account.Name, order.Oco, masterOrderId, orderState);

            List<OrderLink> links;
            if (!_links.TryGetMaster(masterOrderId, out links))
            {
                if (IsCopyableLeaderSubmission(orderState))
                {
                    if (_isCopyingEnabled && IsCopyableMasterOrder(order))
                        CopyLeaderOrderToFollowers(account, order, masterReceivedTicks, DateTime.UtcNow);
                    return;
                }

                if (orderState == OrderState.Cancelled || orderState == OrderState.Rejected ||
                    orderState == OrderState.Filled)
                {
                    byte claimed;
                    _copiedLeaderOrders.TryRemove(masterOrderId, out claimed);

                    // Fail closed: a master exit ended but no mapping exists for it
                    // (e.g. the copier was restarted mid-trade). Cancel matching
                    // unmanaged copied exits instead of guessing a remap.
                    if (orderState != OrderState.Rejected && IsExitOrder(account, order))
                        ReconcileUnmappedMasterExit(account, order);
                }
                return;
            }

            switch (orderState)
            {
                case OrderState.Accepted:
                case OrderState.Working:
                case OrderState.TriggerPending:
                    MirrorMasterOrderChange(order, links);
                    break;

                case OrderState.Filled:
                    HandleMasterOrderFilled(order, links);
                    break;

                case OrderState.Cancelled:
                    HandleMasterOrderCancelled(order, links, ocoSiblingFilled);
                    break;

                case OrderState.Rejected:
                    CancelFollowerLinks(links);
                    CancelFollowerOcoGroups(links);
                    CleanupMasterOrder(masterOrderId);
                    break;
            }
        }

        // The master ATM moved a stop/target or changed quantity: converge the
        // mapped follower orders via Account.Change. Never recreate the order.
        private void MirrorMasterOrderChange(Order masterOrder, List<OrderLink> links)
        {
            double limitPrice = masterOrder.LimitPrice;
            double stopPrice = masterOrder.StopPrice;
            int masterQuantity = masterOrder.Quantity;

            OrderLink[] snapshot = OrderLinks.Snapshot(links);
            // Allocated before any target is written: once a target changes, nothing
            // may fail before its sync is claimed and queued, or an identical later
            // update would see no change and the follower would never converge.
            WorkBatch batch = new WorkBatch(snapshot.Length);
            try
            {
                for (int i = 0; i < snapshot.Length; i++)
                {
                    OrderLink link = snapshot[i];
                    int quantity = masterQuantity;
                    bool dirty = false;
                    lock (link)
                    {
                        if (link.IsTerminal || link.CancelRequested)
                            continue;
                        if (link.TargetLimitPrice != limitPrice)
                        {
                            link.TargetLimitPrice = limitPrice;
                            dirty = true;
                        }
                        if (link.TargetStopPrice != stopPrice)
                        {
                            link.TargetStopPrice = stopPrice;
                            dirty = true;
                        }
                        if (quantity > 0 && link.TargetQuantity != quantity)
                        {
                            link.TargetQuantity = quantity;
                            dirty = true;
                        }
                    }
                    if (dirty && ClaimSync(link))
                        batch.Add(link.Queue, link.SyncRequest);
                }
            }
            finally
            {
                batch.Wake();
            }
        }

        private void HandleMasterOrderFilled(Order masterOrder, List<OrderLink> links)
        {
            // Follower copies of a filled master order stay working on purpose:
            // the follower bracket resolves through its own fills and OCO. A
            // follower stop is never cancelled just because the master filled.
            OrderLink[] snapshot = OrderLinks.Snapshot(links);
            for (int i = 0; i < snapshot.Length; i++)
                snapshot[i].MasterTerminal = true;

            CleanupMasterOrder(masterOrder.Id);
        }

        private void HandleMasterOrderCancelled(Order masterOrder, List<OrderLink> links, bool ocoSiblingFilled)
        {
            if (!ocoSiblingFilled)
            {
                // Genuine cancel (trader or ATM removed the order): mirror it.
                CancelFollowerLinks(links);
            }
            else
            {
                // The master ATM cancelled this order because its OCO sibling
                // filled. The follower bracket keeps protecting the follower
                // position and resolves via its own OCO; only enforce the cancel
                // where the follower's own sibling already filled.
                OrderLink[] snapshot = OrderLinks.Snapshot(links);
                for (int i = 0; i < snapshot.Length; i++)
                {
                    OrderLink link = snapshot[i];
                    link.MasterTerminal = true;
                    if (_links.HasFilledSibling(link))
                        RequestLinkCancel(link);
                }
            }
            CleanupMasterOrder(masterOrder.Id);
        }

        private void CancelFollowerLinks(List<OrderLink> links)
        {
            OrderLink[] snapshot = OrderLinks.Snapshot(links);
            for (int i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].MasterTerminal = true;
                RequestLinkCancel(snapshot[i]);
            }
        }

        // Risk cancels are immediate: they run inline on the event thread, not
        // through the submit queue. If the follower order is still being created
        // the flag makes the worker fail it closed instead.
        private void RequestLinkCancel(OrderLink link)
        {
            Order followerOrder = null;
            lock (link)
            {
                if (link.IsTerminal)
                    return;
                link.CancelRequested = true;
                if (link.FollowerOrder != null && link.IsSubmitted)
                    followerOrder = link.FollowerOrder;
            }

            if (followerOrder != null)
                TryCancelOrder(link, followerOrder);
            else
                EnqueueLinkSync(link);
        }

        private void TryCancelOrder(OrderLink link, Order order)
        {
            try
            {
                SubmitQueue queue = link.Queue;
                if (queue.Enter())
                {
                    try
                    {
                        if (IsActiveOrderState(order.OrderState))
                            link.FollowerAccount.Cancel(new Order[] { order });
                    }
                    finally
                    {
                        queue.Exit();
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 cancel failed: " + ex);
            }
        }

        private void CleanupMasterOrder(long masterOrderId)
        {
            _links.RemoveMaster(masterOrderId);
            byte claimed;
            _copiedLeaderOrders.TryRemove(masterOrderId, out claimed);
        }

        private void HandleFollowerOrderUpdate(Order order, OrderEventArgs e)
        {
            OrderLink link;
            if (!_links.TryGetByFollowerOrder(order.Id, out link))
                return;

            OrderState orderState = e.OrderState;

            if (orderState == OrderState.Filled)
            {
                lock (link)
                {
                    link.IsFilled = true;
                    link.IsTerminal = true;
                }

                if (link.IsExit)
                {
                    // Follower bracket cleanup must not wait for the master: if a
                    // follower target fills before the master's, the sibling stop
                    // is cancelled right here (the shared follower OCO id is the
                    // venue-side backstop for the same case).
                    CancelFollowerOcoSiblings(link);
                    SweepFollowerExitsIfMasterFlat(link);
                }
                else
                {
                    // Bridge the gap between the entry fill and the position
                    // becoming visible, so bracket copies are never skipped.
                    _recentEntryFills[link.ScopeKey] = Stopwatch.GetTimestamp();
                    RemoveActiveEntryLink(link.ScopeKey);
                }

                _links.Remove(link);
            }
            else if (orderState == OrderState.Cancelled || orderState == OrderState.Rejected)
            {
                lock (link)
                    link.IsTerminal = true;

                if (orderState == OrderState.Rejected && link.IsExit)
                    CancelFollowerOcoSiblings(link);

                if (!link.IsExit)
                    RemoveActiveEntryLink(link.ScopeKey);

                _links.Remove(link);
            }
        }

        private void CancelFollowerOcoSiblings(OrderLink filledLink)
        {
            OrderLink[] members = _links.OcoGroup(filledLink);
            if (members == null)
                return;

            for (int i = 0; i < members.Length; i++)
            {
                if (!ReferenceEquals(members[i], filledLink))
                    RequestLinkCancel(members[i]);
            }
        }

        private void CancelFollowerOcoGroups(List<OrderLink> links)
        {
            OrderLink[] snapshot = OrderLinks.Snapshot(links);
            for (int i = 0; i < snapshot.Length; i++)
                CancelFollowerOcoSiblings(snapshot[i]);
        }

        // Fail closed: after a follower take profit fills and the master is flat,
        // no copied exit whose bracket already resolved (its follower OCO group
        // saw a fill, or it is a single-order mapping whose master order is gone)
        // may stay working. Groups still protecting an open follower position are
        // left alone. Slow-path reconciliation; runs only on a follower exit fill.
        private void SweepFollowerExitsIfMasterFlat(OrderLink filledExit)
        {
            if (HasOpenPosition(filledExit.MasterAccount, filledExit.Instrument))
                return;

            _links.ForEachLiveExit(filledExit.FollowerName, filledExit.Instrument.FullName, _cancelIfOrphaned);
        }

        private void CancelIfOrphaned(OrderLink link)
        {
            bool orphaned = link.FollowerOco.Length == 0
                ? link.MasterTerminal
                : _links.HasFilledSibling(link);

            if (orphaned)
                RequestLinkCancel(link);
        }

        // Fail closed: a master exit went terminal but we hold no mapping for it
        // (e.g. copier restart). Cancel working copied exits we no longer manage.
        private void ReconcileUnmappedMasterExit(Account masterAccount, Order masterOrder)
        {
            FollowerCopyRoute[] routes;
            if (!_leaderRoutesByName.TryGetValue(masterAccount.Name, out routes))
                return;

            string instrumentName = masterOrder.Instrument != null
                ? masterOrder.Instrument.FullName
                : null;
            if (instrumentName == null)
                return;

            for (int i = 0; i < routes.Length; i++)
            {
                Account followerAccount = routes[i].Account;
                try
                {
                    List<Order> toCancel = null;
                    lock (followerAccount.Orders)
                    {
                        foreach (Order followerOrder in followerAccount.Orders)
                        {
                            if (!IsActiveOrderState(followerOrder.OrderState)) continue;
                            if (!IsExitOrder(followerAccount, followerOrder)) continue;
                            if (!string.Equals(followerOrder.Name, "REPEATER9000", StringComparison.Ordinal)) continue;
                            if (followerOrder.Instrument == null ||
                                followerOrder.Instrument.FullName != instrumentName) continue;
                            if (_links.IsMapped(followerOrder.Id)) continue;

                            if (toCancel == null)
                                toCancel = new List<Order>();
                            toCancel.Add(followerOrder);
                        }
                    }
                    SubmitQueue queue = routes[i].Queue;
                    if (toCancel != null && queue.Enter())
                    {
                        try
                        {
                            followerAccount.Cancel(toCancel);
                        }
                        finally
                        {
                            queue.Exit();
                        }
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 exit reconciliation failed: " + ex);
                }
            }
        }

        private void AddActiveEntryLink(string scopeKey)
        {
            _activeEntryLinks.AddOrUpdate(scopeKey, 1, (k, current) => current + 1);
        }

        private void RemoveActiveEntryLink(string scopeKey)
        {
            int count = _activeEntryLinks.AddOrUpdate(scopeKey, 0, (k, current) => Math.Max(0, current - 1));
            if (count == 0)
                ((ICollection<KeyValuePair<string, int>>)_activeEntryLinks).Remove(
                    new KeyValuePair<string, int>(scopeKey, 0));
        }

        // A master exit is only copied to followers that have copied exposure to
        // protect: a live copied entry order or an open position. This keeps
        // rejected/skipped followers from receiving naked exit orders.
        private bool CanCopyExitToFollower(FollowerCopyRoute route, Instrument instrument, string key)
        {
            int activeEntries;
            if (_activeEntryLinks.TryGetValue(key, out activeEntries) && activeEntries > 0)
                return true;

            long fillTicks;
            if (_recentEntryFills.TryGetValue(key, out fillTicks))
            {
                if (TicksToMilliseconds(Stopwatch.GetTimestamp() - fillTicks) < 10000)
                    return true;
                ((ICollection<KeyValuePair<string, long>>)_recentEntryFills).Remove(
                    new KeyValuePair<string, long>(key, fillTicks));
            }

            return HasOpenPosition(route.Account, instrument);
        }

        private static bool HasOpenPosition(Account account, Instrument instrument)
        {
            return GetMarketPosition(account, instrument) != MarketPosition.Flat;
        }

        private static MarketPosition GetMarketPosition(Account account, Instrument instrument)
        {
            try
            {
                string instrumentName = instrument.FullName;
                foreach (Position position in account.Positions)
                {
                    if (position.MarketPosition != MarketPosition.Flat &&
                        position.Instrument != null &&
                        position.Instrument.FullName == instrumentName)
                        return position.MarketPosition;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 position lookup failed: " + ex);
            }
            return MarketPosition.Flat;
        }

        private bool ClaimSync(OrderLink link)
        {
            return !_workers.IsClosed && Interlocked.Exchange(ref link.SyncQueued, 1) == 0;
        }

        private void EnqueueLinkSync(OrderLink link)
        {
            if (!ClaimSync(link))
                return;
            link.Queue.Post(link.SyncRequest);
        }

        private bool IsCopyableLeaderSubmission(OrderState orderState)
        {
            return orderState == OrderState.Submitted ||
                orderState == OrderState.Accepted ||
                orderState == OrderState.Working ||
                orderState == OrderState.TriggerPending;
        }

        // Entries and ATM stop/target children are all copied; the child orders
        // carry the master OCO that drives follower-side OCO assignment.
        private static bool IsCopyableMasterOrder(Order order)
        {
            OrderAction action = order.OrderAction;
            if (action != OrderAction.Buy && action != OrderAction.SellShort &&
                action != OrderAction.Sell && action != OrderAction.BuyToCover)
                return false;

            OrderType type = order.OrderType;
            return type == OrderType.Market || type == OrderType.Limit ||
                type == OrderType.StopMarket || type == OrderType.StopLimit ||
                type == OrderType.MIT;
        }

        // A master order is an exit only if it closes against the master's live
        // position in that instrument. A Sell placed while flat is a short ENTRY
        // (NT8 does not reliably use SellShort), so it must copy as an entry.
        private static bool IsExitOrder(Account account, Order order)
        {
            OrderAction action = order.OrderAction;
            if (action == OrderAction.BuyToCover)
                return true;
            if (action == OrderAction.SellShort)
                return false;

            MarketPosition position = GetMarketPosition(account, order.Instrument);
            return action == OrderAction.Sell
                ? position == MarketPosition.Long
                : position == MarketPosition.Short;
        }

        private static bool IsActiveOrderState(OrderState state)
        {
            return state == OrderState.Submitted || state == OrderState.Accepted ||
                state == OrderState.Working || state == OrderState.TriggerPending ||
                state == OrderState.ChangePending || state == OrderState.ChangeSubmitted ||
                state == OrderState.PartFilled;
        }

        private static string FollowerScopeKey(string followerName, Instrument instrument)
        {
            return followerName + "|" + instrument.FullName;
        }

        private void AbandonUnsubmittedLink(OrderLink link)
        {
            Order followerOrder;
            lock (link)
            {
                link.IsTerminal = true;
                followerOrder = link.FollowerOrder;
            }
            if (!link.IsExit)
                RemoveActiveEntryLink(link.ScopeKey);
            if (followerOrder != null)
                _probe.Forget(followerOrder.Id);
            _links.Remove(link);
        }

        // Runs on the follower's submit worker.
        private void RunRequest(CopyRequest request)
        {
            if (request.IsCreate)
                CopyExecutionToFollower(request);
            else
            {
                Interlocked.Exchange(ref request.Link.SyncQueued, 0);
                SyncFollowerOrder(request.Link);
            }
        }

        private void CopyExecutionToFollower(CopyRequest request)
        {
            OrderLink link = request.Link;
            string followerName = link.FollowerName;
            Order followerOrder = null;

            try
            {
                if (_workers.IsClosed)
                {
                    AbandonUnsubmittedLink(link);
                    return;
                }
                double limitPrice = 0;
                double stopPrice = 0;
                int quantity = 0;
                bool abandoned = false;
                lock (link)
                {
                    if (link.CancelRequested || link.IsTerminal)
                    {
                        link.IsTerminal = true;
                        abandoned = true;
                    }
                    else
                    {
                        limitPrice = link.TargetLimitPrice;
                        stopPrice = link.TargetStopPrice;
                        quantity = link.TargetQuantity;
                    }
                }
                if (abandoned)
                {
                    AbandonUnsubmittedLink(link);
                    return;
                }

                long orderCreatedTicks = Stopwatch.GetTimestamp();
                followerOrder = link.FollowerAccount.CreateOrder(
                    link.Instrument,
                    link.OrderAction,
                    link.OrderType,
                    OrderEntry.Automated,
                    link.TimeInForce,
                    quantity,
                    limitPrice,
                    stopPrice,
                    link.FollowerOco,
                    "REPEATER9000",
                    Core.Globals.MaxDate,
                    null);

                lock (link)
                    link.FollowerOrder = followerOrder;
                _links.MapFollowerOrder(followerOrder.Id, link);

                long beforeSubmitTicks = Stopwatch.GetTimestamp();
                _probe.Record(followerOrder.Id, followerName, request.MasterReceivedTicks, orderCreatedTicks,
                    beforeSubmitTicks, beforeSubmitTicks, request.MasterReceivedUtc);

                if (link.Queue.Enter())
                {
                    try
                    {
                        lock (link)
                        {
                            if (link.CancelRequested || link.IsTerminal)
                                abandoned = true;
                        }
                        if (!abandoned)
                            link.FollowerAccount.Submit(new Order[] { followerOrder });
                    }
                    finally
                    {
                        link.Queue.Exit();
                    }
                }
                else
                    abandoned = true;
                if (abandoned)
                {
                    AbandonUnsubmittedLink(link);
                    return;
                }

                long afterSubmitTicks = Stopwatch.GetTimestamp();
                _probe.Record(followerOrder.Id, followerName, request.MasterReceivedTicks, orderCreatedTicks,
                    beforeSubmitTicks, afterSubmitTicks, request.MasterReceivedUtc);

                bool cancelNow = false;
                bool resync = false;
                lock (link)
                {
                    link.IsSubmitted = true;
                    if (link.CancelRequested)
                        cancelNow = true;
                    else if (link.TargetLimitPrice != limitPrice ||
                        link.TargetStopPrice != stopPrice ||
                        link.TargetQuantity != quantity)
                        resync = true;
                }

                // The master may have moved or cancelled the order while this
                // submit was in flight; converge before going back to the queue.
                if (cancelNow)
                    TryCancelOrder(link, followerOrder);
                else if (resync)
                    SyncFollowerOrder(link);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 follower copy failed: " + ex);
                lock (link)
                    link.IsTerminal = true;
                if (!link.IsExit)
                    RemoveActiveEntryLink(link.ScopeKey);
                if (followerOrder != null)
                    _probe.Forget(followerOrder.Id);
                _links.Remove(link);

                _reportStatus(string.Format("Error copying to {0}: {1}", followerName, ex.Message));
            }
        }

        // Converge a mapped follower order to the master's latest state: cancel
        // if the master went away, otherwise Change price/quantity in place.
        private void SyncFollowerOrder(OrderLink link)
        {
            if (_workers.IsClosed)
                return;
            Order followerOrder;
            bool cancelRequested;
            double limitPrice;
            double stopPrice;
            int quantity;

            lock (link)
            {
                if (link.IsTerminal || link.FollowerOrder == null || !link.IsSubmitted)
                    return;
                followerOrder = link.FollowerOrder;
                cancelRequested = link.CancelRequested;
                limitPrice = link.TargetLimitPrice;
                stopPrice = link.TargetStopPrice;
                quantity = link.TargetQuantity;
            }

            if (cancelRequested)
            {
                TryCancelOrder(link, followerOrder);
                return;
            }

            if (!IsActiveOrderState(followerOrder.OrderState))
                return;

            try
            {
                bool changed = false;
                OrderType orderType = followerOrder.OrderType;

                if ((orderType == OrderType.Limit || orderType == OrderType.StopLimit) &&
                    limitPrice > 0 && followerOrder.LimitPrice != limitPrice)
                {
                    followerOrder.LimitPriceChanged = limitPrice;
                    changed = true;
                }

                if ((orderType == OrderType.StopMarket || orderType == OrderType.StopLimit ||
                    orderType == OrderType.MIT) &&
                    stopPrice > 0 && followerOrder.StopPrice != stopPrice)
                {
                    followerOrder.StopPriceChanged = stopPrice;
                    changed = true;
                }

                if (quantity > 0 && followerOrder.Quantity != quantity)
                {
                    followerOrder.QuantityChanged = quantity;
                    changed = true;
                }

                SubmitQueue queue = link.Queue;
                if (changed && queue.Enter())
                {
                    try
                    {
                        link.FollowerAccount.Change(new Order[] { followerOrder });
                    }
                    finally
                    {
                        queue.Exit();
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 follower sync failed: " + ex);
            }
        }

        private static double TicksToMilliseconds(long ticks)
        {
            return ticks * 1000.0 / Stopwatch.Frequency;
        }

        #endregion

        #region JIT Warm-up

        // JIT the copier ahead of the first trade. Otherwise the first copy of the
        // session compiles and loads, on the account event thread, this class, its
        // nested types and every generic collection they hold (including the
        // collections' own node and segment types), delaying every follower.
        private static void PrepareEventPath()
        {
            const System.Reflection.BindingFlags members = System.Reflection.BindingFlags.DeclaredOnly |
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            // Nested types of nested types too: the modules' own lambda and iterator classes.
            List<Type> types = new List<Type>(typeof(Repeater9000Copier).GetNestedTypes(members));
            for (int n = 0; n < types.Count; n++)
                types.AddRange(types[n].GetNestedTypes(members));
            types.Add(typeof(Repeater9000Copier));
            HashSet<Type> seen = new HashSet<Type>(types);
            int ownTypes = types.Count;
            GC.KeepAlive(DateTime.UtcNow); // its first call pays a one-time setup (~10 us)
            for (int t = 0; t < ownTypes; t++)
            {
                if (!types[t].ContainsGenericParameters)
                    System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(types[t].TypeHandle);
                foreach (System.Reflection.FieldInfo field in types[t].GetFields(members))
                    AddGenericType(field.FieldType, types, seen);
            }

            foreach (Type type in types)
            {
                if (type.ContainsGenericParameters)
                    continue;
                RuntimeTypeHandle[] instantiation = null;
                if (type.IsGenericType)
                {
                    Type[] arguments = type.GetGenericArguments();
                    instantiation = new RuntimeTypeHandle[arguments.Length];
                    for (int i = 0; i < arguments.Length; i++)
                        instantiation[i] = arguments[i].TypeHandle;
                }

                List<System.Reflection.MethodBase> methods =
                    new List<System.Reflection.MethodBase>(type.GetMethods(members));
                methods.AddRange(type.GetConstructors(members));
                foreach (System.Reflection.MethodBase method in methods)
                {
                    if (method.IsAbstract || method.ContainsGenericParameters)
                        continue;
                    try
                    {
                        System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle, instantiation);
                    }
                    catch (Exception)
                    {
                        // Best effort: a method that cannot be prepared JITs on its first call.
                    }
                }
            }
        }

        // A closed generic type (or array of one) plus its generic definition's nested
        // types closed over the same arguments: dictionary nodes, queue segments.
        private static void AddGenericType(Type type, List<Type> types, HashSet<Type> seen)
        {
            while (type.IsArray)
                type = type.GetElementType();
            if (!type.IsGenericType || type.ContainsGenericParameters || !seen.Add(type))
                return;
            types.Add(type);
            Type[] arguments = type.GetGenericArguments();

            // Struct keys: the default comparer is built by reflection and JIT-compiled
            // on first use (over 100 us on the first copy); build and prepare it now.
            foreach (Type argument in arguments)
            {
                if (!argument.IsValueType)
                    continue;
                object comparer = typeof(EqualityComparer<>).MakeGenericType(argument)
                    .GetProperty("Default").GetValue(null, null);
                if (seen.Add(comparer.GetType()))
                    types.Add(comparer.GetType());
            }
            foreach (Type nested in type.GetGenericTypeDefinition().GetNestedTypes(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            {
                if (!nested.IsGenericTypeDefinition || nested.GetGenericArguments().Length != arguments.Length)
                    continue;
                try
                {
                    AddGenericType(nested.MakeGenericType(arguments), types, seen);
                }
                catch (ArgumentException)
                {
                    // The nested type's constraints reject these arguments; skip it.
                }
            }
        }

        #endregion

        #region Routes and Links

        private sealed class FollowerCopyRoute
        {
            public readonly string FollowerName;
            public readonly Account Account;
            public readonly SubmitQueue Queue;
            private Tuple<Instrument, string> _scopeKey; // last instrument's key; immutable, so races only miss

            public FollowerCopyRoute(string followerName, Account account, SubmitQueue queue)
            {
                FollowerName = followerName;
                Account = account;
                Queue = queue;
            }

            public string ScopeKey(Instrument instrument)
            {
                Tuple<Instrument, string> entry = _scopeKey;
                if (entry == null || !ReferenceEquals(entry.Item1, instrument))
                    _scopeKey = entry = Tuple.Create(instrument, FollowerScopeKey(FollowerName, instrument));
                return entry.Item2;
            }
        }

        // One mapped follower order per master order per follower account. The
        // master ATM is the source of truth; the link carries the latest master
        // state (Target*) that the follower order must converge to. The link is
        // its own lock: lock (link) guards FollowerOrder and the Target* fields.
        private sealed class OrderLink
        {
            public readonly Account MasterAccount;
            public readonly long MasterOrderId;
            public readonly string MasterOco;
            public readonly string FollowerName;
            public readonly Account FollowerAccount;
            public readonly Instrument Instrument;
            public readonly OrderAction OrderAction;
            public readonly OrderType OrderType;
            public readonly TimeInForce TimeInForce;
            public readonly string FollowerOco;
            public readonly string ScopeKey;         // FollowerScopeKey(follower, instrument)
            public readonly bool IsExit;
            public readonly SubmitQueue Queue;       // the follower's submit worker
            public readonly CopyRequest SyncRequest; // reused: SyncQueued allows one in flight

            public Order FollowerOrder;          // assigned once by the submit worker (under the lock)
            public volatile bool IsSubmitted;
            public volatile bool CancelRequested;
            public volatile bool IsTerminal;     // follower order reached a terminal state
            public volatile bool IsFilled;       // follower order fully filled
            public volatile bool MasterTerminal; // master order filled/cancelled/rejected
            public int SyncQueued;

            public double TargetLimitPrice;      // master-side values, under the lock
            public double TargetStopPrice;
            public int TargetQuantity;           // follower-scaled quantity, under the lock

            public OrderLink(Account masterAccount, long masterOrderId, string masterOco,
                FollowerCopyRoute route, string scopeKey, Instrument instrument,
                OrderAction orderAction, OrderType orderType, TimeInForce timeInForce,
                string followerOco, bool isExit, int quantity, double limitPrice, double stopPrice)
            {
                MasterAccount = masterAccount;
                MasterOrderId = masterOrderId;
                MasterOco = masterOco;
                FollowerName = route.FollowerName;
                FollowerAccount = route.Account;
                Instrument = instrument;
                OrderAction = orderAction;
                OrderType = orderType;
                TimeInForce = timeInForce;
                FollowerOco = followerOco;
                ScopeKey = scopeKey;
                IsExit = isExit;
                Queue = route.Queue;
                SyncRequest = new CopyRequest(this);
                TargetQuantity = quantity;
                TargetLimitPrice = limitPrice;
                TargetStopPrice = stopPrice;
            }
        }

        private sealed class CopyRequest
        {
            public readonly OrderLink Link;
            public readonly bool IsCreate;
            public readonly long MasterReceivedTicks;
            public readonly DateTime MasterReceivedUtc;
            public WorkBatch Batch; // set by SubmitQueue.Post / WorkBatch.Add, read by the worker

            public CopyRequest(OrderLink link, long masterReceivedTicks,
                DateTime masterReceivedUtc)
            {
                Link = link;
                IsCreate = true;
                MasterReceivedTicks = masterReceivedTicks;
                MasterReceivedUtc = masterReceivedUtc;
            }

            public CopyRequest(OrderLink link)
            {
                Link = link;
                IsCreate = false;
            }
        }

        // Every index over the live links, and the follower OCO ids. All maps are
        // touched from account event threads and submit workers, so they are
        // concurrent.
        private sealed class OrderLinks
        {
            // A filled master OCO group's fill memory outlives the moment its leader
            // account confirmed every member terminal by 3 minutes, plus up to one sweep.
            private const int ClosedOcoMemoryMs = 3 * 60 * 1000;
            private const int ClosedOcoSweepMs = 30 * 1000;

            private readonly ConcurrentDictionary<LinkKey, OrderLink> _linksByMasterFollower =
                new ConcurrentDictionary<LinkKey, OrderLink>();                                 // LinkKey(masterOrderId, followerName) -> link
            private readonly ConcurrentDictionary<long, OrderLink> _linksByFollowerOrderId =
                new ConcurrentDictionary<long, OrderLink>();                                    // follower order id -> link
            private readonly ConcurrentDictionary<long, List<OrderLink>> _linksByMasterOrderId =
                new ConcurrentDictionary<long, List<OrderLink>>();                              // master order id -> all follower links
            private readonly ConcurrentDictionary<string, string> _followerOcoByMasterOco =
                new ConcurrentDictionary<string, string>(StringComparer.Ordinal);              // masterOco|followerName -> follower OCO id
            private readonly ConcurrentDictionary<string, List<OrderLink>> _followerOcoGroups =
                new ConcurrentDictionary<string, List<OrderLink>>(StringComparer.Ordinal);     // follower OCO id -> member links
            private readonly ConcurrentDictionary<string, LeaderOcoGroups> _ocoGroupsByLeader =
                new ConcurrentDictionary<string, LeaderOcoGroups>(StringComparer.Ordinal);     // leader account name -> its master OCO groups

            public bool IsEmpty
            {
                get { return _linksByMasterFollower.IsEmpty; }
            }

            // One follower OCO id per master OCO group per follower; "" without a master OCO.
            public string FollowerOco(string masterOco, string followerName)
            {
                if (masterOco.Length == 0)
                    return string.Empty;
                return _followerOcoByMasterOco.GetOrAdd(
                    masterOco + "|" + followerName, k => "RPT9K" + Guid.NewGuid().ToString("N"));
            }

            // False if the follower already has a link for this master order.
            public bool TryAdd(OrderLink link)
            {
                return _linksByMasterFollower.TryAdd(new LinkKey(link.MasterOrderId, link.FollowerName), link);
            }

            public void JoinOcoGroup(OrderLink link)
            {
                if (link.FollowerOco.Length == 0)
                    return;

                List<OrderLink> group = _followerOcoGroups.GetOrAdd(link.FollowerOco,
                    k => new List<OrderLink>());
                lock (group)
                    group.Add(link);
            }

            public void AddMaster(long masterOrderId, List<OrderLink> links)
            {
                _linksByMasterOrderId[masterOrderId] = links;
            }

            public bool TryGetMaster(long masterOrderId, out List<OrderLink> links)
            {
                return _linksByMasterOrderId.TryGetValue(masterOrderId, out links);
            }

            public void RemoveMaster(long masterOrderId)
            {
                List<OrderLink> links;
                _linksByMasterOrderId.TryRemove(masterOrderId, out links);
            }

            public void MapFollowerOrder(long followerOrderId, OrderLink link)
            {
                _linksByFollowerOrderId[followerOrderId] = link;
            }

            public bool TryGetByFollowerOrder(long followerOrderId, out OrderLink link)
            {
                return _linksByFollowerOrderId.TryGetValue(followerOrderId, out link);
            }

            public bool IsMapped(long followerOrderId)
            {
                return _linksByFollowerOrderId.ContainsKey(followerOrderId);
            }

            // Hands visit every exit link of this follower in this instrument that is not
            // terminal yet. Live enumeration, not a snapshot: links mapped or removed
            // meanwhile may be missed. visit runs inside the scan, link by link.
            public void ForEachLiveExit(string followerName, string instrumentName, Action<OrderLink> visit)
            {
                foreach (KeyValuePair<long, OrderLink> pair in _linksByFollowerOrderId)
                {
                    OrderLink link = pair.Value;
                    if (!link.IsExit || link.IsTerminal)
                        continue;
                    if (!string.Equals(link.FollowerName, followerName, StringComparison.Ordinal))
                        continue;
                    if (link.Instrument.FullName != instrumentName)
                        continue;
                    visit(link);
                }
            }

            // A snapshot of the link's follower OCO group, the link included; null without one.
            public OrderLink[] OcoGroup(OrderLink link)
            {
                if (link.FollowerOco.Length == 0)
                    return null;

                List<OrderLink> group;
                if (!_followerOcoGroups.TryGetValue(link.FollowerOco, out group))
                    return null;

                return Snapshot(group);
            }

            public bool HasFilledSibling(OrderLink link)
            {
                OrderLink[] members = OcoGroup(link);
                if (members == null)
                    return false;

                for (int i = 0; i < members.Length; i++)
                {
                    if (!ReferenceEquals(members[i], link) && members[i].IsFilled)
                        return true;
                }
                return false;
            }

            // OCO tracking runs for these leaders. A leader dropped from the routes keeps
            // its tracking ClosedOcoMemoryMs longer, so events its old routes admitted
            // still classify; re-adding it meanwhile keeps everything. Close passes none.
            // Configuring thread only.
            public void TrackLeaders(ICollection<string> leaderNames)
            {
                foreach (KeyValuePair<string, LeaderOcoGroups> pair in _ocoGroupsByLeader)
                {
                    if (!leaderNames.Contains(pair.Key))
                        pair.Value.Retire();
                }
                foreach (string name in leaderNames)
                {
                    while (!_ocoGroupsByLeader.GetOrAdd(name, n => new LeaderOcoGroups(n, _ocoGroupsByLeader)).Reinstate())
                    {
                        // its sweep removed it just now: add a fresh one
                    }
                }
            }

            // Records the order's state in its master OCO group and returns whether a member
            // of that group filled: a cancel with a filled sibling came from NinjaTrader.
            public bool TrackMasterOrder(string leaderName, string masterOco, long orderId, OrderState state)
            {
                LeaderOcoGroups groups;
                return !string.IsNullOrEmpty(masterOco) && _ocoGroupsByLeader.TryGetValue(leaderName, out groups) &&
                    groups.Track(masterOco, orderId, state);
            }

            // One leader account's master OCO groups as the account reports them: every
            // live report adds the order, its terminal report removes it. Once no member
            // is live the group is closed. Without a fill it is forgotten at once; with
            // one, the leader's own sweep timer forgets it ClosedOcoMemoryMs later, because
            // a member the account reports late reopens the group and its cancel must still
            // find the fill. The event thread never touches a timer: arming one costs
            // microseconds.
            private sealed class LeaderOcoGroups
            {
                private readonly ConcurrentDictionary<string, MasterOcoGroup> _groups =
                    new ConcurrentDictionary<string, MasterOcoGroup>(StringComparer.Ordinal);   // master OCO id -> group
                private readonly string _leaderName;
                private readonly ConcurrentDictionary<string, LeaderOcoGroups> _owner;
                private readonly System.Threading.Timer _sweep;
                private bool _retired;   // guarded by this
                private bool _removed;   // guarded by this; out of _owner for good
                private int _retiredAt;  // Environment.TickCount

                public LeaderOcoGroups(string leaderName, ConcurrentDictionary<string, LeaderOcoGroups> owner)
                {
                    _leaderName = leaderName;
                    _owner = owner;
                    _sweep = new System.Threading.Timer(ForgetExpired, null, ClosedOcoSweepMs, ClosedOcoSweepMs);
                }

                public void Retire()
                {
                    lock (this)
                    {
                        if (_retired)
                            return;
                        _retired = true;
                        _retiredAt = Environment.TickCount;
                    }
                }

                // False once the sweep removed it. Every group stays as it was: a member seen
                // live before retirement may still be live, and only its own terminal event
                // may close the group. One that ended unobserved keeps its group for good.
                public bool Reinstate()
                {
                    lock (this)
                    {
                        _retired = false;
                        return !_removed;
                    }
                }

                public bool Track(string masterOco, long orderId, OrderState state)
                {
                    bool ended = state == OrderState.Cancelled || state == OrderState.Rejected;
                    while (true)
                    {
                        MasterOcoGroup group;
                        if (!ended)
                            group = _groups.GetOrAdd(masterOco, k => new MasterOcoGroup(k));
                        else if (!_groups.TryGetValue(masterOco, out group))
                            return false; // nothing live, nothing filled: nothing to remember

                        lock (group)
                        {
                            if (group.Forgotten)
                                continue; // forgotten meanwhile: look the group up again

                            if (state == OrderState.Filled)
                                group.Filled = true;
                            else if (!ended)
                            {
                                group.LiveOrderIds.Add(orderId);
                                return group.Filled;
                            }
                            group.LiveOrderIds.Remove(orderId);
                            if (group.LiveOrderIds.Count == 0)
                            {
                                if (group.Filled)
                                    group.ClosedAt = Environment.TickCount;
                                else
                                    Forget(group);
                            }
                            return group.Filled;
                        }
                    }
                }

                // Timer thread. Open groups wait for their next closure, which restarts the
                // clock; a retired leader goes whole once its grace is over.
                private void ForgetExpired(object state)
                {
                    int now = Environment.TickCount;
                    lock (this)
                    {
                        if (_retired && unchecked(now - _retiredAt) >= ClosedOcoMemoryMs)
                        {
                            _removed = true;
                            ((ICollection<KeyValuePair<string, LeaderOcoGroups>>)_owner).Remove(
                                new KeyValuePair<string, LeaderOcoGroups>(_leaderName, this));
                            _sweep.Dispose();
                            return;
                        }
                    }
                    foreach (KeyValuePair<string, MasterOcoGroup> pair in _groups)
                    {
                        MasterOcoGroup group = pair.Value;
                        lock (group)
                        {
                            if (group.Filled && group.LiveOrderIds.Count == 0 &&
                                unchecked(now - group.ClosedAt) >= ClosedOcoMemoryMs)
                                Forget(group);
                        }
                    }
                }

                // Caller holds the group's lock.
                private void Forget(MasterOcoGroup group)
                {
                    group.Forgotten = true;
                    ((ICollection<KeyValuePair<string, MasterOcoGroup>>)_groups).Remove(
                        new KeyValuePair<string, MasterOcoGroup>(group.Oco, group));
                }
            }

            private sealed class MasterOcoGroup
            {
                public readonly string Oco;
                public readonly HashSet<long> LiveOrderIds = new HashSet<long>();
                public bool Filled;
                public bool Forgotten;   // out of its leader's map; trackers holding it look again
                public int ClosedAt;     // Environment.TickCount when a filled group last closed

                public MasterOcoGroup(string oco)
                {
                    Oco = oco;
                }
            }

            public void Remove(OrderLink link)
            {
                OrderLink removed;
                _linksByMasterFollower.TryRemove(new LinkKey(link.MasterOrderId, link.FollowerName), out removed);

                Order followerOrder;
                lock (link)
                    followerOrder = link.FollowerOrder;
                if (followerOrder != null)
                {
                    OrderLink byId;
                    _linksByFollowerOrderId.TryRemove(followerOrder.Id, out byId);
                }

                List<OrderLink> masterLinks;
                if (_linksByMasterOrderId.TryGetValue(link.MasterOrderId, out masterLinks))
                {
                    lock (masterLinks)
                        masterLinks.Remove(link);
                }

                // Filled links stay in their OCO group list as fill memory until the
                // whole group is terminal; then the group record is dropped.
                if (link.FollowerOco.Length > 0)
                {
                    List<OrderLink> group;
                    if (_followerOcoGroups.TryGetValue(link.FollowerOco, out group))
                    {
                        bool allTerminal = true;
                        lock (group)
                        {
                            for (int i = 0; i < group.Count; i++)
                            {
                                if (!group[i].IsTerminal)
                                {
                                    allTerminal = false;
                                    break;
                                }
                            }
                        }
                        if (allTerminal)
                        {
                            List<OrderLink> gone;
                            _followerOcoGroups.TryRemove(link.FollowerOco, out gone);
                            string followerOco;
                            _followerOcoByMasterOco.TryRemove(
                                link.MasterOco + "|" + link.FollowerName, out followerOco);
                        }
                    }
                }
            }

            public static OrderLink[] Snapshot(List<OrderLink> links)
            {
                lock (links)
                    return links.ToArray();
            }

            // Allocation-free key for _linksByMasterFollower (master order id, follower name).
            private struct LinkKey : IEquatable<LinkKey>
            {
                private readonly long _masterOrderId;
                private readonly string _followerName;

                public LinkKey(long masterOrderId, string followerName)
                {
                    _masterOrderId = masterOrderId;
                    _followerName = followerName;
                }

                public bool Equals(LinkKey other)
                {
                    return _masterOrderId == other._masterOrderId &&
                        string.Equals(_followerName, other._followerName, StringComparison.Ordinal);
                }

                public override bool Equals(object obj)
                {
                    return obj is LinkKey && Equals((LinkKey)obj);
                }

                public override int GetHashCode()
                {
                    return _masterOrderId.GetHashCode() ^ _followerName.GetHashCode();
                }
            }
        }

        #endregion

        #region Submit Workers

        // One worker thread per follower account runs that follower's requests in
        // order. Close is the shutdown fence: it holds every SubmitGate while it sets
        // _isDisposed, and every account call re-checks _isDisposed under its gate.
        private sealed class SubmitWorkers
        {
            private readonly Action<CopyRequest> _run;
            private readonly Dictionary<string, SubmitQueue> _submitQueues =
                new Dictionary<string, SubmitQueue>(StringComparer.Ordinal); // follower name -> worker; configuring (window) thread only
            private volatile bool _isDisposed;

            public SubmitWorkers(Action<CopyRequest> run)
            {
                _run = run;
            }

            public bool IsClosed
            {
                get { return _isDisposed; }
            }

            // Direct enumeration: no snapshot.
            public bool IsIdle
            {
                get
                {
                    foreach (SubmitQueue queue in _submitQueues.Values)
                    {
                        if (!queue.IsIdle)
                            return false;
                    }
                    return true;
                }
            }

            // The follower's queue; its worker thread starts with it.
            public SubmitQueue For(string followerName)
            {
                SubmitQueue queue;
                if (_submitQueues.TryGetValue(followerName, out queue))
                    return queue;

                queue = new SubmitQueue(this);
                _submitQueues[followerName] = queue;
                try
                {
                    Thread worker = new Thread(() => ProcessSubmitQueue(queue));
                    worker.IsBackground = true;
                    worker.Name = "REPEATER9000 " + followerName;
                    worker.Start();
                }
                catch
                {
                    // Never keep a queue without its worker; the next rebuild retries the start.
                    _submitQueues.Remove(followerName);
                    throw;
                }
                return queue;
            }

            public void Close()
            {
                // Same cutoff as one global gate: wait until no follower account call is in
                // flight, then stop new ones (each re-checks _isDisposed under its gate).
                DisposeUnderGates(new List<SubmitQueue>(_submitQueues.Values), 0);

                foreach (SubmitQueue queue in _submitQueues.Values)
                {
                    try
                    {
                        queue.Stop();
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine("REPEATER9000 submit worker stop failed: " + ex);
                    }
                }
            }

            private void DisposeUnderGates(List<SubmitQueue> queues, int index)
            {
                if (index == queues.Count)
                {
                    _isDisposed = true;
                    return;
                }
                lock (queues[index].SubmitGate)
                    DisposeUnderGates(queues, index + 1);
            }

            private void ProcessSubmitQueue(SubmitQueue queue)
            {
                try
                {
                    CopyRequest request;
                    while ((request = queue.Take()) != null)
                    {
                        try
                        {
                            // Help wake the rest of this request's batch before doing our own work.
                            if (request.Batch != null)
                                request.Batch.Help();
                            if (!_isDisposed)
                                _run(request);
                        }
                        catch (Exception ex)
                        {
                            Trace.WriteLine("REPEATER9000 submit worker failed: " + ex);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 submit worker terminated: " + ex);
                }
            }
        }

        // One per follower account, created with its route on the window thread.
        // SubmitGate serializes that account's API calls (never across accounts,
        // so one follower's slow Submit cannot stall every other copy).
        //
        // A worker that runs dry parks on a kernel event at once; Post pays for a
        // kernel wake only when the worker is parked. Spinning before parking was
        // measured and loses: a spinning worker competes for the core with the
        // event thread and the other workers, so it is slower under load and burns
        // CPU. ManualResetEventSlim is not used for the same reason: it spins before
        // it blocks, and it blocks and wakes through a lock and Monitor.Wait/Pulse,
        // which made waking 20 parked workers slower than an AutoResetEvent.
        private sealed class SubmitQueue
        {
            private const int Running = 0, Parked = 1;

            public readonly object SubmitGate = new object(); // locked only by SubmitWorkers.DisposeUnderGates and Enter/Exit
            private readonly SubmitWorkers _workers;
            private readonly ConcurrentQueue<CopyRequest> _requests = new ConcurrentQueue<CopyRequest>();
            private volatile bool _isCompleted;
            private int _state; // Running or Parked; written only by the worker
            private readonly AutoResetEvent _wake = new AutoResetEvent(false);

            public SubmitQueue(SubmitWorkers workers)
            {
                _workers = workers;
            }

            public bool IsIdle
            {
                get { return _isCompleted || (_requests.IsEmpty && Volatile.Read(ref _state) == Parked); }
            }

            // Takes the account's gate for one API call. False, with the gate already
            // released, once the workers are closed: the call must not run.
            public bool Enter()
            {
                Monitor.Enter(SubmitGate);
                if (_workers.IsClosed)
                {
                    Monitor.Exit(SubmitGate);
                    return false;
                }
                return true;
            }

            public void Exit()
            {
                Monitor.Exit(SubmitGate);
            }

            public void Post(CopyRequest request)
            {
                request.Batch = null;
                _requests.Enqueue(request); // interlocked: ordered before the State read
                WakeIfParked();
            }

            // WorkBatch.Add: the batch wakes the worker once every request is queued.
            public void Enqueue(CopyRequest request)
            {
                _requests.Enqueue(request);
            }

            // The caller must have enqueued (or seen enqueued) the request first.
            public void WakeIfParked()
            {
                if (Volatile.Read(ref _state) == Parked)
                    _wake.Set();
            }

            public void Stop()
            {
                _isCompleted = true;
                _wake.Set();
            }

            // Blocks until a request arrives; null once stopped.
            public CopyRequest Take()
            {
                CopyRequest request;
                while (!_isCompleted)
                {
                    if (_requests.TryDequeue(out request))
                        return request;

                    // Full fence before the re-check pairs with Post: either Post sees
                    // Parked and wakes us, or we see its request and skip the wait.
                    Interlocked.Exchange(ref _state, Parked);
                    if (_requests.IsEmpty && !_isCompleted)
                        _wake.WaitOne();
                    Volatile.Write(ref _state, Running);
                }
                return null;
            }
        }

        // Requests for several followers raised by one order event. All of them are
        // queued before any worker is woken; the posting thread then rings the
        // workers in order and every worker it wakes helps ring the rest, so N
        // parked workers are awake after a few wake latencies instead of N
        // back-to-back kernel calls on NinjaTrader's event thread.
        private sealed class WorkBatch
        {
            private readonly SubmitQueue[] _queues; // capacity = most requests the caller can add
            private int _count;
            private int _next;
            private volatile bool _armed;

            public WorkBatch(int capacity)
            {
                _queues = new SubmitQueue[capacity];
            }

            public void Add(SubmitQueue queue, CopyRequest request)
            {
                request.Batch = this;
                queue.Enqueue(request);
                _queues[_count++] = queue;
            }

            // Posting thread, after the last Add.
            public void Wake()
            {
                _armed = true;
                Help();
            }

            // Rings every worker nobody has rung yet; woken workers call it too.
            public void Help()
            {
                if (!_armed)
                    return;
                int i;
                while ((i = Interlocked.Increment(ref _next) - 1) < _count)
                    _queues[i].WakeIfParked();
            }
        }

        #endregion

        #region Latency Probe

        // Off unless enabled. Keeps the copy timestamps of each submitted follower
        // order and appends one CSV row when that order part-fills, fills, is
        // cancelled or is rejected.
        private sealed class LatencyProbe
        {
            private static readonly string LatencyProbeFilePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "NinjaTrader 8", "Repeater9000LatencyProbe.csv");
            private static readonly object LatencyProbeFileLock = new object();
            private const string LatencyProbeHeader = "RecordedUtc,OrderId,Follower,OrderState,MasterExecutionReceivedUtc,OrderCreatedUtc,BeforeSubmitUtc,AfterSubmitUtc,FollowerOrderUpdateUtc,MasterExecutionReceivedTicks,OrderCreatedTicks,BeforeSubmitTicks,AfterSubmitTicks,FollowerOrderUpdateTicks,OrderCreateDelayMs,SubmitDelayMs,SubmitCallMs,OrderUpdateDelayMs,FillDelayMs";

            private readonly ConcurrentDictionary<long, PendingOrderInfo> _pendingOrders =
                new ConcurrentDictionary<long, PendingOrderInfo>();
            private bool _enabled;

            // Every set applies: on creates the CSV file, off forgets the pending rows.
            public bool Enabled
            {
                get { return _enabled; }
                set
                {
                    _enabled = value;
                    if (value)
                        EnsureLatencyProbeFile();
                    else
                        _pendingOrders.Clear();
                }
            }

            public void Record(long followerOrderId, string followerName, long masterReceivedTicks, long orderCreatedTicks,
                long beforeSubmitTicks, long afterSubmitTicks, DateTime masterReceivedUtc)
            {
                if (!_enabled)
                    return;
                _pendingOrders[followerOrderId] = new PendingOrderInfo(followerName, masterReceivedTicks,
                    orderCreatedTicks, beforeSubmitTicks, afterSubmitTicks, masterReceivedUtc);
            }

            public void Forget(long followerOrderId)
            {
                PendingOrderInfo pending;
                _pendingOrders.TryRemove(followerOrderId, out pending);
            }

            public void OnOrderUpdate(Order order, OrderState orderState, long nowTicks)
            {
                if (orderState != OrderState.Cancelled && orderState != OrderState.Rejected &&
                    orderState != OrderState.PartFilled && orderState != OrderState.Filled)
                    return;

                if (!_enabled)
                    return;

                long orderId = order.Id;
                PendingOrderInfo pendingOrder;

                if (orderState == OrderState.Cancelled || orderState == OrderState.Rejected ||
                    orderState == OrderState.Filled)
                {
                    if (!_pendingOrders.TryRemove(orderId, out pendingOrder))
                        return;
                }
                else if (!_pendingOrders.TryGetValue(orderId, out pendingOrder))
                    return;

                WriteLatencyProbeAsync(pendingOrder, order, orderState, nowTicks);
            }

            private static DateTime ProbeUtc(PendingOrderInfo pendingOrder, long timestamp)
            {
                return pendingOrder.MasterReceivedUtc.AddSeconds(
                    (timestamp - pendingOrder.MasterReceivedTimestamp) / (double)Stopwatch.Frequency);
            }

            // Only the timestamp is taken on the event thread; formatting and file I/O
            // run on the thread pool so the probe does not delay the next order event.
            private void WriteLatencyProbeAsync(PendingOrderInfo pendingOrder, Order order,
                OrderState orderState, long orderUpdateTimestamp)
            {
                long orderId = order.Id;
                DateTime recordedUtc = DateTime.UtcNow;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        string row = BuildLatencyProbeRow(pendingOrder, orderId, orderState,
                            orderUpdateTimestamp, recordedUtc);
                        lock (LatencyProbeFileLock)
                        {
                            string directory = Path.GetDirectoryName(LatencyProbeFilePath);
                            if (!string.IsNullOrEmpty(directory))
                                Directory.CreateDirectory(directory);

                            bool writeHeader = !File.Exists(LatencyProbeFilePath);
                            using (StreamWriter writer = new StreamWriter(LatencyProbeFilePath, true))
                            {
                                if (writeHeader)
                                    writer.WriteLine(LatencyProbeHeader);
                                writer.WriteLine(row);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine("REPEATER9000 latency write failed: " + ex);
                    }
                });
            }

            private void EnsureLatencyProbeFile()
            {
                lock (LatencyProbeFileLock)
                {
                    string directory = Path.GetDirectoryName(LatencyProbeFilePath);
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);

                    if (File.Exists(LatencyProbeFilePath))
                        return;

                    using (StreamWriter writer = new StreamWriter(LatencyProbeFilePath, false))
                        writer.WriteLine(LatencyProbeHeader);
                }
            }

            private static string BuildLatencyProbeRow(PendingOrderInfo pendingOrder, long orderId,
                OrderState orderState, long orderUpdateTimestamp, DateTime recordedUtc)
            {
                double orderCreateDelayMs = TicksToMilliseconds(
                    pendingOrder.OrderCreatedTimestamp - pendingOrder.MasterReceivedTimestamp);
                double submitDelayMs = TicksToMilliseconds(
                    pendingOrder.BeforeSubmitTimestamp - pendingOrder.MasterReceivedTimestamp);
                double submitCallMs = TicksToMilliseconds(
                    pendingOrder.AfterSubmitTimestamp - pendingOrder.BeforeSubmitTimestamp);
                double orderUpdateDelayMs = TicksToMilliseconds(
                    orderUpdateTimestamp - pendingOrder.AfterSubmitTimestamp);
                string fillDelayMs = orderState == OrderState.Filled
                    ? orderUpdateDelayMs.ToString("F3", CultureInfo.InvariantCulture)
                    : string.Empty;

                return string.Join(",",
                    recordedUtc.ToString("O", CultureInfo.InvariantCulture),
                    orderId.ToString(CultureInfo.InvariantCulture),
                    Csv(pendingOrder.FollowerName),
                    Csv(orderState.ToString()),
                    pendingOrder.MasterReceivedUtc.ToString("O", CultureInfo.InvariantCulture),
                    ProbeUtc(pendingOrder, pendingOrder.OrderCreatedTimestamp).ToString("O", CultureInfo.InvariantCulture),
                    ProbeUtc(pendingOrder, pendingOrder.BeforeSubmitTimestamp).ToString("O", CultureInfo.InvariantCulture),
                    ProbeUtc(pendingOrder, pendingOrder.AfterSubmitTimestamp).ToString("O", CultureInfo.InvariantCulture),
                    ProbeUtc(pendingOrder, orderUpdateTimestamp).ToString("O", CultureInfo.InvariantCulture),
                    pendingOrder.MasterReceivedTimestamp.ToString(CultureInfo.InvariantCulture),
                    pendingOrder.OrderCreatedTimestamp.ToString(CultureInfo.InvariantCulture),
                    pendingOrder.BeforeSubmitTimestamp.ToString(CultureInfo.InvariantCulture),
                    pendingOrder.AfterSubmitTimestamp.ToString(CultureInfo.InvariantCulture),
                    orderUpdateTimestamp.ToString(CultureInfo.InvariantCulture),
                    orderCreateDelayMs.ToString("F3", CultureInfo.InvariantCulture),
                    submitDelayMs.ToString("F3", CultureInfo.InvariantCulture),
                    submitCallMs.ToString("F3", CultureInfo.InvariantCulture),
                    orderUpdateDelayMs.ToString("F3", CultureInfo.InvariantCulture),
                    fillDelayMs);
            }

            private static string Csv(string value)
            {
                if (string.IsNullOrEmpty(value))
                    return string.Empty;

                if (value.IndexOfAny(new char[] { ',', '"', '\r', '\n' }) < 0)
                    return value;

                return "\"" + value.Replace("\"", "\"\"") + "\"";
            }

            private struct PendingOrderInfo
            {
                public readonly string FollowerName;
                public readonly long MasterReceivedTimestamp;
                public readonly long OrderCreatedTimestamp;
                public readonly long BeforeSubmitTimestamp;
                public readonly long AfterSubmitTimestamp;
                public readonly DateTime MasterReceivedUtc;

                public PendingOrderInfo(string followerName, long masterReceivedTimestamp,
                    long orderCreatedTimestamp, long beforeSubmitTimestamp, long afterSubmitTimestamp,
                    DateTime masterReceivedUtc)
                {
                    FollowerName = followerName;
                    MasterReceivedTimestamp = masterReceivedTimestamp;
                    OrderCreatedTimestamp = orderCreatedTimestamp;
                    BeforeSubmitTimestamp = beforeSubmitTimestamp;
                    AfterSubmitTimestamp = afterSubmitTimestamp;
                    MasterReceivedUtc = masterReceivedUtc;
                }
            }
        }

        #endregion
    }

    #endregion
}

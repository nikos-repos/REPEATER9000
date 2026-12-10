#region Using declarations
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Data;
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
        public bool LatencyProbeEnabled { get; set; }
        public bool MaeMfeTrackingEnabled { get; set; }
        public List<FollowerAccountData> Followers { get; set; }
        public List<FollowerGroupData> Groups { get; set; }

        public Repeater9000Settings()
        {
            LatencyProbeEnabled = false;
            MaeMfeTrackingEnabled = false;
            Followers = new List<FollowerAccountData>();
            Groups = new List<FollowerGroupData>();
        }
    }

    #endregion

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

    public class Repeater9000Window : Window
    {
        #region Fields

        private static readonly string SettingsFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "NinjaTrader 8", "Repeater9000Settings.xml");
        private static readonly string LatencyProbeFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "NinjaTrader 8", "Repeater9000LatencyProbe.csv");
        private static readonly string MaeMfeFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "NinjaTrader 8", "REPEATER9000_MAE_MFE_Trades.csv");
        private static readonly object LatencyProbeFileLock = new object();
        private const string LatencyProbeHeader = "RecordedUtc,OrderId,Follower,OrderState,MasterExecutionReceivedUtc,OrderCreatedUtc,BeforeSubmitUtc,AfterSubmitUtc,FollowerOrderUpdateUtc,MasterExecutionReceivedTicks,OrderCreatedTicks,BeforeSubmitTicks,AfterSubmitTicks,FollowerOrderUpdateTicks,OrderCreateDelayMs,SubmitDelayMs,SubmitCallMs,OrderUpdateDelayMs,FillDelayMs";
        private const string MaeMfeHeader = "RecordedUtc,EpisodeId,Account,Instrument,Side,EntryTime,ExitTime,PlatformTimeZone,EntryBasisFirstFill,EntryBasisWeighted,EntryBid,EntryAsk,ExitAverage,PeakQuantity,MaxBid,MaxBidTime,MinBid,MinBidTime,MaxAsk,MaxAskTime,MinAsk,MinAskTime,MaxLast,MaxLastTime,MinLast,MinLastTime,MfeExecutablePoints,MaeExecutablePoints,MfeLastPoints,MaeLastPoints,MfeTicks,MaeTicks,Coverage,MeasurementConvention";
        private const string MaeMfeConvention = "Executable excursion: long=bid, short=ask; entry basis=size-weighted across scale-ins";
        private const int MaeMfeCloseGraceMilliseconds = 250;
        // ponytail: flat backoff after a failed writer pass, enough to stop a hot spin
        // on a persistent disk fault without delaying shutdown past the 2s join.
        private const int MaeMfeWriterRetryMilliseconds = 250;

        private ObservableCollection<FollowerAccountData> _followers;
        private ObservableCollection<FollowerGroupData> _groups;
        private Dictionary<string, Account> _accountCache;
        private ConcurrentDictionary<long, PendingOrderInfo> _pendingOrders;
        private ConcurrentDictionary<string, SubmitQueue> _submitQueues;

        // _copiedLeaderOrders only deduplicates the initial copy of a master order.
        // It never suppresses later change/cancel/fill mirroring - that flows
        // through the link maps below.
        private ConcurrentDictionary<long, byte> _copiedLeaderOrders;

        // Master-to-follower order mirroring state. All maps are touched from
        // account event threads and submit workers, so they are concurrent.
        private ConcurrentDictionary<string, OrderLink> _linksByMasterFollower;    // LinkKey(masterOrderId, followerName) -> link
        private ConcurrentDictionary<long, OrderLink> _linksByFollowerOrderId;     // follower order id -> link
        private ConcurrentDictionary<long, List<OrderLink>> _linksByMasterOrderId; // master order id -> all follower links
        private ConcurrentDictionary<string, string> _followerOcoByMasterOco;      // masterOco|followerName -> follower OCO id
        private ConcurrentDictionary<string, List<OrderLink>> _followerOcoGroups;  // follower OCO id -> member links
        private ConcurrentDictionary<string, byte> _masterOcoFillSeen;             // master OCO ids that had a member fill
        private ConcurrentDictionary<string, int> _activeEntryLinks;               // followerName|instrument -> live copied entry count
        private ConcurrentDictionary<string, long> _recentEntryFills;              // followerName|instrument -> last entry fill ticks

        private volatile Dictionary<string, FollowerCopyRoute[]> _leaderRoutesByName;
        private volatile Dictionary<string, FollowerAccountData> _followersByName;

        // UI Elements
        private Button _enableCopyingButton;
        private CheckBox _latencyProbeCheckBox;
        private CheckBox _maeMfeTrackingCheckBox;
        private DataGrid _followerDataGrid;
        private DataGrid _groupDataGrid;
        private TextBlock _selectionTextBlock;
        private TextBlock _statusTextBlock;

        private bool _isCopyingEnabled;
        private bool _isLatencyProbeEnabled;
        private volatile bool _isMaeMfeTrackingEnabled;
        private bool _isLoadingSettings;
        private volatile bool _isDisposed;
        private bool _isShuttingDown;
        // Broker calls take the read side and run concurrently across accounts;
        // OnClosed takes the write side, so disposal waits for every in-flight
        // Submit/Change/Cancel to drain. A plain lock here serialised every broker
        // call in the process, which defeated the per-follower submit workers.
        // Never disposed: teardown would only race the last workers for no gain.
        // SupportsRecursion is deliberate, not a default. NinjaTrader can raise
        // OrderUpdate synchronously from inside Submit/Cancel, and that path reaches
        // TryCancelOrder via CancelFollowerOcoSiblings - a second read acquire on the
        // same thread. Monitor allowed that; NoRecursion would throw where the old
        // code worked. RWLS grants a recursive read immediately, so writers cannot
        // starve it.
        private readonly ReaderWriterLockSlim _submissionGate =
            new ReaderWriterLockSlim(LockRecursionPolicy.SupportsRecursion);
        private int _copyPathPrepared;
        private volatile HashSet<string> _maeMfeAccounts;
        private ConcurrentDictionary<string, MaeMfeInstrumentState> _maeMfeByInstrument;
        private ConcurrentQueue<MaeMfePrimeRequest> _maeMfePrimeRequests;
        private ConcurrentQueue<string> _maeMfeRows;
        private ManualResetEventSlim _maeMfeWriterSignal;
        private Thread _maeMfeWriterThread;
        private volatile bool _maeMfeWriterStopping;
        private int _maeMfeGeneration;
        private bool _maeMfeSelfTestFailed;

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

        private sealed class FollowerCopyRoute
        {
            public readonly FollowerAccountData Follower;
            public readonly Account Account;

            public FollowerCopyRoute(FollowerAccountData follower, Account account)
            {
                Follower = follower;
                Account = account;
            }
        }

        // One mapped follower order per master order per follower account. The
        // master ATM is the source of truth; the link carries the latest master
        // state (Target*) that the follower order must converge to.
        private sealed class OrderLink
        {
            public readonly object Gate = new object();
            public readonly Account MasterAccount;
            public readonly long MasterOrderId;
            public readonly string MasterOco;
            public readonly FollowerAccountData Follower;
            public readonly Account FollowerAccount;
            public readonly Instrument Instrument;
            public readonly OrderAction OrderAction;
            public readonly OrderType OrderType;
            public readonly TimeInForce TimeInForce;
            public readonly string FollowerOco;
            public readonly bool IsExit;

            public Order FollowerOrder;          // assigned once by the submit worker (under Gate)
            public volatile bool IsSubmitted;
            public volatile bool CancelRequested;
            public volatile bool IsTerminal;     // follower order reached a terminal state
            public volatile bool IsFilled;       // follower order fully filled
            public volatile bool MasterTerminal; // master order filled/cancelled/rejected
            public int SyncQueued;

            public double TargetLimitPrice;      // master-side values, guarded by Gate
            public double TargetStopPrice;
            public int TargetQuantity;           // follower-scaled quantity, guarded by Gate

            public OrderLink(Account masterAccount, long masterOrderId, string masterOco,
                FollowerCopyRoute route, Instrument instrument, OrderAction orderAction,
                OrderType orderType, TimeInForce timeInForce, string followerOco, bool isExit,
                int quantity, double limitPrice, double stopPrice)
            {
                MasterAccount = masterAccount;
                MasterOrderId = masterOrderId;
                MasterOco = masterOco;
                Follower = route.Follower;
                FollowerAccount = route.Account;
                Instrument = instrument;
                OrderAction = orderAction;
                OrderType = orderType;
                TimeInForce = timeInForce;
                FollowerOco = followerOco;
                IsExit = isExit;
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

        private sealed class SubmitQueue
        {
            public readonly ConcurrentQueue<CopyRequest> Requests = new ConcurrentQueue<CopyRequest>();
            public readonly ManualResetEventSlim Signal = new ManualResetEventSlim(false);
            public volatile bool IsCompleted;
        }

        private struct MaeMfePoint
        {
            public readonly double Price;
            public readonly DateTime Time;

            public MaeMfePoint(double price, DateTime time)
            {
                Price = price;
                Time = time;
            }
        }

        private sealed class MaeMfeQuoteCache
        {
            public double Bid;
            public DateTime BidTime;
            public double Ask;
            public DateTime AskTime;
            public double Last;
            public DateTime LastTime;
        }

        private sealed class MaeMfeEpisode
        {
            public readonly string Id = Guid.NewGuid().ToString("N");
            public readonly string AccountName;
            public readonly string InstrumentName;
            public readonly double TickSize;
            public readonly int Side;
            public readonly DateTime EntryTime;
            public readonly double EntryBasisAtFirstFill;
            public readonly double EntryBid;
            public readonly double EntryAsk;
            public readonly HashSet<string> ExecutionIds = new HashSet<string>(StringComparer.Ordinal);
            public readonly string Coverage;
            public int NetQuantity;
            public int PeakQuantity;
            public double EntryBasis;
            public double ExitNotional;
            public int ExitQuantity;
            public DateTime ExitTime;
            public DateTime CloseDeadlineUtc;
            public bool PendingClose;

            private readonly MaeMfeSeries _bids = new MaeMfeSeries();
            private readonly MaeMfeSeries _asks = new MaeMfeSeries();
            private readonly MaeMfeSeries _lasts = new MaeMfeSeries();

            public MaeMfeEpisode(string accountName, string instrumentName, double tickSize,
                int side, int quantity, double entryBasis, DateTime entryTime, string coverage,
                double entryBid, double entryAsk)
            {
                if (string.IsNullOrEmpty(instrumentName))
                    throw new ArgumentException("Instrument name is required.", "instrumentName");
                if (tickSize <= 0)
                    throw new ArgumentOutOfRangeException("tickSize");

                AccountName = accountName;
                InstrumentName = instrumentName;
                TickSize = tickSize;
                Side = side;
                NetQuantity = side * quantity;
                PeakQuantity = quantity;
                EntryBasis = entryBasis;
                EntryBasisAtFirstFill = entryBasis;
                EntryTime = entryTime;
                Coverage = coverage;
                EntryBid = entryBid;
                EntryAsk = entryAsk;
            }

            public void Observe(MarketDataType type, double price, DateTime time)
            {
                if (price <= 0 || time < EntryTime || (PendingClose && time > ExitTime))
                    return;

                if (type == MarketDataType.Bid)
                    _bids.Observe(price, time);
                else if (type == MarketDataType.Ask)
                    _asks.Observe(price, time);
                else if (type == MarketDataType.Last)
                    _lasts.Observe(price, time);
            }

            public MaeMfePoint MaxBid() { return _bids.Extreme(EntryTime, ExitTime, true); }
            public MaeMfePoint MinBid() { return _bids.Extreme(EntryTime, ExitTime, false); }
            public MaeMfePoint MaxAsk() { return _asks.Extreme(EntryTime, ExitTime, true); }
            public MaeMfePoint MinAsk() { return _asks.Extreme(EntryTime, ExitTime, false); }
            public MaeMfePoint MaxLast() { return _lasts.Extreme(EntryTime, ExitTime, true); }
            public MaeMfePoint MinLast() { return _lasts.Extreme(EntryTime, ExitTime, false); }
        }

        // One price series of an episode. Two structures are required, not one:
        // the monotone high/low trails retain every running extreme, so the answer
        // survives a trade of any length in fixed space, while the raw recent ring
        // retains the last quotes verbatim, so a tick that arrives out of order
        // during the close grace can still win once later-stamped ticks fall
        // outside the window. Either one alone is wrong.
        private sealed class MaeMfeSeries
        {
            // ponytail: 64 deep is sized for the 250ms close grace; raise all three together if that window grows.
            private const int Capacity = 64;
            private readonly MaeMfePoint[] _highs = new MaeMfePoint[Capacity];
            private readonly MaeMfePoint[] _lows = new MaeMfePoint[Capacity];
            private readonly MaeMfePoint[] _recent = new MaeMfePoint[Capacity];
            private int _highCount, _highIndex;
            private int _lowCount, _lowIndex;
            private int _recentCount, _recentIndex;

            public void Observe(double price, DateTime time)
            {
                Add(_recent, ref _recentCount, ref _recentIndex, price, time);
                if (_highCount == 0 || price > Newest(_highs, _highIndex).Price)
                    Add(_highs, ref _highCount, ref _highIndex, price, time);
                if (_lowCount == 0 || price < Newest(_lows, _lowIndex).Price)
                    Add(_lows, ref _lowCount, ref _lowIndex, price, time);
            }

            public MaeMfePoint Extreme(DateTime entryTime, DateTime exitTime, bool high)
            {
                MaeMfePoint result = new MaeMfePoint();
                if (high)
                    Consider(ref result, _highs, _highCount, _highIndex, entryTime, exitTime, true);
                else
                    Consider(ref result, _lows, _lowCount, _lowIndex, entryTime, exitTime, false);
                Consider(ref result, _recent, _recentCount, _recentIndex, entryTime, exitTime, high);
                return result;
            }

            private static void Add(MaeMfePoint[] points, ref int count,
                ref int index, double price, DateTime time)
            {
                points[index] = new MaeMfePoint(price, time);
                index = (index + 1) % points.Length;
                if (count < points.Length)
                    count++;
            }

            private static MaeMfePoint Newest(MaeMfePoint[] points, int nextIndex)
            {
                return points[(nextIndex + points.Length - 1) % points.Length];
            }

            private static void Consider(ref MaeMfePoint result, MaeMfePoint[] points,
                int count, int nextIndex, DateTime entryTime, DateTime exitTime, bool high)
            {
                for (int offset = 1; offset <= count; offset++)
                {
                    MaeMfePoint point = points[(nextIndex + points.Length - offset) % points.Length];
                    if (point.Time < entryTime || point.Time > exitTime)
                        continue;
                    if (result.Time == DateTime.MinValue ||
                        (high ? point.Price > result.Price : point.Price < result.Price))
                        result = point;
                }
            }
        }

        private sealed class MaeMfeInstrumentState
        {
            public readonly Instrument Instrument;
            public readonly MaeMfeQuoteCache Quote = new MaeMfeQuoteCache();
            public readonly Dictionary<string, MaeMfeEpisode> OpenEpisodes =
                new Dictionary<string, MaeMfeEpisode>(StringComparer.Ordinal);
            public readonly List<MaeMfeEpisode> ClosingEpisodes = new List<MaeMfeEpisode>();
            public int SubscriptionState;

            // ponytail: 256-slot ring of execution ids from closed episodes. Stops a
            // duplicate fill delivered after its episode is gone from opening a phantom
            // one. Linear scan, but only on the rare no-open-episode path.
            private const int RecentExecutionCapacity = 256;
            private readonly string[] _recentExecutions = new string[RecentExecutionCapacity];
            private int _recentExecutionIndex;

            public MaeMfeInstrumentState(Instrument instrument)
            {
                if (instrument == null)
                    throw new ArgumentNullException("instrument");
                Instrument = instrument;
            }

            public void RememberExecutions(MaeMfeEpisode episode)
            {
                foreach (string executionId in episode.ExecutionIds)
                {
                    _recentExecutions[_recentExecutionIndex] =
                        episode.AccountName + "|" + executionId;
                    _recentExecutionIndex =
                        (_recentExecutionIndex + 1) % RecentExecutionCapacity;
                }
            }

            public bool WasRecentlyClosed(string accountName, string executionId)
            {
                string key = accountName + "|" + executionId;
                for (int i = 0; i < _recentExecutions.Length; i++)
                    if (string.Equals(_recentExecutions[i], key, StringComparison.Ordinal))
                        return true;
                return false;
            }
        }

        private struct MaeMfePrimeRequest
        {
            public readonly string AccountName;
            public readonly Instrument Instrument;
            public readonly int Side;
            public readonly int Quantity;
            public readonly double AveragePrice;
            public readonly DateTime Time;

            public MaeMfePrimeRequest(Instrument instrument)
            {
                AccountName = null;
                Instrument = instrument;
                Side = 0;
                Quantity = 0;
                AveragePrice = 0;
                Time = DateTime.MinValue;
            }

            public MaeMfePrimeRequest(string accountName, Instrument instrument, int side,
                int quantity, double averagePrice, DateTime time)
            {
                AccountName = accountName;
                Instrument = instrument;
                Side = side;
                Quantity = quantity;
                AveragePrice = averagePrice;
                Time = time;
            }
        }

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
            _accountCache = new Dictionary<string, Account>(StringComparer.Ordinal);
            _pendingOrders = new ConcurrentDictionary<long, PendingOrderInfo>();
            _submitQueues = new ConcurrentDictionary<string, SubmitQueue>(StringComparer.Ordinal);
            _copiedLeaderOrders = new ConcurrentDictionary<long, byte>();
            _linksByMasterFollower = new ConcurrentDictionary<string, OrderLink>(StringComparer.Ordinal);
            _linksByFollowerOrderId = new ConcurrentDictionary<long, OrderLink>();
            _linksByMasterOrderId = new ConcurrentDictionary<long, List<OrderLink>>();
            _followerOcoByMasterOco = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
            _followerOcoGroups = new ConcurrentDictionary<string, List<OrderLink>>(StringComparer.Ordinal);
            _masterOcoFillSeen = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            _activeEntryLinks = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
            _recentEntryFills = new ConcurrentDictionary<string, long>(StringComparer.Ordinal);
            _leaderRoutesByName = new Dictionary<string, FollowerCopyRoute[]>(StringComparer.Ordinal);
            _followersByName = new Dictionary<string, FollowerAccountData>(StringComparer.Ordinal);
            _maeMfeAccounts = new HashSet<string>(StringComparer.Ordinal);
            _maeMfeByInstrument = new ConcurrentDictionary<string, MaeMfeInstrumentState>(StringComparer.Ordinal);
            _maeMfePrimeRequests = new ConcurrentQueue<MaeMfePrimeRequest>();
            _maeMfeRows = new ConcurrentQueue<string>();
            _maeMfeWriterSignal = new ManualResetEventSlim(false);

            // A measurement self-check must never stop the copier from opening.
            // On failure the feature refuses to arm; order mirroring is unaffected.
            try
            {
                MaeMfeSelfTest();
            }
            catch (Exception ex)
            {
                _maeMfeSelfTestFailed = true;
                Trace.WriteLine("REPEATER9000 MAE/MFE self-test failed: " + ex);
            }

            InitializeUI();
            LoadSettings();
            CacheAccounts();
            RebuildFollowerMap();
            if (_isLatencyProbeEnabled)
            {
                EnsureLatencyProbeFile();
                UpdateStatus("Latency probe on");
            }
            else
            {
                UpdateStatus("Latency probe off");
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
            _latencyProbeCheckBox.Checked += (s, e) => { _isLatencyProbeEnabled = true; EnsureLatencyProbeFile(); if (!_isLoadingSettings) SaveSettings(false); }; // Latency settings cannot affect routes; do not re-attach copier handlers.
            _latencyProbeCheckBox.Unchecked += (s, e) => { _isLatencyProbeEnabled = false; _pendingOrders.Clear(); if (!_isLoadingSettings) SaveSettings(false); }; // Latency settings cannot affect routes; do not re-attach copier handlers.
            advanced.Children.Add(_latencyProbeCheckBox);
            _maeMfeTrackingCheckBox = new CheckBox
            {
                Content = "MAE / MFE Tracking",
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 40, 0),
                ToolTip = "Writes completed master-account excursions to REPEATER9000_MAE_MFE_Trades.csv"
            };
            _maeMfeTrackingCheckBox.Checked += (s, e) => { SetMaeMfeTrackingEnabled(true); if (!_isLoadingSettings) SaveSettings(false); }; // Tracking cannot affect routes; do not re-attach copier handlers.
            _maeMfeTrackingCheckBox.Unchecked += (s, e) => { SetMaeMfeTrackingEnabled(false); if (!_isLoadingSettings) SaveSettings(false); }; // Tracking cannot affect routes; do not re-attach copier handlers.
            advanced.Children.Add(_maeMfeTrackingCheckBox);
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
            _isCopyingEnabled = !_isCopyingEnabled;
            if (_isCopyingEnabled)
                PrepareCopyPath();
            UpdateAllStatuses();
            SaveSettings();
        }

        // Force the JIT to compile the copy path on this button click instead of on
        // the first live trade. PrepareMethod compiles only the named method, not its
        // callees, so the chain is listed explicitly. NinjaTrader's own CreateOrder
        // and Submit are left alone - pinning their overloads by reflection is more
        // fragile than the millisecond it would save.
        private void PrepareCopyPath()
        {
            if (Interlocked.Exchange(ref _copyPathPrepared, 1) != 0)
                return;

            string[] names =
            {
                "CopyLeaderOrderToFollowers", "CopyExecutionToFollower", "ProcessSubmitQueue",
                "SyncFollowerOrder", "TryCancelOrder", "HandleMasterOrderUpdate",
                "MirrorMasterOrderChange", "EnqueueLinkSync", "EnsureSubmitWorker",
                "IsExitOrder", "IsCopyableMasterOrder", "IsCopyableLeaderSubmission",
                "CanCopyExitToFollower", "GetMarketPosition", "AddActiveEntryLinks",
                "LinkKey", "FollowerScopeKey", "SnapshotLinks", "RemoveLink"
            };

            int prepared = 0;
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    MethodInfo[] overloads = typeof(Repeater9000Window).GetMember(names[i],
                        MemberTypes.Method, BindingFlags.Instance | BindingFlags.Static |
                        BindingFlags.NonPublic | BindingFlags.Public) as MethodInfo[];
                    if (overloads == null)
                        continue;
                    for (int j = 0; j < overloads.Length; j++)
                    {
                        RuntimeHelpers.PrepareMethod(overloads[j].MethodHandle);
                        prepared++;
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 prepare failed for " + names[i] + ": " + ex);
                }
            }
            Trace.WriteLine("REPEATER9000 copy path prepared: " + prepared + " methods");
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

        private void CacheAccounts()
        {
            UnsubscribeFromAccountEvents();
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

        private void RefreshAccountCache()
        {
            CacheAccounts();
            RebuildFollowerMap();
        }

        private List<string> GetNonFollowerAccounts()
        {
            HashSet<string> followerNames = new HashSet<string>();
            foreach (FollowerAccountData f in _followers)
            {
                followerNames.Add(f.AccountName);
            }

            List<string> result = new List<string>();
            foreach (string name in _accountCache.Keys)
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
            foreach (string name in _accountCache.Keys)
            {
                if (!existingFollowers.Contains(name) && !leaderAccounts.Contains(name))
                    result.Add(name);
            }
            return result;
        }

        private bool IsAccountFollower(string accountName)
        {
            foreach (FollowerAccountData f in _followers)
            {
                if (f.AccountName == accountName)
                    return true;
            }
            return false;
        }

        private void RefreshAccountEventSubscriptions()
        {
            UnsubscribeFromAccountEvents();
            foreach (KeyValuePair<string, Account> pair in _accountCache)
                if (_leaderRoutesByName.ContainsKey(pair.Key) || _followersByName.ContainsKey(pair.Key))
                    pair.Value.OrderUpdate += OnOrderUpdate;
        }

        private void UnsubscribeFromAccountEvents()
        {
            foreach (Account account in _accountCache.Values)
            {
                try
                {
                    account.OrderUpdate -= OnOrderUpdate;
                    // CacheAccounts clears the account handles, so tracking must detach here too.
                    account.ExecutionUpdate -= OnMaeMfeExecutionUpdate;
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 unsubscribe failed: " + ex);
                }
            }
        }

        #endregion

        #region Event Handlers - Order Updates

        private void CopyLeaderOrderToFollowers(Account account, Order order,
            long masterReceivedTicks, DateTime masterReceivedUtc)
        {
            if (!_isCopyingEnabled || _isDisposed) return;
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
            // so master change/cancel events always find the mapping.
            List<OrderLink> links = new List<OrderLink>();
            for (int i = 0; i < routes.Length; i++)
            {
                try
                {
                    FollowerCopyRoute route = routes[i];

                    // Exits are copied whenever the follower has copied exposure to protect.
                    bool copyable = !isExit || CanCopyExitToFollower(route, instrument);
                    if (!copyable)
                        continue;

                    int quantity = leaderQuantity;
                    if (quantity <= 0)
                        continue;

                    string followerName = route.Follower.AccountName;
                    string linkKey = LinkKey(order.Id, followerName);
                    if (_linksByMasterFollower.ContainsKey(linkKey))
                        continue;

                    // One follower OCO id per master OCO group per follower.
                    // Sibling stop/target copies share it, so the venue's own
                    // OCO handling protects the bracket even if the copier lags.
                    string followerOco = string.Empty;
                    if (masterOco.Length > 0)
                    {
                        followerOco = _followerOcoByMasterOco.GetOrAdd(
                            masterOco + "|" + followerName,
                            k => "RPT9K" + Guid.NewGuid().ToString("N"));
                    }

                    OrderLink link = new OrderLink(account, order.Id, masterOco, route,
                        instrument, order.OrderAction, order.OrderType, order.TimeInForce,
                        followerOco, isExit, quantity, limitPrice, stopPrice);

                    _linksByMasterFollower[linkKey] = link;
                    links.Add(link);

                    if (followerOco.Length > 0)
                    {
                        List<OrderLink> group = _followerOcoGroups.GetOrAdd(followerOco,
                            k => new List<OrderLink>());
                        lock (group)
                            group.Add(link);
                    }

                    if (!isExit)
                        AddActiveEntryLinks(followerName, instrument, 1);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 route copy failed: " + ex);
                }
            }

            if (links.Count == 0)
                return;

            _linksByMasterOrderId[order.Id] = links;

            // Pass 2: hand off to the per-follower submit workers.
            for (int i = 0; i < links.Count; i++)
            {
                OrderLink link = links[i];
                SubmitQueue queue = EnsureSubmitWorker(link.Follower.AccountName);
                queue.Requests.Enqueue(new CopyRequest(link, masterReceivedTicks, masterReceivedUtc));
                queue.Signal.Set();
            }
        }

        private void OnOrderUpdate(object sender, OrderEventArgs e)
        {
            long nowTicks = Stopwatch.GetTimestamp();

            if (_isDisposed) return;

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

            UpdateLatencyProbe(order, e.OrderState, nowTicks);

            // Tracking runs last and holds no copier lock; the normal path is one lock-free dictionary read, while first sight only schedules setup.
            // Guarded so a tracker defect can never propagate out of the copier's order handler.
            try
            {
                HashSet<string> trackedAccounts = _maeMfeAccounts;
                if (_isMaeMfeTrackingEnabled && trackedAccounts.Contains(account.Name) &&
                    order.Instrument != null && !_maeMfeByInstrument.ContainsKey(order.Instrument.FullName))
                    EnsureMaeMfeMarketSubscription(order.Instrument);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 MAE/MFE subscription hook failed: " + ex);
            }
        }

        private void HandleMasterOrderUpdate(Account account, Order order, OrderEventArgs e,
            long masterReceivedTicks)
        {
            OrderState orderState = e.OrderState;
            long masterOrderId = order.Id;

            List<OrderLink> links;
            if (!_linksByMasterOrderId.TryGetValue(masterOrderId, out links))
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

                    if (orderState == OrderState.Filled && !string.IsNullOrEmpty(order.Oco))
                        _masterOcoFillSeen[order.Oco] = 1;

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
                    HandleMasterOrderCancelled(order, links);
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

            OrderLink[] snapshot = SnapshotLinks(links);
            for (int i = 0; i < snapshot.Length; i++)
            {
                OrderLink link = snapshot[i];
                int quantity = masterQuantity;
                bool dirty = false;
                lock (link.Gate)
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
                if (dirty)
                    EnqueueLinkSync(link);
            }
        }

        private void HandleMasterOrderFilled(Order masterOrder, List<OrderLink> links)
        {
            string masterOco = masterOrder.Oco;
            if (!string.IsNullOrEmpty(masterOco))
                _masterOcoFillSeen[masterOco] = 1;

            // Follower copies of a filled master order stay working on purpose:
            // the follower bracket resolves through its own fills and OCO. A
            // follower stop is never cancelled just because the master filled.
            OrderLink[] snapshot = SnapshotLinks(links);
            for (int i = 0; i < snapshot.Length; i++)
                snapshot[i].MasterTerminal = true;

            CleanupMasterOrder(masterOrder.Id);
        }

        private void HandleMasterOrderCancelled(Order masterOrder, List<OrderLink> links)
        {
            string masterOco = masterOrder.Oco;
            bool ocoSiblingFilled = !string.IsNullOrEmpty(masterOco) &&
                _masterOcoFillSeen.ContainsKey(masterOco);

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
                OrderLink[] snapshot = SnapshotLinks(links);
                for (int i = 0; i < snapshot.Length; i++)
                {
                    OrderLink link = snapshot[i];
                    link.MasterTerminal = true;
                    if (HasFilledFollowerSibling(link))
                        RequestLinkCancel(link);
                }
            }
            CleanupMasterOrder(masterOrder.Id);
        }

        private void CancelFollowerLinks(List<OrderLink> links)
        {
            OrderLink[] snapshot = SnapshotLinks(links);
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
            lock (link.Gate)
            {
                if (link.IsTerminal)
                    return;
                link.CancelRequested = true;
                if (link.FollowerOrder != null && link.IsSubmitted)
                    followerOrder = link.FollowerOrder;
            }

            if (followerOrder != null)
                TryCancelOrder(link.FollowerAccount, followerOrder);
            else
                EnqueueLinkSync(link);
        }

        private void TryCancelOrder(Account account, Order order)
        {
            try
            {
                _submissionGate.EnterReadLock();
                try
                {
                    if (!_isDisposed && IsActiveOrderState(order.OrderState))
                        account.Cancel(new Order[] { order });
                }
                finally { _submissionGate.ExitReadLock(); }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 cancel failed: " + ex);
            }
        }

        private void CleanupMasterOrder(long masterOrderId)
        {
            List<OrderLink> links;
            _linksByMasterOrderId.TryRemove(masterOrderId, out links);
            byte claimed;
            _copiedLeaderOrders.TryRemove(masterOrderId, out claimed);
        }

        private void HandleFollowerOrderUpdate(Order order, OrderEventArgs e)
        {
            OrderLink link;
            if (!_linksByFollowerOrderId.TryGetValue(order.Id, out link))
                return;

            OrderState orderState = e.OrderState;

            if (orderState == OrderState.Filled)
            {
                lock (link.Gate)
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
                    _recentEntryFills[FollowerScopeKey(link.Follower.AccountName, link.Instrument)] =
                        Stopwatch.GetTimestamp();
                    AddActiveEntryLinks(link.Follower.AccountName, link.Instrument, -1);
                }

                RemoveLink(link);
            }
            else if (orderState == OrderState.Cancelled || orderState == OrderState.Rejected)
            {
                lock (link.Gate)
                    link.IsTerminal = true;

                if (orderState == OrderState.Rejected && link.IsExit)
                    CancelFollowerOcoSiblings(link);

                if (!link.IsExit)
                    AddActiveEntryLinks(link.Follower.AccountName, link.Instrument, -1);

                RemoveLink(link);
            }
        }

        private void CancelFollowerOcoSiblings(OrderLink filledLink)
        {
            if (filledLink.FollowerOco.Length == 0)
                return;

            List<OrderLink> group;
            if (!_followerOcoGroups.TryGetValue(filledLink.FollowerOco, out group))
                return;

            OrderLink[] members = SnapshotLinks(group);
            for (int i = 0; i < members.Length; i++)
            {
                if (!ReferenceEquals(members[i], filledLink))
                    RequestLinkCancel(members[i]);
            }
        }

        private void CancelFollowerOcoGroups(List<OrderLink> links)
        {
            OrderLink[] snapshot = SnapshotLinks(links);
            for (int i = 0; i < snapshot.Length; i++)
                CancelFollowerOcoSiblings(snapshot[i]);
        }

        private bool HasFilledFollowerSibling(OrderLink link)
        {
            if (link.FollowerOco.Length == 0)
                return false;

            List<OrderLink> group;
            if (!_followerOcoGroups.TryGetValue(link.FollowerOco, out group))
                return false;

            OrderLink[] members = SnapshotLinks(group);
            for (int i = 0; i < members.Length; i++)
            {
                if (!ReferenceEquals(members[i], link) && members[i].IsFilled)
                    return true;
            }
            return false;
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

            string followerName = filledExit.Follower.AccountName;
            string instrumentName = filledExit.Instrument.FullName;

            foreach (KeyValuePair<long, OrderLink> pair in _linksByFollowerOrderId)
            {
                OrderLink link = pair.Value;
                if (!link.IsExit || link.IsTerminal)
                    continue;
                if (!string.Equals(link.Follower.AccountName, followerName, StringComparison.Ordinal))
                    continue;
                if (link.Instrument.FullName != instrumentName)
                    continue;

                bool orphaned = link.FollowerOco.Length == 0
                    ? link.MasterTerminal
                    : HasFilledFollowerSibling(link);

                if (orphaned)
                    RequestLinkCancel(link);
            }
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
                    // Resolved once, outside the Orders lock: every candidate below is
                    // filtered to this one instrument, and taking Positions while holding
                    // Orders would nest two NinjaTrader locks for no reason.
                    MarketPosition followerPosition =
                        GetMarketPosition(followerAccount, masterOrder.Instrument);

                    List<Order> toCancel = null;
                    lock (followerAccount.Orders)
                    {
                        foreach (Order followerOrder in followerAccount.Orders)
                        {
                            if (!IsActiveOrderState(followerOrder.OrderState)) continue;
                            if (!IsExitOrder(followerOrder, followerPosition)) continue;
                            if (!string.Equals(followerOrder.Name, "REPEATER9000", StringComparison.Ordinal)) continue;
                            if (followerOrder.Instrument == null ||
                                followerOrder.Instrument.FullName != instrumentName) continue;
                            if (_linksByFollowerOrderId.ContainsKey(followerOrder.Id)) continue;

                            if (toCancel == null)
                                toCancel = new List<Order>();
                            toCancel.Add(followerOrder);
                        }
                    }
                    if (toCancel != null)
                    {
                        _submissionGate.EnterReadLock();
                        try
                        {
                            if (!_isDisposed)
                                followerAccount.Cancel(toCancel);
                        }
                        finally { _submissionGate.ExitReadLock(); }
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 exit reconciliation failed: " + ex);
                }
            }
        }

        private void RemoveLink(OrderLink link)
        {
            OrderLink removed;
            _linksByMasterFollower.TryRemove(LinkKey(link.MasterOrderId, link.Follower.AccountName), out removed);

            Order followerOrder;
            lock (link.Gate)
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
                            link.MasterOco + "|" + link.Follower.AccountName, out followerOco);
                        if (!HasFollowerOcoMappings(link.MasterOco))
                        {
                            byte fillSeen;
                            _masterOcoFillSeen.TryRemove(link.MasterOco, out fillSeen);
                        }
                    }
                }
            }
        }

        private static OrderLink[] SnapshotLinks(List<OrderLink> links)
        {
            lock (links)
                return links.ToArray();
        }

        private void AddActiveEntryLinks(string followerName, Instrument instrument, int delta)
        {
            string key = FollowerScopeKey(followerName, instrument);
            int count = _activeEntryLinks.AddOrUpdate(key, delta > 0 ? delta : 0,
                (k, current) => Math.Max(0, current + delta));
            if (count == 0)
                ((ICollection<KeyValuePair<string, int>>)_activeEntryLinks).Remove(
                    new KeyValuePair<string, int>(key, 0));
        }

        // A master exit is only copied to followers that have copied exposure to
        // protect: a live copied entry order or an open position. This keeps
        // rejected/skipped followers from receiving naked exit orders.
        private bool CanCopyExitToFollower(FollowerCopyRoute route, Instrument instrument)
        {
            string key = FollowerScopeKey(route.Follower.AccountName, instrument);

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
                // NinjaTrader mutates Positions from its own threads, so enumerate under
                // the same lock its code takes. An unlocked scan can throw mid-enumeration,
                // and the catch below would then report Flat - silently reclassifying a
                // live exit as an entry.
                lock (account.Positions)
                {
                    foreach (Position position in account.Positions)
                    {
                        if (position.MarketPosition == MarketPosition.Flat ||
                            position.Instrument == null)
                            continue;
                        // NinjaTrader hands out singleton Instrument objects, so the
                        // reference test hits in practice; FullName builds a string on
                        // every call and is only the cold fallback.
                        if (ReferenceEquals(position.Instrument, instrument) ||
                            position.Instrument.FullName == instrument.FullName)
                            return position.MarketPosition;
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 position lookup failed: " + ex);
            }
            return MarketPosition.Flat;
        }

        private void EnqueueLinkSync(OrderLink link)
        {
            if (_isDisposed || Interlocked.Exchange(ref link.SyncQueued, 1) != 0)
                return;
            SubmitQueue queue = EnsureSubmitWorker(link.Follower.AccountName);
            queue.Requests.Enqueue(new CopyRequest(link));
            queue.Signal.Set();
        }

        private void UpdateLatencyProbe(Order order, OrderState orderState, long nowTicks)
        {
            if (orderState != OrderState.Cancelled && orderState != OrderState.Rejected &&
                orderState != OrderState.PartFilled && orderState != OrderState.Filled)
                return;

            if (!_isLatencyProbeEnabled)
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

            return IsExitOrder(order, GetMarketPosition(account, order.Instrument));
        }

        // Overload for callers that already resolved the position, so a scan of many
        // orders in one instrument does not re-walk Account.Positions for each one.
        private static bool IsExitOrder(Order order, MarketPosition position)
        {
            OrderAction action = order.OrderAction;
            if (action == OrderAction.BuyToCover)
                return true;
            if (action == OrderAction.SellShort)
                return false;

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

        private static string LinkKey(long masterOrderId, string followerName)
        {
            return masterOrderId.ToString(CultureInfo.InvariantCulture) + "|" + followerName;
        }

        private static string FollowerScopeKey(string followerName, Instrument instrument)
        {
            return followerName + "|" + instrument.FullName;
        }

        private bool HasFollowerOcoMappings(string masterOco)
        {
            string prefix = masterOco + "|";
            foreach (string key in _followerOcoByMasterOco.Keys)
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                    return true;
            return false;
        }

        private void AbandonUnsubmittedLink(OrderLink link)
        {
            Order followerOrder;
            lock (link.Gate)
            {
                link.IsTerminal = true;
                followerOrder = link.FollowerOrder;
            }
            if (!link.IsExit)
                AddActiveEntryLinks(link.Follower.AccountName, link.Instrument, -1);
            if (followerOrder != null)
            {
                PendingOrderInfo pending;
                _pendingOrders.TryRemove(followerOrder.Id, out pending);
            }
            RemoveLink(link);
        }

        private void CopyExecutionToFollower(CopyRequest request)
        {
            OrderLink link = request.Link;
            FollowerAccountData follower = link.Follower;
            Order followerOrder = null;

            try
            {
                if (_isDisposed)
                {
                    AbandonUnsubmittedLink(link);
                    return;
                }
                double limitPrice = 0;
                double stopPrice = 0;
                int quantity = 0;
                bool abandoned = false;
                lock (link.Gate)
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

                lock (link.Gate)
                    link.FollowerOrder = followerOrder;
                _linksByFollowerOrderId[followerOrder.Id] = link;

                long beforeSubmitTicks = Stopwatch.GetTimestamp();
                if (_isLatencyProbeEnabled)
                    _pendingOrders[followerOrder.Id] = new PendingOrderInfo(follower.AccountName,
                        request.MasterReceivedTicks, orderCreatedTicks, beforeSubmitTicks,
                        beforeSubmitTicks, request.MasterReceivedUtc);

                _submissionGate.EnterReadLock();
                try
                {
                    lock (link.Gate)
                    {
                        if (_isDisposed || link.CancelRequested || link.IsTerminal)
                            abandoned = true;
                    }
                    if (!abandoned)
                        link.FollowerAccount.Submit(new Order[] { followerOrder });
                }
                finally { _submissionGate.ExitReadLock(); }
                if (abandoned)
                {
                    AbandonUnsubmittedLink(link);
                    return;
                }

                long afterSubmitTicks = Stopwatch.GetTimestamp();
                if (_isLatencyProbeEnabled)
                    _pendingOrders[followerOrder.Id] = new PendingOrderInfo(follower.AccountName,
                        request.MasterReceivedTicks, orderCreatedTicks, beforeSubmitTicks,
                        afterSubmitTicks, request.MasterReceivedUtc);

                bool cancelNow = false;
                bool resync = false;
                lock (link.Gate)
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
                    TryCancelOrder(link.FollowerAccount, followerOrder);
                else if (resync)
                    SyncFollowerOrder(link);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 follower copy failed: " + ex);
                lock (link.Gate)
                    link.IsTerminal = true;
                if (!link.IsExit)
                    AddActiveEntryLinks(follower.AccountName, link.Instrument, -1);
                if (followerOrder != null)
                {
                    PendingOrderInfo pending;
                    _pendingOrders.TryRemove(followerOrder.Id, out pending);
                }
                RemoveLink(link);

                string message = ex.Message;
                Dispatcher.InvokeAsync(() => UpdateStatus(string.Format("Error copying to {0}: {1}", follower.AccountName, message)));
            }
        }

        // Converge a mapped follower order to the master's latest state: cancel
        // if the master went away, otherwise Change price/quantity in place.
        private void SyncFollowerOrder(OrderLink link)
        {
            if (_isDisposed)
                return;
            Order followerOrder;
            bool cancelRequested;
            double limitPrice;
            double stopPrice;
            int quantity;

            lock (link.Gate)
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
                TryCancelOrder(link.FollowerAccount, followerOrder);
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

                if (changed)
                {
                    _submissionGate.EnterReadLock();
                    try
                    {
                        if (!_isDisposed)
                            link.FollowerAccount.Change(new Order[] { followerOrder });
                    }
                    finally { _submissionGate.ExitReadLock(); }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 follower sync failed: " + ex);
            }
        }

        private SubmitQueue EnsureSubmitWorker(string followerName)
        {
            SubmitQueue queue;
            if (_submitQueues.TryGetValue(followerName, out queue))
                return queue;

            queue = new SubmitQueue();
            if (_submitQueues.TryAdd(followerName, queue))
            {
                Thread worker = new Thread(() => ProcessSubmitQueue(queue));
                worker.IsBackground = true;
                worker.Name = "REPEATER9000 " + followerName;
                worker.Start();
                return queue;
            }

            queue.Signal.Dispose();
            _submitQueues.TryGetValue(followerName, out queue);
            return queue;
        }

        private void ProcessSubmitQueue(SubmitQueue queue)
        {
            try
            {
                while (!queue.IsCompleted)
                {
                    CopyRequest request;
                    if (!queue.Requests.TryDequeue(out request))
                    {
                        queue.Signal.Reset();
                        if (!queue.Requests.IsEmpty)
                            queue.Signal.Set();
                        else
                            queue.Signal.Wait();
                        continue;
                    }

                    try
                    {
                        if (!_isDisposed)
                        {
                            if (request.IsCreate)
                                CopyExecutionToFollower(request);
                            else
                            {
                                Interlocked.Exchange(ref request.Link.SyncQueued, 0);
                                SyncFollowerOrder(request.Link);
                            }
                        }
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

        private void StopSubmitWorkers()
        {
            foreach (SubmitQueue queue in _submitQueues.Values)
            {
                try
                {
                    queue.IsCompleted = true;
                    queue.Signal.Set();
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 submit worker stop failed: " + ex);
                }
            }
        }

        private static double TicksToMilliseconds(long ticks)
        {
            return ticks * 1000.0 / Stopwatch.Frequency;
        }

        private static DateTime ProbeUtc(PendingOrderInfo pendingOrder, long timestamp)
        {
            return pendingOrder.MasterReceivedUtc.AddSeconds(
                (timestamp - pendingOrder.MasterReceivedTimestamp) / (double)Stopwatch.Frequency);
        }

        private void WriteLatencyProbeAsync(PendingOrderInfo pendingOrder, Order order,
            OrderState orderState, long orderUpdateTimestamp)
        {
            string row = BuildLatencyProbeRow(pendingOrder, order, orderState, orderUpdateTimestamp);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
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

        private static string BuildLatencyProbeRow(PendingOrderInfo pendingOrder, Order order,
            OrderState orderState, long orderUpdateTimestamp)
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
                DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                order.Id.ToString(CultureInfo.InvariantCulture),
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

        #endregion

        #region Follower/Group Logic Helpers

        private string GetFollowerLeader(FollowerAccountData follower)
        {
            FollowerGroupData group = GetFollowerGroup(follower);
            if (group != null && !string.IsNullOrEmpty(group.LeaderAccountName))
                return group.LeaderAccountName;

            return null;
        }

        private FollowerGroupData GetFollowerGroup(FollowerAccountData follower)
        {
            if (!follower.HasGroup) return null;

            foreach (FollowerGroupData g in _groups)
            {
                if (g.GroupName == follower.GroupName)
                    return g;
            }
            return null;
        }

        private void RebuildFollowerMap()
        {
            Dictionary<string, List<FollowerCopyRoute>> routeLists =
                new Dictionary<string, List<FollowerCopyRoute>>(StringComparer.Ordinal);
            Dictionary<string, FollowerAccountData> followersByName =
                new Dictionary<string, FollowerAccountData>(StringComparer.Ordinal);
            HashSet<string> maeMfeAccounts = new HashSet<string>(StringComparer.Ordinal);

            foreach (FollowerGroupData group in _groups)
                if (!string.IsNullOrEmpty(group.LeaderAccountName))
                    maeMfeAccounts.Add(group.LeaderAccountName);

            foreach (FollowerAccountData follower in _followers)
            {
                if (!string.IsNullOrEmpty(follower.AccountName))
                    followersByName[follower.AccountName] = follower;

                string leader = GetFollowerLeader(follower);
                if (string.IsNullOrEmpty(leader)) continue;

                Account followerAccount;
                if (!_accountCache.TryGetValue(follower.AccountName, out followerAccount))
                    continue;

                FollowerCopyRoute route = new FollowerCopyRoute(follower, followerAccount);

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

            _followersByName = followersByName;
            _leaderRoutesByName = routesByLeader;
            _maeMfeAccounts = maeMfeAccounts;

            // Spin the submit workers up here, not on the first copy: EnsureSubmitWorker
            // used to run inline in the fan-out loop, so the first trade of a session
            // paid thread creation per follower on the account event thread.
            foreach (KeyValuePair<string, List<FollowerCopyRoute>> pair in routeLists)
                for (int i = 0; i < pair.Value.Count; i++)
                    EnsureSubmitWorker(pair.Value[i].Follower.AccountName);

            RefreshAccountEventSubscriptions();
            RefreshMaeMfeExecutionSubscriptions();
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
            if (_linksByMasterFollower.IsEmpty)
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
            _isCopyingEnabled = false;
            UpdateAllStatuses();
            SaveSettings();
            int flattened = 0;
            foreach (FollowerAccountData follower in _followers)
            {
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
            UpdateStatus("Copying disabled; flatten requested for " + flattened + " follower account(s)");
        }

        private void UpdateAllStatuses()
        {
            foreach (FollowerAccountData follower in _followers)
                follower.Status = _isCopyingEnabled ? "Copying Enabled" : "Copying Disabled";
            if (_enableCopyingButton != null)
            {
                _enableCopyingButton.Content = _isCopyingEnabled ? "COPYING ENABLED" : "COPYING DISABLED";
                _enableCopyingButton.Background = _isCopyingEnabled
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


        #region MAE / MFE Tracking

        // NinjaTrader Trade.Mae*/Mfe* fields do not expose the executable bid/ask
        // extrema or entry quote snapshot required by this CSV, so this tracker
        // intentionally keeps quote-side measurement even when native fields exist.
        private void SetMaeMfeTrackingEnabled(bool enabled)
        {
            if (_isMaeMfeTrackingEnabled == enabled)
                return;

            if (enabled && _maeMfeSelfTestFailed)
            {
                if (_maeMfeTrackingCheckBox != null)
                {
                    _maeMfeTrackingCheckBox.IsChecked = false;
                    _maeMfeTrackingCheckBox.IsEnabled = false;
                }
                UpdateStatus("MAE / MFE tracking unavailable: self-test failed, see log");
                return;
            }

            Interlocked.Increment(ref _maeMfeGeneration);
            _isMaeMfeTrackingEnabled = enabled;
            if (enabled)
            {
                StartMaeMfeWriter();
                RefreshMaeMfeExecutionSubscriptions();
                UpdateStatus("MAE / MFE tracking on: " + MaeMfeFilePath);
            }
            else
            {
                DisableMaeMfeTracking();
                UpdateStatus("MAE / MFE tracking off");
            }
        }

        private void RefreshMaeMfeExecutionSubscriptions()
        {
            HashSet<string> trackedAccounts = _maeMfeAccounts;
            foreach (KeyValuePair<string, Account> pair in _accountCache)
            {
                try
                {
                    pair.Value.ExecutionUpdate -= OnMaeMfeExecutionUpdate;
                    if (_isMaeMfeTrackingEnabled && trackedAccounts.Contains(pair.Key))
                    {
                        pair.Value.ExecutionUpdate += OnMaeMfeExecutionUpdate;
                        PrimeMaeMfeAccount(pair.Value);
                    }
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 MAE/MFE account subscription failed: " + ex);
                }
            }
        }

        private void PrimeMaeMfeAccount(Account account)
        {
            Dictionary<string, Instrument> instruments =
                new Dictionary<string, Instrument>(StringComparer.Ordinal);
            List<MaeMfePrimeRequest> positions = new List<MaeMfePrimeRequest>();
            DateTime now = MaeMfeNow();

            try
            {
                lock (account.Orders)
                {
                    foreach (Order order in account.Orders)
                        if (order != null && order.Instrument != null)
                            instruments[order.Instrument.FullName] = order.Instrument;
                }

                lock (account.Positions)
                {
                    foreach (Position position in account.Positions)
                    {
                        if (position == null || position.Instrument == null ||
                            position.MarketPosition == MarketPosition.Flat)
                            continue;
                        instruments[position.Instrument.FullName] = position.Instrument;
                        positions.Add(new MaeMfePrimeRequest(account.Name, position.Instrument,
                            position.MarketPosition == MarketPosition.Long ? 1 : -1,
                            position.Quantity, position.AveragePrice, now));
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 MAE/MFE account prime failed: " + ex);
                return;
            }

            foreach (Instrument instrument in instruments.Values)
                _maeMfePrimeRequests.Enqueue(new MaeMfePrimeRequest(instrument));
            for (int i = 0; i < positions.Count; i++)
                _maeMfePrimeRequests.Enqueue(positions[i]);
            if (instruments.Count > 0 || positions.Count > 0)
                _maeMfeWriterSignal.Set();
        }

        private void ProcessMaeMfePrimeRequests()
        {
            MaeMfePrimeRequest request;
            while (_maeMfePrimeRequests.TryDequeue(out request))
            {
                EnsureMaeMfeMarketSubscription(request.Instrument);
                if (request.Quantity <= 0)
                    continue;
                MaeMfeInstrumentState state;
                if (!_maeMfeByInstrument.TryGetValue(request.Instrument.FullName, out state))
                    continue;
                lock (state)
                {
                    if (state.OpenEpisodes.ContainsKey(request.AccountName))
                        continue;
                    state.OpenEpisodes[request.AccountName] = BeginMaeMfeEpisode(state,
                        request.AccountName, request.Side, request.Quantity, request.AveragePrice,
                        request.Time, "STARTED_NONFLAT");
                }
            }
        }

        private void EnsureMaeMfeMarketSubscription(Instrument instrument)
        {
            if (!_isMaeMfeTrackingEnabled || instrument == null)
                return;

            string instrumentName = instrument.FullName;
            MaeMfeInstrumentState state;
            if (!_maeMfeByInstrument.TryGetValue(instrumentName, out state))
            {
                MaeMfeInstrumentState created = new MaeMfeInstrumentState(instrument);
                state = _maeMfeByInstrument.GetOrAdd(instrumentName, created);
            }
            if (Interlocked.CompareExchange(ref state.SubscriptionState, 1, 0) != 0)
                return;

            int generation = Volatile.Read(ref _maeMfeGeneration);
            CaptureMaeMfeSnapshot(state);
            if (instrument.Dispatcher.HasShutdownStarted)
            {
                Interlocked.Exchange(ref state.SubscriptionState, 0);
                return;
            }

            instrument.Dispatcher.InvokeAsync(() =>
            {
                bool subscribed = false;
                try
                {
                    instrument.MarketData.Update += OnMaeMfeMarketData;
                    subscribed = true;
                    if (!_isMaeMfeTrackingEnabled || _isDisposed ||
                        Volatile.Read(ref _maeMfeGeneration) != generation)
                    {
                        instrument.MarketData.Update -= OnMaeMfeMarketData;
                        Interlocked.Exchange(ref state.SubscriptionState, 0);
                        return;
                    }

                    Interlocked.Exchange(ref state.SubscriptionState, 2);
                    CaptureMaeMfeSnapshot(state);
                }
                catch (Exception ex)
                {
                    if (subscribed)
                    {
                        try { instrument.MarketData.Update -= OnMaeMfeMarketData; }
                        catch { }
                    }
                    Interlocked.Exchange(ref state.SubscriptionState, 0);
                    Trace.WriteLine("REPEATER9000 MAE/MFE market subscription failed: " + ex);
                }
            });
        }

        private void CaptureMaeMfeSnapshot(Instrument instrument)
        {
            if (instrument == null)
                return;
            MaeMfeInstrumentState state;
            if (_maeMfeByInstrument.TryGetValue(instrument.FullName, out state))
                CaptureMaeMfeSnapshot(state);
        }

        private void CaptureMaeMfeSnapshot(MaeMfeInstrumentState state)
        {
            try
            {
                MarketDataEventArgs bid = state.Instrument.MarketData.Bid;
                MarketDataEventArgs ask = state.Instrument.MarketData.Ask;
                MarketDataEventArgs last = state.Instrument.MarketData.Last;
                lock (state)
                {
                    if (bid != null && bid.Price > 0 && bid.Time >= state.Quote.BidTime)
                    {
                        state.Quote.Bid = bid.Price;
                        state.Quote.BidTime = bid.Time;
                    }
                    if (ask != null && ask.Price > 0 && ask.Time >= state.Quote.AskTime)
                    {
                        state.Quote.Ask = ask.Price;
                        state.Quote.AskTime = ask.Time;
                    }
                    if (last != null && last.Price > 0 && last.Time >= state.Quote.LastTime)
                    {
                        state.Quote.Last = last.Price;
                        state.Quote.LastTime = last.Time;
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 MAE/MFE snapshot failed: " + ex);
            }
        }

        // Tracking handlers must be total: a throw here runs on a NinjaTrader event
        // thread and would stop the platform's own subscribers for that raise.
        private void OnMaeMfeMarketData(object sender, MarketDataEventArgs e)
        {
            try { HandleMaeMfeMarketData(e); }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 MAE/MFE market data handler failed: " + ex);
            }
        }

        private void HandleMaeMfeMarketData(MarketDataEventArgs e)
        {
            if (!_isMaeMfeTrackingEnabled || e == null || e.Instrument == null ||
                (e.MarketDataType != MarketDataType.Bid &&
                 e.MarketDataType != MarketDataType.Ask &&
                 e.MarketDataType != MarketDataType.Last))
                return;

            string instrumentName = e.Instrument.FullName;
            MaeMfeInstrumentState state;
            if (!_maeMfeByInstrument.TryGetValue(instrumentName, out state))
                return;

            lock (state)
            {
                MaeMfeQuoteCache quote = state.Quote;
                if (e.MarketDataType == MarketDataType.Bid && e.Time >= quote.BidTime)
                {
                    quote.Bid = e.Price;
                    quote.BidTime = e.Time;
                }
                else if (e.MarketDataType == MarketDataType.Ask && e.Time >= quote.AskTime)
                {
                    quote.Ask = e.Price;
                    quote.AskTime = e.Time;
                }
                else if (e.MarketDataType == MarketDataType.Last && e.Time >= quote.LastTime)
                {
                    quote.Last = e.Price;
                    quote.LastTime = e.Time;
                }

                foreach (MaeMfeEpisode episode in state.OpenEpisodes.Values)
                    episode.Observe(e.MarketDataType, e.Price, e.Time);
                for (int i = 0; i < state.ClosingEpisodes.Count; i++)
                    state.ClosingEpisodes[i].Observe(e.MarketDataType, e.Price, e.Time);
            }
        }

        private void OnMaeMfeExecutionUpdate(object sender, ExecutionEventArgs e)
        {
            try { HandleMaeMfeExecutionUpdate(sender, e); }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 MAE/MFE execution handler failed: " + ex);
            }
        }

        private void HandleMaeMfeExecutionUpdate(object sender, ExecutionEventArgs e)
        {
            if (!_isMaeMfeTrackingEnabled || e == null || e.Operation != Operation.Add)
                return;

            Execution execution = e.Execution;
            Account account = sender as Account;
            HashSet<string> trackedAccounts = _maeMfeAccounts;
            if (execution == null || execution.Instrument == null || execution.Quantity <= 0 ||
                account == null || !trackedAccounts.Contains(account.Name))
                return;

            EnsureMaeMfeMarketSubscription(execution.Instrument);
            CaptureMaeMfeSnapshot(execution.Instrument);

            int signedQuantity = execution.Quantity;
            if (execution.Order != null)
            {
                OrderAction action = execution.Order.OrderAction;
                if (action == OrderAction.Sell || action == OrderAction.SellShort)
                    signedQuantity = -execution.Quantity;
            }
            else if (execution.MarketPosition == MarketPosition.Short)
            {
                signedQuantity = -execution.Quantity;
            }
            else if (execution.MarketPosition == MarketPosition.Flat)
            {
                MaeMfeInstrumentState state;
                if (_maeMfeByInstrument.TryGetValue(execution.Instrument.FullName, out state))
                {
                    lock (state)
                    {
                        MaeMfeEpisode current;
                        if (state.OpenEpisodes.TryGetValue(account.Name, out current))
                            signedQuantity = current.NetQuantity > 0
                                ? -execution.Quantity
                                : execution.Quantity;
                    }
                }
            }

            DateTime fillTime = execution.Time == DateTime.MinValue
                ? MaeMfeNow()
                : execution.Time;
            ProcessMaeMfeExecution(account.Name, execution.Instrument, signedQuantity,
                execution.Price, fillTime, execution.ExecutionId);
        }

        private void ProcessMaeMfeExecution(string accountName, Instrument instrument,
            int signedQuantity, double price, DateTime time, string executionId)
        {
            MaeMfeInstrumentState state;
            if (!_maeMfeByInstrument.TryGetValue(instrument.FullName, out state))
                return;

            lock (state)
            {
                MaeMfeEpisode episode;
                if (!state.OpenEpisodes.TryGetValue(accountName, out episode))
                {
                    if (!string.IsNullOrEmpty(executionId) &&
                        state.WasRecentlyClosed(accountName, executionId))
                        return;

                    int side = signedQuantity > 0 ? 1 : -1;
                    episode = BeginMaeMfeEpisode(state, accountName, side,
                        Math.Abs(signedQuantity), price, time, "LIVE");
                    if (!string.IsNullOrEmpty(executionId))
                        episode.ExecutionIds.Add(executionId);
                    state.OpenEpisodes[accountName] = episode;
                    return;
                }

                if (!string.IsNullOrEmpty(executionId) && !episode.ExecutionIds.Add(executionId))
                    return;

                int before = episode.NetQuantity;
                int after = ApplyMaeMfeFill(episode, signedQuantity, price);
                if ((before > 0 && signedQuantity > 0) ||
                    (before < 0 && signedQuantity < 0))
                    return;
                if (after == 0)
                {
                    CloseMaeMfeEpisode(state, episode, time);
                    return;
                }
                if ((after > 0) == (before > 0))
                    return;

                CloseMaeMfeEpisode(state, episode, time);
                MaeMfeEpisode reversal = BeginMaeMfeEpisode(state, accountName,
                    after > 0 ? 1 : -1, Math.Abs(after), price, time, "LIVE_REVERSAL");
                if (!string.IsNullOrEmpty(executionId))
                    reversal.ExecutionIds.Add(executionId);
                state.OpenEpisodes[accountName] = reversal;
            }
        }

        private static int ApplyMaeMfeFill(MaeMfeEpisode episode, int signedQuantity, double price)
        {
            int before = episode.NetQuantity;
            if ((before > 0 && signedQuantity > 0) ||
                (before < 0 && signedQuantity < 0))
            {
                int beforeQuantity = Math.Abs(before);
                int addedQuantity = Math.Abs(signedQuantity);
                int afterQuantity = beforeQuantity + addedQuantity;
                episode.EntryBasis = ((episode.EntryBasis * beforeQuantity) +
                    (price * addedQuantity)) / afterQuantity;
                episode.NetQuantity = before + signedQuantity;
                episode.PeakQuantity = Math.Max(episode.PeakQuantity, afterQuantity);
                return episode.NetQuantity;
            }

            int closingQuantity = Math.Min(Math.Abs(before), Math.Abs(signedQuantity));
            episode.ExitNotional += price * closingQuantity;
            episode.ExitQuantity += closingQuantity;
            episode.NetQuantity = before + signedQuantity;
            return episode.NetQuantity;
        }

        private MaeMfeEpisode BeginMaeMfeEpisode(MaeMfeInstrumentState state,
            string accountName, int side, int quantity, double entryBasis,
            DateTime entryTime, string coverage)
        {
            MaeMfeQuoteCache quote = state.Quote;
            bool warm = Volatile.Read(ref state.SubscriptionState) == 2 &&
                (side > 0 ? quote.BidTime <= entryTime && quote.BidTime != DateTime.MinValue
                          : quote.AskTime <= entryTime && quote.AskTime != DateTime.MinValue);
            double entryBid = quote.BidTime != DateTime.MinValue && quote.BidTime <= entryTime
                ? quote.Bid : double.NaN;
            double entryAsk = quote.AskTime != DateTime.MinValue && quote.AskTime <= entryTime
                ? quote.Ask : double.NaN;
            MaeMfeEpisode episode = new MaeMfeEpisode(accountName,
                state.Instrument.FullName, state.Instrument.MasterInstrument.TickSize,
                side, quantity, entryBasis, entryTime,
                warm ? coverage + "_WARM" : coverage + "_PARTIAL", entryBid, entryAsk);
            if (!double.IsNaN(entryBid))
                episode.Observe(MarketDataType.Bid, entryBid, quote.BidTime);
            if (!double.IsNaN(entryAsk))
                episode.Observe(MarketDataType.Ask, entryAsk, quote.AskTime);
            if (quote.LastTime != DateTime.MinValue && quote.LastTime <= entryTime)
                episode.Observe(MarketDataType.Last, quote.Last, quote.LastTime);
            return episode;
        }

        private void CloseMaeMfeEpisode(MaeMfeInstrumentState state,
            MaeMfeEpisode episode, DateTime exitTime)
        {
            episode.NetQuantity = 0;
            episode.ExitTime = exitTime;
            episode.CloseDeadlineUtc = DateTime.UtcNow.AddMilliseconds(MaeMfeCloseGraceMilliseconds);
            episode.PendingClose = true;
            state.OpenEpisodes.Remove(episode.AccountName);
            state.ClosingEpisodes.Add(episode);
            state.RememberExecutions(episode);
            _maeMfeWriterSignal.Set();
        }

        private bool HasPendingMaeMfeCloses()
        {
            foreach (MaeMfeInstrumentState state in _maeMfeByInstrument.Values)
                lock (state)
                    if (state.ClosingEpisodes.Count > 0)
                        return true;
            return false;
        }

        private void FlushExpiredMaeMfeCloses()
        {
            DateTime nowUtc = DateTime.UtcNow;
            foreach (MaeMfeInstrumentState state in _maeMfeByInstrument.Values)
            {
                lock (state)
                {
                    for (int i = state.ClosingEpisodes.Count - 1; i >= 0; i--)
                    {
                        MaeMfeEpisode episode = state.ClosingEpisodes[i];
                        if (episode.CloseDeadlineUtc > nowUtc)
                            continue;
                        state.ClosingEpisodes.RemoveAt(i);
                        _maeMfeRows.Enqueue(BuildMaeMfeRow(episode));
                    }
                }
            }
        }

        private static string BuildMaeMfeRow(MaeMfeEpisode episode)
        {
            MaeMfePoint maxBid = episode.MaxBid();
            MaeMfePoint minBid = episode.MinBid();
            MaeMfePoint maxAsk = episode.MaxAsk();
            MaeMfePoint minAsk = episode.MinAsk();
            MaeMfePoint maxLast = episode.MaxLast();
            MaeMfePoint minLast = episode.MinLast();

            double mfeQuote = double.NaN;
            double maeQuote = double.NaN;
            if (episode.Side > 0 && IsMaeMfePoint(maxBid) && IsMaeMfePoint(minBid))
            {
                mfeQuote = Math.Max(0, maxBid.Price - episode.EntryBasis);
                maeQuote = Math.Max(0, episode.EntryBasis - minBid.Price);
            }
            else if (episode.Side < 0 && IsMaeMfePoint(maxAsk) && IsMaeMfePoint(minAsk))
            {
                mfeQuote = Math.Max(0, episode.EntryBasis - minAsk.Price);
                maeQuote = Math.Max(0, maxAsk.Price - episode.EntryBasis);
            }

            double mfeLast = double.NaN;
            double maeLast = double.NaN;
            if (IsMaeMfePoint(maxLast) && IsMaeMfePoint(minLast))
            {
                mfeLast = episode.Side > 0
                    ? Math.Max(0, maxLast.Price - episode.EntryBasis)
                    : Math.Max(0, episode.EntryBasis - minLast.Price);
                maeLast = episode.Side > 0
                    ? Math.Max(0, episode.EntryBasis - minLast.Price)
                    : Math.Max(0, maxLast.Price - episode.EntryBasis);
            }

            double mfeTicks = !double.IsNaN(mfeQuote)
                ? Math.Round(mfeQuote / episode.TickSize, 4) : double.NaN;
            double maeTicks = !double.IsNaN(maeQuote)
                ? Math.Round(maeQuote / episode.TickSize, 4) : double.NaN;
            double exitAverage = episode.ExitQuantity > 0
                ? episode.ExitNotional / episode.ExitQuantity : double.NaN;
            string coverage = episode.Coverage;
            if (!IsMaeMfePoint(maxBid) && !IsMaeMfePoint(maxAsk) &&
                episode.ExitTime - episode.EntryTime > TimeSpan.FromSeconds(1))
                coverage += "_NO_QUOTES";

            return string.Join(",", new string[]
            {
                MaeMfeUtcDate(DateTime.UtcNow),
                Csv(episode.Id),
                Csv(episode.AccountName),
                Csv(episode.InstrumentName),
                episode.Side > 0 ? "Long" : "Short",
                MaeMfeDate(episode.EntryTime),
                MaeMfeDate(episode.ExitTime),
                Csv(MaeMfeTimeZone()),
                MaeMfePrice(episode.EntryBasisAtFirstFill, episode.TickSize),
                MaeMfePrice(episode.EntryBasis, episode.TickSize),
                MaeMfePrice(episode.EntryBid, episode.TickSize),
                MaeMfePrice(episode.EntryAsk, episode.TickSize),
                MaeMfePrice(exitAverage, episode.TickSize),
                episode.PeakQuantity.ToString(CultureInfo.InvariantCulture),
                MaeMfePointPrice(maxBid, episode.TickSize), MaeMfePointTime(maxBid),
                MaeMfePointPrice(minBid, episode.TickSize), MaeMfePointTime(minBid),
                MaeMfePointPrice(maxAsk, episode.TickSize), MaeMfePointTime(maxAsk),
                MaeMfePointPrice(minAsk, episode.TickSize), MaeMfePointTime(minAsk),
                MaeMfePointPrice(maxLast, episode.TickSize), MaeMfePointTime(maxLast),
                MaeMfePointPrice(minLast, episode.TickSize), MaeMfePointTime(minLast),
                MaeMfeNumber(mfeQuote), MaeMfeNumber(maeQuote),
                MaeMfeNumber(mfeLast), MaeMfeNumber(maeLast),
                MaeMfeNumber(mfeTicks), MaeMfeNumber(maeTicks),
                Csv(coverage),
                Csv(MaeMfeConvention)
            });
        }

        private static bool IsMaeMfePoint(MaeMfePoint point)
        {
            return point.Price > 0 && point.Time != DateTime.MinValue;
        }

        private static string MaeMfePointPrice(MaeMfePoint point, double tickSize)
        {
            return IsMaeMfePoint(point) ? MaeMfePrice(point.Price, tickSize) : string.Empty;
        }

        private static string MaeMfePointTime(MaeMfePoint point)
        {
            return IsMaeMfePoint(point) ? MaeMfeDate(point.Time) : string.Empty;
        }

        private static string MaeMfePrice(double value, double tickSize)
        {
            return double.IsNaN(value) || double.IsInfinity(value)
                ? string.Empty
                : (Math.Round(value / tickSize) * tickSize).ToString(
                    "0.############", CultureInfo.InvariantCulture);
        }

        private static string MaeMfeNumber(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value)
                ? string.Empty
                : value.ToString("0.############", CultureInfo.InvariantCulture);
        }

        private static string MaeMfeDate(DateTime value)
        {
            return value == DateTime.MinValue
                ? string.Empty
                : value.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture);
        }

        private static string MaeMfeUtcDate(DateTime value)
        {
            return value == DateTime.MinValue
                ? string.Empty
                : value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        }

        private static string MaeMfeTimeZone()
        {
            return NinjaTrader.Core.Globals.GeneralOptions != null &&
                NinjaTrader.Core.Globals.GeneralOptions.TimeZoneInfo != null
                ? NinjaTrader.Core.Globals.GeneralOptions.TimeZoneInfo.Id
                : string.Empty;
        }

        private static DateTime MaeMfeNow()
        {
            return NinjaTrader.Core.Globals.Now;
        }

        private void StartMaeMfeWriter()
        {
            if (_maeMfeWriterThread != null && _maeMfeWriterThread.IsAlive)
                return;
            _maeMfeWriterStopping = false;
            _maeMfeWriterThread = new Thread(ProcessMaeMfeWriter);
            _maeMfeWriterThread.IsBackground = true;
            _maeMfeWriterThread.Name = "REPEATER9000 MAE/MFE CSV";
            _maeMfeWriterThread.Start();
        }

        private void ProcessMaeMfeWriter()
        {
            try
            {
                string directory = Path.GetDirectoryName(MaeMfeFilePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                while (!_maeMfeWriterStopping || !_maeMfeRows.IsEmpty ||
                    !_maeMfePrimeRequests.IsEmpty || HasPendingMaeMfeCloses())
                {
                    // Guarded per pass, not per thread: a malformed episode or a failed
                    // write costs one batch. A throw that escaped to the outer catch
                    // would end the thread and silently stop every future row.
                    try
                    {
                        ProcessMaeMfePrimeRequests();
                        FlushExpiredMaeMfeCloses();

                        List<string> batch = new List<string>();
                        string row;
                        while (_maeMfeRows.TryDequeue(out row))
                            batch.Add(row);
                        if (batch.Count > 0)
                        {
                            if (!File.Exists(MaeMfeFilePath))
                                batch.Insert(0, MaeMfeHeader);
                            File.AppendAllLines(MaeMfeFilePath, batch);
                        }
                    }
                    catch (Exception ex)
                    {
                        // Rows already dequeued are dropped, not retried: a persistent
                        // write failure would otherwise grow the queue without bound and
                        // spin on the same doomed batch. The offending episode is already
                        // out of ClosingEpisodes, so the next pass makes progress.
                        Trace.WriteLine("REPEATER9000 MAE/MFE writer pass failed: " + ex);
                        Thread.Sleep(MaeMfeWriterRetryMilliseconds);
                        continue;
                    }

                    if (_maeMfeWriterStopping)
                        continue;

                    _maeMfeWriterSignal.Reset();
                    if (!_maeMfeRows.IsEmpty || !_maeMfePrimeRequests.IsEmpty)
                        _maeMfeWriterSignal.Set();
                    else
                        _maeMfeWriterSignal.Wait(HasPendingMaeMfeCloses() ? 50 : Timeout.Infinite);
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("REPEATER9000 MAE/MFE writer failed: " + ex);
            }
        }

        private void DisableMaeMfeTracking()
        {
            foreach (Account account in _accountCache.Values)
            {
                try
                {
                    account.ExecutionUpdate -= OnMaeMfeExecutionUpdate;
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("REPEATER9000 MAE/MFE unsubscribe failed: " + ex);
                }
            }

            List<MaeMfeInstrumentState> states =
                new List<MaeMfeInstrumentState>(_maeMfeByInstrument.Values);
            _maeMfeByInstrument.Clear();
            MaeMfePrimeRequest ignoredPrime;
            while (_maeMfePrimeRequests.TryDequeue(out ignoredPrime)) { }

            for (int i = 0; i < states.Count; i++)
            {
                MaeMfeInstrumentState state = states[i];
                if (Volatile.Read(ref state.SubscriptionState) != 2 ||
                    state.Instrument.Dispatcher.HasShutdownStarted)
                    continue;
                state.Instrument.Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        state.Instrument.MarketData.Update -= OnMaeMfeMarketData;
                        Interlocked.Exchange(ref state.SubscriptionState, 0);
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine("REPEATER9000 MAE/MFE market unsubscribe failed: " + ex);
                    }
                });
            }
        }

        private void StopMaeMfeTracking()
        {
            DisableMaeMfeTracking();
            _maeMfeWriterStopping = true;
            _maeMfeWriterSignal.Set();
            Thread writer = _maeMfeWriterThread;
            if (writer != null && writer.IsAlive)
                writer.Join(2000);
            _maeMfeWriterThread = null;
            _maeMfeWriterSignal.Dispose();
        }

        private static void MaeMfeSelfTest()
        {
            DateTime t = new DateTime(2026, 1, 1, 9, 30, 0, DateTimeKind.Unspecified);

            MaeMfeEpisode simpleLong = new MaeMfeEpisode("A", "TEST", 1, 1, 1, 100, t, "TEST", 100, 101);
            simpleLong.Observe(MarketDataType.Bid, 103, t.AddMilliseconds(1));
            simpleLong.Observe(MarketDataType.Bid, 98, t.AddMilliseconds(2));
            AssertMaeMfe(ApplyMaeMfeFill(simpleLong, -1, 101) == 0, "simple long close");
            simpleLong.ExitTime = t.AddSeconds(1);
            AssertMaeMfe(simpleLong.MaxBid().Price == 103 && simpleLong.MinBid().Price == 98, "simple long extremes");

            MaeMfeEpisode simpleShort = new MaeMfeEpisode("A", "TEST", 1, -1, 1, 100, t, "TEST", 99, 100);
            simpleShort.Observe(MarketDataType.Ask, 97, t.AddMilliseconds(1));
            simpleShort.Observe(MarketDataType.Ask, 104, t.AddMilliseconds(2));
            AssertMaeMfe(ApplyMaeMfeFill(simpleShort, 1, 99) == 0, "simple short close");
            simpleShort.ExitTime = t.AddSeconds(1);
            AssertMaeMfe(simpleShort.MinAsk().Price == 97 && simpleShort.MaxAsk().Price == 104, "simple short extremes");

            MaeMfeEpisode scaleIn = new MaeMfeEpisode("A", "TEST", 1, 1, 1, 100, t, "TEST", 100, 101);
            AssertMaeMfe(ApplyMaeMfeFill(scaleIn, 1, 102) == 2 &&
                scaleIn.EntryBasis == 101 && scaleIn.EntryBasisAtFirstFill == 100, "scale in");
            AssertMaeMfe(ApplyMaeMfeFill(scaleIn, -2, 103) == 0, "scale in close");

            MaeMfeEpisode partial = new MaeMfeEpisode("A", "TEST", 1, 1, 2, 100, t, "TEST", 100, 101);
            AssertMaeMfe(ApplyMaeMfeFill(partial, -1, 101) == 1 &&
                ApplyMaeMfeFill(partial, -1, 102) == 0 && partial.ExitQuantity == 2, "partial exits");

            MaeMfeEpisode reversal = new MaeMfeEpisode("A", "TEST", 1, 1, 1, 100, t, "TEST", 100, 101);
            AssertMaeMfe(ApplyMaeMfeFill(reversal, -2, 99) == -1, "reversal");

            MaeMfeEpisode late = new MaeMfeEpisode("A", "TEST", 1, 1, 1, 100, t, "TEST", 100, 101);
            late.Observe(MarketDataType.Bid, 10, t.AddMilliseconds(100));
            late.Observe(MarketDataType.Bid, 12, t.AddMilliseconds(1200));
            late.ExitTime = t.AddMilliseconds(1100);
            late.PendingClose = true;
            late.Observe(MarketDataType.Bid, 11, t.AddMilliseconds(1100));
            late.Observe(MarketDataType.Bid, 999, t.AddSeconds(2));
            AssertMaeMfe(late.MaxBid().Price == 11, "out-of-order close grace");

            // The case that matters most: an extreme set early in a long trade must
            // survive thousands of later quotes. A raw recent-quote ring alone fails this.
            MaeMfeEpisode deep = new MaeMfeEpisode("A", "TEST", 1, 1, 1, 100, t, "TEST", 100, 101);
            for (int i = 0; i < 500; i++)
                deep.Observe(MarketDataType.Bid,
                    i == 3 ? 150 : (i == 7 ? 50 : 101), t.AddMilliseconds(i + 1));
            deep.ExitTime = t.AddSeconds(10);
            AssertMaeMfe(deep.MaxBid().Price == 150 && deep.MinBid().Price == 50,
                "extremes survive buffer wrap");
        }

        private static void AssertMaeMfe(bool condition, string caseName)
        {
            if (!condition)
                throw new InvalidOperationException("MAE/MFE self-test failed: " + caseName);
        }

        #endregion

        #region Settings Persistence

        // rebuildFollowerMap:false when a setting cannot affect routes: rebuilding re-attaches every copier OrderUpdate handler.
        private void SaveSettings(bool rebuildFollowerMap = true)
        {
            try
            {
                Repeater9000Settings settings = new Repeater9000Settings
                {
                    LatencyProbeEnabled = _isLatencyProbeEnabled,
                    MaeMfeTrackingEnabled = _isMaeMfeTrackingEnabled,
                    Followers = new List<FollowerAccountData>(_followers),
                    Groups = new List<FollowerGroupData>(_groups)
                };

                string directory = Path.GetDirectoryName(SettingsFilePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);
                string temporaryPath = SettingsFilePath + ".tmp";
                XmlSerializer serializer = new XmlSerializer(typeof(Repeater9000Settings));
                using (StreamWriter writer = new StreamWriter(temporaryPath))
                {
                    serializer.Serialize(writer, settings);
                }
                if (File.Exists(SettingsFilePath))
                    File.Replace(temporaryPath, SettingsFilePath, null);
                else
                    File.Move(temporaryPath, SettingsFilePath);

                if (!_isDisposed && rebuildFollowerMap) RebuildFollowerMap();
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
                if (!File.Exists(SettingsFilePath)) return;

                XmlSerializer serializer = new XmlSerializer(typeof(Repeater9000Settings));
                using (StreamReader reader = new StreamReader(SettingsFilePath))
                {
                    Repeater9000Settings settings = (Repeater9000Settings)serializer.Deserialize(reader);

                    // A saved layout must never resume live copying on startup.
                    _isCopyingEnabled = false;
                    _isLatencyProbeEnabled = settings.LatencyProbeEnabled;
                    _latencyProbeCheckBox.IsChecked = _isLatencyProbeEnabled;
                    _maeMfeTrackingCheckBox.IsChecked = settings.MaeMfeTrackingEnabled;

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
                }

                RebuildFollowerMap();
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
            if (_isDisposed) return;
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
            // Write side: blocks until every in-flight broker call has returned.
            _submissionGate.EnterWriteLock();
            try { _isDisposed = true; }
            finally { _submissionGate.ExitWriteLock(); }

            UnsubscribeFromAccountEvents();
            StopSubmitWorkers();
            StopMaeMfeTracking();
            SaveSettings();

            base.OnClosed(e);
        }

        #endregion
    }

    #region Dialog Windows

    public class AccountSelectionDialog : Window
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

    public class MultiAccountSelectionDialog : Window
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

    public class GroupEditorDialog : Window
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

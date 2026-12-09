using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using NinjaTrader.Cbi;

namespace NinjaTrader.Core
{
    public static class Globals
    {
        public static readonly DateTime MaxDate = new DateTime(2099, 12, 1);
    }
}

namespace NinjaTrader.Cbi
{
    public enum OrderState { Unknown, Initialized, Submitted, Accepted, TriggerPending, Working, ChangePending, ChangeSubmitted, CancelPending, CancelSubmitted, Cancelled, Rejected, PartFilled, Filled }
    public enum OrderAction { Buy, BuyToCover, Sell, SellShort }
    public enum OrderType { Limit, Market, MIT, StopLimit, StopMarket, Unknown }
    public enum TimeInForce { Day, Gtc }
    public enum OrderEntry { Automated, Manual }
    public enum MarketPosition { Flat, Long, Short }
    public enum ConnectionStatus { Connected, Disconnected }

    public sealed class Instrument
    {
        private readonly string _fullName;
        public Instrument(string fullName) { _fullName = fullName; }
        public string FullName { get { return _fullName; } }
    }

    public sealed class Connection
    {
        public ConnectionStatus Status { get; set; }
    }

    public sealed class Position
    {
        public Instrument Instrument { get; set; }
        public MarketPosition MarketPosition { get; set; }
        public int Quantity { get; set; }
    }

    public sealed class Order
    {
        private volatile OrderState _state;
        public long Id { get; set; }
        public Account Account { get; set; }
        public Instrument Instrument { get; set; }
        public OrderAction OrderAction { get; set; }
        public OrderType OrderType { get; set; }
        public TimeInForce TimeInForce { get; set; }
        public int Quantity { get; set; }
        public double LimitPrice { get; set; }
        public double StopPrice { get; set; }
        public string Oco { get; set; }
        public string Name { get; set; }
        public OrderState OrderState { get { return _state; } set { _state = value; } }
        public double LimitPriceChanged { get; set; }
        public double StopPriceChanged { get; set; }
        public int QuantityChanged { get; set; }

        // harness bookkeeping
        public int CreatedStep;
        public string Label;
        public int EventSeq;
        public bool Listed;
    }

    public sealed class OrderEventArgs : EventArgs
    {
        private readonly Order _order;
        private readonly OrderState _state;
        public OrderEventArgs(Order order, OrderState state) { _order = order; _state = state; }
        public Order Order { get { return _order; } }
        public OrderState OrderState { get { return _state; } }
    }

    public sealed class Account
    {
        public static readonly List<Account> All = new List<Account>();

        private readonly HarnessUi.Sim _sim;
        private readonly string _name;
        private readonly Connection _connection = new Connection { Status = ConnectionStatus.Connected };
        private readonly List<Order> _orders = new List<Order>();
        private readonly List<Position> _positions = new List<Position>();
        public bool RejectSubmits;
        public long LastApiStamp;
        public readonly object ApiLock = new object();
        public readonly List<HarnessUi.PendingEvent> Pending = new List<HarnessUi.PendingEvent>();

        public Account(HarnessUi.Sim sim, string name) { _sim = sim; _name = name; }

        public HarnessUi.Sim Sim { get { return _sim; } }
        public string Name { get { return _name; } }
        public Connection Connection { get { return _connection; } }
        public List<Order> Orders { get { return _orders; } }
        public List<Position> Positions { get { return _positions; } }

        public event EventHandler<OrderEventArgs> OrderUpdate;

        public int SubscriberCount
        {
            get { EventHandler<OrderEventArgs> h = OrderUpdate; return h == null ? 0 : h.GetInvocationList().Length; }
        }

        public void Raise(Order order, OrderState state)
        {
            EventHandler<OrderEventArgs> h = OrderUpdate;
            if (h != null) h(this, new OrderEventArgs(order, state));
        }

        public Order CreateOrder(Instrument instrument, OrderAction action, OrderType orderType, OrderEntry orderEntry,
            TimeInForce timeInForce, int quantity, double limitPrice, double stopPrice, string oco, string name,
            DateTime gtd, object customOrder)
        {
            return _sim.CreateOrder(this, instrument, action, orderType, timeInForce, quantity, limitPrice, stopPrice, oco, name);
        }

        public void Submit(IEnumerable<Order> orders) { _sim.Submit(this, orders); }
        public void Change(IEnumerable<Order> orders) { _sim.Change(this, orders); }
        public void Cancel(IEnumerable<Order> orders) { _sim.Cancel(this, orders); }
        public void Flatten(ICollection<Instrument> instruments) { throw new NotSupportedException(); }
    }
}

namespace HarnessUi
{
    public interface IHarnessEngine
    {
        void Configure(string[][] groups, string[][] followers);
        void SetCopying(bool on);
        void SetProbe(bool on);
        bool IsIdle();
        void CloseEngine();
        List<string> Statuses { get; }
        string Counts();
    }

    public enum WindowStartupLocation { Manual, CenterScreen, CenterOwner }

    public static class Brushes
    {
        public static readonly object Black = new object();
    }

    public sealed class Dispatcher
    {
        public void InvokeAsync(Action action) { action(); }
    }

    public sealed class Button { }
    public sealed class CheckBox { }
    public sealed class DataGrid { }
    public sealed class TextBlock { }

    public static class HarnessPaths
    {
        public static string Base = Path.GetTempPath();
        public static string Root(string variant) { return Path.Combine(Base, variant); }
    }

    public class Window
    {
        private static readonly Dispatcher SharedDispatcher = new Dispatcher();
        public string Title { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double MinWidth { get; set; }
        public double MinHeight { get; set; }
        public WindowStartupLocation WindowStartupLocation { get; set; }
        public object Background { get; set; }
        public Dispatcher Dispatcher { get { return SharedDispatcher; } }

        public void Close()
        {
            CancelEventArgs e = new CancelEventArgs();
            OnClosing(e);
            if (!e.Cancel) OnClosed(EventArgs.Empty);
        }

        public void Hide() { }
        protected virtual void OnClosing(CancelEventArgs e) { }
        protected virtual void OnClosed(EventArgs e) { }
    }

    public enum LogKind { Create, Submit, Change, Cancel, Deliver, Note }

    public sealed class LogEntry
    {
        public int Step;
        public LogKind Kind;
        public Account Account;
        public Order Order;
        public OrderState State;
        public int Quantity;
        public double LimitPrice;
        public double StopPrice;
        public string Text;
    }

    public sealed class PendingEvent
    {
        public Account Account;
        public Order Order;
        public OrderState State;
        public int Seq;
    }

    // Deterministic exchange + account simulator. Fills only happen on the driver
    // thread (Tick), so positions never change under a worker thread.
    public sealed class Sim
    {
        private readonly object _gate = new object();
        private long _nextId = 1000;
        private volatile int _step;
        private readonly Dictionary<string, string> _ocoLabels = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly List<Order> _unlabeled = new List<Order>();

        public readonly List<Account> Accounts = new List<Account>();
        public readonly List<LogEntry> Log = new List<LogEntry>();
        public readonly Dictionary<long, Order> OrdersById = new Dictionary<long, Order>();
        public readonly Dictionary<Instrument, double> LastPrice = new Dictionary<Instrument, double>();
        public bool Quiet;
        public static long DefaultApiSpinTicks;
        public long ApiSpinTicks = DefaultApiSpinTicks;

        public int Step { get { return _step; } }
        public int NextStep() { return ++_step; }

        public Account AddAccount(string name)
        {
            Account a = new Account(this, name);
            Accounts.Add(a);
            Accounts.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
            return a;
        }

        // Simulated account API latency (busy wait, like a synchronous call).
        private void Spin()
        {
            long ticks = ApiSpinTicks;
            if (ticks <= 0) return;
            long start = Stopwatch.GetTimestamp();
            while (Stopwatch.GetTimestamp() - start < ticks) { }
        }

        private void Record(LogKind kind, Account a, Order o)
        {
            if (Quiet) return;
            Log.Add(new LogEntry
            {
                Step = _step, Kind = kind, Account = a, Order = o, State = o.OrderState,
                Quantity = o.Quantity, LimitPrice = o.LimitPrice, StopPrice = o.StopPrice
            });
        }

        public void Note(string text)
        {
            lock (_gate)
                Log.Add(new LogEntry { Step = _step, Kind = LogKind.Note, Text = text });
        }

        // Bench mode locks per account (like independent NT accounts); parity mode
        // keeps one lock so the log order is reproducible.
        private object LockFor(Account a)
        {
            return Quiet ? a.ApiLock : _gate;
        }

        private static void Set(Order o, OrderState state)
        {
            o.OrderState = state;
            lock (o.Account.Pending)
                o.Account.Pending.Add(new PendingEvent { Account = o.Account, Order = o, State = state, Seq = o.EventSeq++ });
        }

        public static bool IsActive(OrderState s)
        {
            return s == OrderState.Submitted || s == OrderState.Accepted || s == OrderState.Working ||
                s == OrderState.TriggerPending || s == OrderState.ChangePending ||
                s == OrderState.ChangeSubmitted || s == OrderState.PartFilled;
        }

        public Order CreateOrder(Account a, Instrument instrument, OrderAction action, OrderType type,
            TimeInForce tif, int quantity, double limitPrice, double stopPrice, string oco, string name)
        {
            Order o = new Order
            {
                Account = a, Instrument = instrument, OrderAction = action, OrderType = type,
                TimeInForce = tif, Quantity = quantity, LimitPrice = limitPrice, StopPrice = stopPrice,
                Oco = oco, Name = name, OrderState = OrderState.Initialized
            };
            o.Id = Interlocked.Increment(ref _nextId);
            o.CreatedStep = _step;
            if (Quiet) return o;
            lock (_gate)
            {
                OrdersById[o.Id] = o;
                _unlabeled.Add(o);
                Record(LogKind.Create, a, o);
            }
            return o;
        }

        public void Submit(Account a, IEnumerable<Order> orders)
        {
            Spin();
            long stamp = Stopwatch.GetTimestamp();
            lock (LockFor(a))
            {
                a.LastApiStamp = stamp;
                foreach (Order o in orders)
                {
                    Record(LogKind.Submit, a, o);
                    if (!o.Listed)
                    {
                        o.Listed = true;
                        lock (a.Orders) a.Orders.Add(o);
                    }
                    Set(o, OrderState.Submitted);
                    if (a.RejectSubmits)
                    {
                        Set(o, OrderState.Rejected);
                        continue;
                    }
                    Set(o, OrderState.Accepted);
                    Set(o, OrderState.Working);
                }
            }
        }

        public void Change(Account a, IEnumerable<Order> orders)
        {
            Spin();
            long stamp = Stopwatch.GetTimestamp();
            lock (LockFor(a))
            {
                a.LastApiStamp = stamp;
                foreach (Order o in orders)
                {
                    if (o.LimitPriceChanged > 0) o.LimitPrice = o.LimitPriceChanged;
                    if (o.StopPriceChanged > 0) o.StopPrice = o.StopPriceChanged;
                    if (o.QuantityChanged > 0) o.Quantity = o.QuantityChanged;
                    Record(LogKind.Change, a, o);
                    if (!IsActive(o.OrderState)) continue;
                    Set(o, OrderState.ChangePending);
                    Set(o, OrderState.ChangeSubmitted);
                    Set(o, OrderState.Working);
                }
            }
        }

        public void Cancel(Account a, IEnumerable<Order> orders)
        {
            Spin();
            long stamp = Stopwatch.GetTimestamp();
            lock (LockFor(a))
            {
                a.LastApiStamp = stamp;
                foreach (Order o in orders)
                {
                    Record(LogKind.Cancel, a, o);
                    if (!IsActive(o.OrderState)) continue;
                    Set(o, OrderState.CancelPending);
                    Set(o, OrderState.Cancelled);
                }
            }
        }

        private static bool Triggers(Order o, double price)
        {
            bool buy = o.OrderAction == OrderAction.Buy || o.OrderAction == OrderAction.BuyToCover;
            switch (o.OrderType)
            {
                case OrderType.Market: return true;
                case OrderType.Limit: return buy ? price <= o.LimitPrice : price >= o.LimitPrice;
                case OrderType.StopMarket:
                case OrderType.StopLimit: return buy ? price >= o.StopPrice : price <= o.StopPrice;
                case OrderType.MIT: return buy ? price <= o.StopPrice : price >= o.StopPrice;
            }
            return false;
        }

        public void Tick(Instrument instrument, double price)
        {
            lock (_gate)
            {
                LastPrice[instrument] = price;
                foreach (Account a in Accounts)
                {
                    List<Order> candidates = new List<Order>();
                    lock (a.Orders)
                        foreach (Order o in a.Orders)
                            if (o.Instrument == instrument && IsActive(o.OrderState)) candidates.Add(o);
                    candidates.Sort((x, y) => string.CompareOrdinal(x.Label, y.Label));
                    foreach (Order o in candidates)
                    {
                        if (!IsActive(o.OrderState) || !Triggers(o, price)) continue;
                        Set(o, OrderState.Filled);
                        ApplyFill(a, o);
                        if (string.IsNullOrEmpty(o.Oco)) continue;
                        foreach (Order sibling in candidates)
                        {
                            if (sibling == o || sibling.Oco != o.Oco || !IsActive(sibling.OrderState)) continue;
                            Set(sibling, OrderState.CancelPending);
                            Set(sibling, OrderState.Cancelled);
                        }
                    }
                }
            }
        }

        private static void ApplyFill(Account a, Order o)
        {
            int signed = (o.OrderAction == OrderAction.Buy || o.OrderAction == OrderAction.BuyToCover) ? o.Quantity : -o.Quantity;
            lock (a.Positions)
            {
                Position p = a.Positions.Find(x => x.Instrument == o.Instrument);
                int current = p == null ? 0 : (p.MarketPosition == MarketPosition.Long ? p.Quantity : -p.Quantity);
                int next = current + signed;
                if (p != null) a.Positions.Remove(p);
                if (next != 0)
                    a.Positions.Add(new Position
                    {
                        Instrument = o.Instrument,
                        MarketPosition = next > 0 ? MarketPosition.Long : MarketPosition.Short,
                        Quantity = Math.Abs(next)
                    });
            }
        }

        // Called only when every worker is idle: labels depend on step + order shape,
        // never on the racy creation order between follower workers.
        public void AssignLabels()
        {
            lock (_gate)
            {
                if (_unlabeled.Count == 0) return;
                _unlabeled.Sort(CompareShape);
                Dictionary<string, int> seq = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (Order o in _unlabeled)
                {
                    string prefix = o.Account.Name + "/" + o.CreatedStep;
                    int k;
                    seq.TryGetValue(prefix, out k);
                    seq[prefix] = k + 1;
                    o.Label = prefix + "." + k;
                    if (!string.IsNullOrEmpty(o.Oco) && !_ocoLabels.ContainsKey(o.Oco))
                        _ocoLabels[o.Oco] = "oco" + _ocoLabels.Count;
                }
                _unlabeled.Clear();
            }
        }

        private static int CompareShape(Order x, Order y)
        {
            int c = string.CompareOrdinal(x.Account.Name, y.Account.Name);
            if (c == 0) c = x.CreatedStep.CompareTo(y.CreatedStep);
            if (c == 0) c = x.OrderAction.CompareTo(y.OrderAction);
            if (c == 0) c = x.OrderType.CompareTo(y.OrderType);
            if (c == 0) c = x.Quantity.CompareTo(y.Quantity);
            if (c == 0) c = x.LimitPrice.CompareTo(y.LimitPrice);
            if (c == 0) c = x.StopPrice.CompareTo(y.StopPrice);
            if (c == 0) c = string.CompareOrdinal(x.Name, y.Name);
            return c;
        }

        public string Oco(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "-";
            string label;
            lock (_gate)
                return _ocoLabels.TryGetValue(raw, out label) ? label : "?" + raw;
        }

        public List<PendingEvent> TakePending()
        {
            List<PendingEvent> batch = new List<PendingEvent>();
            lock (_gate)
                foreach (Account a in Accounts)
                    lock (a.Pending)
                    {
                        batch.AddRange(a.Pending);
                        a.Pending.Clear();
                    }
            return batch;
        }

        public void RecordDelivery(PendingEvent e)
        {
            if (Quiet) return;
            lock (_gate)
                Log.Add(new LogEntry { Step = _step, Kind = LogKind.Deliver, Account = e.Account, Order = e.Order, State = e.State });
        }
    }
}

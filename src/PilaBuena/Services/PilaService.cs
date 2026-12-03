using System.Globalization;
using PilaBuena.Data;
using PilaBuena.Domain;
using PilaBuena.Structures;
using Microsoft.Data.Sqlite;

namespace PilaBuena.Services;

public sealed class PilaException : Exception
{
    public string[] Problems { get; }
    public PilaException(params string[] problems) : base(string.Join(" ", problems)) => Problems = problems;
}

public sealed class OrderLineInput
{
    public int ProductId { get; set; }
    public int Qty { get; set; }
}

public sealed class OrderRequest
{
    public string CustomerName { get; set; } = "";
    public string ContactNo { get; set; } = "";
    public string Address { get; set; } = "";
    public OrderLineInput[] Lines { get; set; } = Array.Empty<OrderLineInput>();
}

public sealed class ProductInput
{
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int StockQty { get; set; }
    public int LowStockLevel { get; set; } = 3;
    public string Icon { get; set; } = "package";
}

public sealed class LinePosition
{
    public int ProductId { get; init; }
    public string ProductName { get; init; } = "";
    public int Qty { get; init; }
    public bool Served { get; init; }
    public DateTime? ServedAt { get; init; }
    public int Position { get; init; }
    public int InLine { get; init; }
    public int Stock { get; init; }
    public bool WaitingForRestock { get; init; }
}

public sealed class ServedTicket
{
    public string TransactionNo { get; init; } = "";
    public string ProductName { get; init; } = "";
    public int Qty { get; init; }
}

public sealed class ServeOutcome
{
    public ServedTicket[] Served { get; init; } = Array.Empty<ServedTicket>();
    public string[] Completed { get; init; } = Array.Empty<string>();
}

public sealed class PlaceResult
{
    public required Order Order { get; init; }
    public required LinePosition[] Positions { get; init; }
    public required ServeOutcome Outcome { get; init; }
}

public sealed class StockLogEntry
{
    public string When { get; init; } = "";
    public string Product { get; init; } = "";
    public int Change { get; init; }
    public string Reason { get; init; } = "";
}

public sealed class DashboardStats
{
    public decimal SalesToday { get; init; }
    public int OrdersToday { get; init; }
    public decimal TotalSales { get; init; }
    public int OnProcess { get; init; }
    public int Done { get; init; }
    public int Claimed { get; init; }
    public int Cancelled { get; init; }
    public int LowStock { get; init; }
    public int StockOut { get; init; }
    public int Waiting { get; init; }
}

public sealed class PilaService
{
    private const string StampFormat = "yyyy-MM-dd HH:mm:ss";
    public const int MaxQtyPerLine = 50;

    private readonly PilaDb _db;
    private readonly Func<DateTime> _clock;
    private readonly object _sync = new();
    private readonly QueueBoard _board = new();
    private readonly Dictionary<int, Product> _products = new();
    private readonly List<Order> _orders = new();
    private readonly Dictionary<int, Order> _ordersById = new();

    public PilaService(PilaDb db, Func<DateTime>? clock = null)
    {
        _db = db;
        _clock = clock ?? (() => DateTime.Now);
        Load();
    }

    private sealed class ServePlan
    {
        public List<QueueTicket> Served { get; } = new();
        public Dictionary<int, int> StockAfter { get; } = new();
        public Dictionary<int, Order> Completed { get; } = new();
    }

    public static string NormalizeContact(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var chars = new List<char>();
        foreach (var ch in raw.Trim()) if (char.IsDigit(ch)) chars.Add(ch);
        return new string(chars.ToArray());
    }

    private DateTime NowSeconds()
    {
        var t = _clock();
        return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, t.Kind);
    }

    private static string Stamp(DateTime t) => t.ToString(StampFormat, CultureInfo.InvariantCulture);
    private static DateTime Parse(string s) => DateTime.ParseExact(s, StampFormat, CultureInfo.InvariantCulture);
    private static DateTime? ParseNull(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : Parse(r.GetString(i));

    public void Load()
    {
        lock (_sync)
        {
            _board.Clear();
            _products.Clear();
            _orders.Clear();
            _ordersById.Clear();
            using var conn = _db.Open();

            using (var cmd = PilaDb.Command(conn, null, "SELECT product_id, name, price, stock_qty, low_stock_level, icon FROM products ORDER BY product_id"))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    var p = new Product
                    {
                        Id = r.GetInt32(0), Name = r.GetString(1), Price = r.GetDecimal(2), StockQty = r.GetInt32(3),
                        LowStockLevel = r.GetInt32(4), Icon = r.GetString(5),
                    };
                    _products[p.Id] = p;
                    _board.For(p.Id);
                }

            var items = new Dictionary<int, List<OrderItem>>();
            using (var cmd = PilaDb.Command(conn, null,
                "SELECT order_item_id, order_id, product_id, product_name, qty, unit_price, served, served_at FROM order_items ORDER BY order_item_id"))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    int orderId = r.GetInt32(1);
                    if (!items.TryGetValue(orderId, out var list)) items[orderId] = list = new();
                    list.Add(new OrderItem
                    {
                        Id = r.GetInt32(0), OrderId = orderId, ProductId = r.GetInt32(2), ProductName = r.GetString(3), Qty = r.GetInt32(4),
                        UnitPrice = r.GetDecimal(5), Served = r.GetInt32(6) == 1, ServedAt = ParseNull(r, 7),
                    });
                }

            using (var cmd = PilaDb.Command(conn, null,
                """
                SELECT order_id, transaction_no, customer_id, customer_name, contact_no, address, total_sale, status,
                       order_date, done_at, claimed_at, cancelled_at
                FROM orders ORDER BY order_date, order_id
                """))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    int id = r.GetInt32(0);
                    var o = new Order
                    {
                        Id = id, TransactionNo = r.GetString(1), CustomerId = r.GetInt32(2), CustomerName = r.GetString(3),
                        ContactNo = r.GetString(4), Address = r.GetString(5), TotalSale = r.GetDecimal(6), Status = r.GetString(7),
                        OrderDate = Parse(r.GetString(8)), DoneAt = ParseNull(r, 9), ClaimedAt = ParseNull(r, 10), CancelledAt = ParseNull(r, 11),
                        Items = items.TryGetValue(id, out var ls) ? ls.ToArray() : Array.Empty<OrderItem>(),
                    };
                    _orders.Add(o);
                    _ordersById[id] = o;
                }

            using (var cmd = PilaDb.Command(conn, null,
                """
                SELECT entry_id, product_id, order_id, qty, queued_at
                FROM queue_entries
                WHERE served_at IS NULL AND cancelled_at IS NULL
                ORDER BY queued_at, entry_id
                """))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    int orderId = r.GetInt32(2);
                    _board.For(r.GetInt32(1)).Enqueue(new QueueTicket
                    {
                        EntryId = r.GetInt64(0), ProductId = r.GetInt32(1), OrderId = orderId,
                        TransactionNo = _ordersById.TryGetValue(orderId, out var o) ? o.TransactionNo : $"#{orderId}",
                        Qty = r.GetInt32(3), QueuedAt = Parse(r.GetString(4)),
                    });
                }
        }
    }

    public PlaceResult PlaceOrder(OrderRequest req)
    {
        var problems = new List<string>();
        var name = (req.CustomerName ?? "").Trim();
        var address = (req.Address ?? "").Trim();
        var contact = NormalizeContact(req.ContactNo);
        if (name.Length < 2 || name.Length > 80) problems.Add("Please enter the customer's full name.");
        if (contact.Length < 7 || contact.Length > 13) problems.Add("Please enter a valid contact number (e.g. 0917 123 4567).");
        if (address.Length < 5 || address.Length > 200) problems.Add("Please enter the customer's address.");
        var lines = (req.Lines ?? Array.Empty<OrderLineInput>()).Where(l => l != null && l.ProductId > 0).ToArray();
        if (lines.Length == 0) problems.Add("Add at least one Noche Buena item to the order.");

        lock (_sync)
        {
            var merged = new List<(Product Product, int Qty)>();
            foreach (var line in lines)
            {
                if (!_products.TryGetValue(line.ProductId, out var product)) { problems.Add("One of the products is no longer on the counter."); continue; }
                if (line.Qty <= 0) { problems.Add($"Please enter a quantity for {product.Name}."); continue; }
                int at = merged.FindIndex(m => m.Product.Id == product.Id);
                if (at >= 0) merged[at] = (product, merged[at].Qty + line.Qty);
                else merged.Add((product, line.Qty));
            }
            foreach (var (product, qty) in merged)
                if (qty > MaxQtyPerLine) problems.Add($"{product.Name}: up to {MaxQtyPerLine} per order only.");
            if (problems.Count > 0) throw new PilaException(problems.Distinct().ToArray());

            var at0 = NowSeconds();
            var now = Stamp(at0);
            decimal total = 0;
            foreach (var (product, qty) in merged) total += product.Price * qty;

            using var conn = _db.Open();
            using var tx = conn.BeginTransaction();
            long customerId = PilaDb.Scalar<long>(conn, tx, "SELECT customer_id FROM customers WHERE contact_no = $c", ("$c", contact));
            if (customerId == 0)
                customerId = PilaDb.Scalar<long>(conn, tx,
                    "INSERT INTO customers (name, contact_no, address, created_at, updated_at) VALUES ($n, $c, $a, $t, $t); SELECT last_insert_rowid();",
                    ("$n", name), ("$c", contact), ("$a", address), ("$t", now));
            else
                PilaDb.Exec(conn, tx, "UPDATE customers SET name = $n, address = $a, updated_at = $t WHERE customer_id = $id",
                    ("$n", name), ("$a", address), ("$t", now), ("$id", customerId));

            string prefix = $"TN-{at0:yyMMdd}-";
            string? last = PilaDb.Scalar<string>(conn, tx,
                "SELECT transaction_no FROM orders WHERE transaction_no LIKE $p ORDER BY transaction_no DESC LIMIT 1", ("$p", prefix + "%"));
            int seq = last == null ? 1 : int.Parse(last[prefix.Length..], CultureInfo.InvariantCulture) + 1;
            string tn = $"{prefix}{seq:0000}";

            long orderId = PilaDb.Scalar<long>(conn, tx,
                """
                INSERT INTO orders (transaction_no, customer_id, customer_name, contact_no, address, total_sale, status, order_date, created_at, updated_at)
                VALUES ($tn, $cid, $n, $c, $a, $total, 'On Process', $t, $t, $t); SELECT last_insert_rowid();
                """,
                ("$tn", tn), ("$cid", customerId), ("$n", name), ("$c", contact), ("$a", address), ("$total", total), ("$t", now));

            var order = new Order
            {
                Id = (int)orderId, TransactionNo = tn, CustomerId = (int)customerId, CustomerName = name, ContactNo = contact,
                Address = address, TotalSale = total, Status = OrderStatus.OnProcess, OrderDate = at0,
            };
            var orderItems = new OrderItem[merged.Count];
            var tickets = new QueueTicket[merged.Count];
            var lineOverride = new Dictionary<int, QueueTicket[]>();
            for (int k = 0; k < merged.Count; k++)
            {
                var (product, qty) = merged[k];
                long itemId = PilaDb.Scalar<long>(conn, tx,
                    """
                    INSERT INTO order_items (order_id, product_id, product_name, qty, unit_price, served, created_at, updated_at)
                    VALUES ($o, $p, $n, $q, $u, 0, $t, $t); SELECT last_insert_rowid();
                    """,
                    ("$o", orderId), ("$p", product.Id), ("$n", product.Name), ("$q", qty), ("$u", product.Price), ("$t", now));
                long entryId = PilaDb.Scalar<long>(conn, tx,
                    """
                    INSERT INTO queue_entries (product_id, order_id, qty, queued_at, created_at, updated_at)
                    VALUES ($p, $o, $q, $t, $t, $t); SELECT last_insert_rowid();
                    """,
                    ("$p", product.Id), ("$o", orderId), ("$q", qty), ("$t", now));
                orderItems[k] = new OrderItem
                {
                    Id = (int)itemId, OrderId = (int)orderId, ProductId = product.Id, ProductName = product.Name, Qty = qty, UnitPrice = product.Price,
                };
                tickets[k] = new QueueTicket { EntryId = entryId, ProductId = product.Id, OrderId = (int)orderId, TransactionNo = tn, Qty = qty, QueuedAt = at0 };
                var existing = _board.For(product.Id).ToArray();
                var line = new QueueTicket[existing.Length + 1];
                Array.Copy(existing, line, existing.Length);
                line[^1] = tickets[k];
                lineOverride[product.Id] = line;
            }
            order.Items = orderItems;

            var plan = PlanServing(lineOverride.Keys, null, lineOverride, int.MaxValue, order);
            WritePlan(conn, tx, plan, now);
            tx.Commit();

            ApplyAfterCommit(() =>
            {
                _orders.Add(order);
                _ordersById[order.Id] = order;
                _board.EnqueueOrder(tickets);
                ApplyPlan(plan, at0);
            });

            return new PlaceResult { Order = order.Clone(), Positions = PositionsLocked(order), Outcome = Describe(plan) };
        }
    }

    public ServeOutcome ServeNext(int productId)
    {
        lock (_sync)
        {
            var product = RequireProduct(productId);
            var queue = _board.For(productId);
            if (queue.IsEmpty()) throw new PilaException($"Walang nakapila for {product.Name}. The line is empty.");
            var front = queue.Peek();
            if (product.StockQty < front.Qty)
                throw new PilaException($"{front.TransactionNo} needs {front.Qty} {product.Name} but only {product.StockQty} left. Waiting for restock, and no one behind can skip the line.");

            var plan = PlanServing(new[] { productId }, null, null, 1, null);
            return Commit(plan);
        }
    }

    public (Product Product, ServeOutcome Outcome) Restock(int productId, int addQty)
    {
        if (addQty <= 0 || addQty > 10_000) throw new PilaException("Restock quantity must be between 1 and 10,000.");
        lock (_sync)
        {
            var product = RequireProduct(productId);
            var at = NowSeconds();
            var now = Stamp(at);
            var stock = new Dictionary<int, int> { [productId] = product.StockQty + addQty };
            var plan = PlanServing(new[] { productId }, stock, null, int.MaxValue, null);

            using var conn = _db.Open();
            using var tx = conn.BeginTransaction();
            PilaDb.Exec(conn, tx, "UPDATE products SET stock_qty = stock_qty + $q, updated_at = $t WHERE product_id = $id",
                ("$q", addQty), ("$t", now), ("$id", productId));
            Log(conn, tx, productId, null, addQty, "Restock", now);
            WritePlan(conn, tx, plan, now);
            tx.Commit();

            ApplyAfterCommit(() =>
            {
                product.StockQty += addQty;
                ApplyPlan(plan, at);
            });
            return (product.Clone(), Describe(plan));
        }
    }

    public (Order Order, ServeOutcome Outcome) Cancel(int orderId)
    {
        lock (_sync)
        {
            var order = RequireOrder(orderId);
            if (order.Status != OrderStatus.OnProcess)
                throw new PilaException($"{order.TransactionNo} is already {order.Status}. Only orders On Process can be cancelled.");

            var at = NowSeconds();
            var now = Stamp(at);
            var stock = new Dictionary<int, int>();
            var lines = new Dictionary<int, QueueTicket[]>();
            foreach (var item in order.Items)
            {
                var product = RequireProduct(item.ProductId);
                stock[item.ProductId] = product.StockQty + (item.Served ? item.Qty : 0);
                lines[item.ProductId] = _board.For(item.ProductId).ToArray().Where(t => t.OrderId != orderId).ToArray();
            }
            var plan = PlanServing(lines.Keys, stock, lines, int.MaxValue, null);

            using var conn = _db.Open();
            using var tx = conn.BeginTransaction();
            PilaDb.Exec(conn, tx,
                "UPDATE queue_entries SET cancelled_at = $t, updated_at = $t WHERE order_id = $o AND served_at IS NULL AND cancelled_at IS NULL",
                ("$t", now), ("$o", orderId));
            foreach (var item in order.Items.Where(i => i.Served))
            {
                PilaDb.Exec(conn, tx, "UPDATE products SET stock_qty = stock_qty + $q, updated_at = $t WHERE product_id = $id",
                    ("$q", item.Qty), ("$t", now), ("$id", item.ProductId));
                Log(conn, tx, item.ProductId, orderId, item.Qty, $"Returned ({order.TransactionNo} cancelled)", now);
            }
            int changed = PilaDb.Exec(conn, tx,
                "UPDATE orders SET status = 'Cancelled', cancelled_at = $t, updated_at = $t WHERE order_id = $o AND status = 'On Process'",
                ("$t", now), ("$o", orderId));
            if (changed != 1) throw new PilaException("The order changed while cancelling. Please refresh and try again.");
            WritePlan(conn, tx, plan, now);
            tx.Commit();

            ApplyAfterCommit(() =>
            {
                _board.RemoveOrderEverywhere(orderId);
                foreach (var item in order.Items.Where(i => i.Served)) _products[item.ProductId].StockQty += item.Qty;
                order.Status = OrderStatus.Cancelled;
                order.CancelledAt = at;
                ApplyPlan(plan, at);
            });
            return (order.Clone(), Describe(plan));
        }
    }

    public Order Claim(int orderId)
    {
        lock (_sync)
        {
            var order = RequireOrder(orderId);
            if (order.Status == OrderStatus.Claimed) throw new PilaException($"{order.TransactionNo} was already claimed.");
            if (order.Status != OrderStatus.Done)
                throw new PilaException($"{order.TransactionNo} is {order.Status}. Only Done orders can be claimed.");
            var at = NowSeconds();
            var now = Stamp(at);
            using var conn = _db.Open();
            using var tx = conn.BeginTransaction();
            int changed = PilaDb.Exec(conn, tx,
                "UPDATE orders SET status = 'Claimed', claimed_at = $t, updated_at = $t WHERE order_id = $o AND status = 'Done'",
                ("$t", now), ("$o", orderId));
            if (changed != 1) throw new PilaException("The order changed while claiming. Please refresh and try again.");
            tx.Commit();
            ApplyAfterCommit(() =>
            {
                order.Status = OrderStatus.Claimed;
                order.ClaimedAt = at;
            });
            return order.Clone();
        }
    }

    public Product AddProduct(ProductInput input)
    {
        var problems = new List<string>();
        var name = (input.Name ?? "").Trim();
        if (name.Length < 2 || name.Length > 60) problems.Add("Product name is required (2 to 60 characters).");
        if (input.Price <= 0 || input.Price > 1_000_000) problems.Add("Price must be greater than ₱0.");
        if (input.StockQty < 0 || input.StockQty > 10_000) problems.Add("Opening stock must be between 0 and 10,000.");
        if (input.LowStockLevel < 0 || input.LowStockLevel > 1000) problems.Add("Last-stock level must be between 0 and 1,000.");
        var icon = string.IsNullOrWhiteSpace(input.Icon) ? "package" : input.Icon.Trim();
        if (icon.Length > 40 || icon.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '-'))) problems.Add("Choose a valid icon.");
        lock (_sync)
        {
            if (name.Length >= 2 && _products.Values.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                problems.Add($"\"{name}\" is already on the counter. Restock it instead.");
            if (problems.Count > 0) throw new PilaException(problems.ToArray());

            var now = Stamp(NowSeconds());
            using var conn = _db.Open();
            using var tx = conn.BeginTransaction();
            long id = PilaDb.Scalar<long>(conn, tx,
                """
                INSERT INTO products (name, price, stock_qty, low_stock_level, icon, created_at, updated_at)
                VALUES ($n, $p, $s, $l, $i, $t, $t); SELECT last_insert_rowid();
                """,
                ("$n", name), ("$p", input.Price), ("$s", input.StockQty), ("$l", input.LowStockLevel), ("$i", icon), ("$t", now));
            if (input.StockQty > 0) Log(conn, tx, id, null, input.StockQty, "Opening stock", now);
            tx.Commit();

            var product = new Product { Id = (int)id, Name = name, Price = input.Price, StockQty = input.StockQty, LowStockLevel = input.LowStockLevel, Icon = icon };
            ApplyAfterCommit(() =>
            {
                _products[product.Id] = product;
                _board.For(product.Id);
            });
            return product.Clone();
        }
    }

    public Product[] Products()
    {
        lock (_sync) return _products.Values.OrderBy(p => p.Id).Select(p => p.Clone()).ToArray();
    }

    public Product? FindProduct(int id)
    {
        lock (_sync) return _products.TryGetValue(id, out var p) ? p.Clone() : null;
    }

    public QueueTicket[] Line(int productId)
    {
        lock (_sync) return _board.Has(productId) ? _board.For(productId).ToArray() : Array.Empty<QueueTicket>();
    }

    public QueueTicket? PeekNext(int productId)
    {
        lock (_sync) return _board.Has(productId) ? _board.For(productId).TryPeek() : null;
    }

    public int WaitingCount(int productId)
    {
        lock (_sync) return _board.Has(productId) ? _board.For(productId).Count : 0;
    }

    public int PositionOf(int productId, int orderId)
    {
        lock (_sync) return _board.Has(productId) ? _board.For(productId).PositionOf(orderId) : 0;
    }

    public bool IsFrontBlocked(int productId)
    {
        lock (_sync)
        {
            if (!_board.Has(productId) || !_products.TryGetValue(productId, out var p)) return false;
            var front = _board.For(productId).TryPeek();
            return front != null && p.StockQty < front.Qty;
        }
    }

    public Order[] Orders()
    {
        lock (_sync) return _orders.Select(o => o.Clone()).ToArray();
    }

    public Order? FindOrder(int id)
    {
        lock (_sync) return _ordersById.TryGetValue(id, out var o) ? o.Clone() : null;
    }

    public Order? FindByTransactionNo(string? tn)
    {
        if (string.IsNullOrWhiteSpace(tn)) return null;
        var key = tn.Trim();
        lock (_sync)
        {
            var o = _orders.FirstOrDefault(x => string.Equals(x.TransactionNo, key, StringComparison.OrdinalIgnoreCase));
            return o?.Clone();
        }
    }

    public Order[] Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return Array.Empty<Order>();
        var term = query.Trim();
        if (term.Length > 60) term = term[..60];
        var digits = NormalizeContact(term);
        bool looksLikePhone = digits.Length >= 4 && term.All(c => char.IsDigit(c) || c == ' ' || c == '-' || c == '+');
        lock (_sync)
        {
            return _orders.Where(o =>
                    o.TransactionNo.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || o.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (looksLikePhone && o.ContactNo.Contains(digits)))
                .Reverse().Select(o => o.Clone()).ToArray();
        }
    }

    public LinePosition[] Positions(int orderId)
    {
        lock (_sync) return _ordersById.TryGetValue(orderId, out var o) ? PositionsLocked(o) : Array.Empty<LinePosition>();
    }

    public DashboardStats Stats()
    {
        lock (_sync)
        {
            var today = _clock().Date;
            var live = _orders.Where(o => o.Status != OrderStatus.Cancelled).ToArray();
            var todays = live.Where(o => o.OrderDate.Date == today).ToArray();
            return new DashboardStats
            {
                SalesToday = todays.Sum(o => o.TotalSale),
                OrdersToday = todays.Length,
                TotalSales = live.Sum(o => o.TotalSale),
                OnProcess = _orders.Count(o => o.Status == OrderStatus.OnProcess),
                Done = _orders.Count(o => o.Status == OrderStatus.Done),
                Claimed = _orders.Count(o => o.Status == OrderStatus.Claimed),
                Cancelled = _orders.Count(o => o.Status == OrderStatus.Cancelled),
                LowStock = _products.Values.Count(p => p.State == StockState.LastStock),
                StockOut = _products.Values.Count(p => p.State == StockState.StockOut),
                Waiting = _board.TotalWaiting,
            };
        }
    }

    public StockLogEntry[] StockLog(int take = 30)
    {
        using var conn = _db.Open();
        using var cmd = PilaDb.Command(conn, null,
            "SELECT l.logged_at, p.name, l.change_qty, l.reason FROM stock_log l JOIN products p ON p.product_id = l.product_id ORDER BY l.log_id DESC LIMIT $n",
            ("$n", take));
        using var r = cmd.ExecuteReader();
        var list = new List<StockLogEntry>();
        while (r.Read()) list.Add(new StockLogEntry { When = r.GetString(0), Product = r.GetString(1), Change = r.GetInt32(2), Reason = r.GetString(3) });
        return list.ToArray();
    }

    private Product RequireProduct(int id) =>
        _products.TryGetValue(id, out var p) ? p : throw new PilaException("That product is no longer on the counter.");

    private Order RequireOrder(int id) =>
        _ordersById.TryGetValue(id, out var o) ? o : throw new PilaException("We couldn't find that order. Please check the T.N.");

    private LinePosition[] PositionsLocked(Order order)
    {
        var result = new LinePosition[order.Items.Length];
        for (int k = 0; k < order.Items.Length; k++)
        {
            var item = order.Items[k];
            var queue = _board.For(item.ProductId);
            int pos = item.Served ? 0 : queue.PositionOf(order.Id);
            int stock = _products.TryGetValue(item.ProductId, out var p) ? p.StockQty : 0;
            bool blocked = false;
            if (pos > 0)
            {
                int needed = 0;
                int i = 1;
                foreach (var t in queue.ToArray())
                {
                    needed += t.Qty;
                    if (i++ == pos) break;
                }
                blocked = needed > stock;
            }
            result[k] = new LinePosition
            {
                ProductId = item.ProductId, ProductName = item.ProductName, Qty = item.Qty, Served = item.Served, ServedAt = item.ServedAt,
                Position = pos, InLine = queue.Count, Stock = stock, WaitingForRestock = blocked,
            };
        }
        return result;
    }

    private ServePlan PlanServing(IEnumerable<int> productIds, Dictionary<int, int>? stockOverride,
        Dictionary<int, QueueTicket[]>? lineOverride, int maxPerProduct, Order? pendingOrder)
    {
        var plan = new ServePlan();
        var servedKeys = new HashSet<(int OrderId, int ProductId)>();
        foreach (var productId in productIds.Distinct().OrderBy(x => x))
        {
            int stock = stockOverride != null && stockOverride.TryGetValue(productId, out var s) ? s : _products[productId].StockQty;
            var line = lineOverride != null && lineOverride.TryGetValue(productId, out var l) ? l : _board.For(productId).ToArray();
            int served = 0;
            foreach (var ticket in line)
            {
                if (served >= maxPerProduct || stock < ticket.Qty) break;
                stock -= ticket.Qty;
                served++;
                plan.Served.Add(ticket);
                servedKeys.Add((ticket.OrderId, ticket.ProductId));
            }
            plan.StockAfter[productId] = stock;
        }

        foreach (var ticket in plan.Served)
        {
            if (plan.Completed.ContainsKey(ticket.OrderId)) continue;
            var order = pendingOrder != null && pendingOrder.Id == ticket.OrderId ? pendingOrder : _ordersById[ticket.OrderId];
            if (order.Items.All(i => i.Served || servedKeys.Contains((order.Id, i.ProductId))))
                plan.Completed[order.Id] = order;
        }
        return plan;
    }

    private void WritePlan(SqliteConnection conn, SqliteTransaction tx, ServePlan plan, string now)
    {
        foreach (var t in plan.Served)
        {
            int a = PilaDb.Exec(conn, tx,
                "UPDATE queue_entries SET served_at = $t, updated_at = $t WHERE entry_id = $e AND served_at IS NULL AND cancelled_at IS NULL",
                ("$t", now), ("$e", t.EntryId));
            int b = PilaDb.Exec(conn, tx,
                "UPDATE order_items SET served = 1, served_at = $t, updated_at = $t WHERE order_id = $o AND product_id = $p AND served = 0",
                ("$t", now), ("$o", t.OrderId), ("$p", t.ProductId));
            int c = PilaDb.Exec(conn, tx,
                "UPDATE products SET stock_qty = stock_qty - $q, updated_at = $t WHERE product_id = $p AND stock_qty >= $q",
                ("$q", t.Qty), ("$t", now), ("$p", t.ProductId));
            if (a != 1 || b != 1 || c != 1) throw new PilaException("The line changed while serving. Please refresh and try again.");
            Log(conn, tx, t.ProductId, t.OrderId, -t.Qty, $"Served ({t.TransactionNo})", now);
        }
        foreach (var order in plan.Completed.Values)
        {
            int d = PilaDb.Exec(conn, tx,
                "UPDATE orders SET status = 'Done', done_at = $t, updated_at = $t WHERE order_id = $o AND status = 'On Process'",
                ("$t", now), ("$o", order.Id));
            if (d != 1) throw new PilaException("The order changed while serving. Please refresh and try again.");
        }
    }

    private void ApplyPlan(ServePlan plan, DateTime at)
    {
        foreach (var t in plan.Served)
        {
            var dequeued = _board.For(t.ProductId).Dequeue();
            if (dequeued.EntryId != t.EntryId) throw new InvalidOperationException("Queue order drifted from the serving plan.");
            var order = _ordersById[t.OrderId];
            var item = order.Items.First(i => i.ProductId == t.ProductId);
            item.Served = true;
            item.ServedAt = at;
        }
        foreach (var (productId, stock) in plan.StockAfter) _products[productId].StockQty = stock;
        foreach (var order in plan.Completed.Values)
        {
            var live = _ordersById[order.Id];
            live.Status = OrderStatus.Done;
            live.DoneAt = at;
        }
    }

    private ServeOutcome Commit(ServePlan plan)
    {
        var at = NowSeconds();
        var now = Stamp(at);
        using (var conn = _db.Open())
        using (var tx = conn.BeginTransaction())
        {
            WritePlan(conn, tx, plan, now);
            tx.Commit();
        }
        ApplyAfterCommit(() => ApplyPlan(plan, at));
        return Describe(plan);
    }

    private void ApplyAfterCommit(Action apply)
    {
        try { apply(); }
        catch
        {
            Load();
            throw;
        }
    }

    private ServeOutcome Describe(ServePlan plan) => new()
    {
        Served = plan.Served.Select(t => new ServedTicket { TransactionNo = t.TransactionNo, ProductName = _products[t.ProductId].Name, Qty = t.Qty }).ToArray(),
        Completed = plan.Completed.Values.Select(o => o.TransactionNo).ToArray(),
    };

    private static void Log(SqliteConnection conn, SqliteTransaction tx, long productId, long? orderId, int change, string reason, string now) =>
        PilaDb.Exec(conn, tx,
            "INSERT INTO stock_log (product_id, order_id, change_qty, reason, logged_at, created_at, updated_at) VALUES ($p, $o, $q, $r, $t, $t, $t)",
            ("$p", productId), ("$o", orderId), ("$q", change), ("$r", reason), ("$t", now));
}

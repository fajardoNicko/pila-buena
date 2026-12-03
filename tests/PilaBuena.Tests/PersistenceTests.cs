using PilaBuena.Data;
using PilaBuena.Domain;
using PilaBuena.Services;

namespace PilaBuena.Tests;

public sealed class PersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pila-tests-" + Guid.NewGuid().ToString("N"));
    private readonly PilaDb _db;
    private DateTime _now = new(2026, 12, 3, 9, 0, 0);

    public PersistenceTests()
    {
        _db = new PilaDb(Path.Combine(_dir, "pila_buena.db"));
        _db.EnsureCreated("admin", "secret-pass");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private PilaService NewService() => new(_db, () => _now);

    private static int Id(PilaService s, string name) => s.Products().Single(p => p.Name == name).Id;
    private static int Stock(PilaService s, string name) => s.Products().Single(p => p.Name == name).StockQty;
    private static string[] Line(PilaService s, string name) => s.Line(Id(s, name)).Select(t => t.TransactionNo).ToArray();

    private Order Place(PilaService s, string customer, params (string Product, int Qty)[] lines)
    {
        _now = _now.AddMinutes(1);
        return s.PlaceOrder(new OrderRequest
        {
            CustomerName = customer, ContactNo = "0917 555 " + (1000 + customer.Length).ToString(), Address = "12 Mabini St., Malolos, Bulacan",
            Lines = lines.Select(l => new OrderLineInput { ProductId = Id(s, l.Product), Qty = l.Qty }).ToArray(),
        }).Order;
    }

    private long Count(string sql)
    {
        using var conn = _db.Open();
        return PilaDb.Scalar<long>(conn, null, sql);
    }

    [Fact]
    public void Seed_creates_eight_products_with_small_stock_and_empty_lines()
    {
        var s = NewService();
        var products = s.Products();
        Assert.Equal(8, products.Length);
        Assert.Equal(new[] { "Spaghetti", "Christmas Ham", "Queso de Bola", "Fruit Salad", "Leche Flan", "Lechon Belly", "Embutido", "Bibingka" },
            products.Select(p => p.Name).ToArray());
        Assert.Equal(850m, products[1].Price);
        Assert.All(products, p => Assert.InRange(p.StockQty, 3, 10));
        Assert.All(products, p => Assert.Equal(0, s.WaitingCount(p.Id)));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM admins"));
    }

    [Fact]
    public void Saving_an_order_generates_tn_computes_total_and_serves_when_stock_allows()
    {
        var s = NewService();
        var o = Place(s, "Maria Clara", ("Spaghetti", 2), ("Queso de Bola", 1));
        Assert.Equal("TN-261203-0001", o.TransactionNo);
        Assert.Equal(2 * 120m + 400m, o.TotalSale);
        Assert.Equal(OrderStatus.Done, o.Status);
        Assert.Equal(2, o.ServedCount);
        Assert.Equal(6, Stock(s, "Spaghetti"));
        Assert.Equal(4, Stock(s, "Queso de Bola"));
        Assert.Empty(Line(s, "Spaghetti"));
        Assert.Equal("TN-261203-0002", Place(s, "Jose Rizal", ("Bibingka", 1)).TransactionNo);
        Assert.Equal(3, Count("SELECT COUNT(*) FROM queue_entries WHERE served_at IS NOT NULL"));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM stock_log WHERE reason = 'Served (TN-261203-0001)' AND change_qty = -2"));
    }

    [Fact]
    public void Duplicate_rows_are_merged_and_client_prices_are_ignored()
    {
        var s = NewService();
        var o = Place(s, "Maria Clara", ("Embutido", 1), ("Embutido", 2));
        Assert.Single(o.Items);
        Assert.Equal(3, o.Items[0].Qty);
        Assert.Equal(750m, o.TotalSale);
    }

    [Fact]
    public void Strict_fifo_front_waits_at_stock_out_and_nobody_behind_jumps_the_line()
    {
        var s = NewService();
        var a = Place(s, "Ana", ("Christmas Ham", 3));
        var b = Place(s, "Ben", ("Christmas Ham", 2));
        var c = Place(s, "Carlo", ("Christmas Ham", 1));

        Assert.Equal(OrderStatus.Done, s.FindOrder(a.Id)!.Status);
        Assert.Equal(1, Stock(s, "Christmas Ham"));
        Assert.Equal(new[] { b.TransactionNo, c.TransactionNo }, Line(s, "Christmas Ham"));
        Assert.Equal(OrderStatus.OnProcess, s.FindOrder(c.Id)!.Status);
        Assert.True(s.IsFrontBlocked(Id(s, "Christmas Ham")));
        Assert.Equal(2, s.PositionOf(Id(s, "Christmas Ham"), c.Id));

        var ex = Assert.Throws<PilaException>(() => s.ServeNext(Id(s, "Christmas Ham")));
        Assert.Contains("Waiting for restock", ex.Message);
        Assert.Equal(1, Stock(s, "Christmas Ham"));
        Assert.Equal(2, s.WaitingCount(Id(s, "Christmas Ham")));
    }

    [Fact]
    public void Stock_depletes_to_zero_and_later_orders_wait_instead_of_being_refused()
    {
        var s = NewService();
        var first = Place(s, "Ana", ("Lechon Belly", 2));
        var second = Place(s, "Ben", ("Lechon Belly", 1));
        Assert.Equal(0, Stock(s, "Lechon Belly"));
        Assert.Equal(StockState.StockOut, s.FindProduct(Id(s, "Lechon Belly"))!.State);
        Assert.Equal(OrderStatus.Done, s.FindOrder(first.Id)!.Status);
        Assert.Equal(OrderStatus.Done, s.FindOrder(second.Id)!.Status);

        var third = Place(s, "Carlo", ("Lechon Belly", 1));
        Assert.Equal(OrderStatus.OnProcess, third.Status);
        Assert.Equal(new[] { third.TransactionNo }, Line(s, "Lechon Belly"));
        var pos = s.Positions(third.Id).Single();
        Assert.Equal(1, pos.Position);
        Assert.True(pos.WaitingForRestock);
        Assert.Equal(0, Count("SELECT COUNT(*) FROM products WHERE stock_qty < 0"));
    }

    [Fact]
    public void Restock_auto_serves_waiting_orders_in_fifo_until_stock_runs_out_again()
    {
        var s = NewService();
        Place(s, "Ana", ("Christmas Ham", 4));
        var b = Place(s, "Ben", ("Christmas Ham", 2));
        var c = Place(s, "Carlo", ("Christmas Ham", 1));
        var d = Place(s, "Dina", ("Christmas Ham", 3));
        Assert.Equal(0, Stock(s, "Christmas Ham"));

        var (product, outcome) = s.Restock(Id(s, "Christmas Ham"), 4);
        Assert.Equal(new[] { b.TransactionNo, c.TransactionNo }, outcome.Served.Select(x => x.TransactionNo).ToArray());
        Assert.Equal(1, product.StockQty);
        Assert.Equal(new[] { d.TransactionNo }, Line(s, "Christmas Ham"));
        Assert.Equal(OrderStatus.Done, s.FindOrder(b.Id)!.Status);
        Assert.Equal(OrderStatus.Done, s.FindOrder(c.Id)!.Status);
        Assert.Equal(OrderStatus.OnProcess, s.FindOrder(d.Id)!.Status);

        s.Restock(Id(s, "Christmas Ham"), 2);
        Assert.Equal(0, Stock(s, "Christmas Ham"));
        Assert.Empty(Line(s, "Christmas Ham"));
        Assert.Equal(OrderStatus.Done, s.FindOrder(d.Id)!.Status);
        Assert.Equal(2, Count("SELECT COUNT(*) FROM stock_log WHERE reason = 'Restock'"));
        Assert.Throws<PilaException>(() => s.Restock(Id(s, "Christmas Ham"), 0));
    }

    [Fact]
    public void Independent_queues_a_blocked_product_does_not_hold_other_lines()
    {
        var s = NewService();
        Place(s, "Ana", ("Lechon Belly", 3));
        var b = Place(s, "Ben", ("Lechon Belly", 1));
        var c = Place(s, "Carlo", ("Spaghetti", 1));
        Assert.Equal(new[] { b.TransactionNo }, Line(s, "Lechon Belly"));
        Assert.Empty(Line(s, "Spaghetti"));
        Assert.Equal(OrderStatus.Done, s.FindOrder(c.Id)!.Status);
        Assert.Equal(7, Stock(s, "Spaghetti"));
    }

    [Fact]
    public void Order_in_several_queues_is_done_only_after_every_item_is_served()
    {
        var s = NewService();
        Place(s, "Ana", ("Christmas Ham", 4), ("Lechon Belly", 3));
        var o = Place(s, "Ben", ("Spaghetti", 1), ("Christmas Ham", 1), ("Lechon Belly", 1));

        var live = s.FindOrder(o.Id)!;
        Assert.Equal(OrderStatus.OnProcess, live.Status);
        Assert.Equal(1, live.ServedCount);
        Assert.Equal(1, s.PositionOf(Id(s, "Christmas Ham"), o.Id));
        Assert.Equal(1, s.PositionOf(Id(s, "Lechon Belly"), o.Id));
        Assert.Equal(0, s.PositionOf(Id(s, "Spaghetti"), o.Id));

        s.Restock(Id(s, "Christmas Ham"), 1);
        live = s.FindOrder(o.Id)!;
        Assert.Equal(OrderStatus.OnProcess, live.Status);
        Assert.Equal(2, live.ServedCount);
        Assert.Null(live.DoneAt);

        _now = _now.AddMinutes(5);
        s.Restock(Id(s, "Lechon Belly"), 1);
        live = s.FindOrder(o.Id)!;
        Assert.Equal(OrderStatus.Done, live.Status);
        Assert.Equal(3, live.ServedCount);
        Assert.Equal(_now, live.DoneAt);
    }

    [Fact]
    public void Cancelling_removes_the_order_from_every_queue_and_returns_served_stock()
    {
        var s = NewService();
        Place(s, "Ana", ("Christmas Ham", 4));
        var x = Place(s, "Ben", ("Christmas Ham", 1), ("Lechon Belly", 1), ("Leche Flan", 2));
        var y = Place(s, "Carlo", ("Christmas Ham", 1));
        Assert.Equal(2, Stock(s, "Lechon Belly"));
        Assert.Equal(4, Stock(s, "Leche Flan"));

        var (cancelled, _) = s.Cancel(x.Id);
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        Assert.Equal(new[] { y.TransactionNo }, Line(s, "Christmas Ham"));
        Assert.Equal(1, s.PositionOf(Id(s, "Christmas Ham"), y.Id));
        Assert.Equal(3, Stock(s, "Lechon Belly"));
        Assert.Equal(6, Stock(s, "Leche Flan"));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM queue_entries WHERE cancelled_at IS NOT NULL"));
        Assert.Equal(2, Count("SELECT COUNT(*) FROM stock_log WHERE reason LIKE 'Returned%'"));

        var again = Assert.Throws<PilaException>(() => s.Cancel(x.Id));
        Assert.Contains("Only orders On Process", again.Message);

        var restarted = NewService();
        Assert.Equal(new[] { y.TransactionNo }, Line(restarted, "Christmas Ham"));
        Assert.Equal(OrderStatus.Cancelled, restarted.FindOrder(x.Id)!.Status);
    }

    [Fact]
    public void Cancelling_a_blocked_front_order_lets_the_next_in_line_be_served()
    {
        var s = NewService();
        Place(s, "Ana", ("Christmas Ham", 3));
        var big = Place(s, "Ben", ("Christmas Ham", 2));
        var small = Place(s, "Carlo", ("Christmas Ham", 1));
        Assert.Equal(new[] { big.TransactionNo, small.TransactionNo }, Line(s, "Christmas Ham"));

        var (_, outcome) = s.Cancel(big.Id);
        Assert.Equal(new[] { small.TransactionNo }, outcome.Served.Select(t => t.TransactionNo).ToArray());
        Assert.Equal(new[] { small.TransactionNo }, outcome.Completed);
        Assert.Empty(Line(s, "Christmas Ham"));
        Assert.Equal(0, Stock(s, "Christmas Ham"));
    }

    [Fact]
    public void Claim_moves_done_orders_to_claimed_only()
    {
        var s = NewService();
        var done = Place(s, "Ana", ("Bibingka", 1));
        Place(s, "Ben", ("Lechon Belly", 3));
        var waiting = Place(s, "Carlo", ("Lechon Belly", 1));

        Assert.Throws<PilaException>(() => s.Claim(waiting.Id));
        var claimed = s.Claim(done.Id);
        Assert.Equal(OrderStatus.Claimed, claimed.Status);
        Assert.NotNull(claimed.ClaimedAt);
        Assert.Throws<PilaException>(() => s.Claim(done.Id));
        Assert.Throws<PilaException>(() => s.Cancel(done.Id));
        Assert.Equal(OrderStatus.Claimed, NewService().FindOrder(done.Id)!.Status);
    }

    [Fact]
    public void Restart_rebuilds_every_product_queue_in_identical_order()
    {
        var s = NewService();
        Place(s, "Ana", ("Christmas Ham", 4), ("Lechon Belly", 3), ("Queso de Bola", 5));
        Place(s, "Ben", ("Christmas Ham", 2), ("Queso de Bola", 1));
        Place(s, "Carlo", ("Lechon Belly", 1), ("Christmas Ham", 1));
        var d = Place(s, "Dina", ("Queso de Bola", 2), ("Lechon Belly", 2), ("Christmas Ham", 1));
        Place(s, "Eli", ("Christmas Ham", 1));
        s.Cancel(d.Id);

        var before = s.Products().ToDictionary(p => p.Id, p => s.Line(p.Id).Select(t => (t.EntryId, t.OrderId, t.Qty, t.TransactionNo)).ToArray());
        var stockBefore = s.Products().Select(p => p.StockQty).ToArray();

        var restarted = NewService();
        foreach (var p in restarted.Products())
            Assert.Equal(before[p.Id], restarted.Line(p.Id).Select(t => (t.EntryId, t.OrderId, t.Qty, t.TransactionNo)).ToArray());
        Assert.Equal(stockBefore, restarted.Products().Select(p => p.StockQty).ToArray());
        Assert.Equal(3, restarted.WaitingCount(Id(restarted, "Christmas Ham")));
        Assert.Equal(s.Orders().Select(o => (o.TransactionNo, o.Status, o.ServedCount)).ToArray(),
            restarted.Orders().Select(o => (o.TransactionNo, o.Status, o.ServedCount)).ToArray());

        restarted.Restock(Id(restarted, "Christmas Ham"), 10);
        Assert.Empty(Line(restarted, "Christmas Ham"));
        Assert.Equal(6, Stock(restarted, "Christmas Ham"));
    }

    [Fact]
    public void Serve_next_on_an_empty_line_explains_itself()
    {
        var s = NewService();
        var ex = Assert.Throws<PilaException>(() => s.ServeNext(Id(s, "Spaghetti")));
        Assert.Contains("Walang nakapila", ex.Message);
    }

    [Fact]
    public void Invalid_orders_are_rejected_without_touching_queues_or_stock()
    {
        var s = NewService();
        var ex = Assert.Throws<PilaException>(() => s.PlaceOrder(new OrderRequest { CustomerName = "A", ContactNo = "12", Address = "x" }));
        Assert.Equal(4, ex.Problems.Length);
        Assert.Throws<PilaException>(() => s.PlaceOrder(new OrderRequest
        {
            CustomerName = "Ana", ContactNo = "09171234567", Address = "Malolos, Bulacan",
            Lines = new[] { new OrderLineInput { ProductId = Id(s, "Spaghetti"), Qty = 0 } },
        }));
        Assert.Throws<PilaException>(() => s.PlaceOrder(new OrderRequest
        {
            CustomerName = "Ana", ContactNo = "09171234567", Address = "Malolos, Bulacan",
            Lines = new[] { new OrderLineInput { ProductId = 999, Qty = 1 } },
        }));
        Assert.Equal(0, Count("SELECT COUNT(*) FROM orders"));
        Assert.Equal(8, Stock(s, "Spaghetti"));
    }

    [Fact]
    public void Transaction_numbers_restart_each_day_and_search_finds_tn_name_and_contact()
    {
        var s = NewService();
        var a = Place(s, "Maria Clara", ("Bibingka", 1));
        _now = new DateTime(2026, 12, 4, 8, 0, 0);
        var b = Place(s, "Jose Rizal", ("Bibingka", 1));
        Assert.Equal("TN-261203-0001", a.TransactionNo);
        Assert.Equal("TN-261204-0001", b.TransactionNo);

        Assert.Equal(new[] { a.TransactionNo }, s.Search("261203").Select(o => o.TransactionNo).ToArray());
        Assert.Equal(new[] { b.TransactionNo }, s.Search("rizal").Select(o => o.TransactionNo).ToArray());
        Assert.Equal(2, s.Search("0917-555").Length);
        Assert.Empty(s.Search("zzz"));
        Assert.Equal(b.Id, s.FindByTransactionNo("tn-261204-0001")!.Id);
    }

    [Fact]
    public void Add_product_creates_a_new_empty_line_and_stats_count_sales_at_save()
    {
        var s = NewService();
        var p = s.AddProduct(new ProductInput { Name = "Buko Pandan", Price = 160, StockQty = 2, LowStockLevel = 1, Icon = "cup-soda" });
        Assert.Equal(0, s.WaitingCount(p.Id));
        Assert.Throws<PilaException>(() => s.AddProduct(new ProductInput { Name = "buko pandan", Price = 1, StockQty = 1 }));

        Place(s, "Ana", ("Buko Pandan", 2));
        var cancelled = Place(s, "Ben", ("Buko Pandan", 1));
        Place(s, "Carlo", ("Buko Pandan", 1));
        s.Cancel(cancelled.Id);
        var stats = s.Stats();
        Assert.Equal(480m, stats.SalesToday);
        Assert.Equal(1, stats.OnProcess);
        Assert.Equal(1, stats.Cancelled);
        Assert.Equal(1, stats.StockOut);
        Assert.Equal(1, stats.Waiting);
        Assert.Equal(1, NewService().WaitingCount(p.Id));
    }
}

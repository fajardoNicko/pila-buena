namespace PilaBuena.Domain;

public enum StockState { Available, LastStock, StockOut }

public static class OrderStatus
{
    public const string OnProcess = "On Process";
    public const string Done = "Done";
    public const string Claimed = "Claimed";
    public const string Cancelled = "Cancelled";

    public static readonly string[] All = { OnProcess, Done, Claimed, Cancelled };
}

public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int StockQty { get; set; }
    public int LowStockLevel { get; set; } = 3;
    public string Icon { get; set; } = "package";

    public StockState State =>
        StockQty <= 0 ? StockState.StockOut
        : StockQty <= LowStockLevel ? StockState.LastStock
        : StockState.Available;

    public Product Clone() => (Product)MemberwiseClone();
}

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string ContactNo { get; set; } = "";
    public string Address { get; set; } = "";
}

public sealed class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public int Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public bool Served { get; set; }
    public DateTime? ServedAt { get; set; }
    public decimal LineTotal => UnitPrice * Qty;

    public OrderItem Clone() => (OrderItem)MemberwiseClone();
}

public sealed class Order
{
    public int Id { get; set; }
    public string TransactionNo { get; set; } = "";
    public int CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public string ContactNo { get; set; } = "";
    public string Address { get; set; } = "";
    public decimal TotalSale { get; set; }
    public string Status { get; set; } = OrderStatus.OnProcess;
    public DateTime OrderDate { get; set; }
    public DateTime? DoneAt { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public OrderItem[] Items { get; set; } = Array.Empty<OrderItem>();

    public int ServedCount
    {
        get { int n = 0; foreach (var i in Items) if (i.Served) n++; return n; }
    }

    public bool AllServed => Items.Length > 0 && ServedCount == Items.Length;
    public bool IsOpen => Status == OrderStatus.OnProcess;

    public Order Clone()
    {
        var copy = (Order)MemberwiseClone();
        copy.Items = Items.Select(i => i.Clone()).ToArray();
        return copy;
    }
}

public sealed class QueueTicket
{
    public long EntryId { get; init; }
    public int ProductId { get; init; }
    public int OrderId { get; init; }
    public string TransactionNo { get; init; } = "";
    public int Qty { get; init; }
    public DateTime QueuedAt { get; init; }
}

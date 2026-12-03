using System.Globalization;
using PilaBuena.Domain;

namespace PilaBuena.Infrastructure;

public static class Fmt
{
    private static readonly CultureInfo Ph = CultureInfo.GetCultureInfo("en-PH");
    public static string Peso(decimal v) => "₱" + v.ToString("#,##0.00", Ph);
    public static string PesoShort(decimal v) => "₱" + v.ToString(v % 1 == 0 ? "#,##0" : "#,##0.00", Ph);
    public static string Date(DateTime d) => d.ToString("MMM d, yyyy · h:mm tt", Ph);
    public static string Time(DateTime d) => d.ToString("h:mm tt", Ph);

    public static string Contact(string digits) =>
        digits.Length == 11 ? $"{digits[..4]} {digits[4..7]} {digits[7..]}" : digits;

    public static string StockText(Product p) => p.State switch
    {
        StockState.StockOut => "Stock out",
        StockState.LastStock => $"Last stock · {p.StockQty} left",
        _ => $"{p.StockQty} in stock",
    };

    public static string StockBadge(Product p) => p.State switch
    {
        StockState.StockOut => "badge badge-out",
        StockState.LastStock => "badge badge-low",
        _ => "badge badge-ok",
    };

    public static string StatusBadge(string status) => status switch
    {
        OrderStatus.Done => "badge badge-done",
        OrderStatus.Claimed => "badge badge-claimed",
        OrderStatus.Cancelled => "badge badge-cancelled",
        _ => "badge badge-process",
    };

    private static readonly string[] Paints = { "paint-red", "paint-cobalt", "paint-yellow", "paint-green" };
    public static string Paint(int id) => Paints[((id % Paints.Length) + Paints.Length - 1) % Paints.Length];

    public static string Short(string transactionNo) => transactionNo.Length > 4 ? transactionNo[^4..] : transactionNo;

    public static string Ordinal(int n) => "#" + n.ToString(CultureInfo.InvariantCulture);
}

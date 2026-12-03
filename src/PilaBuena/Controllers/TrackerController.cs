using PilaBuena.Domain;
using PilaBuena.Services;
using Microsoft.AspNetCore.Mvc;

namespace PilaBuena.Controllers;

public sealed class TrackerModel
{
    public required Order[] OnProcess { get; init; }
    public required Order[] Done { get; init; }
    public int Cancelled { get; init; }
    public string? Query { get; init; }
    public Order[]? Results { get; init; }
}

public sealed class TrackModel
{
    public string? Tn { get; init; }
    public Order? Order { get; init; }
    public LinePosition[] Positions { get; init; } = Array.Empty<LinePosition>();
}

[Route("")]
public sealed class TrackerController : Controller
{
    private readonly PilaService _pila;
    public TrackerController(PilaService pila) => _pila = pila;

    [HttpGet("tracker")]
    public IActionResult Index(string? q)
    {
        var orders = _pila.Orders();
        var onProcess = orders.Where(o => o.Status == OrderStatus.OnProcess).OrderBy(o => o.OrderDate).ThenBy(o => o.Id).ToArray();
        var done = orders.Where(o => o.Status == OrderStatus.Done || o.Status == OrderStatus.Claimed)
            .OrderBy(o => o.DoneAt ?? o.OrderDate).ThenBy(o => o.Id).ToArray();
        Order[]? results = null;
        if (!string.IsNullOrWhiteSpace(q))
        {
            q = q.Trim();
            if (q.Length > 60) q = q[..60];
            results = _pila.Search(q);
        }
        return View(new TrackerModel
        {
            OnProcess = onProcess, Done = done, Cancelled = orders.Count(o => o.Status == OrderStatus.Cancelled), Query = q, Results = results,
        });
    }

    [HttpGet("track")]
    public IActionResult Track(string? tn)
    {
        if (string.IsNullOrWhiteSpace(tn)) return View(new TrackModel());
        var order = _pila.FindByTransactionNo(tn);
        if (order == null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View(new TrackModel { Tn = tn.Trim() });
        }
        return View(new TrackModel { Tn = order.TransactionNo, Order = order, Positions = _pila.Positions(order.Id) });
    }

    [HttpGet("tracker/{tn}/slip")]
    public IActionResult Slip(string tn)
    {
        var order = _pila.FindByTransactionNo(tn);
        if (order == null) return NotFound();
        if (order.Status != OrderStatus.Done && order.Status != OrderStatus.Claimed)
        {
            TempData["Error"] = $"{order.TransactionNo} is {order.Status}. The claim slip is ready once every item is served.";
            return Redirect($"/track?tn={order.TransactionNo}");
        }
        return View(order);
    }

    [HttpPost("tracker/{id:int}/claim")]
    public IActionResult Claim(int id, string? returnUrl)
    {
        try
        {
            var o = _pila.Claim(id);
            TempData["Success"] = $"{o.TransactionNo} claimed by {o.CustomerName}. Maligayang Pasko!";
        }
        catch (PilaException ex) { TempData["Error"] = ex.Message; }
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/tracker");
    }

    [HttpPost("tracker/{id:int}/cancel")]
    public IActionResult Cancel(int id, string? returnUrl)
    {
        try
        {
            var (o, outcome) = _pila.Cancel(id);
            var served = outcome.Served.Length == 0 ? "" : $" Next in line served: {string.Join(", ", outcome.Served.Select(s => $"{s.TransactionNo} ({s.ProductName})"))}.";
            TempData["Success"] = $"{o.TransactionNo} was cancelled and removed from every line.{served}";
        }
        catch (PilaException ex) { TempData["Error"] = ex.Message; }
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/tracker");
    }
}

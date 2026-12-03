using PilaBuena.Domain;
using PilaBuena.Services;
using Microsoft.AspNetCore.Mvc;

namespace PilaBuena.Controllers;

public sealed class TicketView
{
    public required QueueTicket Ticket { get; init; }
    public int Position { get; init; }
    public string Customer { get; init; } = "";
}

public sealed class QueueCard
{
    public required Product Product { get; init; }
    public required TicketView[] Tickets { get; init; }
    public bool Blocked { get; init; }
    public bool Peeked { get; init; }
    public int Waiting => Tickets.Length;
}

public sealed class QueuesModel
{
    public required QueueCard[] Cards { get; init; }
    public int TotalWaiting => Cards.Sum(c => c.Waiting);
    public int BlockedLines => Cards.Count(c => c.Blocked);
    public int StockOuts => Cards.Count(c => c.Product.State == StockState.StockOut);
}

[Route("queues")]
public sealed class QueuesController : Controller
{
    private readonly PilaService _pila;
    public QueuesController(PilaService pila) => _pila = pila;

    [HttpGet("")]
    public IActionResult Index(int? peek)
    {
        var cards = _pila.Products().Select(p =>
        {
            var line = _pila.Line(p.Id);
            var tickets = new TicketView[line.Length];
            for (int i = 0; i < line.Length; i++)
                tickets[i] = new TicketView { Ticket = line[i], Position = i + 1, Customer = _pila.FindOrder(line[i].OrderId)?.CustomerName ?? "" };
            return new QueueCard { Product = p, Tickets = tickets, Blocked = _pila.IsFrontBlocked(p.Id), Peeked = peek == p.Id };
        }).ToArray();
        if (peek.HasValue && cards.All(c => c.Product.Id != peek.Value)) return NotFound();
        return View(new QueuesModel { Cards = cards });
    }

    [HttpGet("{id:int}/peek")]
    public IActionResult Peek(int id)
    {
        var product = _pila.FindProduct(id);
        if (product == null) return NotFound();
        var next = _pila.PeekNext(id);
        TempData["Info"] = next == null
            ? $"Peek · {product.Name}: walang nakapila. The line is empty."
            : $"Peek · next for {product.Name}: {next.TransactionNo} ({_pila.FindOrder(next.OrderId)?.CustomerName}) needs {next.Qty}. {_pila.WaitingCount(id)} waiting, {product.StockQty} in stock.";
        return Redirect($"/queues?peek={id}#q-{id}");
    }

    [HttpPost("{id:int}/serve")]
    public IActionResult Serve(int id)
    {
        if (_pila.FindProduct(id) == null) return NotFound();
        try
        {
            var outcome = _pila.ServeNext(id);
            var t = outcome.Served[0];
            var done = outcome.Completed.Length > 0 ? $" {t.TransactionNo} is now complete and moved to Done." : "";
            TempData["Success"] = $"Served {t.Qty} {t.ProductName} to {t.TransactionNo}.{done}";
        }
        catch (PilaException ex) { TempData["Error"] = ex.Message; }
        return Redirect($"/queues#q-{id}");
    }
}

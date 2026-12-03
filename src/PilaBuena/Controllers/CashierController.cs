using PilaBuena.Domain;
using PilaBuena.Services;
using Microsoft.AspNetCore.Mvc;

namespace PilaBuena.Controllers;

public sealed class CashierForm
{
    public string CustomerName { get; set; } = "";
    public string ContactNo { get; set; } = "";
    public string Address { get; set; } = "";
    public List<OrderLineInput> Lines { get; set; } = new();
}

public sealed class PeekRow
{
    public required Product Product { get; init; }
    public QueueTicket? Next { get; init; }
    public string? NextCustomer { get; init; }
    public int Waiting { get; init; }
    public bool Blocked { get; init; }
}

public sealed class CashierModel
{
    public required CashierForm Form { get; init; }
    public required Product[] Products { get; init; }
    public required PeekRow[] Peek { get; init; }
    public string[] Errors { get; init; } = Array.Empty<string>();
}

public sealed class SavedModel
{
    public required Order Order { get; init; }
    public required LinePosition[] Positions { get; init; }
    public bool JustSaved { get; init; }
}

[Route("")]
public sealed class CashierController : Controller
{
    public const int DefaultRows = 3;
    private readonly PilaService _pila;
    public CashierController(PilaService pila) => _pila = pila;

    [HttpGet("")]
    public IActionResult Index() => View(Build(new CashierForm()));

    [HttpPost("cashier/orders")]
    public IActionResult Save(CashierForm form)
    {
        form.Lines ??= new();
        try
        {
            var result = _pila.PlaceOrder(new OrderRequest
            {
                CustomerName = form.CustomerName ?? "", ContactNo = form.ContactNo ?? "", Address = form.Address ?? "",
                Lines = form.Lines.Where(l => l != null).ToArray(),
            });
            TempData["Saved"] = result.Order.TransactionNo;
            return RedirectToAction(nameof(Saved), new { tn = result.Order.TransactionNo });
        }
        catch (PilaException ex)
        {
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return View("Index", Build(form, ex.Problems));
        }
    }

    [HttpGet("cashier/saved/{tn}")]
    public IActionResult Saved(string tn)
    {
        var order = _pila.FindByTransactionNo(tn);
        if (order == null) return NotFound();
        return View(new SavedModel
        {
            Order = order,
            Positions = _pila.Positions(order.Id),
            JustSaved = TempData["Saved"] as string == order.TransactionNo,
        });
    }

    private CashierModel Build(CashierForm form, params string[] errors)
    {
        var products = _pila.Products();
        while (form.Lines.Count < DefaultRows) form.Lines.Add(new OrderLineInput());
        var peek = products.Select(p =>
        {
            var next = _pila.PeekNext(p.Id);
            return new PeekRow
            {
                Product = p, Next = next, Waiting = _pila.WaitingCount(p.Id), Blocked = _pila.IsFrontBlocked(p.Id),
                NextCustomer = next == null ? null : _pila.FindOrder(next.OrderId)?.CustomerName,
            };
        }).ToArray();
        return new CashierModel { Form = form, Products = products, Peek = peek, Errors = errors };
    }
}

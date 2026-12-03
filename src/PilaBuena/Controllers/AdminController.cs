using System.Security.Claims;
using PilaBuena.Domain;
using PilaBuena.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace PilaBuena.Controllers;

public sealed class InventoryRow
{
    public required Product Product { get; init; }
    public int Waiting { get; init; }
    public bool Blocked { get; init; }
    public int UnitsSold { get; init; }
}

public sealed class AdminDashboardModel
{
    public required DashboardStats Stats { get; init; }
    public required InventoryRow[] Inventory { get; init; }
    public required StockLogEntry[] Log { get; init; }
    public required Order[] Recent { get; init; }
}

public sealed class AdminOrdersModel
{
    public required Order[] Orders { get; init; }
    public string Status { get; init; } = "all";
    public string? Query { get; init; }
    public required Dictionary<string, int> Counts { get; init; }
}

public sealed class ProductFormModel
{
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int StockQty { get; set; }
    public int LowStockLevel { get; set; } = 3;
    public string Icon { get; set; } = "package";
    public string[] Errors { get; set; } = Array.Empty<string>();
}

[Authorize(Roles = "Admin")]
[Route("admin")]
public sealed class AdminController : Controller
{
    public static readonly string[] Icons = { "package", "utensils", "ham", "beef", "drumstick", "fish", "cake-slice", "cookie", "cherry", "apple", "grape", "citrus", "circle-dot", "sandwich", "salad", "soup", "cup-soda", "wine", "egg", "croissant" };
    private readonly PilaService _pila;
    public AdminController(PilaService pila) => _pila = pila;

    [AllowAnonymous, HttpGet("login")]
    public IActionResult Login(string? returnUrl) => View(model: returnUrl);

    [AllowAnonymous, HttpPost("login")]
    public async Task<IActionResult> Login(string username, string password, string? returnUrl, [FromServices] AdminAuth auth)
    {
        if (!auth.Verify(username, password))
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            ViewData["Error"] = "Mali ang username o password. Please try again.";
            ViewData["Username"] = username;
            return View(model: returnUrl);
        }
        var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, username.Trim()), new Claim(ClaimTypes.Role, "Admin") },
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        TempData["Success"] = $"Welcome back, {username.Trim()}!";
        return Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : RedirectToAction(nameof(Dashboard));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Success"] = "You have been signed out.";
        return Redirect("/");
    }

    [HttpGet("")]
    public IActionResult Dashboard() => View(new AdminDashboardModel
    {
        Stats = _pila.Stats(),
        Inventory = Inventory(),
        Log = _pila.StockLog(8),
        Recent = _pila.Orders().Reverse().Take(6).ToArray(),
    });

    [HttpGet("inventory")]
    public IActionResult Inventory(string? filter)
    {
        var rows = Inventory();
        rows = filter switch
        {
            "low" => rows.Where(r => r.Product.State == StockState.LastStock).ToArray(),
            "out" => rows.Where(r => r.Product.State == StockState.StockOut).ToArray(),
            "waiting" => rows.Where(r => r.Waiting > 0).ToArray(),
            _ => rows,
        };
        ViewData["Filter"] = filter ?? "all";
        return View(rows);
    }

    [HttpPost("products/{id:int}/restock")]
    public IActionResult Restock(int id, int qty, string? returnUrl)
    {
        try
        {
            var (p, outcome) = _pila.Restock(id, qty);
            var served = outcome.Served.Length == 0
                ? " No one was waiting."
                : $" Auto-served {outcome.Served.Length} waiting order{(outcome.Served.Length == 1 ? "" : "s")}: {string.Join(", ", outcome.Served.Select(s => $"{s.TransactionNo} × {s.Qty}"))}.";
            var done = outcome.Completed.Length == 0 ? "" : $" Now Done: {string.Join(", ", outcome.Completed)}.";
            TempData["Success"] = $"Restocked {p.Name} +{qty}.{served}{done} {p.StockQty} left on the counter.";
        }
        catch (PilaException ex) { TempData["Error"] = ex.Message; }
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/admin/inventory");
    }

    [HttpGet("products/new")]
    public IActionResult NewProduct() => View(new ProductFormModel());

    [HttpPost("products/new")]
    public IActionResult NewProduct(ProductFormModel form)
    {
        try
        {
            var p = _pila.AddProduct(new ProductInput
            {
                Name = form.Name ?? "", Price = form.Price, StockQty = form.StockQty, LowStockLevel = form.LowStockLevel,
                Icon = Icons.Contains(form.Icon) ? form.Icon : "package",
            });
            TempData["Success"] = $"{p.Name} is now on the counter with its own empty line.";
            return Redirect("/admin/inventory");
        }
        catch (PilaException ex)
        {
            form.Errors = ex.Problems;
            Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            return View(form);
        }
    }

    [HttpGet("orders")]
    public IActionResult Orders(string? status, string? q)
    {
        var all = _pila.Orders();
        var counts = OrderStatus.All.ToDictionary(s => s, s => all.Count(o => o.Status == s));
        var key = OrderStatus.All.FirstOrDefault(s => string.Equals(s.Replace(" ", "-"), status, StringComparison.OrdinalIgnoreCase));
        IEnumerable<Order> list = string.IsNullOrWhiteSpace(q) ? all.Reverse() : _pila.Search(q);
        if (key != null) list = list.Where(o => o.Status == key);
        return View(new AdminOrdersModel { Orders = list.ToArray(), Status = key ?? "all", Query = q?.Trim(), Counts = counts });
    }

    [HttpGet("stock-log")]
    public IActionResult StockLog() => View(_pila.StockLog(200));

    private InventoryRow[] Inventory()
    {
        var orders = _pila.Orders();
        return _pila.Products().Select(p => new InventoryRow
        {
            Product = p, Waiting = _pila.WaitingCount(p.Id), Blocked = _pila.IsFrontBlocked(p.Id),
            UnitsSold = orders.Where(o => o.Status != OrderStatus.Cancelled).SelectMany(o => o.Items).Where(i => i.ProductId == p.Id && i.Served).Sum(i => i.Qty),
        }).ToArray();
    }
}

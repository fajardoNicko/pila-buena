using PilaBuena.Data;
using PilaBuena.Services;

var builder = WebApplication.CreateBuilder(args);

var dbPath = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Database:Path"] ?? "App_Data/pila_buena.db");
var db = new PilaDb(dbPath);
db.EnsureCreated(
    builder.Configuration["Admin:Username"] ?? "admin",
    builder.Configuration["Admin:DefaultPassword"] ?? "Handaan@2026");

builder.Services.AddSingleton(db);
builder.Services.AddSingleton(sp => new PilaService(db));

var app = builder.Build();

app.MapGet("/", (PilaService pila) => string.Join("\n", pila.Products().Select(p => $"{p.Name}: {p.StockQty} in stock, {pila.WaitingCount(p.Id)} waiting")));

app.Logger.LogInformation("Pila Buena database: {Path}", db.DatabasePath);
app.Run();

public partial class Program { }

using PilaBuena.Data;
using PilaBuena.Services;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

var dbPath = Path.Combine(builder.Environment.ContentRootPath, builder.Configuration["Database:Path"] ?? "App_Data/pila_buena.db");
var db = new PilaDb(dbPath);
db.EnsureCreated(
    builder.Configuration["Admin:Username"] ?? "admin",
    builder.Configuration["Admin:DefaultPassword"] ?? "Handaan@2026");

builder.Services.AddSingleton(db);
builder.Services.AddSingleton(sp => new PilaService(db));
builder.Services.AddSingleton<AdminAuth>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = ".PilaBuena.Admin";
        o.Cookie.HttpOnly = true;
        o.LoginPath = "/admin/login";
        o.LogoutPath = "/admin/logout";
        o.AccessDeniedPath = "/admin/login";
        o.SlidingExpiration = true;
        o.ExpireTimeSpan = TimeSpan.FromHours(4);
    });
builder.Services.AddAuthorization();
builder.Services.AddControllersWithViews(o => o.Filters.Add(new Microsoft.AspNetCore.Mvc.AutoValidateAntiforgeryTokenAttribute()));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
}
app.UseStatusCodePagesWithReExecute("/error/{0}");
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Logger.LogInformation("Pila Buena database: {Path}", db.DatabasePath);
app.Run();

public partial class Program { }

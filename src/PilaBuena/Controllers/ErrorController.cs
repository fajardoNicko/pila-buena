using Microsoft.AspNetCore.Mvc;

namespace PilaBuena.Controllers;

public sealed class ErrorController : Controller
{
    [Route("error/{code:int?}")]
    public IActionResult Index(int? code)
    {
        Response.StatusCode = code ?? 500;
        ViewData["Code"] = code ?? 500;
        return View("~/Views/Shared/Error.cshtml");
    }
}

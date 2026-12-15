using Chirper.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Chirper.Controllers;

public sealed class SiteController(FrontendAssets assets, IAntiforgery antiforgery)
    : ChirperController(assets, antiforgery)
{
    [HttpGet("/")]
    public IActionResult Welcome() => Page("Welcome", "frameworkVersion", Framework.Version);

    [Route("/error")]
    public IActionResult Error()
    {
        var status = HttpContext.Features.Get<IExceptionHandlerFeature>() is not null
            ? StatusCodes.Status500InternalServerError : Response.StatusCode;
        if (status < 400)
            status = StatusCodes.Status404NotFound;
        var message = status switch
        {
            400 => "Bad request",
            403 => "Forbidden",
            419 => "Page expired",
            404 => "Page not found",
            429 => "Too many requests",
            _ => "Something went wrong",
        };
        return Page("Error", "error", new { status, message }, status);
    }
}

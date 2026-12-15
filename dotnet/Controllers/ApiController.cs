using Chirper.Web;
using Microsoft.AspNetCore.Mvc;

namespace Chirper.Controllers;

/// <summary>Routes outside Laravel's web middleware: no session, no CSRF cookie and no Inertia.</summary>
[ApiController]
public sealed class ApiController : ControllerBase
{
    [HttpGet("/up")]
    public IActionResult Up() => Ok("OK");

    [HttpGet("/api/version")]
    public IActionResult FrameworkVersion() => Ok(new { aspnet = Framework.Version });
}

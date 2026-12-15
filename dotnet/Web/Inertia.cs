using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Chirper.Data;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;

namespace Chirper.Web;

public abstract class ChirperController(FrontendAssets assets, IAntiforgery antiforgery) : Controller
{
    private const string ErrorKey = "ValidationErrors";
    private const string TempDataCookie = ".AspNetCore.Mvc.CookieTempDataProvider";
    private static readonly object SkipXsrfCookie = new();
    protected static readonly JsonSerializerOptions PageJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    protected PublicUser? CurrentUser => HttpContext.Items[typeof(PublicUser)] as PublicUser;
    protected bool IsInertia => Request.Headers.ContainsKey("X-Inertia");

    // Loading TempData makes MVC send a cookie that deletes it, so only read it when the request carries one.
    protected bool HasTempData => Request.Cookies.Keys.Any(key => key.StartsWith(TempDataCookie, StringComparison.Ordinal));

    protected IActionResult Page(string component, string? prop = null, object? value = null,
        int status = StatusCodes.Status200OK)
    {
        // No Cache-Control here: the antiforgery cookie sent with every response sets "no-cache, no-store".
        Response.Headers.Append("Vary", "X-Inertia");
        if (IsInertia && HttpMethods.IsGet(Request.Method)
            && Request.Headers["X-Inertia-Version"].ToString() is { Length: > 0 } version
            && version != assets.Version)
        {
            if (HasTempData)
                TempData.Keep();
            Response.Headers["X-Inertia-Location"] = PageUrl();
            return StatusCode(StatusCodes.Status409Conflict);
        }

        var errors = HasTempData && TempData[ErrorKey] is string saved
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(saved)
            : null;
        var props = new Dictionary<string, object?>
        {
            ["name"] = "Chirper",
            ["user"] = CurrentUser,
            ["status"] = null,
            ["errors"] = errors ?? [],
        };
        if (prop is not null)
            props[prop] = value;

        var page = new Dictionary<string, object?>
        {
            ["component"] = component,
            ["props"] = props,
            ["url"] = PageUrl(),
            ["version"] = assets.Version,
            ["clearHistory"] = HasTempData && TempData["ClearHistory"] is true,
        };
        if (IsInertia)
        {
            Response.Headers["X-Inertia"] = "true";
            return new JsonResult(page, PageJson) { StatusCode = status };
        }

        Response.StatusCode = status;
        return View("Inertia", new InertiaDocument(JsonSerializer.Serialize(page, PageJson), assets.For(component)));
    }

    // Error pages run as a re-executed /error request, so report the URL that failed, as Laravel does.
    private string PageUrl()
    {
        if (HttpContext.Features.Get<IStatusCodeReExecuteFeature>() is { } reExecute)
            return reExecute.OriginalPathBase + reExecute.OriginalPath + reExecute.OriginalQueryString;
        if (HttpContext.Features.Get<IExceptionHandlerPathFeature>() is { } exception)
            return Request.PathBase + exception.Path;
        return (Request.PathBase + Request.Path + Request.QueryString).ToString();
    }

    protected IActionResult Invalid(string path, Dictionary<string, string> errors)
    {
        TempData[ErrorKey] = JsonSerializer.Serialize(errors);
        return AfterMutation(path);
    }

    protected IActionResult AfterMutation(string path)
    {
        if (HttpMethods.IsPut(Request.Method) || HttpMethods.IsDelete(Request.Method))
        {
            Response.Headers.Location = path;
            return StatusCode(StatusCodes.Status303SeeOther);
        }

        return LocalRedirect(path);
    }

    /// <summary>Logout clears the antiforgery cookies, so a fresh pair is issued on the next page.</summary>
    protected void ForgetXsrfCookies()
    {
        Response.Cookies.Delete("XSRF-TOKEN");
        Response.Cookies.Delete("__ChirperCsrf");
        HttpContext.Items[SkipXsrfCookie] = true;
    }

    // Laravel's VerifyCsrfToken adds a freshly encrypted XSRF-TOKEN cookie to every web response. Do the same,
    // after the action, so a token issued at login or registration belongs to the user who just signed in.
    public override void OnActionExecuted(ActionExecutedContext context)
    {
        if (HttpContext.Items.ContainsKey(SkipXsrfCookie))
            return;

        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken!, new CookieOptions
        {
            SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps,
        });
    }
}

/// <summary>Laravel answers a missing or wrong CSRF token with 419 Page Expired, not 400.</summary>
public sealed class PageExpired : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is IAntiforgeryValidationFailedResult)
            context.Result = new StatusCodeResult(419);
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}

/// <summary>The ASP.NET Core shared framework's version, such as 11.0.1.</summary>
public static class Framework
{
    public static readonly string Version = typeof(WebApplication).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
}

public sealed record InertiaDocument(string PageJson, FrontendFiles Files);
public sealed record FrontendFiles(string[] Styles, string[] Preloads, string Script);

public sealed class FrontendAssets
{
    private readonly Dictionary<string, FrontendFiles> pages = new();
    public string Version { get; }

    public FrontendAssets(string webRoot)
    {
        var path = Path.Combine(webRoot, "build", "manifest.json");
        if (!File.Exists(path))
            throw new InvalidOperationException("Frontend assets are missing. Build the image from the repository root.");

        var manifest = File.ReadAllBytes(path);
        Version = Convert.ToHexString(SHA256.HashData(manifest));
        using var document = JsonDocument.Parse(manifest);
        var root = document.RootElement;
        var entry = root.GetProperty("resources/js/app.tsx").GetProperty("file").GetString()!;
        var mainCss = root.GetProperty("resources/css/app.css").GetProperty("file").GetString()!;

        const string prefix = "resources/js/pages/";
        foreach (var item in root.EnumerateObject().Where(item => item.Name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var key = item.Name;
            var styles = new HashSet<string> { "/build/" + mainCss };
            var preloads = new HashSet<string>();
            var visited = new HashSet<string>();
            AddAssets(key, preload: true);
            AddAssets("resources/js/app.tsx", preload: false);
            pages[key[prefix.Length..^4]] = new FrontendFiles([.. styles], [.. preloads], "/build/" + entry);

            void AddAssets(string assetKey, bool preload)
            {
                if (!visited.Add(assetKey))
                    return;
                var asset = root.GetProperty(assetKey);
                if (preload)
                    preloads.Add("/build/" + asset.GetProperty("file").GetString());
                if (asset.TryGetProperty("css", out var css))
                    foreach (var style in css.EnumerateArray())
                        styles.Add("/build/" + style.GetString());
                if (asset.TryGetProperty("imports", out var imports))
                    foreach (var dependency in imports.EnumerateArray())
                        AddAssets(dependency.GetString()!, preload: true);
            }
        }
    }

    public FrontendFiles For(string component) => pages[component];
}

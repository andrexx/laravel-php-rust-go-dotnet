using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Chirper.Data;
using Chirper.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BCryptHash = BCrypt.Net.BCrypt;

namespace Chirper.Controllers;

[AutoValidateAntiforgeryToken]
public sealed class AccountsController(
    ChirperContext database, LoginAttempts attempts, FrontendAssets assets, IAntiforgery antiforgery)
    : ChirperController(assets, antiforgery)
{
    private const string ReturnUrlKey = "ReturnUrl";
    private const string Taken = "The email has already been taken.";
    private static readonly Lazy<string> DummyHash = new(() =>
        Hash(Convert.ToHexString(RandomNumberGenerator.GetBytes(32))));

    [HttpGet("/register")]
    public IActionResult Register() => CurrentUser is null ? Page("Auth/Register") : LocalRedirect("/chirps");

    [HttpPost("/register")]
    public async Task<IActionResult> Register(CancellationToken ct)
    {
        if (CurrentUser is not null)
            return LocalRedirect("/chirps");

        var form = await FormInput.ReadAsync(Request, ct);
        if (form is null)
            return BadRequest();

        var errors = new Dictionary<string, string>();
        if (Rules.RequiredString(form["name"], "name", out var name, max: 255) is { } nameError)
            errors["name"] = nameError;
        if (Rules.RequiredEmail(form["email"], out var email) is { } emailError)
            errors["email"] = emailError;
        if (Rules.RequiredString(form["password"], "password", out var password) is { } passwordError)
            errors["password"] = passwordError;
        else if (password.EnumerateRunes().Count() < 8)
            errors["password"] = "The password field must be at least 8 characters.";
        else if (form["password_confirmation"] as string != password)
            errors["password"] = "The password field confirmation does not match.";
        // Laravel's unique:users,email rule, checked once the address itself is valid.
        if (!errors.ContainsKey("email") && await database.Users.AnyAsync(u => u.Email == email, ct))
            errors["email"] = Taken;
        if (errors.Count > 0)
            return Invalid("/register", errors);

        var user = new User { Name = name, Email = email, Password = Hash(password) };
        database.Users.Add(user);
        try
        {
            await database.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request may have registered the same address between the check and the insert.
            if (!await database.Users.AnyAsync(u => u.Email == email, ct))
                throw;
            return Invalid("/register", new() { ["email"] = Taken });
        }

        await SignInAsync(user.Id, remember: false);
        return LocalRedirect("/chirps");
    }

    [HttpGet("/login")]
    public IActionResult Login([FromQuery] string? returnUrl)
    {
        if (CurrentUser is not null)
            return LocalRedirect("/chirps");

        if (Url.IsLocalUrl(returnUrl))
            TempData[ReturnUrlKey] = returnUrl;
        else if (HasTempData)
            TempData.Remove(ReturnUrlKey);
        return Page("Auth/Login");
    }

    [HttpPost("/login")]
    public async Task<IActionResult> Login(CancellationToken ct)
    {
        if (CurrentUser is not null)
            return LocalRedirect("/chirps");

        var form = await FormInput.ReadAsync(Request, ct);
        if (form is null)
            return BadRequest();

        var returnUrl = HasTempData ? TempData.Peek(ReturnUrlKey) as string : null;
        var loginPath = "/login" + (Url.IsLocalUrl(returnUrl) ? QueryString.Create("ReturnUrl", returnUrl!).ToString() : "");
        var errors = new Dictionary<string, string>();
        if (Rules.RequiredEmail(form["email"], out var email) is { } emailError)
            errors["email"] = emailError;
        if (Rules.RequiredString(form["password"], "password", out var password) is { } passwordError)
            errors["password"] = passwordError;
        if (!Rules.TryBoolean(form["remember"], out var remember))
            errors["remember"] = "The remember field must be true or false.";
        if (errors.Count > 0)
            return Invalid(loginPath, errors);

        var key = $"login:{email}|{HttpContext.Connection.RemoteIpAddress}";
        if (attempts.IsLimited(key))
            return StatusCode(StatusCodes.Status429TooManyRequests);

        var account = await database.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == email, ct);
        if (!BCryptHash.Verify(password, account?.Password ?? DummyHash.Value) || account is null)
        {
            attempts.Failed(key);
            return Invalid(loginPath, new() { ["email"] = "These credentials do not match our records." });
        }

        attempts.Clear(key);
        if (HasTempData)
            TempData.Remove(ReturnUrlKey);
        await SignInAsync(account.Id, remember);
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl! : "/chirps");
    }

    [Authorize]
    [HttpPost("/logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        ForgetXsrfCookies();
        TempData["ClearHistory"] = true;
        return LocalRedirect("/");
    }

    /// <summary>Plain bcrypt at Laravel's default cost of 12, with PHP's $2y$ prefix, so hashes are interchangeable.</summary>
    public static string Hash(string password) => BCryptHash.HashPassword(password, BCryptHash.GenerateSalt(12, 'y'));

    private async Task SignInAsync(long id, bool remember)
    {
        var scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, id.ToString(CultureInfo.InvariantCulture))], scheme);
        var principal = new ClaimsPrincipal(identity);
        await HttpContext.SignInAsync(scheme, principal, new AuthenticationProperties
        {
            IsPersistent = remember,
            ExpiresUtc = remember ? DateTimeOffset.UtcNow.AddDays(30) : null,
        });
        // The XSRF-TOKEN cookie sent after this action must belong to the user who just signed in.
        HttpContext.User = principal;
    }
}

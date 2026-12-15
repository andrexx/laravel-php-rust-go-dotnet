using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Chirper.Tests;

/// <summary>Behavior the Laravel apps share that isn't in SPEC.md's 15 tests.</summary>
public sealed class LaravelParityTests
{
    [Fact]
    public async Task InertiaVisitsFromGuestsAreRedirectedToLogin()
    {
        await using var app = new TestApp();

        var response = await app.Browser().InertiaAsync(HttpMethod.Get, "/chirps");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task LoggingInReturnsToTheIntendedPage()
    {
        await using var app = new TestApp();
        await app.CreateUserAsync("Ada", "ada@example.com");
        var browser = app.Browser();
        await browser.GetAsync("/login?ReturnUrl=%2Fchirps%3Fpage%3D2");

        var response = await browser.PostAsync("/login", new { email = "ada@example.com", password = "password" });

        Assert.Equal("/chirps?page=2", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task ErrorPagesReportTheUrlThatFailed()
    {
        await using var app = new TestApp();

        var response = await app.Browser().InertiaAsync(HttpMethod.Get, "/missing?x=1");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Error", page.GetProperty("component").GetString());
        Assert.Equal("/missing?x=1", page.GetProperty("url").GetString());
        Assert.Equal(404, page.GetProperty("props").GetProperty("error").GetProperty("status").GetInt32());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-token")]
    public async Task AMissingOrWrongCsrfTokenIsPageExpired(string? token)
    {
        await using var app = new TestApp();
        var (browser, _) = await app.ActingAsAsync("Ada", "ada@example.com");
        var request = new HttpRequestMessage(HttpMethod.Post, "/chirps") { Content = JsonContent.Create(new { message = "Hi" }) };
        if (token is not null)
            request.Headers.Add("X-XSRF-TOKEN", token);

        var response = await browser.SendAsync(request);

        Assert.Equal((HttpStatusCode)419, response.StatusCode);
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT COUNT(*) FROM chirps"));
    }

    [Fact]
    public async Task AMessageMustBeAString()
    {
        await using var app = new TestApp();
        var (browser, _) = await app.ActingAsAsync("Ada", "ada@example.com");

        await browser.PostAsync("/chirps", new { message = 123 });

        Assert.Equal("The message field must be a string.", (await browser.ErrorsAsync())["message"]);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("ada lovelace@example.com")]
    [InlineData("ada..lovelace@example.com")]
    [InlineData("Ada <ada@example.com>")]
    [InlineData("ada@")]
    public async Task RegistrationRejectsInvalidEmails(string email)
    {
        await using var app = new TestApp();
        var browser = app.Browser();

        await browser.PostAsync("/register", new
        {
            name = "Ada",
            email,
            password = "correct-horse-battery",
            password_confirmation = "correct-horse-battery",
        });

        Assert.Equal("The email field must be a valid email address.", (await browser.ErrorsAsync())["email"]);
    }

    [Fact]
    public async Task PasswordsAreHashedLikeLaravel()
    {
        await using var app = new TestApp();
        await app.Browser().PostAsync("/register", new
        {
            name = "Ada",
            email = "ada@example.com",
            password = "correct-horse-battery",
            password_confirmation = "correct-horse-battery",
        });

        var hash = await app.ScalarAsync<string>("SELECT password FROM users");

        Assert.StartsWith("$2y$12$", hash);
        Assert.True(BCrypt.Net.BCrypt.Verify("correct-horse-battery", hash));
    }

    [Fact]
    public async Task LoginIsLimitedToFiveFailedAttemptsAMinute()
    {
        await using var app = new TestApp();
        await app.CreateUserAsync("Ada", "ada@example.com");
        var browser = app.Browser();

        for (var i = 0; i < 5; i++)
            await browser.PostAsync("/login", new { email = "ada@example.com", password = "wrong-password" });
        var response = await browser.PostAsync("/login", new { email = "ada@example.com", password = "password" });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
    }

    [Theory]
    [InlineData("database")]
    [InlineData("cookie")]
    public async Task EveryWebResponseResendsTheSessionAndXsrfCookies(string driver)
    {
        await using var app = new TestApp(driver);
        var (browser, _) = await app.ActingAsAsync("Ada", "ada@example.com");

        var feed = await browser.GetAsync("/chirps");
        var post = await browser.PostAsync("/chirps", new { message = "Hi" });

        foreach (var response in new[] { feed, post })
        {
            var cookies = string.Join("\n", response.Headers.GetValues("Set-Cookie"));
            Assert.Contains("chirper_session=", cookies);
            Assert.Contains("XSRF-TOKEN=", cookies);
            Assert.DoesNotContain("CookieTempDataProvider", cookies);
        }
    }

    [Fact]
    public async Task TheApiSendsNoCookies()
    {
        await using var app = new TestApp();
        var (browser, _) = await app.ActingAsAsync("Ada", "ada@example.com");

        var response = await browser.GetAsync("/api/version");

        Assert.False(response.Headers.Contains("Set-Cookie"),
            string.Join("; ", response.Headers.TryGetValues("Set-Cookie", out var values) ? values : []));
    }

    [Fact]
    public async Task DatabaseSessionsRecordTheUserAndTouchTheRowOnEveryRequest()
    {
        await using var app = new TestApp("database");
        var (browser, id) = await app.ActingAsAsync("Ada", "ada@example.com");
        var before = (await app.RowsAsync("SELECT last_activity FROM sessions")).Single()["last_activity"];

        await browser.GetAsync("/chirps");

        var session = (await app.RowsAsync("SELECT user_id, ip_address, user_agent, last_activity FROM sessions")).Single();
        Assert.Equal(id, Convert.ToInt64(session["user_id"]));
        Assert.Equal("Chirper tests", session["user_agent"]);
        Assert.NotEqual(before, session["last_activity"]);
    }

    [Fact]
    public async Task LoggingOutDeletesTheDatabaseSession()
    {
        await using var app = new TestApp("database");
        var (browser, _) = await app.ActingAsAsync("Ada", "ada@example.com");

        await browser.PostAsync("/logout", null);

        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT COUNT(*) FROM sessions"));
    }

    [Fact]
    public async Task FeedTimestampsAreRfc3339InUtc()
    {
        await using var app = new TestApp();
        var (browser, _) = await app.ActingAsAsync("Ada", "ada@example.com");
        await browser.PostAsync("/chirps", new { message = "Hi" });

        var chirp = (await browser.PageAsync("/chirps")).GetProperty("chirps")[0];

        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{6}Z$", chirp.GetProperty("created_at").GetString());
        Assert.Equal(chirp.GetProperty("created_at").GetString(), chirp.GetProperty("updated_at").GetString());
    }
}

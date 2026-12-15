using System.Net;
using System.Text.Json;
using Xunit;

namespace Chirper.Tests;

public sealed class AuthTests
{
    [Fact]
    public async Task PeopleCanRegister()
    {
        await using var app = new TestApp();
        var browser = app.Browser();

        var response = await browser.PostAsync("/register", new
        {
            name = "Ada",
            email = "Ada@Example.com",
            password = "correct-horse-battery",
            password_confirmation = "correct-horse-battery",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/chirps", response.Headers.Location?.OriginalString);
        Assert.Equal("ada@example.com", (await browser.UserAsync()).GetProperty("email").GetString());
        Assert.Equal(1L, await app.ScalarAsync<long>(
            "SELECT COUNT(*) FROM users WHERE name = 'Ada' AND email = 'ada@example.com'"));
    }

    [Fact]
    public async Task EmailsMustBeUnique()
    {
        await using var app = new TestApp();
        await app.CreateUserAsync("Ada", "ada@example.com");
        var browser = app.Browser();

        await browser.PostAsync("/register", new
        {
            name = "Ada",
            email = "ada@example.com",
            password = "correct-horse-battery",
            password_confirmation = "correct-horse-battery",
        });

        Assert.Equal("The email has already been taken.", (await browser.ErrorsAsync())["email"]);
        Assert.Equal(JsonValueKind.Null, (await browser.UserAsync()).ValueKind);
    }

    [Fact]
    public async Task UsersCanLogIn()
    {
        await using var app = new TestApp();
        var id = await app.CreateUserAsync("Ada", "ada@example.com");
        var browser = app.Browser();

        var response = await browser.PostAsync("/login", new { email = "ada@example.com", password = "password" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/chirps", response.Headers.Location?.OriginalString);
        Assert.Equal(id, (await browser.UserAsync()).GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task AWrongPasswordIsRejected()
    {
        await using var app = new TestApp();
        await app.CreateUserAsync("Ada", "ada@example.com");
        var browser = app.Browser();

        await browser.PostAsync("/login", new { email = "ada@example.com", password = "wrong-password" });

        Assert.Equal("These credentials do not match our records.", (await browser.ErrorsAsync())["email"]);
        Assert.Equal(JsonValueKind.Null, (await browser.UserAsync()).ValueKind);
    }

    [Fact]
    public async Task UsersCanLogOut()
    {
        await using var app = new TestApp();
        var (browser, _) = await app.ActingAsAsync("Ada", "ada@example.com");

        var response = await browser.PostAsync("/logout", null);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        Assert.Equal(JsonValueKind.Null, (await browser.UserAsync()).ValueKind);
    }
}

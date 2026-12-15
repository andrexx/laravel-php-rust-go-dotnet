using System.Net;
using Xunit;

namespace Chirper.Tests;

public sealed class ChirpsTests
{
    [Fact]
    public async Task GuestsAreSentToLogin()
    {
        await using var app = new TestApp();

        var response = await app.Browser().GetAsync("/chirps");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task TheFeedShowsAuthorsWithoutTheirEmails()
    {
        await using var app = new TestApp();
        var (author, _) = await app.ActingAsAsync("Taylor", "taylor@example.com");
        await author.PostAsync("/chirps", new { message = "Hello from ASP.NET" });
        var (reader, _) = await app.ActingAsAsync("Reader", "reader@example.com");

        var response = await reader.GetAsync("/chirps");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Hello from ASP.NET", html);
        Assert.Contains("Taylor", html);
        Assert.DoesNotContain("taylor@example.com", html);
    }

    [Fact]
    public async Task UsersCanPostAChirp()
    {
        await using var app = new TestApp();
        var (browser, id) = await app.ActingAsAsync("Ada", "ada@example.com");

        var response = await browser.PostAsync("/chirps", new { message = "My first chirp" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/chirps", response.Headers.Location?.OriginalString);
        Assert.Equal(1L, await app.ScalarAsync<long>(
            "SELECT COUNT(*) FROM chirps WHERE user_id = @user AND message = 'My first chirp'", ("user", id)));
    }

    [Fact]
    public async Task ChirpsMustHaveAShortMessage()
    {
        await using var app = new TestApp();
        var (browser, _) = await app.ActingAsAsync("Ada", "ada@example.com");

        await browser.PostAsync("/chirps", new { message = "" });
        Assert.Equal("The message field is required.", (await browser.ErrorsAsync())["message"]);

        await browser.PostAsync("/chirps", new { message = new string('a', 256) });
        Assert.Equal("The message field must not be greater than 255 characters.", (await browser.ErrorsAsync())["message"]);

        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT COUNT(*) FROM chirps"));
    }

    [Fact]
    public async Task UsersCanEditTheirOwnChirps()
    {
        await using var app = new TestApp();
        var (browser, id) = await app.ActingAsAsync("Ada", "ada@example.com");
        var chirp = await PostChirpAsync(app, browser, id);

        var response = await browser.PutAsync($"/chirps/{chirp}", new { message = "Edited" });

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/chirps", response.Headers.Location?.OriginalString);
        Assert.Equal("Edited", await app.ScalarAsync<string>("SELECT message FROM chirps WHERE id = @id", ("id", chirp)));
    }

    [Fact]
    public async Task UsersCannotEditSomeoneElsesChirp()
    {
        await using var app = new TestApp();
        var (owner, id) = await app.ActingAsAsync("Ada", "ada@example.com");
        var chirp = await PostChirpAsync(app, owner, id);
        var (stranger, _) = await app.ActingAsAsync("Stranger", "stranger@example.com");

        var response = await stranger.PutAsync($"/chirps/{chirp}", new { message = "Edited" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Original", await app.ScalarAsync<string>("SELECT message FROM chirps WHERE id = @id", ("id", chirp)));
    }

    [Fact]
    public async Task UsersCanDeleteTheirOwnChirps()
    {
        await using var app = new TestApp();
        var (browser, id) = await app.ActingAsAsync("Ada", "ada@example.com");
        var chirp = await PostChirpAsync(app, browser, id);

        var response = await browser.DeleteAsync($"/chirps/{chirp}");

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/chirps", response.Headers.Location?.OriginalString);
        Assert.Equal(0L, await app.ScalarAsync<long>("SELECT COUNT(*) FROM chirps WHERE id = @id", ("id", chirp)));
    }

    [Fact]
    public async Task UsersCannotDeleteSomeoneElsesChirp()
    {
        await using var app = new TestApp();
        var (owner, id) = await app.ActingAsAsync("Ada", "ada@example.com");
        var chirp = await PostChirpAsync(app, owner, id);
        var (stranger, _) = await app.ActingAsAsync("Stranger", "stranger@example.com");

        var response = await stranger.DeleteAsync($"/chirps/{chirp}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(1L, await app.ScalarAsync<long>("SELECT COUNT(*) FROM chirps WHERE id = @id", ("id", chirp)));
    }

    private static async Task<long> PostChirpAsync(TestApp app, Browser browser, long user)
    {
        await browser.PostAsync("/chirps", new { message = "Original" });
        return await app.ScalarAsync<long>("SELECT id FROM chirps WHERE user_id = @user", ("user", user));
    }
}

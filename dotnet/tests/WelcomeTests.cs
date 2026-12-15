using System.Net;
using Xunit;

namespace Chirper.Tests;

public sealed class WelcomeTests
{
    [Fact]
    public async Task TheWelcomePageRenders()
    {
        await using var app = new TestApp();

        var response = await app.Browser().GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-page=\"app\"", await response.Content.ReadAsStringAsync());
    }
}

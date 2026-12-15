using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chirper.Web;
using Xunit;

namespace Chirper.Tests;

public sealed class ApiTests
{
    [Fact]
    public async Task TheApiReportsAspNetCoresVersion()
    {
        await using var app = new TestApp();

        var response = await app.Browser().GetAsync("/api/version");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(Framework.Version, body.GetProperty("aspnet").GetString());
        Assert.StartsWith("11.", Framework.Version);
    }
}

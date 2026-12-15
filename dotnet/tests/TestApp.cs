using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chirper.Controllers;
using Chirper.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Chirper.Tests;

/// <summary>
/// The app with a fresh SQLite database in its own temporary folder, like Laravel's RefreshDatabase. The
/// folder also holds a stand-in Vite manifest, so the tests don't need the frontend built.
/// </summary>
public sealed class TestApp : IAsyncDisposable
{
    private const string Manifest = """
        {
          "resources/js/app.tsx": { "file": "assets/app.js", "isEntry": true },
          "resources/css/app.css": { "file": "assets/app.css" },
          "resources/js/pages/Welcome.tsx": { "file": "assets/Welcome.js" },
          "resources/js/pages/Error.tsx": { "file": "assets/Error.js" },
          "resources/js/pages/Auth/Login.tsx": { "file": "assets/Login.js" },
          "resources/js/pages/Auth/Register.tsx": { "file": "assets/Register.js" },
          "resources/js/pages/Chirps/Index.tsx": { "file": "assets/Index.js" }
        }
        """;

    private readonly string root = Directory.CreateTempSubdirectory("chirper-tests-").FullName;
    private readonly WebApplicationFactory<Program> factory;

    public TestApp(string sessionDriver = "database")
    {
        var webRoot = Path.Combine(root, "wwwroot");
        Directory.CreateDirectory(Path.Combine(webRoot, "build"));
        File.WriteAllText(Path.Combine(webRoot, "build", "manifest.json"), Manifest);
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host => host
            .UseContentRoot(root)
            .UseWebRoot(webRoot)
            .UseSetting("SESSION_DRIVER", sessionDriver)
            .UseSetting("Logging:LogLevel:Default", "Warning"));
    }

    public Browser Browser() => new(factory);

    /// <summary>Adds a user with the password "password", like the user factory.</summary>
    public async Task<long> CreateUserAsync(string name, string email)
    {
        await using var database = await Contexts.CreateDbContextAsync();
        var user = new User { Name = name, Email = email, Password = AccountsController.Hash("password") };
        database.Users.Add(user);
        await database.SaveChangesAsync();
        return user.Id;
    }

    /// <summary>A browser logged in as a new user, the equivalent of Laravel's actingAs.</summary>
    public async Task<(Browser Browser, long Id)> ActingAsAsync(string name, string email)
    {
        var id = await CreateUserAsync(name, email);
        var browser = Browser();
        var response = await browser.PostAsync("/login", new { email, password = "password" });
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        return (browser, id);
    }

    // Raw SQL for assertions, like Laravel's assertDatabaseHas, so the tests don't go through the model.
    public async Task<T?> ScalarAsync<T>(string sql, params (string, object?)[] parameters)
    {
        await using var database = await Contexts.CreateDbContextAsync();
        await using var command = await CommandAsync(database, sql, parameters);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default : (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
    }

    public async Task<List<Dictionary<string, object?>>> RowsAsync(string sql, params (string, object?)[] parameters)
    {
        await using var database = await Contexts.CreateDbContextAsync();
        await using var command = await CommandAsync(database, sql, parameters);
        await using DbDataReader reader = await command.ExecuteReaderAsync();
        var rows = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync())
        {
            rows.Add(Enumerable.Range(0, reader.FieldCount)
                .ToDictionary(reader.GetName, i => reader.IsDBNull(i) ? null : reader.GetValue(i)));
        }
        return rows;
    }

    private IDbContextFactory<ChirperContext> Contexts =>
        factory.Services.GetRequiredService<IDbContextFactory<ChirperContext>>();

    private static async Task<DbCommand> CommandAsync(ChirperContext database, string sql, (string Name, object? Value)[] parameters)
    {
        var connection = database.Database.GetDbConnection();
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    public async ValueTask DisposeAsync()
    {
        await factory.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>An HTTP client that keeps cookies and does not follow redirects, so tests can assert on them.</summary>
public sealed class Browser
{
    private static readonly Uri Origin = new("http://localhost");
    private readonly CookieContainer cookies = new();
    private readonly HttpClient client;

    public Browser(WebApplicationFactory<Program> factory)
    {
        client = factory.CreateDefaultClient(Origin, new CookieContainerHandler(cookies));
        client.DefaultRequestHeaders.Add("User-Agent", "Chirper tests");
    }

    public string? Cookie(string name) => cookies.GetCookies(Origin)[name]?.Value is { } value
        ? Uri.UnescapeDataString(value)
        : null;

    public Task<HttpResponseMessage> GetAsync(string path) => client.GetAsync(path);

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => client.SendAsync(request);

    /// <summary>An Inertia visit, which returns the page object as JSON.</summary>
    public async Task<JsonElement> PageAsync(string path, HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = await InertiaAsync(HttpMethod.Get, path);
        Assert.Equal(status, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("props");
    }

    public async Task<HttpResponseMessage> InertiaAsync(HttpMethod method, string path, object? body = null)
    {
        var request = await RequestAsync(method, path, body);
        request.Headers.Add("X-Inertia", "true");
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return await client.SendAsync(request);
    }

    public async Task<HttpResponseMessage> PostAsync(string path, object? body) =>
        await client.SendAsync(await RequestAsync(HttpMethod.Post, path, body));

    public async Task<HttpResponseMessage> PutAsync(string path, object? body) =>
        await client.SendAsync(await RequestAsync(HttpMethod.Put, path, body));

    public async Task<HttpResponseMessage> DeleteAsync(string path) =>
        await client.SendAsync(await RequestAsync(HttpMethod.Delete, path, null));

    /// <summary>The validation errors flashed by the last request, as Inertia's errors prop shows them.</summary>
    public async Task<Dictionary<string, string>> ErrorsAsync() =>
        (await PageAsync("/")).GetProperty("errors").Deserialize<Dictionary<string, string>>()!;

    public async Task<JsonElement> UserAsync() => (await PageAsync("/")).GetProperty("user");

    /// <summary>Builds a JSON request carrying the XSRF-TOKEN cookie in X-XSRF-TOKEN, as Inertia's client does.</summary>
    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, string path, object? body)
    {
        if (method != HttpMethod.Get && Cookie("XSRF-TOKEN") is null)
            (await client.GetAsync("/")).EnsureSuccessStatusCode();

        var request = new HttpRequestMessage(method, path);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        if (method != HttpMethod.Get)
            request.Headers.Add("X-XSRF-TOKEN", Cookie("XSRF-TOKEN"));
        return request;
    }
}

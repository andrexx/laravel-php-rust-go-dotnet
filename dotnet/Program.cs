using Chirper.Data;
using Chirper.Web;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var storage = Directory.CreateDirectory(Path.Combine(builder.Environment.ContentRootPath, "storage"));
var assets = new FrontendAssets(builder.Environment.WebRootPath
    ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot"));

var sessionDriver = builder.Configuration["SESSION_DRIVER"] ?? "database";
if (sessionDriver is not ("database" or "cookie"))
    throw new InvalidOperationException("SESSION_DRIVER must be 'database' or 'cookie'.");

var postgres = builder.Configuration.GetConnectionString("Postgres");
var sqlite = new SqliteConnectionStringBuilder
{
    DataSource = Path.Combine(storage.FullName, "database.sqlite"),
    ForeignKeys = true,
    DefaultTimeout = 5,
};
// A pooled DbContext factory, plus one context per request for controllers. The session store is a
// singleton, so it takes contexts from the factory.
var dataSource = string.IsNullOrEmpty(postgres) ? null : NpgsqlDataSource.Create(postgres);
if (dataSource is not null)
    builder.Services.AddSingleton(dataSource);
builder.Services.AddPooledDbContextFactory<ChirperContext>(options =>
{
    if (dataSource is not null)
        options.UseNpgsql(dataSource);
    else
        options.UseSqlite(sqlite.ToString());
});
builder.Services.AddScoped(services =>
    services.GetRequiredService<IDbContextFactory<ChirperContext>>().CreateDbContext());
builder.Services.AddSingleton(assets);
builder.Services.AddSingleton<DatabaseTickets>();
builder.Services.AddSingleton<LoginAttempts>();
builder.Services.AddMemoryCache();
builder.Services.AddHttpContextAccessor();

builder.Services.AddDataProtection()
    .SetApplicationName("Chirper")
    .PersistKeysToFileSystem(storage.CreateSubdirectory("keys"));
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = "__ChirperCsrf";
});
builder.Services.AddControllersWithViews(options => options.Filters.Add<PageExpired>());
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "chirper_session";
        options.LoginPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromHours(2);
        // Inertia sends X-Requested-With, which makes cookie auth answer 401. Redirect like Laravel instead.
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnValidatePrincipal = async context =>
        {
            // Like Laravel's api middleware group, /api and /up run without the session.
            if (!IsWeb(context.HttpContext))
            {
                context.RejectPrincipal();
                return;
            }

            var database = context.HttpContext.RequestServices.GetRequiredService<ChirperContext>();
            if (long.TryParse(context.Principal?.Identity?.Name, out var id)
                && await database.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id,
                    context.HttpContext.RequestAborted) is { } user)
            {
                context.HttpContext.Items[typeof(PublicUser)] = PublicUser.From(user);
                // Laravel writes the session and re-sends its cookie on every request, so renew the ticket each
                // time: cookie mode re-encrypts the cookie and database mode writes the session row back.
                context.ShouldRenew = true;
            }
            else
            {
                context.RejectPrincipal();
            }
        };
    });

if (sessionDriver == "database")
{
    builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
        .Configure<DatabaseTickets>((options, tickets) => options.SessionStore = tickets);
}

var app = builder.Build();
// Create the schema on first start, as `laravel migrate` does for the Laravel apps.
await using (var database = await app.Services.GetRequiredService<IDbContextFactory<ChirperContext>>().CreateDbContextAsync())
{
    if (database.Database.IsSqlite())
        await database.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = WAL");
    await database.Database.EnsureCreatedAsync();
}

app.UseExceptionHandler("/error");
app.UseStaticFiles();
app.UseStatusCodePagesWithReExecute("/error");
app.UseRouting();
// Authentication has to be registered here: inside a UseWhen branch, WebApplication would also add its own
// copy at the start of the pipeline. API routes skip the session in OnValidatePrincipal instead.
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
await app.RunAsync();

static bool IsWeb(HttpContext context) =>
    !context.Request.Path.StartsWithSegments("/api") && context.Request.Path != "/up";

// Lets the tests host the app with WebApplicationFactory<Program>.
public partial class Program;

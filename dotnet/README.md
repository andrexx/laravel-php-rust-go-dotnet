# Chirper on ASP.NET Core MVC

This app targets .NET 11 and serves the same React/Inertia registration, login, and chirp feed as the Laravel for Go app. The MVC controllers handle the routes, Razor serves the initial Inertia page, and the frontend loads the shared React pages. The welcome page is specific to this app.

Build from the repository root and start on port 8003. Register an account in the browser to use the feed.

```bash
docker build -f dotnet/Dockerfile -t chirper-dotnet:bench .
docker run --rm -p 127.0.0.1:8003:8003 -v chirper-dotnet-data:/app/storage chirper-dotnet:bench
```

Open [Chirper](http://localhost:8003). The app creates its schema at startup. The volume holds SQLite data and the ASP.NET Core Data Protection keys.

- SQLite is the default. For Postgres, set `ConnectionStrings__Postgres` to an Npgsql connection string for an empty database.
- `SESSION_DRIVER=database` stores authenticated session tickets in the database and records activity on each authenticated request. `SESSION_DRIVER=cookie` keeps the ticket in the protected ASP.NET Core cookie.
- `GET /up` checks that the application has started. `GET /api/version` returns the ASP.NET Core shared framework version.

## How it matches the Laravel apps

- Data access goes through EF Core: `User`, `Chirp` and `Session` entities in `Data/`, with a pooled `DbContext`. The feed is `Chirps.AsNoTracking().Include(c => c.User)`, like `Chirp::with('user')`; editing and deleting load the chirp first, like route model binding; `SaveChanges` fills `created_at` and `updated_at` like Eloquent's timestamps. The schema is created at startup with `EnsureCreated`.
- The schema has Laravel's `users`, `sessions` and `chirps` columns and indexes. On Postgres it uses the types Laravel for Go creates (`bigserial`, `varchar(255)`, `timestamp(6)`), and timestamps serialize as RFC 3339 with microseconds, as Go's do.
- Every authenticated web request renews its session, as Laravel saves the session on every request: cookie mode re-encrypts the `chirper_session` cookie, and database mode writes the session row back (payload, user, IP, user agent, `last_activity`). Every web response also carries a fresh `XSRF-TOKEN` cookie, as Laravel's `VerifyCsrfToken` sends. `/api` and `/up` skip the session, like Laravel's `api` routes.
- Validation uses Laravel's rules and default messages, including `string` (a number sent as a message is "must be a string"), RFC email addresses, and the boolean `remember` flag. A missing or wrong CSRF token is a `419 Page expired`.
- Passwords are plain bcrypt at Laravel's cost of 12 with PHP's `$2y$` prefix, so hashes are interchangeable with the Laravel apps.
- Guests are redirected to `/login` on Inertia visits too, and logging in returns them to the page they wanted.
- The header shows 🟣 where the Laravel apps show 🦀, 🐘 and 🐹.

## Tests

`tests/` has the 15 feature tests from [SPEC.md](../SPEC.md) plus checks of the behavior above. Each test starts the app with its own temporary SQLite database and a stand-in Vite manifest, so the frontend doesn't need building.

```bash
dotnet test --project tests
```

See the [three-app benchmark instructions](../benchmarks/README.md#aspnet-core-mvc-rust-and-go) for the production workload and results.

# Chirper on Laravel and ASP.NET Core MVC

Chirper runs on Laravel (PHP), Laravel for Rust, Laravel for Go, and ASP.NET Core MVC on .NET 11. The Laravel apps share the React + Inertia + TypeScript + Tailwind pages, and the MVC app reuses the Go app’s registration, login, and feed pages.

Users register, log in, post chirps of up to 255 characters, and edit or delete their own. Everyone sees one shared feed.

This is the companion repo for the video: VIDEO LINK COMING SOON.

## Layout

```
php/         Laravel 13 (PHP) with Inertia + React
rust/        Laravel for Rust (crate laravel-rust 0.1.3, beta)
go/          Laravel for Go (module go.laravel.com v0.2.0, beta)
dotnet/      ASP.NET Core MVC on .NET 11 with Inertia + React
SPEC.md      how the three Laravel apps line up, piece by piece
benchmarks/  load tests and build timings
```

## Prerequisites

- Node 24 and npm to build the Laravel frontends locally.
- PHP app: PHP 8.3+ with the `pdo_sqlite` extension, and Composer. [php.new](https://php.new) installs both.
- Rust app: Rust stable.
- Go app: Go 1.27+.
- The Laravel CLI for the Rust and Go apps (see the [Laravel for Rust](https://laravel.com/rust/docs/installation) and [Laravel for Go](https://laravel.com/go/docs/installation) installation guides). Without it, `cargo run -- <command>` and `go run . <command>` work in place of `laravel <command>`.

All four implementations use SQLite by default. Each one also supports Postgres.

## Running each app

See the [ASP.NET Core MVC quick start](dotnet/README.md) for the .NET app.

Each Laravel app is self-contained. Copy its `.env.example` to `.env`, install dependencies, generate a key, migrate, seed, and start the dev server. The seeded login is `test@example.com` / `password`. The dev ports differ, so all three can run at once.

PHP:

```bash
cd php && cp .env.example .env && composer install && npm install
php artisan key:generate && php artisan migrate --seed
composer run dev       # http://localhost:8001
```

Rust:

```bash
cd rust && cp .env.example .env && npm install
laravel key:generate && laravel migrate && laravel db:seed
laravel dev            # http://localhost:8000
```

Go:

```bash
cd go && cp .env.example .env && npm install
laravel key:generate && laravel migrate && laravel db:seed
laravel dev            # http://localhost:8002
```

## Using Postgres instead of SQLite

Each Laravel app also includes the Postgres driver. Create an empty database, point the app at it in `.env`, then migrate and seed as above:

- PHP: `DB_CONNECTION=pgsql`, `DB_HOST=127.0.0.1`, `DB_PORT=5432`, `DB_DATABASE=chirper`, `DB_USERNAME=postgres`, `DB_PASSWORD=`
- Rust: `DB_CONNECTION=postgres` and `DATABASE_URL=postgres://postgres@127.0.0.1/chirper`
- Go: `DATABASE_URL=postgres://postgres@127.0.0.1/chirper` (the driver follows the URL scheme)

PHP needs the `pdo_pgsql` extension. The Docker images in each app folder include it.

## Running the tests

Each Laravel app has the same 15 feature tests. Run the setup above first, so each app has a `.env` with a key.

```bash
cd php && npm run build && php artisan test
```

```bash
cd rust && cargo test
```

```bash
cd go && go test ./...
```

The PHP suite needs the frontend built first, because its page tests read Vite's manifest.

The ASP.NET Core MVC app has the same 15 tests plus checks of the Laravel behavior it reproduces (CSRF, cookies, sessions, validation). It needs only the .NET 11 SDK; each test uses its own temporary SQLite database and a stand-in Vite manifest.

```bash
cd dotnet && dotnet test --project tests
```

## Things to know

- Laravel for Rust and Laravel for Go are in beta, so their APIs may change.
- The Go app's welcome page and `/api/version` report `0.1.0`, not `0.2.0`. That's a bug in `go.laravel.com` v0.2.0, whose version constant was never bumped, not something in this app.
- [SPEC.md](SPEC.md) lists every place the apps differ and why.

## Benchmarks

See the [ASP.NET Core MVC, Rust, and Go benchmark](benchmarks/README.md#aspnet-core-mvc-rust-and-go) and the [original Laravel benchmarks](benchmarks/README.md#results).

## License

[MIT](LICENSE). The `rust/` and `go/` folders also keep the `LICENSE.md` their Laravel starters ship with.

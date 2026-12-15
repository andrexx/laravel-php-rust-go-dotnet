# Benchmarks

Load tests and build timings for Chirper. Each comparison runs its servers one at a time on the same machine in Docker.

## ASP.NET Core MVC, Rust, and Go

The three-app run uses ASP.NET Core MVC 11.0.1, Laravel for Rust 0.1.3, and Laravel for Go 0.2.0. It uses the same authenticated HTML feed and JSON post workload as the original harness. The harness checks that the full HTML response embeds all 50 seeded chirps before warming up each server.

The MVC app reuses the registration, login, and feed React pages from the Go app. All three apps reach the database through their framework's model layer: EF Core in the MVC app, and the Eloquent-style models of Laravel for Rust and Go. Each loads the feed by eager-loading every chirp's author, and loads whole rows into model objects before shaping the page props. EF Core fetches the authors with a `JOIN` in the same query; Rust and Go fetch them with a second query.

All three apps do the same session work on each authenticated request. They read the session, load the user, and write the session back: in database mode as an update of the indexed `sessions` row, in cookie mode as a re-encrypted cookie. Each response also carries a fresh `XSRF-TOKEN` cookie. With one shared login, database-mode connections contend on that one row.

Each app has at most 10 Postgres connections. Rust and Go use 10 by default; the harness caps Npgsql, whose default is 100, with `MaxPoolSize=10`. With 100 allowed, all 50 load connections reached Postgres and queued on the shared session row, which halved the MVC app's database-session throughput.

Build all three images from the repository root. The commands use oha in Docker and work on macOS with OrbStack and on Linux:

```bash
docker build -t chirper-rust:bench rust
docker build -t chirper-go:bench go
docker build -f dotnet/Dockerfile -t chirper-dotnet:bench .

for sessions in cookie database; do
    BENCH_APPS=dotnet,rust,go DATABASE=postgres SESSION_DRIVER="$sessions" \
        DURATION=10s LOAD_CPUS=8-11 LOAD_IMAGE=ghcr.io/hatoo/oha:1.17.0 \
        benchmarks/scripts/run.sh 3
done
```

The example gives the app CPUs 2–3, Postgres CPUs 4–5 and oha CPUs 8–11. Adjust these CPU sets for the Docker host. `DATABASE=sqlite` uses SQLite. `LOAD_IMAGE` uses one shared login and drives traffic over the Docker bridge.

### December 14, 2026 results

Apple M4 Pro, ARM64 Docker through OrbStack, and Postgres 18.7. Each server had two vCPUs and 512 MiB, and at most 10 Postgres connections. Each figure is the median of three 10-second trials at 50 connections. The authenticated trials used one shared login.

| Sessions | Workload (requests/s) | ASP.NET Core MVC | Laravel Rust | Laravel Go |
|---|---|---:|---:|---:|
| Cookie | Authenticated feed | 11,718 | 8,069 | 5,353 |
| Cookie | Insert and redirect | 6,681 | 9,716 | 6,142 |
| Database | Authenticated feed | 1,857 | 2,174 | 2,103 |
| Database | Insert and redirect | 1,183 | 1,139 | 1,495 |

With cookie sessions, the MVC app served the feed about 45% faster than Rust, and Rust led inserts by about 45%. With database sessions, the shared session row limits all three apps. Rust and Go served the feed about 15% faster than the MVC app, and the insert results varied more between trials than between apps. The MVC app used the most memory, about 190–220 MiB at peak against Rust's 39 MiB and Go's 25 MiB, and took about 630 ms to start against about 200 ms.

The [cookie-session report](results/postgres/2026-12-14-184408-postgres-cookie-sessions/summary.md) and [database-session report](results/postgres/2026-12-14-185334-postgres-database-sessions/summary.md) contain latency, memory, startup, CPU, and the small JSON endpoint results. Each round includes the raw oha data.

#### EF Core compared with hand-written SQL

An earlier version of the MVC app used hand-written ADO.NET queries: a `JOIN` that read only the six columns the feed shows, and single-statement updates and deletes. It ran on the same machine and harness earlier the same day. Those result folders are not kept in the repository.

| Sessions | Workload (requests/s) | ADO.NET | EF Core |
|---|---|---:|---:|
| Cookie | Authenticated feed | 15,176 | 11,718 |
| Cookie | Insert and redirect | 7,029 | 6,681 |
| Database | Authenticated feed | 1,988 | 1,857 |
| Database | Insert and redirect | 1,382 | 1,183 |

EF Core cost about 23% of feed throughput with cookie sessions, where the app does the most work per request. It also raised start-up time from about 340 ms to 630 ms and idle memory from 65 MiB to 80 MiB. With database sessions, the differences are within the spread between trials.

## Original Laravel benchmark method

`scripts/run.sh` starts one server at a time in its production image (the `Dockerfile` in each app folder), pinned to two CPUs with 512 MB of memory and a fresh database: SQLite by default, or with `DATABASE=postgres` a new Postgres 18 container on two CPUs of its own (default settings, 1 GB). The load generator, [oha](https://github.com/hatoo/oha), runs on separate CPUs, or with `LOAD_HOST` on another machine over the LAN. For each server it:

1. Times a cold start: `docker run` until `/up` answers, including the migrations on an empty database.
2. Reads idle memory.
3. Registers five users and posts 50 chirps through the app's own routes, so every server holds the same rows.
4. Runs `GET /api/version` (JSON, no session), `GET /chirps` (logged in, the full HTML feed of 50 chirps) and `POST /chirps` (logged in, insert and redirect) for 20 seconds each at 50 connections, and samples peak memory during the feed test.
5. Holds the feed at a steady 50 requests per second and averages the CPU it uses.

Each run has three rounds and the tables report medians. Every run is repeated with `SESSION_DRIVER=database` (how the apps ship, so each logged-in request also writes its session) and `SESSION_DRIVER=cookie` (the session lives in an encrypted cookie, so a page view only reads).

By default every connection shares one logged-in user. With database sessions that makes all 50 connections rewrite the same session row, so they queue behind each other in a way real traffic from many users wouldn't. `SEPARATE_LOGINS=1` registers one user per connection and runs one single-connection oha per user (`scripts/load-many.sh`), merging their results with `scripts/merge_oha.py`; those p50 and p99 figures are request-weighted averages of the per-connection percentiles. The Postgres database-sessions run uses separate logins with the load generated from a second machine. The other runs use one shared login, with oha on CPUs 8 to 15, which include the hyperthread siblings of the app's CPUs 2 and 3.

PHP runs twice: on FrankenPHP as a normal PHP server, and on FrankenPHP with Laravel Octane, which keeps the app booted between requests. Octane is added only in `scripts/php-octane.Dockerfile`; the PHP app itself doesn't depend on it.

`scripts/build.sh` times cold and incremental builds, binary sizes and each test suite on a clean copy of the branch, without touching your own build caches.

## Hardware and versions

One desktop: AMD Ryzen 9 9900X, 12 cores and 24 threads, Docker 29. Rust 1.100.1 with `laravel-rust` 0.1.3, Go 1.27.4 with `go.laravel.com` v0.2.0, PHP 8.5 with Laravel 13 on FrankenPHP 1.12. Runs from 2026-12-08.

## Results

Requests per second, medians of three rounds.

### Logged-in feed, `GET /chirps`

| Database and sessions | Rust | Go | PHP | PHP + Octane |
|---|---:|---:|---:|---:|
| Postgres, cookie sessions | 6,734 | 5,310 | 262 | 542 |
| SQLite, cookie sessions | 5,868 | 4,475 | 371 | 524 |
| Postgres, database sessions | 3,080 | 2,968 | 232 | 464 |
| SQLite, database sessions | 57 | 109 | 78 | 85 |

### Posting a chirp, `POST /chirps`

| Database and sessions | Rust | Go | PHP | PHP + Octane |
|---|---:|---:|---:|---:|
| Postgres, cookie sessions | 3,332 | 3,286 | 354 | 953 |
| Postgres, database sessions | 1,790 | 1,684 | 288 | 575 |
| SQLite, cookie sessions | 61 | 176 | 83 | 98 |
| SQLite, database sessions | 30 | 86 | 44 | 52 |

On SQLite, Rust answered 1 to 4% of posts with a 500. Its log shows `database is locked` after SQLite's 5 second busy timeout. Laravel for Go turns on SQLite's WAL mode and immediate write transactions by default, and Laravel for Rust 0.1.3 leaves SQLite's rollback journal on, which explains both the errors and Go's faster SQLite writes. On Postgres, no app returned an error.

### Resources (Postgres, cookie sessions)

| | Rust | Go | PHP | PHP + Octane |
|---|---:|---:|---:|---:|
| Idle memory | 16.7 MB | 4.7 MB | 41 MB | 92 MB |
| Peak memory under feed load | 39 MB | 24 MB | 82 MB | 122 MB |
| CPU at a steady 50 req/s on the feed | 3.6% | 4.0% | 38% | 21% |
| Cold start, including migrations | 232 ms | 226 ms | 521 ms | 626 ms |

CPU is Docker's figure, where 100% is one full core. The other runs' resource numbers are in each run's `summary.md` and are close to these.

### Builds and tests

| Step | Rust | Go | PHP |
|---|---:|---:|---:|
| Cold build, dev | 18.8 s | 10.0 s | no compile step |
| Rebuild after a one-line edit, dev | 1.0 s | 1.4 s | none |
| Cold build, release | 51.6 s | same as dev | `composer install` 2.1 s |
| Rebuild after a one-line edit, release | 3.6 s | same as dev | none |
| Server binary | 48 MB | 51 MB | none |
| 15 tests, already compiled | 0.9 s | 0.7 s | 0.5 s |
| Docker image | 239 MB | 243 MB | 946 MB (968 MB with Octane) |

Dependencies were already downloaded, so cold means compiling everything from scratch. The shared frontend builds in about half a second in every app.

## Reading the results

- With database sessions on Postgres, every logged-in request also waits on its session write. Rust and Go drop to about half their cookie-session throughput with CPU to spare, and PHP barely changes, so Rust and Go still serve about 6 to 7 times as many requests as PHP with Octane. On SQLite, which takes one write at a time, every app stays under 110 req/s.
- The cookie-session runs show what each framework does with the same query and page. There, Rust and Go serve roughly 10 to 25 times as many requests as PHP, and Octane gives PHP up to about twice its normal throughput.
- `GET /api/version` returns a few bytes of JSON with no session or database, so it measures little more than the HTTP server. Its numbers are in the raw results, but don't quote them as app performance.
- This is one machine and a small app. Treat the numbers as a comparison of these three apps, not as a general ranking of the languages.

## Running it yourself

```bash
(cd rust && docker build -t chirper-rust:bench .)
(cd go && docker build -t chirper-go:bench .)
(cd php && docker build -t chirper-php:bench .)
(cd php && docker build -t chirper-php-octane:bench -f ../benchmarks/scripts/php-octane.Dockerfile .)
benchmarks/scripts/run.sh 3
SESSION_DRIVER=cookie benchmarks/scripts/run.sh 3
SEPARATE_LOGINS=1 LOAD_HOST=<ssh host> TARGET_HOST=<this machine's LAN IP> DATABASE=postgres benchmarks/scripts/run.sh 3
DATABASE=postgres SESSION_DRIVER=cookie benchmarks/scripts/run.sh 3
benchmarks/scripts/build.sh
```

`run.sh` needs `oha` (`cargo install oha`) and runs about 20 minutes per command. `DURATION`, `CONNECTIONS`, `APP_CPUS`, `LOAD_CPUS`, `DB_CPUS` and `MEMORY` override the defaults. Each run writes a `summary.md`, its setup and the raw oha JSON to `results/<database>/<date>-<run>/`, and `build.sh` writes to `results/builds/`.

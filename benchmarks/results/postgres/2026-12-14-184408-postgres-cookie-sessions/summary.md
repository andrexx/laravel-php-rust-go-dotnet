# Chirper benchmark, 2026-12-14-184408-postgres-cookie-sessions

```
date: 2026-12-14T18:44:08+02:00
host: Apple M4 Pro, macOS 27.2.1
docker: 29.8.2, OrbStack, aarch64, 14 vCPUs
app cpus: 2,3, memory: 512m
load: oha 1.17.0 in ghcr.io/hatoo/oha:1.17.0 on cpus 8-11, Docker bridge
app order: dotnet,rust,go (rotated each round)
logins: one user shared by every connection
duration: 10s, warmup: 10s, connections: 50, rounds: 3, session driver: cookie
database: postgres, postgres:18 on cpus 4,5 with 1 GB, default settings
database version: postgres (PostgreSQL) 18.7 (Debian 18.7-1.pgdg13+5)
dotnet: chirper-dotnet:bench sha256:a8996a0a21d96f93aa75368eb941316c7b4213afd78ff94fb8197d7975f06a49
rust: chirper-rust:bench sha256:d5dadd5126b09de2c7e7f3013219d5e91dcf111da407bd9d9e41b405a2198e40
go: chirper-go:bench sha256:4db77051715435bf59ba9f9861489b7d070641ce82f29e2529686d165e2ad875
```

## GET /api/version (JSON)

| App | Requests/s | p50 ms | p99 ms | Expected status |
|---|---:|---:|---:|---:|
| ASP.NET Core MVC | 199,734 | 0.21 | 0.62 | 100.0% |
| Rust | 171,531 | 0.29 | 0.46 | 100.0% |
| Go | 92,021 | 0.27 | 6.10 | 100.0% |

## GET /chirps (logged in, 50 chirps, full HTML page)

| App | Requests/s | p50 ms | p99 ms | Expected status |
|---|---:|---:|---:|---:|
| ASP.NET Core MVC | 11,718 | 4.02 | 7.80 | 100.0% |
| Rust | 8,069 | 6.17 | 7.86 | 100.0% |
| Go | 5,353 | 8.45 | 23.73 | 100.0% |

## POST /chirps (logged in, insert and redirect)

| App | Requests/s | p50 ms | p99 ms | Expected status |
|---|---:|---:|---:|---:|
| ASP.NET Core MVC | 6,681 | 7.27 | 11.87 | 100.0% |
| Rust | 9,716 | 5.08 | 7.10 | 100.0% |
| Go | 6,142 | 7.19 | 23.85 | 100.0% |

## Resources

| App | Cold start ms | Idle MiB | Peak MiB under feed load | CPU % at 50 req/s on the feed |
|---|---:|---:|---:|---:|
| ASP.NET Core MVC | 634 | 79.4 | 187.2 | 17.9 |
| Rust | 174 | 16.1 | 37.7 | 9.0 |
| Go | 211 | 5.5 | 24.6 | 13.1 |

| App | Postgres CPU % during the feed load test |
|---|---:|
| ASP.NET Core MVC | 135.0 |
| Rust | 44.0 |
| Go | 24.0 |

CPU % is Docker's figure, where 100% is one full core (each container has two).

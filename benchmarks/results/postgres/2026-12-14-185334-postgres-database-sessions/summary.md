# Chirper benchmark, 2026-12-14-185334-postgres-database-sessions

```
date: 2026-12-14T18:53:34+02:00
host: Apple M4 Pro, macOS 27.2.1
docker: 29.8.2, OrbStack, aarch64, 14 vCPUs
app cpus: 2,3, memory: 512m
load: oha 1.17.0 in ghcr.io/hatoo/oha:1.17.0 on cpus 8-11, Docker bridge
app order: dotnet,rust,go (rotated each round)
logins: one user shared by every connection
duration: 10s, warmup: 10s, connections: 50, rounds: 3, session driver: database
database: postgres, postgres:18 on cpus 4,5 with 1 GB, default settings
database version: postgres (PostgreSQL) 18.7 (Debian 18.7-1.pgdg13+5)
dotnet: chirper-dotnet:bench sha256:a8996a0a21d96f93aa75368eb941316c7b4213afd78ff94fb8197d7975f06a49
rust: chirper-rust:bench sha256:d5dadd5126b09de2c7e7f3013219d5e91dcf111da407bd9d9e41b405a2198e40
go: chirper-go:bench sha256:4db77051715435bf59ba9f9861489b7d070641ce82f29e2529686d165e2ad875
```

## GET /api/version (JSON)

| App | Requests/s | p50 ms | p99 ms | Expected status |
|---|---:|---:|---:|---:|
| ASP.NET Core MVC | 195,222 | 0.21 | 0.68 | 100.0% |
| Rust | 174,621 | 0.29 | 0.45 | 100.0% |
| Go | 92,798 | 0.27 | 5.99 | 100.0% |

## GET /chirps (logged in, 50 chirps, full HTML page)

| App | Requests/s | p50 ms | p99 ms | Expected status |
|---|---:|---:|---:|---:|
| ASP.NET Core MVC | 1,857 | 25.83 | 46.90 | 100.0% |
| Rust | 2,174 | 22.23 | 34.38 | 100.0% |
| Go | 2,103 | 22.50 | 48.85 | 100.0% |

## POST /chirps (logged in, insert and redirect)

| App | Requests/s | p50 ms | p99 ms | Expected status |
|---|---:|---:|---:|---:|
| ASP.NET Core MVC | 1,183 | 36.41 | 171.02 | 100.0% |
| Rust | 1,139 | 34.29 | 244.46 | 100.0% |
| Go | 1,495 | 30.46 | 89.69 | 100.0% |

## Resources

| App | Cold start ms | Idle MiB | Peak MiB under feed load | CPU % at 50 req/s on the feed |
|---|---:|---:|---:|---:|
| ASP.NET Core MVC | 620 | 80.8 | 218.0 | 27.9 |
| Rust | 180 | 16.4 | 39.1 | 10.7 |
| Go | 198 | 5.4 | 20.9 | 14.6 |

| App | Postgres CPU % during the feed load test |
|---|---:|
| ASP.NET Core MVC | 53.6 |
| Rust | 48.7 |
| Go | 36.2 |

CPU % is Docker's figure, where 100% is one full core (each container has two).

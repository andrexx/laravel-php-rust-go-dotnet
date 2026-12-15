#!/usr/bin/env bash
# Load-tests the selected servers one at a time in Docker with the same CPUs and memory.
# Usage: [SESSION_DRIVER=cookie] [DATABASE=postgres] benchmarks/scripts/run.sh [rounds]   (build the images first, see benchmarks/README.md)
# BENCH_APPS selects a comma-separated list. LOAD_IMAGE runs oha on the Docker bridge.
# SEPARATE_LOGINS=1 gives every connection its own logged-in user. LOAD_HOST=<ssh host> with TARGET_HOST=<this machine's LAN IP>
# runs the load generator on another machine.
set -euo pipefail

ROUNDS=${1:-3}
DURATION=${DURATION:-30s}
WARMUP=${WARMUP:-10s}
CONNECTIONS=${CONNECTIONS:-50}
APP_CPUS=${APP_CPUS:-2,3}
LOAD_CPUS=${LOAD_CPUS:-8-15}
MEMORY=${MEMORY:-512m}
SESSION_DRIVER=${SESSION_DRIVER:-database}
DATABASE=${DATABASE:-sqlite}
DB_CPUS=${DB_CPUS:-4,5}
POSTGRES_IMAGE=${POSTGRES_IMAGE:-postgres:18}
HOST_PORT=${HOST_PORT:-18100}
RUN_ID=chirper-bench-$$
NETWORK=$RUN_ID
PG_CONTAINER=$RUN_ID-pg
SEPARATE_LOGINS=${SEPARATE_LOGINS:-0}
LOAD_HOST=${LOAD_HOST:-}
TARGET_HOST=${TARGET_HOST:-}
LOAD_IMAGE=${LOAD_IMAGE:-}
REMOTE_DIR=.cache/chirper-bench

APP_NAMES=${BENCH_APPS:-rust,go,php,php-octane}
IFS=, read -r -a selected <<< "$APP_NAMES"
APPS=()
for name in "${selected[@]}"; do
    case $name in
        rust) APPS+=("rust chirper-rust:bench 8000") ;;
        go) APPS+=("go chirper-go:bench 8002") ;;
        dotnet) APPS+=("dotnet chirper-dotnet:bench 8003") ;;
        php) APPS+=("php chirper-php:bench 8001") ;;
        php-octane) APPS+=("php-octane chirper-php-octane:bench 8001") ;;
        *) echo "Unknown app '$name' in BENCH_APPS" >&2; exit 2 ;;
    esac
done
if [ -n "$LOAD_IMAGE" ] && { [ -n "$LOAD_HOST" ] || [ "$SEPARATE_LOGINS" = 1 ]; }; then
    echo "LOAD_IMAGE uses one shared login and cannot be combined with LOAD_HOST or SEPARATE_LOGINS=1" >&2
    exit 2
fi

MESSAGES=(
    "Just shipped my first Laravel app. Feels good."
    "Coffee first, then migrations."
    "Hot take: SQLite is all you need for most side projects."
    "Refactored a 400 line controller into three small ones today."
    "Does anyone else name every test like a full sentence?"
    "Tailwind classes are long but I stopped caring."
    "Writing the tests first actually saved me an hour today."
    "Deploy Friday? Absolutely not."
    "Inertia makes the frontend feel like part of the backend again."
    "Today I learned what a race condition looks like in production. Fun."
)
NAMES=("Ada Lovelace" "Grace Hopper" "Alan Turing" "Linus Torvalds" "Margaret Hamilton")

OUT=${BENCH_OUT:-"$(dirname "$0")/../results/$DATABASE/$(date +%Y-%m-%d-%H%M%S)-$DATABASE-$SESSION_DRIVER-sessions"}
mkdir -p "$OUT"
BASE="http://${TARGET_HOST:-localhost}:$HOST_PORT"
SCRATCH=$(mktemp -d)
JAR="$SCRATCH/cookies.txt"
USERS="$SCRATCH/users.tsv"
SCRIPTS="$(dirname "$0")"

app_container=
app_volume=
sampler=
db_sampler=
cleanup_app() {
    [ -z "$sampler" ] || kill "$sampler" 2>/dev/null || true
    [ -z "$db_sampler" ] || kill "$db_sampler" 2>/dev/null || true
    if [ -n "$app_container" ]; then
        docker rm -f "$app_container" >/dev/null 2>&1 || true
        docker volume rm "$app_volume" >/dev/null 2>&1 || true
        app_container=
    fi
    [ "$DATABASE" != postgres ] || docker rm -fv "$PG_CONTAINER" >/dev/null 2>&1 || true
}
cleanup() {
    cleanup_app
    docker network rm "$NETWORK" >/dev/null 2>&1 || true
    rm -rf "$SCRATCH"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

load() {
    if [ -n "$LOAD_HOST" ]; then
        ssh "$LOAD_HOST" "$(printf '%q ' "$REMOTE_DIR/oha" --no-tui --wait-ongoing-requests-after-deadline --output-format json "$@")"
    elif [ -n "$LOAD_IMAGE" ]; then
        docker run --rm --network "$NETWORK" --cpuset-cpus="$LOAD_CPUS" "$LOAD_IMAGE" \
            --connect-to "${TARGET_HOST:-localhost}:$HOST_PORT:$app_container:$app_port" \
            --no-tui --wait-ongoing-requests-after-deadline --output-format json "$@"
    else
        taskset -c "$LOAD_CPUS" oha --no-tui --wait-ongoing-requests-after-deadline --output-format json "$@"
    fi
}

# One single-connection oha per user in the first <count> lines of $USERS, merged into one result.
load_many() {
    local out=$1 count=$2 tmp
    shift 2
    tmp=$(mktemp -d)
    head -n "$count" "$USERS" > "$tmp/users.tsv"
    if [ -n "$LOAD_HOST" ]; then
        scp -q "$tmp/users.tsv" "$LOAD_HOST:$REMOTE_DIR/users.tsv"
        ssh "$LOAD_HOST" "rm -rf $REMOTE_DIR/out && $(printf '%q ' env OHA="$REMOTE_DIR/oha" "$REMOTE_DIR/load-many.sh" "$REMOTE_DIR/users.tsv" "$REMOTE_DIR/out" "$@")"
        scp -q -r "$LOAD_HOST:$REMOTE_DIR/out" "$tmp/out"
    else
        taskset -c "$LOAD_CPUS" "$SCRIPTS/load-many.sh" "$tmp/users.tsv" "$tmp/out" "$@"
    fi
    python3 "$SCRIPTS/merge_oha.py" "$tmp/out" > "$out"
    rm -rf "$tmp"
}

# A logged-in load test: <out> <connections> <requests a second, 0 for as fast as possible> <oha args...>.
# @XSRF@ in an argument becomes the session's XSRF token.
logged_in() {
    local out=$1 conns=$2 rate=$3
    shift 3
    if [ "$SEPARATE_LOGINS" = 1 ]; then
        local per=()
        [ "$rate" -gt 0 ] && per=(-q "$((rate / conns))")
        load_many "$out" "$conns" "${per[@]+"${per[@]}"}" -H 'Accept: text/html' "$@"
    else
        local token rated=()
        token=$(xsrf)
        [ "$rate" -gt 0 ] && rated=(-q "$rate")
        load -c "$conns" "${rated[@]+"${rated[@]}"}" -H "Cookie: $(cookie_header)" -H 'Accept: text/html' "${@//@XSRF@/$token}" > "$out"
    fi
}

now_ms() { python3 -c 'import time;print(time.monotonic_ns() // 1_000_000)'; }

xsrf() { awk '$6=="XSRF-TOKEN"{print $7}' "$JAR" | python3 -c 'import sys,urllib.parse;print(urllib.parse.unquote(sys.stdin.read().strip()))'; }

post_json() {
    curl -sf --max-time 10 -o /dev/null -c "$JAR" -b "$JAR" -X POST "$BASE$1" \
        -H 'Content-Type: application/json' -H 'Accept: text/html' \
        -H "X-XSRF-TOKEN: $(xsrf)" -H "Origin: $BASE" -H 'Sec-Fetch-Site: same-origin' \
        --data "$2"
}

# Five users each post two chirps. The last user then posts another 40.
seed() {
    local i j
    for i in "${!NAMES[@]}"; do
        rm -f "$JAR"
        curl -sf --max-time 10 -o /dev/null -c "$JAR" -b "$JAR" "$BASE/register"
        post_json /register "{\"name\":\"${NAMES[$i]}\",\"email\":\"user$i@example.com\",\"password\":\"password123\",\"password_confirmation\":\"password123\"}"
        for j in 0 1; do
            post_json /chirps "{\"message\":\"${MESSAGES[$(((i * 2 + j) % 10))]}\"}"
        done
    done
    # Bring the feed to 50 chirps, all posted by the last user.
    for j in $(seq 1 40); do
        post_json /chirps "{\"message\":\"${MESSAGES[$((j % 10))]}\"}"
    done
}

# Registers one user per connection and saves each session's cookie and XSRF token to $USERS.
register_logins() {
    local k
    : > "$USERS"
    for k in $(seq 1 "$CONNECTIONS"); do
        rm -f "$JAR"
        curl -sf --max-time 10 -o /dev/null -c "$JAR" -b "$JAR" "$BASE/register"
        post_json /register "{\"name\":\"Load User $k\",\"email\":\"load$k@example.com\",\"password\":\"password123\",\"password_confirmation\":\"password123\"}"
        printf '%s\t%s\n' "$(cookie_header)" "$(xsrf)" >> "$USERS"
    done
}

cookie_header() { sed 's/^#HttpOnly_//' "$JAR" | awk 'NF>=7 && $1 !~ /^#/ {printf "%s%s=%s", sep, $6, $7; sep="; "}'; }

# Samples the container's CPU and memory once a second until stopped.
sample_stats() {
    while true; do
        docker stats --no-stream --format '{{.CPUPerc}} {{.MemUsage}}' "$1" 2>/dev/null || true
        sleep 1
    done
}

# A fresh Postgres for each server, on its own CPUs, so every app starts from the same empty database.
start_postgres() {
    docker run -d --name "$PG_CONTAINER" --network "$NETWORK" --network-alias bench-pg \
        --cpuset-cpus="$DB_CPUS" --memory=1g \
        -e POSTGRES_PASSWORD=bench -e POSTGRES_DB=chirper "$POSTGRES_IMAGE" >/dev/null
    local deadline=$((SECONDS + 60))
    until docker exec "$PG_CONTAINER" pg_isready -U postgres -d chirper -h 127.0.0.1 >/dev/null 2>&1; do
        if [ "$SECONDS" -ge "$deadline" ]; then
            docker logs --tail 50 "$PG_CONTAINER" >&2
            return 1
        fi
        sleep 0.2
    done
}

database_env() {
    if [ "$DATABASE" != postgres ]; then
        return
    fi
    case $1 in
        rust) echo "-e DB_CONNECTION=postgres -e DATABASE_URL=postgres://postgres:bench@bench-pg/chirper" ;;
        go) echo "-e DATABASE_URL=postgres://postgres:bench@bench-pg/chirper" ;;
        # Npgsql allows 100 connections by default. Cap it at 10 to match the Go and Rust pools.
        dotnet) echo "-e ConnectionStrings__Postgres=Host=bench-pg;Database=chirper;Username=postgres;Password=bench;MaxPoolSize=10" ;;
        *) echo "-e DB_CONNECTION=pgsql -e DB_HOST=bench-pg -e DB_PORT=5432 -e DB_DATABASE=chirper -e DB_USERNAME=postgres -e DB_PASSWORD=bench" ;;
    esac
}

run_app() {
    local name=$1 image=$2 port=$3 round=$4 dir="$OUT/$1/round-$4"
    mkdir -p "$dir"
    app_container=$RUN_ID-$name
    app_volume=$app_container-data
    app_port=$port

    local key=
    if [ "$name" != dotnet ]; then
        key=$(docker run --rm "$image" sh -c 'if [ -x ./chirper ]; then ./chirper key:generate --show; else php artisan key:generate --show; fi' 2>/dev/null | tail -1)
    fi

    [ "$DATABASE" = postgres ] && start_postgres

    local started deadline
    started=$(now_ms)
    # shellcheck disable=SC2046
    docker run -d --name "$app_container" --network "$NETWORK" --cpuset-cpus="$APP_CPUS" --memory="$MEMORY" \
        -e APP_KEY="$key" -e APP_URL="$BASE" -e SESSION_DRIVER="$SESSION_DRIVER" $(database_env "${name%%-*}") \
        -v "$app_volume:/app/storage" -p "${TARGET_HOST:-127.0.0.1}:$HOST_PORT:$port" "$image" >/dev/null
    deadline=$((SECONDS + 60))
    until curl -sf --max-time 0.5 -o /dev/null "$BASE/up"; do
        if [ "$SECONDS" -ge "$deadline" ]; then
            docker logs --tail 50 "$app_container" >&2
            return 1
        fi
        sleep 0.02
    done
    echo "$(($(now_ms) - started))" > "$dir/cold-start-ms.txt"

    sleep 5
    docker stats --no-stream --format '{{.MemUsage}}' "$app_container" > "$dir/idle-memory.txt"

    seed
    curl -sf --max-time 10 -b "$JAR" "$BASE/chirps" | \
        python3 "$SCRIPTS/check_feed.py" > "$dir/seed-chirps.txt"
    [ "$SEPARATE_LOGINS" = 1 ] && register_logins

    logged_in /dev/null "$CONNECTIONS" 0 -z "$WARMUP" "$BASE/chirps"

    load -z "$DURATION" -c "$CONNECTIONS" "$BASE/api/version" > "$dir/api-version.json"

    sample_stats "$app_container" > "$dir/feed-stats.txt" &
    sampler=$!
    if [ "$DATABASE" = postgres ]; then
        sample_stats "$PG_CONTAINER" > "$dir/feed-db-stats.txt" &
        db_sampler=$!
    fi
    logged_in "$dir/feed.json" "$CONNECTIONS" 0 -z "$DURATION" "$BASE/chirps"
    kill "$sampler" $db_sampler 2>/dev/null || true
    wait "$sampler" $db_sampler 2>/dev/null || true
    sampler=
    db_sampler=

    sample_stats "$app_container" > "$dir/steady-stats.txt" &
    sampler=$!
    logged_in "$dir/steady.json" 10 50 -z "$DURATION" "$BASE/chirps"
    kill "$sampler" 2>/dev/null || true
    wait "$sampler" 2>/dev/null || true
    sampler=

    logged_in "$dir/post.json" "$CONNECTIONS" 0 -z "$DURATION" -m POST -r 0 \
        -H 'Content-Type: application/json' -H 'X-XSRF-TOKEN: @XSRF@' -H "Origin: $BASE" -H 'Sec-Fetch-Site: same-origin' \
        -d '{"message":"Benchmarking the write path."}' "$BASE/chirps"

    cleanup_app
}

{
    echo "date: $(date -Iseconds)"
    if [ "$(uname -s)" = Darwin ]; then
        echo "host: $(sysctl -n machdep.cpu.brand_string), macOS $(sw_vers -productVersion)"
    else
        echo "host: $(lscpu | awk -F: '/Model name/{gsub(/^ +/,"",$2); print $2}'), $(nproc) threads"
    fi
    echo "docker: $(docker info --format '{{.ServerVersion}}, {{.OperatingSystem}}, {{.Architecture}}, {{.NCPU}} vCPUs')"
    echo "app cpus: $APP_CPUS, memory: $MEMORY"
    if [ -n "$LOAD_HOST" ]; then
        echo "load: oha on $LOAD_HOST over the LAN"
    elif [ -n "$LOAD_IMAGE" ]; then
        echo "load: $(docker run --rm "$LOAD_IMAGE" --version) in $LOAD_IMAGE on cpus $LOAD_CPUS, Docker bridge"
    else
        echo "load: $(oha --version) on cpus $LOAD_CPUS"
    fi
    echo "app order: $APP_NAMES (rotated each round)"
    echo "logins: $([ "$SEPARATE_LOGINS" = 1 ] && echo "one user per connection" || echo "one user shared by every connection")"
    echo "duration: $DURATION, warmup: $WARMUP, connections: $CONNECTIONS, rounds: $ROUNDS, session driver: $SESSION_DRIVER"
    echo "database: $DATABASE$([ "$DATABASE" = postgres ] && echo ", $POSTGRES_IMAGE on cpus $DB_CPUS with 1 GB, default settings")"
    if [ "$DATABASE" = postgres ]; then
        echo "database version: $(docker run --rm "$POSTGRES_IMAGE" postgres --version)"
    fi
    for app in "${APPS[@]}"; do
        read -r name image _ <<< "$app"
        echo "$name: $image $(docker image inspect "$image" --format '{{.Id}}')"
    done
} > "$OUT/setup.txt"

docker network create "$NETWORK" >/dev/null

if [ -n "$LOAD_HOST" ]; then
    ssh "$LOAD_HOST" "mkdir -p $REMOTE_DIR"
    scp -q "$(command -v oha)" "$SCRIPTS/load-many.sh" "$LOAD_HOST:$REMOTE_DIR/"
fi

for round in $(seq 1 "$ROUNDS"); do
    for ((index = 0; index < ${#APPS[@]}; index++)); do
        # Rotate the server order so each app runs first once in a three-app, three-round run.
        read -r name image port <<< "${APPS[$(((round - 1 + index) % ${#APPS[@]}))]}"
        echo "round $round: $name"
        run_app "$name" "$image" "$port" "$round"
    done
done

rm -f "$JAR" "$USERS"
[ -n "$LOAD_HOST" ] && ssh "$LOAD_HOST" "rm -rf $REMOTE_DIR"
python3 "$(dirname "$0")/summarize.py" "$OUT" | tee "$OUT/summary.md"

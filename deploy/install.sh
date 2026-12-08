#!/usr/bin/env bash
# install.sh — one-link production installer for Servicedesk.
#
# Usage (tty-safe one-liner — process-substitution keeps stdin on the TTY so
# `read` works during prompts):
#
#     bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/install.sh)
#
# Non-interactive overrides (all optional — prompts fill in the rest):
#
#     DOMAIN=sd.example.com \
#     EMAIL=ops@example.com \
#     SSL=yes \
#     DB_USER=servicedesk_app \
#     DB_PASSWORD=<strong-password-or-empty-to-generate> \
#     INSTALL_DIR=/opt/servicedesk \
#     REPO_URL=https://github.com/404-developer-AI/servicedesk.git \
#     REPO_REF=main \
#     bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/install.sh)
#
# Idempotent: re-running on a healthy install is safe — every step checks
# state before acting. Secrets are only generated on first run; an existing
# /etc/servicedesk/secrets.env is never overwritten.

set -euo pipefail

# ===========================================================================
# Globals + helpers
# ===========================================================================
readonly SECRETS_DIR="/etc/servicedesk"
readonly SECRETS_FILE="${SECRETS_DIR}/secrets.env"
# Non-secret runtime config (TZ, later additions). Split from secrets.env so
# mode 644 is safe — compose bind-mounts both as env_file entries. Keeping the
# two files apart also means `backup.sh` can include env.conf in plain backups
# without ever copying a master-key off the box.
readonly ENV_CONF_FILE="${SECRETS_DIR}/env.conf"
readonly BLOB_ROOT="/var/lib/servicedesk/blobs"
# Shared signal directory for the Let's Encrypt renewal bridge (v0.0.18).
# App container (uid 10001) writes renew.request here; the host-side
# servicedesk-cert-renew.path unit watches, runs certbot, writes renew.status
# back. Bind-mounted into the app at the same path so Options.SignalDirectory
# matches inside + outside the container.
readonly CERT_RENEW_DIR="/var/lib/servicedesk/cert-renew"
# Extra nginx sites (server blocks of other apps on this host), mounted
# read-only into the nginx container; created here, contents never touched.
readonly NGINX_SITES_DIR="${SECRETS_DIR}/nginx-sites.d"
# Shared external Docker network nginx joins next to its own; other apps
# attach their container to it. Must match docker-compose.yml.
readonly EDGE_NETWORK="edge"
readonly SUMMARY_FILE="/root/servicedesk-install-summary.txt"
readonly INSTALL_DIR_DEFAULT="/opt/servicedesk"
readonly REPO_URL_DEFAULT="https://github.com/404-developer-AI/servicedesk.git"
readonly REPO_REF_DEFAULT="main"
readonly PG_APP_DB="servicedesk"
readonly PG_VERSION_TARGET="16"
# Connection budget (v0.0.99): max_connections written into the managed
# postgresql.conf block; the app's Npgsql pool default is documented next to
# it (DependencyInjection.ApplyPoolLimits) so the two numbers stay in view.
readonly PG_MAX_CONNECTIONS="200"
readonly PG_APP_MAX_POOL_SIZE="80"
# Server tuning (v0.0.101): memory/planner values are derived from host RAM
# by compute_pg_tuning() (Postgres ships spinning-disk, 128 MB defaults). Any
# of them can be pinned via env: PG_SHARED_BUFFERS, PG_EFFECTIVE_CACHE_SIZE,
# PG_WORK_MEM, PG_MAINTENANCE_WORK_MEM, PG_RANDOM_PAGE_COST,
# PG_EFFECTIVE_IO_CONCURRENCY, PG_LOG_MIN_DURATION_MS. pg_stat_statements is
# preloaded so slow queries can be inspected on the host (see runbook).
readonly PG_LOG_MIN_DURATION_MS_DEFAULT="500"
# Must match the subnet pinned in deploy/docker-compose.yml. Hardcoded in both
# places because install.sh writes the pg_hba rule BEFORE the compose network
# exists — we cannot query docker for it yet.
readonly COMPOSE_SUBNET="172.28.0.0/16"
readonly COMPOSE_GATEWAY="172.28.0.1"

# Color output — auto-disabled when stdout is not a TTY.
if [[ -t 1 ]]; then
    readonly C_RED=$'\e[31m'
    readonly C_GREEN=$'\e[32m'
    readonly C_YELLOW=$'\e[33m'
    readonly C_BLUE=$'\e[34m'
    readonly C_BOLD=$'\e[1m'
    readonly C_RESET=$'\e[0m'
else
    readonly C_RED="" C_GREEN="" C_YELLOW="" C_BLUE="" C_BOLD="" C_RESET=""
fi

log()   { printf "%s[i]%s %s\n" "$C_BLUE" "$C_RESET" "$*"; }
ok()    { printf "%s[✓]%s %s\n" "$C_GREEN" "$C_RESET" "$*"; }
warn()  { printf "%s[!]%s %s\n" "$C_YELLOW" "$C_RESET" "$*"; }
die()   { printf "%s[✗] %s%s\n" "$C_RED" "$*" "$C_RESET" >&2; exit 1; }
hr()    { printf "%s%s%s\n" "$C_BOLD" "─────────────────────────────────────────────────────────────" "$C_RESET"; }

# ===========================================================================
# prompt helpers
# ===========================================================================
# prompt_default VAR "question" "default"
prompt_default() {
    local __var=$1; local __q=$2; local __def=$3
    if [[ -n "${!__var:-}" ]]; then
        log "Using ${__var} from environment: ${!__var}"
        return
    fi
    local __ans
    read -rp "${C_BOLD}${__q}${C_RESET} [${__def}]: " __ans </dev/tty
    printf -v "$__var" '%s' "${__ans:-$__def}"
}

# prompt_yesno VAR "question" "Y|N"
prompt_yesno() {
    local __var=$1; local __q=$2; local __def=$3
    if [[ -n "${!__var:-}" ]]; then
        log "Using ${__var} from environment: ${!__var}"
        return
    fi
    local __hint; [[ "$__def" == "Y" ]] && __hint="Y/n" || __hint="y/N"
    local __ans
    read -rp "${C_BOLD}${__q}${C_RESET} [${__hint}]: " __ans </dev/tty
    __ans=${__ans:-$__def}
    case "${__ans,,}" in
        y|yes) printf -v "$__var" 'yes' ;;
        n|no)  printf -v "$__var" 'no'  ;;
        *) die "Invalid answer '${__ans}' — expected y or n." ;;
    esac
}

# prompt_password VAR "question" — hidden input + confirm if not env-provided.
prompt_password() {
    local __var=$1; local __q=$2
    if [[ -n "${!__var:-}" ]]; then
        log "Using ${__var} from environment (hidden)."
        return
    fi
    local __p1 __p2
    while true; do
        read -rsp "${C_BOLD}${__q}${C_RESET} (enter = auto-generate): " __p1 </dev/tty; echo
        if [[ -z "$__p1" ]]; then
            __p1="$(openssl rand -base64 32 | tr -d '\n/+=' | head -c 32)"
            log "Generated strong password (32 chars)."
            printf -v "$__var" '%s' "$__p1"
            return
        fi
        read -rsp "Confirm: " __p2 </dev/tty; echo
        if [[ "$__p1" == "$__p2" ]]; then
            printf -v "$__var" '%s' "$__p1"
            return
        fi
        warn "Passwords do not match — try again."
    done
}

# ===========================================================================
# 1. check_os + root
# ===========================================================================
check_os_and_root() {
    [[ $EUID -eq 0 ]] || die "install.sh must run as root (try: sudo bash <(curl …))"

    [[ -f /etc/os-release ]] || die "/etc/os-release not found — only Ubuntu LTS is supported."
    . /etc/os-release
    case "${ID:-}:${VERSION_ID:-}" in
        ubuntu:22.04|ubuntu:24.04) ok "Ubuntu ${VERSION_ID} detected." ;;
        *) die "Unsupported OS: ${PRETTY_NAME:-unknown}. Require Ubuntu 22.04 or 24.04." ;;
    esac
}

# ===========================================================================
# 1b. verify the clock — apt + TLS + Let's Encrypt all refuse to work with
#     a skewed system clock. Fresh VPSes frequently boot with the clock set
#     to their hypervisor host's time and need a few seconds for NTP to
#     converge.
# ===========================================================================
check_clock() {
    local synced
    synced="$(timedatectl show --property=NTPSynchronized --value 2>/dev/null || echo no)"
    if [[ "$synced" == "yes" ]]; then
        ok "System clock is NTP-synchronized."
        return
    fi

    warn "System clock is NOT NTP-synchronized — this breaks apt + TLS + Let's Encrypt."
    log "Enabling systemd-timesyncd and waiting up to 30s for sync …"
    timedatectl set-ntp true >/dev/null 2>&1 || true
    systemctl restart systemd-timesyncd >/dev/null 2>&1 || true

    for i in $(seq 1 15); do
        sleep 2
        synced="$(timedatectl show --property=NTPSynchronized --value 2>/dev/null || echo no)"
        if [[ "$synced" == "yes" ]]; then
            ok "Clock converged after $((i*2))s."
            return
        fi
    done

    die "Clock did not sync within 30s. Fix manually then re-run install.sh:
    sudo apt install -y chrony && sudo systemctl enable --now chrony
    # wait for: chronyc sources → should show a '*' next to a server"
}

# ===========================================================================
# 2. prompts
# ===========================================================================
collect_prompts() {
    hr
    log "${C_BOLD}Servicedesk installer — gathering configuration${C_RESET}"
    hr

    prompt_yesno SSL "Enable TLS via Let's Encrypt?" "Y"
    if [[ "$SSL" == "yes" ]]; then
        prompt_default DOMAIN "Public domain (A-record must already point to this host)" "servicedesk.example.com"
        prompt_default EMAIL  "Email for Let's Encrypt expiry notices" "admin@${DOMAIN}"
    else
        prompt_default DOMAIN "Public hostname or IP (for reverse proxy)" "$(hostname -f 2>/dev/null || echo "localhost")"
        EMAIL="${EMAIL:-disabled@example.com}"
    fi

    prompt_default DB_USER "Postgres app role" "servicedesk_app"
    prompt_password DB_PASSWORD "App-database password"

    INSTALL_DIR="${INSTALL_DIR:-$INSTALL_DIR_DEFAULT}"
    REPO_URL="${REPO_URL:-$REPO_URL_DEFAULT}"
    REPO_REF="${REPO_REF:-$REPO_REF_DEFAULT}"

    hr
    log "Configuration summary:"
    printf "  Domain:       %s\n" "$DOMAIN"
    printf "  SSL:          %s\n" "$SSL"
    [[ "$SSL" == "yes" ]] && printf "  Email:        %s\n" "$EMAIL"
    printf "  DB user:      %s\n" "$DB_USER"
    printf "  DB password:  %s\n" "********"
    printf "  Install dir:  %s\n" "$INSTALL_DIR"
    printf "  Repo:         %s @ %s\n" "$REPO_URL" "$REPO_REF"
    hr

    local confirm="${CONFIRM:-}"
    if [[ -z "$confirm" ]]; then
        read -rp "${C_BOLD}Proceed with install?${C_RESET} [Y/n]: " confirm </dev/tty
        confirm="${confirm:-Y}"
    fi
    [[ "${confirm,,}" == "y" || "${confirm,,}" == "yes" ]] || die "Aborted by user."
}

# ===========================================================================
# 3. install docker
# ===========================================================================
install_docker() {
    if command -v docker >/dev/null 2>&1 && docker compose version >/dev/null 2>&1; then
        ok "Docker + compose already present — skipping install."
        return
    fi
    log "Installing Docker + compose plugin from get.docker.com …"
    curl -fsSL https://get.docker.com | sh
    systemctl enable --now docker
    ok "Docker installed."
}

# ===========================================================================
# 4. install postgres (native on host)
# ===========================================================================
install_postgres() {
    if command -v psql >/dev/null 2>&1 && systemctl is-active --quiet postgresql; then
        ok "PostgreSQL already installed and running."
        return
    fi
    log "Installing PostgreSQL ${PG_VERSION_TARGET} …"
    apt-get update -qq
    apt-get install -y -qq "postgresql-${PG_VERSION_TARGET}" postgresql-client
    systemctl enable --now postgresql
    ok "PostgreSQL installed."
}

# ===========================================================================
# 4b. derive Postgres memory/planner tuning from host RAM (v0.0.101)
#     Postgres shares the host with the app container, so the shares are
#     conservative: shared_buffers 25% (cap 8 GB), effective_cache_size 75%,
#     maintenance_work_mem RAM/16 (64 MB–1 GB), work_mem 16 MB. SSD-class
#     storage is assumed (random_page_cost 1.1, effective_io_concurrency
#     200); pin PG_RANDOM_PAGE_COST=4 for spinning disks.
# ===========================================================================
compute_pg_tuning() {
    local mem_mb
    mem_mb=$(awk '/MemTotal/ {print int($2/1024)}' /proc/meminfo 2>/dev/null || echo 2048)
    [[ "$mem_mb" =~ ^[0-9]+$ ]] && (( mem_mb > 0 )) || mem_mb=2048

    local sb=$(( mem_mb / 4 ));    (( sb < 128 )) && sb=128;  (( sb > 8192 )) && sb=8192
    local ec=$(( mem_mb * 3 / 4 )); (( ec < 512 )) && ec=512
    local mw=$(( mem_mb / 16 ));   (( mw < 64 ))  && mw=64;   (( mw > 1024 )) && mw=1024

    PG_SHARED_BUFFERS="${PG_SHARED_BUFFERS:-${sb}MB}"
    PG_EFFECTIVE_CACHE_SIZE="${PG_EFFECTIVE_CACHE_SIZE:-${ec}MB}"
    PG_WORK_MEM="${PG_WORK_MEM:-16MB}"
    PG_MAINTENANCE_WORK_MEM="${PG_MAINTENANCE_WORK_MEM:-${mw}MB}"
    PG_RANDOM_PAGE_COST="${PG_RANDOM_PAGE_COST:-1.1}"
    PG_EFFECTIVE_IO_CONCURRENCY="${PG_EFFECTIVE_IO_CONCURRENCY:-200}"
    PG_LOG_MIN_DURATION_MS="${PG_LOG_MIN_DURATION_MS:-${PG_LOG_MIN_DURATION_MS_DEFAULT}}"
    log "Postgres tuning for ${mem_mb} MB RAM: shared_buffers=${PG_SHARED_BUFFERS} effective_cache_size=${PG_EFFECTIVE_CACHE_SIZE} work_mem=${PG_WORK_MEM} maintenance_work_mem=${PG_MAINTENANCE_WORK_MEM} random_page_cost=${PG_RANDOM_PAGE_COST}"
}

# ===========================================================================
# 5. configure listen_addresses + pg_hba for the docker bridge
# ===========================================================================
configure_postgres_listen() {
    local pg_conf pg_hba
    pg_conf=$(sudo -u postgres psql -tAc "SHOW config_file")
    pg_hba=$(sudo -u postgres psql -tAc "SHOW hba_file")
    local begin="# >>> servicedesk-managed — do not edit between these markers"
    local end="# <<< servicedesk-managed"

    # Strip any previous servicedesk-managed block so re-runs (and upgrades
    # of install.sh across versions) land on the current policy instead of
    # appending a new block each time. Uses in-place sed; the `\` in the
    # range is the actual regex character class.
    strip_managed_block() {
        local f=$1
        [[ -f "$f" ]] || return 0
        sed -i "/${begin}/,/${end}/d" "$f"
    }

    strip_managed_block "$pg_conf"
    strip_managed_block "$pg_hba"

    # listen_addresses='*' + strict pg_hba is the standard dockerised pattern.
    # pg_hba is the real auth gate; '*' only widens *which interfaces Postgres
    # binds to*, not *who can authenticate*. External firewalls (UFW, cloud
    # provider security groups) should still block 5432 from the WAN — the
    # runbook covers this.
    # Any preload libraries the operator already configured must be kept —
    # shared_preload_libraries is a single list, last occurrence wins.
    local preload existing_preload
    existing_preload=$(sudo -u postgres psql -tAc "SHOW shared_preload_libraries" 2>/dev/null | tr -d ' ')
    if [[ -z "$existing_preload" ]]; then
        preload="pg_stat_statements"
    elif [[ ",${existing_preload}," == *",pg_stat_statements,"* ]]; then
        preload="$existing_preload"
    else
        preload="${existing_preload},pg_stat_statements"
    fi

    compute_pg_tuning
    log "Writing postgresql.conf servicedesk-managed block …"
    cat >> "$pg_conf" <<EOF

${begin}
# Listen on all interfaces so the docker-compose bridge (subnet pinned in
# deploy/docker-compose.yml to ${COMPOSE_SUBNET}) can reach us. Auth is enforced
# by the host-rule below in pg_hba.conf.
listen_addresses = '*'
# Connection budget (v0.0.99). The Postgres default (100, minus 3 reserved for
# superusers) equals Npgsql's default pool size, so a busy app alone could hit
# "53300 remaining connection slots are reserved". The app pins its pool to
# ${PG_APP_MAX_POOL_SIZE} (override: SERVICEDESK_Database__MaxPoolSize); ${PG_MAX_CONNECTIONS} leaves
# headroom for pgAdmin, backups and a second app instance during an update.
max_connections = ${PG_MAX_CONNECTIONS}
# Memory / planner tuning (v0.0.101), derived from host RAM by install.sh
# (env overrides: PG_SHARED_BUFFERS, PG_EFFECTIVE_CACHE_SIZE, PG_WORK_MEM,
# PG_MAINTENANCE_WORK_MEM, PG_RANDOM_PAGE_COST, PG_EFFECTIVE_IO_CONCURRENCY).
shared_buffers = ${PG_SHARED_BUFFERS}
effective_cache_size = ${PG_EFFECTIVE_CACHE_SIZE}
work_mem = ${PG_WORK_MEM}
maintenance_work_mem = ${PG_MAINTENANCE_WORK_MEM}
random_page_cost = ${PG_RANDOM_PAGE_COST}
effective_io_concurrency = ${PG_EFFECTIVE_IO_CONCURRENCY}
wal_compression = on
# Observability (v0.0.101): pg_stat_statements for "which queries are slow",
# plus statements slower than PG_LOG_MIN_DURATION_MS ms in the Postgres log.
shared_preload_libraries = '${preload}'
pg_stat_statements.track = top
log_min_duration_statement = ${PG_LOG_MIN_DURATION_MS}
${end}
EOF

    log "Writing pg_hba.conf servicedesk-managed block (subnet ${COMPOSE_SUBNET}) …"
    cat >> "$pg_hba" <<EOF

${begin}
# Allow the app container on the pinned compose bridge. scram-sha-256 only;
# no 'trust' lines ever. The 'md5' method is deprecated and explicitly avoided.
host    ${PG_APP_DB}   ${DB_USER}   ${COMPOSE_SUBNET}   scram-sha-256
${end}
EOF

    # listen_addresses, max_connections, shared_buffers and
    # shared_preload_libraries are *restart-only* parameters — reload does NOT
    # apply them. Always restart after we've (re)written the block.
    log "Restarting postgresql to apply listen_addresses + hba + tuning …"
    systemctl restart postgresql

    # Verify Postgres is accepting TCP connections from a bridge-local address.
    # pg_isready over 127.0.0.1 proves the listener is up; the actual hba
    # rule is exercised later when the app container authenticates.
    if ! pg_isready -h 127.0.0.1 -p 5432 -t 5 >/dev/null 2>&1; then
        die "Postgres is not accepting connections on 127.0.0.1:5432 after restart.
    Check: systemctl status postgresql
    Check: sudo -u postgres psql -tAc 'SHOW listen_addresses'
    Expected listen_addresses: *"
    fi
    ok "Postgres listen (='*') + hba (${COMPOSE_SUBNET}) configured."
}

# ===========================================================================
# 6. create role + database (idempotent, separate psql-calls — CREATE DATABASE
#    cannot run in a transaction block)
# ===========================================================================
setup_postgres_role_and_db() {
    local exists
    exists=$(sudo -u postgres psql -tAc "SELECT 1 FROM pg_roles WHERE rolname='${DB_USER}'")
    if [[ "$exists" != "1" ]]; then
        log "Creating Postgres role ${DB_USER} …"
        sudo -u postgres psql -c "CREATE ROLE \"${DB_USER}\" WITH LOGIN PASSWORD '${DB_PASSWORD}';"
    else
        log "Role ${DB_USER} already exists — resetting password to match prompt value."
        sudo -u postgres psql -c "ALTER ROLE \"${DB_USER}\" WITH LOGIN PASSWORD '${DB_PASSWORD}';"
    fi

    exists=$(sudo -u postgres psql -tAc "SELECT 1 FROM pg_database WHERE datname='${PG_APP_DB}'")
    if [[ "$exists" != "1" ]]; then
        log "Creating database ${PG_APP_DB} owned by ${DB_USER} …"
        sudo -u postgres psql -c "CREATE DATABASE ${PG_APP_DB} OWNER \"${DB_USER}\";"
    else
        log "Database ${PG_APP_DB} already exists — leaving untouched."
    fi

    log "Locking down schema public …"
    sudo -u postgres psql -d "${PG_APP_DB}" -c "REVOKE ALL ON SCHEMA public FROM PUBLIC;" >/dev/null
    sudo -u postgres psql -d "${PG_APP_DB}" -c "GRANT USAGE, CREATE ON SCHEMA public TO \"${DB_USER}\";" >/dev/null

    # pg_stat_statements needs superuser to install; the app role deliberately
    # is not one, so it lives here instead of in DatabaseBootstrapper. The
    # library was preloaded in configure_postgres_listen (restart done there).
    log "Enabling pg_stat_statements in ${PG_APP_DB} …"
    sudo -u postgres psql -d "${PG_APP_DB}" -c "CREATE EXTENSION IF NOT EXISTS pg_stat_statements;" >/dev/null         || warn "pg_stat_statements could not be created — slow-query inspection unavailable (non-fatal)."

    # v0.1.24 — read-only access to PostgreSQL's statistics views for
    # Settings → Performance (predefined role: no write rights, no superuser).
    sudo -u postgres psql -d "${PG_APP_DB}" -c "GRANT pg_monitor TO \"${DB_USER}\";" >/dev/null \
        || warn "Could not grant pg_monitor to ${DB_USER} — the Performance page shows limited database statistics (non-fatal)."

    ok "Postgres role + database ready."
}

# ===========================================================================
# 7. generate secrets.env (skip if file already exists — protects reruns)
# ===========================================================================
generate_secrets_env() {
    mkdir -p "$SECRETS_DIR"

    if [[ -f "$SECRETS_FILE" ]]; then
        ok "${SECRETS_FILE} already exists — leaving untouched (delete it first if you want to regenerate)."
        return
    fi

    log "Generating ${SECRETS_FILE} …"
    local hash_key master_key
    hash_key="$(openssl rand -base64 32)"
    master_key="$(openssl rand -base64 32)"

    local tmp
    tmp="$(mktemp)"
    cat > "$tmp" <<EOF
# Servicedesk production secrets — managed by install.sh
# Generated: $(date -u +"%Y-%m-%dT%H:%M:%SZ")
# Mode: 600 root:root. Keep out of git, rsync, or any backup that is not encrypted.

SERVICEDESK_ConnectionStrings__Postgres=Host=${COMPOSE_GATEWAY};Port=5432;Database=${PG_APP_DB};Username=${DB_USER};Password=${DB_PASSWORD}
SERVICEDESK_Audit__HashKey=${hash_key}
SERVICEDESK_DataProtection__MasterKey=${master_key}
EOF
    install -m 600 -o root -g root "$tmp" "$SECRETS_FILE"
    rm -f "$tmp"
    ok "secrets.env written (600 root:root)."
}

# ===========================================================================
# 7b. write /etc/servicedesk/env.conf with the host timezone so the app
#     container's clock (logs, cron, shell) matches the admin's local time.
#     docker-compose picks this up via a second env_file entry.
#
# Why detect and pin, rather than rely on the host? Compose containers default
# to UTC regardless of host TZ — without an explicit env-var every fresh
# install shows UTC timestamps in logs, cron fires in UTC, and the in-app
# clock falls back to UTC too until an admin sets App.TimeZone. Detecting at
# install time makes the common case (admin installs from the host they
# already configured) just work.
# ===========================================================================
generate_env_conf() {
    # Idempotent: existing env.conf is NEVER overwritten (admins may have
    # hand-tuned values). Missing keys are appended so new releases (e.g.
    # v0.0.18's TlsCert keys) land on a re-run without losing customizations.

    local detected=""
    if command -v timedatectl >/dev/null 2>&1; then
        detected="$(timedatectl show --value --property=Timezone 2>/dev/null || true)"
    fi
    if [[ -z "$detected" && -r /etc/timezone ]]; then
        detected="$(tr -d '\n' < /etc/timezone)"
    fi
    if [[ -z "$detected" && -L /etc/localtime ]]; then
        # `readlink -f` resolves the symlink into e.g. /usr/share/zoneinfo/Europe/Brussels.
        local target
        target="$(readlink -f /etc/localtime 2>/dev/null || true)"
        if [[ "$target" == */zoneinfo/* ]]; then
            detected="${target#*/zoneinfo/}"
        fi
    fi
    [[ -n "$detected" ]] || detected="UTC"

    # TlsCert keys: empty when SSL=no so the app's tls-cert card reports
    # "monitoring disabled" instead of flagging a missing cert file.
    local tls_domain="" tls_email=""
    if [[ "$SSL" == "yes" ]]; then
        tls_domain="$DOMAIN"
        tls_email="$EMAIL"
    fi

    if [[ ! -f "$ENV_CONF_FILE" ]]; then
        log "Creating ${ENV_CONF_FILE} (detected TZ=${detected}) …"
        local tmp
        tmp="$(mktemp)"
        cat > "$tmp" <<EOF
# Servicedesk runtime environment — managed by install.sh/update.sh.
# This file is NOT a secret. Mode 644 so backup.sh can copy it freely.
# Edit values by re-running install.sh (which is idempotent), by rewriting
# this file and running \`docker compose up -d app\`, or by editing in place
# and (for cert renewal) \`systemctl restart servicedesk-cert-renew.path\`.

# IANA time-zone id. Sets the container's clock (TZ env-var). The UI time
# zone can be overridden independently via the \`App.TimeZone\` setting in
# Settings → General; when that setting is empty the UI falls back to this.
TZ=${detected}

# TLS certificate monitoring + renewal (v0.0.18 tls-cert health subsystem).
# The app reads fullchain.pem's expiry to drive the Health-page card; the
# host-side servicedesk-cert-renew.service reads the same three keys when
# the admin clicks "Renew now" (webroot challenge, no cron).
# Empty Domain → tls-cert card reports "monitoring disabled".
SERVICEDESK_TlsCert__Domain=${tls_domain}
APP_LE_EMAIL=${tls_email}
APP_INSTALL_DIR=${INSTALL_DIR}

# Lock the Host header at the Kestrel boundary. Without this an attacker can
# send a forged Host header to the backend (e.g. via SSRF) and trigger
# cache-poisoning or password-reset link tampering. Empty = wildcard (the
# appsettings.json default), which is fine in dev but should always be set
# in production.
SERVICEDESK_AllowedHosts=${DOMAIN}

# Break-glass for IP blocking (Settings → IP blocking). If a block ever locks
# admins out, uncomment, then run `docker compose up -d` in ${INSTALL_DIR}
# (recreating the container applies it).
# Every request passes; the block list itself is left untouched.
#SERVICEDESK_Security__IpBlocking__Disabled=true
EOF
        install -m 644 -o root -g root "$tmp" "$ENV_CONF_FILE"
        rm -f "$tmp"
        ok "env.conf written (TZ=${detected}, Domain=${tls_domain:-<none>})."
        return
    fi

    # Append-only backfill: only add keys the existing file does NOT already
    # define. An admin's hand-tuned value always wins over the installer's.
    local added=()
    _append_env_conf_if_missing "TZ"                          "$detected"    added
    _append_env_conf_if_missing "SERVICEDESK_TlsCert__Domain" "$tls_domain"  added
    _append_env_conf_if_missing "APP_LE_EMAIL"                "$tls_email"   added
    _append_env_conf_if_missing "APP_INSTALL_DIR"             "$INSTALL_DIR" added
    _append_env_conf_if_missing "SERVICEDESK_AllowedHosts"    "$DOMAIN"      added

    if [[ ${#added[@]} -eq 0 ]]; then
        ok "${ENV_CONF_FILE} already complete — leaving untouched."
    else
        ok "${ENV_CONF_FILE} backfilled with: ${added[*]}"
    fi
}

# Appends KEY=VALUE to env.conf iff KEY isn't already defined. Adds KEY to
# the `out` name-ref so the caller can report what changed.
_append_env_conf_if_missing() {
    local key=$1 value=$2
    local -n out=$3
    if grep -qE "^${key}=" "$ENV_CONF_FILE" 2>/dev/null; then
        return
    fi
    printf '%s=%s\n' "$key" "$value" >> "$ENV_CONF_FILE"
    out+=("$key")
}

# ===========================================================================
# 8. blob-store directory
# ===========================================================================
prepare_blob_root() {
    if [[ -d "$BLOB_ROOT" ]]; then
        ok "Blob root ${BLOB_ROOT} already exists."
    else
        log "Creating blob root ${BLOB_ROOT} …"
        install -d -m 755 -o 10001 -g 10001 "$BLOB_ROOT"
    fi
}

# ===========================================================================
# 8b. cert-renew signal directory. App writes renew.request here (uid 10001);
#     the host-side systemd.path unit reads + runs certbot. 750 owner=10001
#     so the unprivileged container can write and root/systemd can still
#     watch the directory for inotify events.
# ===========================================================================
prepare_cert_renew_dir() {
    if [[ -d "$CERT_RENEW_DIR" ]]; then
        ok "Cert-renew signal dir ${CERT_RENEW_DIR} already exists."
        # Re-apply ownership in case a previous run created it as root.
        chown 10001:10001 "$CERT_RENEW_DIR"
        chmod 750 "$CERT_RENEW_DIR"
        return
    fi
    log "Creating cert-renew signal dir ${CERT_RENEW_DIR} …"
    install -d -m 750 -o 10001 -g 10001 "$CERT_RENEW_DIR"
}

# ===========================================================================
# 8c. host sharing: extra-sites directory + shared `edge` network. Other apps
#     on this host put their nginx server blocks in NGINX_SITES_DIR and attach
#     their container to EDGE_NETWORK. Both are created when missing and
#     otherwise left alone — the contents belong to those apps.
# ===========================================================================
prepare_host_sharing() {
    if [[ -d "$NGINX_SITES_DIR" ]]; then
        ok "Extra nginx sites dir ${NGINX_SITES_DIR} already exists — contents left as-is."
    else
        log "Creating extra nginx sites dir ${NGINX_SITES_DIR} …"
        install -d -m 755 -o root -g root "$NGINX_SITES_DIR"
    fi
    if docker network inspect "$EDGE_NETWORK" >/dev/null 2>&1; then
        ok "Docker network ${EDGE_NETWORK} already exists."
    else
        log "Creating shared Docker network ${EDGE_NETWORK} …"
        docker network create "$EDGE_NETWORK" >/dev/null
    fi
}

# ===========================================================================
# 9. clone or update the repo at INSTALL_DIR
# ===========================================================================
clone_repo() {
    if [[ ! -d "$INSTALL_DIR/.git" ]]; then
        log "Cloning ${REPO_URL} into ${INSTALL_DIR} …"
        mkdir -p "$(dirname "$INSTALL_DIR")"
        git clone --branch "$REPO_REF" "$REPO_URL" "$INSTALL_DIR"
    else
        log "Repo already present at ${INSTALL_DIR} — fetching refs."
        git -C "$INSTALL_DIR" fetch --tags --quiet
        git -C "$INSTALL_DIR" checkout "$REPO_REF" --quiet
        git -C "$INSTALL_DIR" pull --ff-only --quiet || true
    fi
    ok "Repo at ${INSTALL_DIR} on ${REPO_REF}."
}

# ===========================================================================
# 10. nginx template selection based on SSL choice
# ===========================================================================
select_nginx_template() {
    local src
    if [[ "$SSL" == "yes" ]]; then
        src="${INSTALL_DIR}/deploy/nginx/default.conf.template"
    else
        src="${INSTALL_DIR}/deploy/nginx/default-http-only.conf.template"
    fi
    # The compose file bind-mounts deploy/nginx/default.conf.template. For
    # the http-only path, replace that file with the no-TLS variant so the
    # bind-mount picks up the right config without compose edits.
    local target="${INSTALL_DIR}/deploy/nginx/default.conf.template"
    if [[ "$src" != "$target" ]]; then
        cp -f "$src" "$target"
        ok "Selected http-only nginx template."
    else
        ok "Using TLS nginx template."
    fi
}

# ===========================================================================
# 11. build + start app (pre-certbot, nginx not yet up)
# ===========================================================================
start_app() {
    log "Building servicedesk image (first run: ~3-5 min for node + dotnet) …"
    export APP_VERSION
    APP_VERSION="$(cd "$INSTALL_DIR" && git describe --tags --abbrev=0 2>/dev/null | sed 's/^v//' || echo "0.0.0-install")"
    (cd "$INSTALL_DIR/deploy" && DOMAIN="$DOMAIN" docker compose build app)
    (cd "$INSTALL_DIR/deploy" && DOMAIN="$DOMAIN" docker compose up -d app)
    ok "App container started — waiting for health …"
}

wait_for_app_health() {
    local tries=60
    for ((i=1; i<=tries; i++)); do
        local status
        status="$(docker inspect --format='{{.State.Health.Status}}' servicedesk-app-1 2>/dev/null || echo "starting")"
        if [[ "$status" == "healthy" ]]; then
            ok "App is healthy."
            return
        fi
        sleep 2
    done
    docker logs servicedesk-app-1 | tail -50
    die "App did not become healthy in $((tries*2))s — see log above."
}

# ===========================================================================
# 12. post-install: REVOKE audit_log mutations (the table exists after the
#     first DatabaseBootstrapper run).
# ===========================================================================
post_install_revoke_audit_log() {
    log "Applying audit_log REVOKE (UPDATE/DELETE — tamper-evidence)…"
    sudo -u postgres psql -d "${PG_APP_DB}" -c \
        "REVOKE UPDATE, DELETE ON audit_log FROM \"${DB_USER}\";" >/dev/null
    ok "audit_log is now append-only for the app role."
}

# ===========================================================================
# 12b. post-install: seed App.PublicBaseUrl from the captured DOMAIN + SSL.
#      Intake-form mails (v0.0.19), M365 login callback, and mention-
#      notification CTAs all embed absolute URLs built from this setting.
#      Leaving it empty makes embedded links render as '/path/…' which
#      mail clients can't resolve (Outlook shows 'http:///…').
#
#      Idempotent via WHERE value = '' — an admin override in Settings
#      is never clobbered.
# ===========================================================================
seed_public_base_url() {
    local scheme="http"
    [[ "$SSL" == "yes" ]] && scheme="https"
    local base_url="${scheme}://${DOMAIN}"
    log "Seeding App.PublicBaseUrl (when empty) → ${base_url}"
    sudo -u postgres psql -d "${PG_APP_DB}" -c \
        "UPDATE settings SET value = '${base_url}', updated_utc = now() WHERE key = 'App.PublicBaseUrl' AND value = '';" >/dev/null
    ok "App.PublicBaseUrl backfilled where empty."
}

# ===========================================================================
# 13. first-issue Let's Encrypt cert (only when SSL=yes)
# ===========================================================================
bootstrap_certbot() {
    if [[ "$SSL" != "yes" ]]; then
        log "SSL=no → skipping Let's Encrypt certbot step."
        return
    fi
    # Do we already have a cert?
    if docker run --rm -v servicedesk_certs:/etc/letsencrypt alpine \
           test -f "/etc/letsencrypt/live/${DOMAIN}/fullchain.pem" 2>/dev/null; then
        ok "TLS cert for ${DOMAIN} already present — skipping issue."
        return
    fi
    log "Issuing initial Let's Encrypt cert (standalone, port 80) …"
    log "Temporarily freeing :80 — nginx has not been started yet, so nothing else should hold it."
    # Explicit -p 80:80 because the certbot compose service has no 'ports:'
    # block (it's on-demand only). Without this, certbot's standalone HTTP-01
    # challenge server is unreachable from the internet → validation fails.
    (cd "$INSTALL_DIR/deploy" && docker compose run --rm -p 80:80 --entrypoint certbot certbot \
        certonly --standalone \
        -d "$DOMAIN" \
        --email "$EMAIL" \
        --agree-tos --non-interactive --no-eff-email)
    ok "TLS cert issued for ${DOMAIN}."
}

# ===========================================================================
# 13b. relax Let's Encrypt dir perms so the app container (uid 10001) can read
#      fullchain.pem for the tls-cert health card.
#
# certbot creates `/etc/letsencrypt/live` and `/etc/letsencrypt/archive` as
# 0700 root-only (and the per-domain subdirs same). nginx runs as root inside
# its container so doesn't care, but the app container runs as `sd` (uid
# 10001) and the tls-cert health-card reads the cert's notAfter from inside
# the app — which silently flips to Warning ("not readable") without these
# dirs being traversable.
#
# Idempotent: chmod 0755 on an already-0755 dir is a no-op. fullchain.pem
# itself is 0644 by default (the public cert is not secret); privkey.pem
# stays 0600 root-only — the app never touches it.
# ===========================================================================
relax_letsencrypt_perms() {
    if [[ "$SSL" != "yes" ]]; then
        return
    fi
    log "Relaxing /etc/letsencrypt dir perms (app container needs to read fullchain.pem)…"
    docker run --rm -v servicedesk_certs:/etc/letsencrypt alpine sh -c '
        for top in /etc/letsencrypt/live /etc/letsencrypt/archive; do
            [ -d "$top" ] && chmod 0755 "$top"
            for d in "$top"/*; do
                [ -d "$d" ] && chmod 0755 "$d"
            done
        done
    ' >/dev/null
    ok "letsencrypt dir perms relaxed."
}

# ===========================================================================
# 14. start nginx
# ===========================================================================
start_nginx() {
    log "Starting nginx …"
    (cd "$INSTALL_DIR/deploy" && DOMAIN="$DOMAIN" docker compose up -d nginx)
    ok "nginx started."
}

# ===========================================================================
# 14b. cert-renew systemd units (SSL=yes only).
#
# Installs five files:
#   • /usr/local/sbin/servicedesk-cert-renew.sh   (wrapper script)
#   • /etc/systemd/system/servicedesk-cert-renew.path
#   • /etc/systemd/system/servicedesk-cert-renew.service
#   • /etc/systemd/system/servicedesk-cert-renew-all.service
#   • /etc/systemd/system/servicedesk-cert-renew-all.timer
#
# The path unit watches /var/lib/servicedesk/cert-renew/renew.request. When
# the app container writes that file (via the Health-page "Renew now"-action)
# systemd fires the oneshot service, which runs certbot in the existing
# compose `certs`-profile container and HUPs nginx on success.
#
# The timer runs the same script with --all twice a day: `certbot renew` for
# every certificate in the volume (extra domains from deploy/cert-add.sh
# included), nginx HUP only when one was renewed.
#
# Result: renewal is automatic, with an admin-triggered, audit-logged "Renew
# now" on top; the app container stays unprivileged (no docker socket, no
# setuid helper).
# ===========================================================================
install_cert_renew_units() {
    if [[ "$SSL" != "yes" ]]; then
        log "SSL=no → skipping cert-renew systemd units."
        return
    fi

    local src_dir="${INSTALL_DIR}/deploy/cert-renew"
    [[ -d "$src_dir" ]] || die "Cert-renew source directory missing: ${src_dir}"

    log "Installing servicedesk-cert-renew helper + systemd units …"
    install -m 755 -o root -g root \
        "${src_dir}/servicedesk-cert-renew.sh" \
        "/usr/local/sbin/servicedesk-cert-renew.sh"
    install -m 644 -o root -g root \
        "${src_dir}/servicedesk-cert-renew.path" \
        "/etc/systemd/system/servicedesk-cert-renew.path"
    install -m 644 -o root -g root \
        "${src_dir}/servicedesk-cert-renew.service" \
        "/etc/systemd/system/servicedesk-cert-renew.service"
    install -m 644 -o root -g root \
        "${src_dir}/servicedesk-cert-renew-all.service" \
        "/etc/systemd/system/servicedesk-cert-renew-all.service"
    install -m 644 -o root -g root \
        "${src_dir}/servicedesk-cert-renew-all.timer" \
        "/etc/systemd/system/servicedesk-cert-renew-all.timer"

    systemctl daemon-reload
    systemctl enable --now servicedesk-cert-renew.path >/dev/null
    systemctl enable --now servicedesk-cert-renew-all.timer >/dev/null
    ok "Cert-renew path watcher enabled — \"Renew now\" on the Health page is live."
    ok "Cert-renew timer enabled — every certificate renews automatically (twice daily)."
}

# ===========================================================================
# 15. write human-readable summary + delete-reminder
# ===========================================================================
write_summary() {
    local proto="http"
    [[ "$SSL" == "yes" ]] && proto="https"
    local base_url="${proto}://${DOMAIN}"

    umask 077
    cat > "$SUMMARY_FILE" <<EOF
===========================================================================
Servicedesk install summary — $(date -u +"%Y-%m-%dT%H:%M:%SZ")
===========================================================================

App URL:            ${base_url}
Setup wizard:       ${base_url}/setup
  → Open this URL in a browser to create the first admin account.

Install directory:  ${INSTALL_DIR}
Secrets file:       ${SECRETS_FILE}       (mode 600 root:root)
Runtime env file:   ${ENV_CONF_FILE}       (mode 644 root:root — non-secret, TZ + future runtime knobs)
Summary file:       ${SUMMARY_FILE}       (this file — mode 600 root:root)

Postgres:
  Role:             ${DB_USER}
  Database:         ${PG_APP_DB}
  Password:         ${DB_PASSWORD}
  Connection:       Host=${COMPOSE_GATEWAY};Port=5432;Database=${PG_APP_DB};Username=${DB_USER}

TLS:                ${SSL}
$([[ "$SSL" == "yes" ]] && cat <<TLS_EOF
Let's Encrypt cert: /etc/letsencrypt/live/${DOMAIN}/fullchain.pem (inside certbot volume)
Cert renewal:       automatic, twice daily (servicedesk-cert-renew-all.timer)
                    on demand: Settings → Health → TLS certificate → "Renew now"
                    (backed by servicedesk-cert-renew.path systemd unit)
TLS_EOF
)

Day-to-day operations:
  Update:           bash <(curl -sSL ${REPO_URL%%.git}/raw/${REPO_REF}/deploy/update.sh)
  Backup:           sudo ${INSTALL_DIR}/deploy/backup.sh
  Restore:          sudo ${INSTALL_DIR}/deploy/restore.sh <backup-dir>
  Container status: docker compose -f ${INSTALL_DIR}/deploy/docker-compose.yml ps
  App logs:         docker logs -f servicedesk-app-1
  nginx logs:       docker logs -f servicedesk-nginx-1

Other apps on this host:
  nginx sites:      ${NGINX_SITES_DIR}/*.conf  (apply: sudo ${INSTALL_DIR}/deploy/nginx-reload.sh)
  Docker network:   ${EDGE_NETWORK}  (attach the other app's container)
  Extra cert:       sudo ${INSTALL_DIR}/deploy/cert-add.sh <domain>

===========================================================================
SECURITY — DELETE THIS FILE ONCE YOU HAVE COPIED THE VALUES TO A PASSWORD
MANAGER:

    shred -u ${SUMMARY_FILE}

This file contains the DB password + URLs in plaintext. It is mode 600 and
owned by root, but there is no reason to keep it on disk after setup.
===========================================================================
EOF

    hr
    ok "Install complete."
    hr
    cat "$SUMMARY_FILE"
    hr
    printf "%s⚠  A copy of the above summary is saved to %s.\n" "$C_YELLOW" "$SUMMARY_FILE"
    printf "   Copy the secrets to a password manager, then DELETE the file:\n"
    printf "     %sshred -u %s%s\n" "$C_BOLD" "$SUMMARY_FILE" "$C_RESET"
    hr
}

# ===========================================================================
# main
# ===========================================================================
main() {
    hr
    log "${C_BOLD}Servicedesk installer${C_RESET}"
    hr

    check_os_and_root
    check_clock
    collect_prompts
    install_docker
    install_postgres
    configure_postgres_listen
    setup_postgres_role_and_db
    generate_secrets_env
    generate_env_conf
    prepare_blob_root
    prepare_cert_renew_dir
    prepare_host_sharing
    clone_repo
    select_nginx_template
    start_app
    wait_for_app_health
    post_install_revoke_audit_log
    seed_public_base_url
    bootstrap_certbot
    relax_letsencrypt_perms
    start_nginx
    install_cert_renew_units
    write_summary
}

main "$@"

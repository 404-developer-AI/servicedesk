#!/usr/bin/env bash
# update.sh — one-liner production updater for Servicedesk.
#
# Safe path for upgrading a live install:
#   1. pre-update backup (default: YES, --no-backup to skip) — checks its own disk room
#      then: at least UPDATE_MIN_FREE_GB (5) free for the build, before anything changes
#   2. git fetch + checkout target ref (default: latest v* tag)
#   3. diff .env.example against secrets.env → prompt for any new required vars
#   4. docker compose build app (new image)
#   5. docker compose up -d app (DatabaseBootstrapper runs idempotent schema DDL)
#   6. wait for health
#   7. ON FAILURE → automatic rollback to previous git ref + rebuild + start
#   8. pull the nginx image + recreate it if the image or template changed
#      (only after `nginx -t` passes on the new config, extra sites included)
#   9. prune the servicedesk's own superseded images + build cache older than
#      a week (other apps' images on this host are never touched)
#  10. re-apply REVOKE UPDATE, DELETE ON audit_log (idempotent)
#
# Data-loss guarantees:
#   • Postgres stays native on host — never touched by this script.
#   • Blob bind-mount /var/lib/servicedesk/blobs is never touched.
#   • secrets.env is never overwritten — only appended to when new required
#     vars appear.
#
# Usage (tty-safe one-liner):
#   bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/update.sh)
#
# Non-interactive overrides:
#   REPO_REF=v0.0.15 SKIP_BACKUP=1 bash <(curl -sSL …/update.sh)

set -euo pipefail

readonly SECRETS_DIR="/etc/servicedesk"
readonly SECRETS_FILE="${SECRETS_DIR}/secrets.env"
readonly ENV_CONF_FILE="${SECRETS_DIR}/env.conf"
readonly INSTALL_DIR_DEFAULT="/opt/servicedesk"
readonly PG_APP_DB="servicedesk"
readonly CERT_RENEW_DIR="/var/lib/servicedesk/cert-renew"
# Host sharing — must match install.sh + docker-compose.yml + Dockerfile.
readonly NGINX_SITES_DIR="${SECRETS_DIR}/nginx-sites.d"
readonly EDGE_NETWORK="edge"
readonly APP_IMAGE_REPO="servicedesk/app"
readonly APP_IMAGE_LABEL="be.steaan.app=servicedesk"
# Connection budget (v0.0.99) — must match install.sh.
readonly PG_MAX_CONNECTIONS="200"
readonly PG_LOG_MIN_DURATION_MS_DEFAULT="500"

# --- colors + log helpers (identical to install.sh) ----------------------
if [[ -t 1 ]]; then
    readonly C_RED=$'\e[31m' C_GREEN=$'\e[32m' C_YELLOW=$'\e[33m' C_BLUE=$'\e[34m' C_BOLD=$'\e[1m' C_RESET=$'\e[0m'
else
    readonly C_RED="" C_GREEN="" C_YELLOW="" C_BLUE="" C_BOLD="" C_RESET=""
fi
log()  { printf "%s[i]%s %s\n" "$C_BLUE"   "$C_RESET" "$*"; }
ok()   { printf "%s[✓]%s %s\n" "$C_GREEN"  "$C_RESET" "$*"; }
warn() { printf "%s[!]%s %s\n" "$C_YELLOW" "$C_RESET" "$*"; }
die()  { printf "%s[✗] %s%s\n" "$C_RED" "$*" "$C_RESET" >&2; exit 1; }
hr()   { printf "%s%s%s\n" "$C_BOLD" "─────────────────────────────────────────────────────────────" "$C_RESET"; }

# ===========================================================================
# 1. preflight — require root, existing install
# ===========================================================================
preflight() {
    [[ $EUID -eq 0 ]] || die "update.sh must run as root (sudo bash <(curl …))"
    [[ -f "$SECRETS_FILE" ]] || die "No existing install detected (${SECRETS_FILE} missing). Run install.sh first."

    INSTALL_DIR="${INSTALL_DIR:-$INSTALL_DIR_DEFAULT}"
    [[ -d "${INSTALL_DIR}/.git" ]] || die "No git checkout at ${INSTALL_DIR} — can't update."

    # Recover DB_USER + DOMAIN from the existing secrets.env (format:
    # SERVICEDESK_ConnectionStrings__Postgres=Host=…;Username=foo;Password=bar).
    local conn
    conn="$(grep '^SERVICEDESK_ConnectionStrings__Postgres=' "$SECRETS_FILE" | cut -d= -f2-)"
    DB_USER="$(echo "$conn" | grep -oE 'Username=[^;]+' | cut -d= -f2)"
    [[ -n "$DB_USER" ]] || die "Could not parse Username from ${SECRETS_FILE}."

    # The nginx template only holds the `${DOMAIN}` placeholder, so the real
    # value comes from env.conf (written by install.sh), then from the running
    # nginx container's environment. update.sh recreates nginx with this
    # value, so a wrong one takes the site offline — never guess.
    _valid_domain() { [[ "$1" =~ ^[A-Za-z0-9.-]+$ ]]; }
    if [[ -n "${DOMAIN:-}" ]] && ! _valid_domain "$DOMAIN"; then
        die "DOMAIN='${DOMAIN}' is not a valid host name."
    fi
    if [[ -z "${DOMAIN:-}" ]]; then
        local candidate
        for candidate in \
            "$(grep -oE '^SERVICEDESK_AllowedHosts=[^;,[:space:]]+' "$ENV_CONF_FILE" 2>/dev/null | cut -d= -f2-)" \
            "$(grep -oE '^SERVICEDESK_TlsCert__Domain=[^[:space:]]+' "$ENV_CONF_FILE" 2>/dev/null | cut -d= -f2-)" \
            "$(docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' servicedesk-nginx-1 2>/dev/null | grep -oE '^DOMAIN=.+' | cut -d= -f2-)"; do
            if [[ -n "$candidate" ]] && _valid_domain "$candidate"; then
                DOMAIN="$candidate"
                break
            fi
        done
    fi
    [[ -n "${DOMAIN:-}" ]] || die "Could not determine the domain — rerun with DOMAIN=your.domain."

    ok "Existing install detected — user=${DB_USER} domain=${DOMAIN}"
}

# ===========================================================================
# 2. pre-update backup
# ===========================================================================
run_backup() {
    if [[ -n "${SKIP_BACKUP:-}" ]]; then
        warn "SKIP_BACKUP set — continuing WITHOUT a safety backup."
        return
    fi
    local ans
    if [[ -n "${NO_PROMPT:-}" ]]; then
        ans="Y"
    else
        read -rp "${C_BOLD}Run pre-update backup first?${C_RESET} [Y/n] (strongly recommended): " ans </dev/tty
        ans="${ans:-Y}"
    fi
    if [[ "${ans,,}" =~ ^(y|yes)$ ]]; then
        log "Running backup.sh …"
        "${INSTALL_DIR}/deploy/backup.sh" || die "Backup failed — aborting update."
        ok "Backup complete."
    else
        warn "Backup skipped by user request."
    fi
}

# ===========================================================================
# 3. record current state so we can roll back
# ===========================================================================
snapshot_current_state() {
    PREVIOUS_SHA="$(git -C "$INSTALL_DIR" rev-parse HEAD)"
    PREVIOUS_REF="$(git -C "$INSTALL_DIR" rev-parse --abbrev-ref HEAD 2>/dev/null || echo "$PREVIOUS_SHA")"
    log "Snapshot: on ref '${PREVIOUS_REF}' at ${PREVIOUS_SHA:0:12}."

    # install.sh copies the http-only template over default.conf.template
    # when the admin opted out of Let's Encrypt. That local edit would make
    # every checkout that touches the TLS template abort, so remember the
    # mode and re-apply it after each checkout (see checkout_ref).
    NGINX_HTTP_ONLY=0
    local tpl="${INSTALL_DIR}/deploy/nginx/default.conf.template"
    if [[ -f "$tpl" ]] && ! grep -q "listen 443" "$tpl"; then
        NGINX_HTTP_ONLY=1
        log "http-only nginx install — the template choice is kept across the update."
    fi
}

# release_eol_only_changes REF — a file committed with a stray CR (from a
# Windows checkout) shows as modified on Linux although nobody touched it, and
# blocks every checkout that changes it ("Your local changes … would be
# overwritten"). Files whose only difference is CRs at line ends are taken
# from REF; a real local edit is left alone and still stops the checkout.
release_eol_only_changes() {
    local ref="$1" f
    while IFS= read -r -d '' f; do
        git -C "$INSTALL_DIR" diff --quiet --ignore-cr-at-eol -- "$f" || continue
        git -C "$INSTALL_DIR" cat-file -e "${ref}:${f}" 2>/dev/null || continue
        git -C "$INSTALL_DIR" checkout --quiet "$ref" -- "$f"
        log "Line endings only: took ${f} from ${ref}."
    done < <(git -C "$INSTALL_DIR" diff --name-only -z)
}

# checkout_ref REF [pull] — git checkout that survives the http-only template
# swap. With "pull", a branch ref is also fast-forwarded to its latest commit.
checkout_ref() {
    local tpl="deploy/nginx/default.conf.template"
    if (( NGINX_HTTP_ONLY )); then
        git -C "$INSTALL_DIR" checkout --quiet -- "$tpl"
    fi
    release_eol_only_changes "$1"
    git -C "$INSTALL_DIR" checkout "$1" --quiet
    if [[ "${2:-}" == "pull" ]] && git -C "$INSTALL_DIR" symbolic-ref -q HEAD >/dev/null; then
        # origin is authoritative for deploys: when the branch can't be
        # fast-forwarded (upstream history was rewritten), move to it anyway.
        if ! git -C "$INSTALL_DIR" merge --ff-only --quiet "origin/$1" 2>/dev/null; then
            warn "origin/$1 is not a fast-forward of the local branch (rewritten upstream history) — resetting to origin/$1."
            git -C "$INSTALL_DIR" reset --keep --quiet "origin/$1"
        fi
    fi
    if (( NGINX_HTTP_ONLY )); then
        cp -f "${INSTALL_DIR}/deploy/nginx/default-http-only.conf.template" "${INSTALL_DIR}/${tpl}"
    fi
}

# ===========================================================================
# 4. fetch + checkout target ref
# ===========================================================================
fetch_and_checkout() {
    log "Fetching refs from origin …"
    # --force + --prune-tags: a tag that moved upstream (history rewrite)
    # replaces the local copy instead of aborting the fetch, and tags deleted
    # upstream disappear locally.
    git -C "$INSTALL_DIR" fetch --tags --force --prune --prune-tags --quiet

    local target="${REPO_REF:-}"
    if [[ -z "$target" ]]; then
        target="$(git -C "$INSTALL_DIR" tag -l 'v*' | sort -V | tail -1)"
        if [[ -z "$target" ]]; then
            target="main"
            warn "No v* tags found — falling back to '${target}'."
        fi
    fi
    log "Target ref: ${target}"

    if [[ "$target" == "$PREVIOUS_SHA" ]] || [[ "$target" == "$PREVIOUS_REF" && "$(git -C "$INSTALL_DIR" rev-parse "$target")" == "$PREVIOUS_SHA" ]]; then
        ok "Already on ${target} — nothing to update."
        exit 0
    fi

    checkout_ref "$target" pull
    NEW_SHA="$(git -C "$INSTALL_DIR" rev-parse HEAD)"
    ok "Checked out ${target} (${NEW_SHA:0:12})."
}

# ===========================================================================
# 5. diff .env.example → prompt for new required vars
# ===========================================================================
reconcile_env_vars() {
    local example="${INSTALL_DIR}/.env.example"
    [[ -f "$example" ]] || { warn "No .env.example in repo — skipping env-var reconciliation."; return; }

    local new_vars=()
    while IFS= read -r line; do
        [[ "$line" =~ ^[[:space:]]*# ]] && continue
        [[ "$line" =~ ^[[:space:]]*$ ]] && continue
        local key="${line%%=*}"
        [[ -z "$key" ]] && continue
        # secrets.env only holds SERVICEDESK_* keys. Non-secret env-vars like
        # ASPNETCORE_ENVIRONMENT are set by docker-compose directly and don't
        # belong in secrets.env — skip them here.
        [[ "$key" =~ ^SERVICEDESK_ ]] || continue
        if ! grep -q "^${key}=" "$SECRETS_FILE"; then
            new_vars+=("$key")
        fi
    done < "$example"

    if [[ ${#new_vars[@]} -eq 0 ]]; then
        ok "No new required env-vars — secrets.env is up to date."
        return
    fi

    hr
    warn "This update introduces ${#new_vars[@]} new required env-var(s):"
    for k in "${new_vars[@]}"; do printf "    • %s\n" "$k"; done
    hr

    for k in "${new_vars[@]}"; do
        local val=""
        if [[ -n "${NO_PROMPT:-}" ]]; then
            die "New var ${k} is required but NO_PROMPT is set. Aborting."
        fi
        read -rp "Value for ${k} (enter = auto-generate 32-char random): " val </dev/tty
        if [[ -z "$val" ]]; then
            val="$(openssl rand -base64 32)"
            log "Generated value for ${k}."
        fi
        printf '%s=%s\n' "$k" "$val" >> "$SECRETS_FILE"
    done
    ok "secrets.env updated with ${#new_vars[@]} new value(s)."
}

# ===========================================================================
# 5b. ensure /etc/servicedesk/env.conf exists. Installs predating v0.0.18
#     don't have it, but docker-compose.yml now lists it as env_file — a
#     missing file makes `compose up` abort with `env file not found`.
#     Re-detect the host timezone here so the upgrade path matches a fresh
#     install without requiring the admin to re-run install.sh.
# ===========================================================================
ensure_env_conf() {
    local detected=""
    if command -v timedatectl >/dev/null 2>&1; then
        detected="$(timedatectl show --value --property=Timezone 2>/dev/null || true)"
    fi
    if [[ -z "$detected" && -r /etc/timezone ]]; then
        detected="$(tr -d '\n' < /etc/timezone)"
    fi
    if [[ -z "$detected" && -L /etc/localtime ]]; then
        local target
        target="$(readlink -f /etc/localtime 2>/dev/null || true)"
        if [[ "$target" == */zoneinfo/* ]]; then
            detected="${target#*/zoneinfo/}"
        fi
    fi
    [[ -n "$detected" ]] || detected="UTC"

    # Detect whether the install was set up with SSL — we fill TlsCert keys
    # only when there's actually a cert to monitor. Presence of a fullchain
    # is the most reliable signal (nginx template may list DOMAIN for HTTP
    # installs too).
    local tls_domain="" tls_email=""
    if [[ -n "${DOMAIN:-}" ]] && docker run --rm -v servicedesk_certs:/etc/letsencrypt alpine \
            test -f "/etc/letsencrypt/live/${DOMAIN}/fullchain.pem" 2>/dev/null; then
        tls_domain="$DOMAIN"
        # No stored LE email — use the Unknown-admin fallback. Admin can edit
        # env.conf and re-run `systemctl restart servicedesk-cert-renew.path`
        # if they want a different renewal-notice address.
        tls_email="${LE_EMAIL:-admin@${DOMAIN}}"
    fi

    if [[ ! -f "$ENV_CONF_FILE" ]]; then
        log "Creating ${ENV_CONF_FILE} (first upgrade to v0.0.18+) with TZ=${detected} …"
        mkdir -p "$SECRETS_DIR"
        local tmp
        tmp="$(mktemp)"
        cat > "$tmp" <<EOF
# Servicedesk runtime environment — managed by install.sh/update.sh.
# Non-secret. Mode 644. Safe to edit and restart the app container.
TZ=${detected}
SERVICEDESK_TlsCert__Domain=${tls_domain}
APP_LE_EMAIL=${tls_email}
APP_INSTALL_DIR=${INSTALL_DIR}
EOF
        install -m 644 -o root -g root "$tmp" "$ENV_CONF_FILE"
        rm -f "$tmp"
        ok "env.conf created (TZ=${detected}, Domain=${tls_domain:-<none>})."
        return
    fi

    # Existing file: only backfill keys that are missing — admin's manual
    # edits always win. Crucial on v0.0.17 → v0.0.18 upgrades that added the
    # TlsCert keys.
    local added=()
    _append_env_conf_if_missing "TZ"                          "$detected"    added
    _append_env_conf_if_missing "SERVICEDESK_TlsCert__Domain" "$tls_domain"  added
    _append_env_conf_if_missing "APP_LE_EMAIL"                "$tls_email"   added
    _append_env_conf_if_missing "APP_INSTALL_DIR"             "$INSTALL_DIR" added

    if [[ ${#added[@]} -gt 0 ]]; then
        ok "${ENV_CONF_FILE} backfilled with: ${added[*]}"
    fi
}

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
# 5b2. host sharing: extra nginx sites dir + shared `edge` network. The new
#      docker-compose.yml mounts the dir into nginx and declares `edge` as an
#      external network, so both must exist before the first compose call.
#      Created when missing; the dir's contents belong to other apps and are
#      never touched.
# ===========================================================================
ensure_host_sharing() {
    if [[ ! -d "$NGINX_SITES_DIR" ]]; then
        log "Creating extra nginx sites dir ${NGINX_SITES_DIR} …"
        install -d -m 755 -o root -g root "$NGINX_SITES_DIR"
    fi
    if ! docker network inspect "$EDGE_NETWORK" >/dev/null 2>&1; then
        log "Creating shared Docker network ${EDGE_NETWORK} …"
        docker network create "$EDGE_NETWORK" >/dev/null
    fi
    ok "Host sharing ready (${NGINX_SITES_DIR}, network ${EDGE_NETWORK})."
}

# ===========================================================================
# 5c. cert-renew bridge (v0.0.18). Installs or refreshes the host-side
#     systemd.path + service + wrapper script that implement the Health-page
#     "Renew now"-action. Idempotent: files are install(1)'d (overwrite OK),
#     systemctl enable only re-runs when state isn't already enabled.
# ===========================================================================
ensure_cert_renew_bridge() {
    # Create / fix the signal directory regardless of SSL state — costs
    # nothing and means turning SSL on later doesn't require install.sh.
    if [[ ! -d "$CERT_RENEW_DIR" ]]; then
        log "Creating cert-renew signal dir ${CERT_RENEW_DIR} …"
        install -d -m 750 -o 10001 -g 10001 "$CERT_RENEW_DIR"
    else
        chown 10001:10001 "$CERT_RENEW_DIR" 2>/dev/null || true
        chmod 750 "$CERT_RENEW_DIR" 2>/dev/null || true
    fi

    local src_dir="${INSTALL_DIR}/deploy/cert-renew"
    if [[ ! -d "$src_dir" ]]; then
        warn "Cert-renew source directory missing (${src_dir}) — skipping systemd-unit install."
        return
    fi

    # Only install systemd units when the host actually has a cert to renew.
    # Pre-SSL installs shouldn't have renewal bridge running.
    local have_cert=no
    if [[ -n "${DOMAIN:-}" ]] && docker run --rm -v servicedesk_certs:/etc/letsencrypt alpine \
            test -f "/etc/letsencrypt/live/${DOMAIN}/fullchain.pem" 2>/dev/null; then
        have_cert=yes
    fi
    if [[ "$have_cert" != "yes" ]]; then
        log "No Let's Encrypt cert detected — skipping cert-renew systemd units."
        return
    fi

    log "Refreshing servicedesk-cert-renew helper + systemd units …"
    install -m 755 -o root -g root \
        "${src_dir}/servicedesk-cert-renew.sh" \
        "/usr/local/sbin/servicedesk-cert-renew.sh"
    install -m 644 -o root -g root \
        "${src_dir}/servicedesk-cert-renew.path" \
        "/etc/systemd/system/servicedesk-cert-renew.path"
    install -m 644 -o root -g root \
        "${src_dir}/servicedesk-cert-renew.service" \
        "/etc/systemd/system/servicedesk-cert-renew.service"
    # Scheduled renewal of every certificate in the volume (same script,
    # --all). Older installs only renewed when an admin clicked "Renew now".
    install -m 644 -o root -g root \
        "${src_dir}/servicedesk-cert-renew-all.service" \
        "/etc/systemd/system/servicedesk-cert-renew-all.service"
    install -m 644 -o root -g root \
        "${src_dir}/servicedesk-cert-renew-all.timer" \
        "/etc/systemd/system/servicedesk-cert-renew-all.timer"

    systemctl daemon-reload
    if ! systemctl is-enabled servicedesk-cert-renew.path >/dev/null 2>&1; then
        systemctl enable servicedesk-cert-renew.path >/dev/null
    fi
    if ! systemctl is-active servicedesk-cert-renew.path >/dev/null 2>&1; then
        systemctl start servicedesk-cert-renew.path
    fi
    if ! systemctl is-enabled servicedesk-cert-renew-all.timer >/dev/null 2>&1; then
        systemctl enable servicedesk-cert-renew-all.timer >/dev/null
    fi
    if ! systemctl is-active servicedesk-cert-renew-all.timer >/dev/null 2>&1; then
        systemctl start servicedesk-cert-renew-all.timer
    fi
    ok "Cert-renew bridge active — \"Renew now\" on the Health page is live."
    ok "Cert-renew timer active — every certificate renews automatically (twice daily)."
}

# ===========================================================================
# 6. build + swap app container
# ===========================================================================
# MinVer can't read tags from inside the image build — .dockerignore strips
# .git — so we compute the version on the host (mirroring install.sh) and
# pass it through as a build-arg. Must be re-computed after any git checkout
# because HEAD (and therefore the nearest tag) changes: the rollback path
# below relies on this to tag the restored image with the *previous* version,
# not the failed new one.
compute_app_version() {
    export APP_VERSION
    APP_VERSION="$(git -C "$INSTALL_DIR" describe --tags --abbrev=0 2>/dev/null | sed 's/^v//' || echo "0.0.0-update")"
}

rebuild_and_restart_app() {
    compute_app_version
    log "Building new app image at version ${APP_VERSION} (this can take 2-5 min) …"
    (cd "${INSTALL_DIR}/deploy" && DOMAIN="$DOMAIN" docker compose build app)
    log "Stopping old app …"
    (cd "${INSTALL_DIR}/deploy" && docker compose stop app)
    log "Starting new app …"
    (cd "${INSTALL_DIR}/deploy" && DOMAIN="$DOMAIN" docker compose up -d app)
}

# Relax /etc/letsencrypt/{live,archive} dir perms so the app container (uid
# 10001) can read fullchain.pem for the tls-cert health card. certbot
# defaults those dirs to 0700 root-only, which silently flips the card to
# Warning ("not readable"). fullchain.pem is 0644 (public cert is not
# secret); privkey.pem stays 0600. Idempotent — chmod on already-0755 is a
# no-op. Pre-v0.0.49 installs upgrade through this on the first update.
#
# Probe is DOMAIN-independent: preflight's DOMAIN detection grep extracts
# the literal `${DOMAIN}` placeholder out of the nginx template, not the
# resolved value, so a DOMAIN-keyed probe (v0.0.49) silently skipped. We
# instead check whether any populated subdir exists under
# /etc/letsencrypt/live and act on that.
relax_letsencrypt_perms() {
    if ! docker run --rm -v servicedesk_certs:/etc/letsencrypt alpine \
            sh -c '[ -d /etc/letsencrypt/live ] && [ -n "$(ls -A /etc/letsencrypt/live 2>/dev/null)" ]' 2>/dev/null; then
        return
    fi
    log "Relaxing /etc/letsencrypt dir perms (app container reads fullchain.pem) …"
    docker run --rm -v servicedesk_certs:/etc/letsencrypt alpine sh -c '
        for top in /etc/letsencrypt/live /etc/letsencrypt/archive; do
            [ -d "$top" ] && chmod 0755 "$top"
            for d in "$top"/*; do
                [ -d "$d" ] && chmod 0755 "$d"
            done
        done
    ' >/dev/null 2>&1 || true
}

wait_for_health_or_rollback() {
    local tries=60
    for ((i=1; i<=tries; i++)); do
        local status
        status="$(docker inspect --format='{{.State.Health.Status}}' servicedesk-app-1 2>/dev/null || echo "starting")"
        if [[ "$status" == "healthy" ]]; then
            ok "New app is healthy (${NEW_SHA:0:12})."
            return 0
        fi
        sleep 2
    done

    warn "New app did NOT reach healthy state in $((tries*2))s — rolling back to ${PREVIOUS_SHA:0:12} …"
    docker logs servicedesk-app-1 2>&1 | tail -40
    checkout_ref "$PREVIOUS_SHA"
    compute_app_version
    (cd "${INSTALL_DIR}/deploy" && DOMAIN="$DOMAIN" docker compose build app)
    (cd "${INSTALL_DIR}/deploy" && docker compose stop app)
    (cd "${INSTALL_DIR}/deploy" && DOMAIN="$DOMAIN" docker compose up -d app)
    warn "Rollback complete. Investigate the logs above before retrying."
    return 1
}

# ===========================================================================
# 7. nginx: pull the pinned image (security patches) and recreate the
#    container when the image or its template changed. A HUP is not enough
#    for a template change: the entrypoint renders *.template via envsubst
#    only at container start. Recreating costs a ~1-2 s blip; nothing
#    happens when neither changed.
#
#    Before any recreate, the new image renders the new template in a
#    throwaway container and runs `nginx -t` over it plus every extra site in
#    NGINX_SITES_DIR. A failure keeps the running nginx as-is: a broken file
#    of another app must never take the servicedesk offline.
# ===========================================================================
nginx_config_valid() {
    local out
    if out="$(cd "${INSTALL_DIR}/deploy" && DOMAIN="$DOMAIN" \
            docker compose run --rm --no-deps -T nginx nginx -t 2>&1)"; then
        return 0
    fi
    printf '%s\n' "$out" | tail -20 >&2
    return 1
}

update_nginx() {
    local before after diff
    before="$(docker inspect -f '{{.Image}}' servicedesk-nginx-1 2>/dev/null || echo "")"

    if ! (cd "${INSTALL_DIR}/deploy" && DOMAIN="$DOMAIN" docker compose pull --quiet nginx); then
        warn "Could not pull the nginx image — keeping the local one."
    fi

    if ! nginx_config_valid; then
        warn "nginx config test FAILED (output above) — nginx was NOT recreated and keeps running its current config."
        warn "Fix or remove the offending file in ${NGINX_SITES_DIR}/, then run: cd ${INSTALL_DIR}/deploy && DOMAIN=${DOMAIN} docker compose up -d --no-deps --force-recreate nginx"
        return 0
    fi

    diff="$(git -C "$INSTALL_DIR" diff --name-only "$PREVIOUS_SHA" HEAD -- deploy/nginx/ 2>/dev/null || echo "")"
    if [[ -n "$diff" ]]; then
        log "nginx config changed (${diff//$'\n'/, }) — recreating nginx …"
        (cd "${INSTALL_DIR}/deploy" && DOMAIN="$DOMAIN" docker compose up -d --no-deps --force-recreate nginx)
    else
        # Recreates only if the image (or the compose definition) changed.
        (cd "${INSTALL_DIR}/deploy" && DOMAIN="$DOMAIN" docker compose up -d --no-deps nginx)
    fi

    after="$(docker inspect -f '{{.Image}}' servicedesk-nginx-1 2>/dev/null || echo "")"
    if [[ -n "$diff" ]]; then
        ok "nginx recreated with the new config."
    elif [[ "$before" != "$after" ]]; then
        ok "nginx updated to a new image."
    else
        ok "nginx image and config unchanged."
    fi
    # The superseded nginx image is ours to drop (prune_docker only removes
    # images labelled as the servicedesk's). Refused, and kept, while any
    # container still uses it.
    if [[ -n "$before" && -n "$after" && "$before" != "$after" ]]; then
        docker image rm "$before" >/dev/null 2>&1 || true
    fi
}

# ===========================================================================
# 5b. ensure Postgres connection budget + server tuning (v0.0.99 / v0.0.101)
#     Pre-v0.0.99 installs run the Postgres default max_connections (100,
#     minus 3 reserved for superusers) which equals Npgsql's default pool
#     size, so a busy morning could hit "53300 remaining connection slots are
#     reserved". v0.0.101 adds the memory/planner tuning + pg_stat_statements
#     that install.sh now writes for fresh installs.
#     Rules, so we never fight an operator who tuned Postgres by hand:
#     - max_connections: only raised, never lowered.
#     - every other key: written into the managed block only when it is not
#       already there AND the effective value is still the Postgres default
#       (i.e. nobody tuned it anywhere). Values already in our block are
#       left alone (idempotent, no restart churn on every update).
#     - shared_preload_libraries: pg_stat_statements is appended to whatever
#       is loaded today, never replaces it.
#     Restart happens once, only if the file changed. Runs BEFORE the app is
#     rebuilt, so the ~2 s Postgres restart lands while the old app is still
#     up; Npgsql re-opens broken pooled connections transparently.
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
}

ensure_postgres_tuning() {
    if ! command -v psql >/dev/null 2>&1 || ! sudo -u postgres psql -tAc "SELECT 1" >/dev/null 2>&1; then
        warn "Local Postgres not reachable via psql — skipping Postgres tuning (remote/managed DB?)."
        return 0
    fi
    local pg_conf
    pg_conf="$(sudo -u postgres psql -tAc "SHOW config_file")"
    [[ -f "$pg_conf" ]] || { warn "postgresql.conf not found at '${pg_conf}' — skipping Postgres tuning."; return 0; }

    local begin="# >>> servicedesk-managed — do not edit between these markers"
    local end="# <<< servicedesk-managed"
    if ! grep -qF "$begin" "$pg_conf"; then
        # Unusual (hand-configured host): create an empty managed block so the
        # helpers below have somewhere to write.
        printf '\n%s\n# Connection budget + tuning — see deploy/install.sh for the rationale.\n%s\n' "$begin" "$end" >> "$pg_conf"
    fi
    local before_hash
    before_hash="$(md5sum "$pg_conf" | cut -d' ' -f1)"

    # in_block KEY → 0 if the managed block already sets KEY
    in_block() { sed -n "/${begin}/,/${end}/p" "$pg_conf" | grep -qE "^${1}\s*="; }
    # set_in_block KEY VALUE → replace inside the block, or insert before the end marker
    set_in_block() {
        local key=$1 value=$2
        if in_block "$key"; then
            sed -i "/${begin}/,/${end}/s|^${key}\s*=.*|${key} = ${value}|" "$pg_conf"
        else
            sed -i "/${end}/i ${key} = ${value}" "$pg_conf"
        fi
    }
    # tune_if_untouched KEY VALUE DEFAULT… → write only when not in our block
    # and the effective value still equals one of the Postgres defaults given.
    tune_if_untouched() {
        local key=$1 value=$2; shift 2
        in_block "$key" && return 0
        local current d
        current="$(sudo -u postgres psql -tAc "SHOW ${key}" 2>/dev/null | tr -d ' ')"
        for d in "$@"; do
            if [[ "$current" == "$d" ]]; then set_in_block "$key" "$value"; log "  ${key}: ${current:-<unset>} → ${value}"; return 0; fi
        done
        ok "  ${key}=${current} already tuned (not by us) — leaving as is."
    }

    # --- connection budget (v0.0.99): only ever raise ---
    local current_mc
    current_mc="$(sudo -u postgres psql -tAc "SHOW max_connections" 2>/dev/null || echo 0)"
    if [[ "${current_mc}" =~ ^[0-9]+$ ]] && (( current_mc >= PG_MAX_CONNECTIONS )); then
        ok "Postgres max_connections=${current_mc} (>= ${PG_MAX_CONNECTIONS}) — nothing to do."
    else
        set_in_block "max_connections" "${PG_MAX_CONNECTIONS}"
        log "  max_connections: ${current_mc} → ${PG_MAX_CONNECTIONS}"
    fi

    # --- memory / planner tuning (v0.0.101) ---
    compute_pg_tuning
    log "Postgres tuning check (host RAM-derived; only untouched defaults are changed) …"
    tune_if_untouched shared_buffers             "${PG_SHARED_BUFFERS}"           "128MB"
    tune_if_untouched effective_cache_size       "${PG_EFFECTIVE_CACHE_SIZE}"     "4GB"
    tune_if_untouched work_mem                   "${PG_WORK_MEM}"                 "4MB"
    tune_if_untouched maintenance_work_mem       "${PG_MAINTENANCE_WORK_MEM}"     "64MB"
    tune_if_untouched random_page_cost           "${PG_RANDOM_PAGE_COST}"         "4"
    tune_if_untouched effective_io_concurrency   "${PG_EFFECTIVE_IO_CONCURRENCY}" "1" "0" "16"
    tune_if_untouched wal_compression            "on"                             "off"
    tune_if_untouched log_min_duration_statement "${PG_LOG_MIN_DURATION_MS}"      "-1"

    # --- pg_stat_statements: append to whatever is preloaded today ---
    local existing_preload
    existing_preload="$(sudo -u postgres psql -tAc "SHOW shared_preload_libraries" 2>/dev/null | tr -d ' ')"
    if [[ ",${existing_preload}," != *",pg_stat_statements,"* ]]; then
        local preload="pg_stat_statements"
        [[ -n "$existing_preload" ]] && preload="${existing_preload},pg_stat_statements"
        set_in_block "shared_preload_libraries" "'${preload}'"
        in_block "pg_stat_statements.track" || set_in_block "pg_stat_statements.track" "top"
        log "  shared_preload_libraries: '${existing_preload}' → '${preload}'"
    fi

    local after_hash
    after_hash="$(md5sum "$pg_conf" | cut -d' ' -f1)"
    if [[ "$before_hash" != "$after_hash" ]]; then
        log "Restarting Postgres to apply the tuning (restart-only parameters) …"
        systemctl restart postgresql
        if ! pg_isready -h 127.0.0.1 -p 5432 -t 10 >/dev/null 2>&1; then
            die "Postgres did not come back after the tuning change — inspect 'journalctl -u postgresql' before continuing."
        fi
        ok "Postgres restarted: max_connections=$(sudo -u postgres psql -tAc "SHOW max_connections"), shared_buffers=$(sudo -u postgres psql -tAc "SHOW shared_buffers")."
    else
        ok "Postgres tuning already in place — no restart needed."
    fi

    # Extension needs the library loaded (restart above) and superuser; the app
    # role is deliberately neither, so it is created here, not in the bootstrapper.
    sudo -u postgres psql -d "${PG_APP_DB}" -c "CREATE EXTENSION IF NOT EXISTS pg_stat_statements;" >/dev/null 2>&1 \
        && ok "pg_stat_statements available in ${PG_APP_DB}." \
        || warn "pg_stat_statements could not be created in ${PG_APP_DB} (non-fatal — slow-query inspection unavailable)."

    # v0.1.24 — Settings → Performance reads PostgreSQL's statistics views
    # (pg_stat_statements of every role, pg_stat_activity, pg_locks, pg_stat_io).
    # pg_monitor is the predefined READ-ONLY role for exactly that: no write
    # rights, no superuser, the audit_log REVOKE is unaffected. Idempotent.
    sudo -u postgres psql -d "${PG_APP_DB}" -c "GRANT pg_monitor TO \"${DB_USER}\";" >/dev/null 2>&1 \
        && ok "pg_monitor granted to ${DB_USER} (read-only statistics for the Performance page)." \
        || warn "Could not grant pg_monitor to ${DB_USER} (non-fatal — the Performance page shows limited database statistics)."
}

# ===========================================================================
# 8. ensure REVOKE on audit_log stays in place after potential pg_restore
# ===========================================================================
reapply_audit_log_revoke() {
    sudo -u postgres psql -d "${PG_APP_DB}" -c \
        "REVOKE UPDATE, DELETE ON audit_log FROM \"${DB_USER}\";" >/dev/null 2>&1 || true
    ok "audit_log REVOKE re-applied (idempotent)."
}

# ===========================================================================
# 8b. backfill App.PublicBaseUrl if empty. Pre-v0.0.19 installs never
#     populated it; v0.0.19 intake-form mails + M365 login + mention
#     notifications all embed absolute URLs built from this setting.
#     Scheme comes from cert-presence (same signal ensure_env_conf uses).
#     WHERE value = '' guards against clobbering admin-configured values.
# ===========================================================================
backfill_public_base_url() {
    local scheme="http"
    if [[ -n "${DOMAIN:-}" ]] && docker run --rm -v servicedesk_certs:/etc/letsencrypt alpine \
            test -f "/etc/letsencrypt/live/${DOMAIN}/fullchain.pem" 2>/dev/null; then
        scheme="https"
    fi
    local base_url="${scheme}://${DOMAIN}"
    sudo -u postgres psql -d "${PG_APP_DB}" -c \
        "UPDATE settings SET value = '${base_url}', updated_utc = now() WHERE key = 'App.PublicBaseUrl' AND value = '';" >/dev/null 2>&1 || true
    ok "App.PublicBaseUrl backfilled where empty (base=${base_url})."
}

# ===========================================================================
# 9. human summary of the update
# ===========================================================================
print_summary() {
    hr
    ok "Update complete."
    printf "  From:  %s\n" "$PREVIOUS_SHA"
    printf "  To:    %s\n" "$NEW_SHA"
    local changes
    changes="$(git -C "$INSTALL_DIR" log --oneline "$PREVIOUS_SHA..$NEW_SHA" 2>/dev/null | head -20)"
    if [[ -n "$changes" ]]; then
        printf "\n  Commits landed:\n%s\n" "$changes" | sed 's/^/    /'
    fi
    hr
    log "If you see issues, the previous version is still available:"
    printf "    sudo REPO_REF=%s bash <(curl -sSL …/update.sh)\n" "${PREVIOUS_SHA:0:12}"
    hr
}

# ===========================================================================
# Disk space for the build — checked after the pre-update backup (which
# checks its own room) and before anything is fetched, so a refusal changes
# nothing: same git ref, old app still running. UPDATE_MIN_FREE_GB tunes it.
# ===========================================================================
check_build_space() {
    local min_gb="${UPDATE_MIN_FREE_GB:-5}" root avail
    [[ "$min_gb" =~ ^[0-9]+$ ]] || die "UPDATE_MIN_FREE_GB must be a whole number of GB (got '${min_gb}')."
    root="$(docker info -f '{{.DockerRootDir}}' 2>/dev/null || echo /var/lib/docker)"
    avail="$(df -B1 --output=avail "$root" 2>/dev/null | tail -1 | tr -d ' ')"
    if [[ ! "$avail" =~ ^[0-9]+$ ]]; then
        warn "Could not read the free space on ${root} — skipping the build space check."
        return
    fi
    local avail_gb
    avail_gb="$(awk -v b="$avail" 'BEGIN { printf "%.1f", b / 1073741824 }')"
    if (( avail < min_gb * 1073741824 )); then
        die "Only ${avail_gb} GB free on ${root}; building the new version needs at least ${min_gb} GB. Nothing changed. Free space (e.g. docker builder prune -f) and run the update again."
    fi
    ok "Disk space for the build: ${avail_gb} GB free (needs ${min_gb} GB)."
}

# ===========================================================================
# Docker cleanup — only after a successful update. Every update builds the
# app image on this host; without pruning the build cache and the superseded
# images pile up release after release (prod reached 25 GB of build cache).
# A week of build cache is kept so the next build stays fast; a rollback
# rebuilds from git and never needs an old image. Never fails the update.
#
# Only the servicedesk's own images: other apps on this host may keep an
# unused image on purpose (e.g. their previous version for a rollback). The
# build cache is shared and disposable, so that prune stays host-wide.
# ===========================================================================
prune_docker() {
    log "Pruning old servicedesk images and build cache …"
    # -a: superseded app images keep their version tag (servicedesk/app:0.1.x),
    # so they are never "dangling". The label (set in the Dockerfile) limits
    # the prune to our own images, tagged or dangling.
    docker image prune -a -f --filter "label=${APP_IMAGE_LABEL}" --filter until=168h >/dev/null 2>&1 \
        || warn "docker image prune failed — skipped."
    prune_unlabelled_app_images
    docker builder prune -f --filter until=168h >/dev/null 2>&1 || warn "docker builder prune failed — skipped."
    ok "Docker cleanup done."
    docker system df 2>/dev/null || true
}

# App images built before the Dockerfile carried the label: matched by name,
# same one-week rule. `docker image rm` refuses (and we keep) an image a
# container still uses.
prune_unlabelled_app_images() {
    local cutoff ref created
    cutoff=$(( $(date +%s) - 168 * 3600 ))
    while read -r ref; do
        [[ -n "$ref" && "$ref" != *"<none>"* && "$ref" != "${APP_IMAGE_REPO}:${APP_VERSION:-}" ]] || continue
        created="$(docker image inspect -f '{{.Created}}' "$ref" 2>/dev/null || true)"
        [[ -n "$created" ]] || continue
        (( $(date -d "$created" +%s 2>/dev/null || echo "$cutoff") < cutoff )) || continue
        docker image rm "$ref" >/dev/null 2>&1 || true
    done < <(docker image ls --filter "reference=${APP_IMAGE_REPO}" --format '{{.Repository}}:{{.Tag}}' 2>/dev/null)
}

# ===========================================================================
# main
# ===========================================================================
main() {
    hr
    log "${C_BOLD}Servicedesk updater${C_RESET}"
    hr
    preflight
    run_backup
    check_build_space
    snapshot_current_state
    fetch_and_checkout
    reconcile_env_vars
    ensure_env_conf
    ensure_host_sharing
    ensure_cert_renew_bridge
    relax_letsencrypt_perms
    ensure_postgres_tuning
    rebuild_and_restart_app
    if ! wait_for_health_or_rollback; then
        exit 1
    fi
    update_nginx
    prune_docker
    reapply_audit_log_revoke
    backfill_public_base_url
    print_summary
}

main "$@"

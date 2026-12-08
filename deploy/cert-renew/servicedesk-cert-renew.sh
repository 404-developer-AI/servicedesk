#!/usr/bin/env bash
# servicedesk-cert-renew.sh — host-side Let's Encrypt renewal helper.
#
# Two modes, one script (shared lock, permission fix-up and nginx reload):
#
#   (no argument)  Triggered by /etc/systemd/system/servicedesk-cert-renew.path
#                  when the app container drops
#                  /var/lib/servicedesk/cert-renew/renew.request (Health page
#                  "Renew now"). Re-issues the servicedesk's own certificate.
#
#   --all          Triggered twice a day by servicedesk-cert-renew-all.timer.
#                  Runs `certbot renew` for EVERY certificate in the certs
#                  volume — the servicedesk's own and any extra domain added
#                  with deploy/cert-add.sh — and reloads nginx only when one
#                  was actually renewed.
#
# Both run certbot in the existing compose `certs`-profile container (webroot
# challenge, nginx keeps serving) and write the outcome to renew.status so the
# app health card can render the "Last renew attempt" detail line. The timer
# writes a status only when it renewed something or failed — a "nothing due"
# run leaves the admin's last result in place.
#
# Security note: this script is the ONLY component on the host that has
# docker / certbot privileges. The servicedesk app container NEVER mounts the
# docker socket — the signal-file bridge keeps the container unprivileged.

set -euo pipefail

readonly SIGNAL_DIR="/var/lib/servicedesk/cert-renew"
readonly REQUEST_FILE="${SIGNAL_DIR}/renew.request"
readonly STATUS_FILE="${SIGNAL_DIR}/renew.status"
readonly LOCK_FILE="/var/lock/servicedesk-cert-renew.lock"
readonly APP_UID="10001"
readonly APP_GID="10001"
readonly NGINX_CONTAINER="servicedesk-nginx-1"
readonly CERTS_VOLUME="servicedesk_certs"
# Touched inside the certs volume by certbot's --deploy-hook, which runs once
# per certificate that was actually renewed. Its presence after `renew` is the
# only reliable "something changed" signal (the exit code is 0 either way).
readonly RENEWED_MARKER=".servicedesk-renewed"
readonly ENV_CONF="/etc/servicedesk/env.conf"

MODE="request"
case "${1:-}" in
    "")    ;;
    --all) MODE="all" ;;
    *)     echo "Usage: $0 [--all]" >&2; exit 2 ;;
esac

# Load env.conf — provides SERVICEDESK_TlsCert__Domain, APP_LE_EMAIL,
# APP_INSTALL_DIR. Set -a / +a exports so any child processes inherit.
if [[ -f "$ENV_CONF" ]]; then
    set -a
    # shellcheck disable=SC1090
    source "$ENV_CONF"
    set +a
fi

DOMAIN="${SERVICEDESK_TlsCert__Domain:-}"
EMAIL="${APP_LE_EMAIL:-}"
INSTALL_DIR="${APP_INSTALL_DIR:-/opt/servicedesk}"

write_status() {
    local state=$1
    local detail=${2:-}
    local utc
    utc="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    local tmp
    tmp="$(mktemp "${STATUS_FILE}.XXXXXX")"
    {
        printf 'state=%s\n' "$state"
        printf 'utc=%s\n' "$utc"
        [[ -n "$detail" ]] && printf 'detail=%s\n' "$detail"
    } > "$tmp"
    mv "$tmp" "$STATUS_FILE"
    # The app container (uid 10001) must be able to read; systemd writes as
    # root. 644 + matching owner keeps it readable across the bind mount.
    chown "$APP_UID:$APP_GID" "$STATUS_FILE" 2>/dev/null || true
    chmod 644 "$STATUS_FILE"
}

# Relax dir perms so the app container (uid 10001) can still read
# fullchain.pem after a renewal. certbot recreates the archive/live dirs as
# 0700 root-only, which silently flips the tls-cert health card to Warning
# ("not readable"). The public cert (fullchain.pem, 0644) is not secret;
# privkey.pem stays 0600 root-only.
relax_letsencrypt_perms() {
    docker run --rm -v "${CERTS_VOLUME}:/etc/letsencrypt" alpine sh -c '
        for top in /etc/letsencrypt/live /etc/letsencrypt/archive; do
            [ -d "$top" ] && chmod 0755 "$top"
            for d in "$top"/*; do
                [ -d "$d" ] && chmod 0755 "$d"
            done
        done
    ' >/dev/null 2>&1 || true
}

# HUP makes nginx re-read its config + ssl_certificate / ssl_certificate_key
# files without dropping active connections. Old workers finish in-flight
# requests; new workers pick up the fresh cert. A config that fails to load
# leaves the running config in place (nginx logs the error), so a HUP never
# takes the site down.
reload_nginx() {
    docker kill -s HUP "$NGINX_CONTAINER" >/dev/null 2>&1
}

# Trim — the detail field lands in a HealthDetail value and a thousand lines
# of certbot output would wreck the card's layout. Full output stays in the
# journal of the unit that ran this script.
log_tail() {
    tail -c 400 "$1" | tr '\n' ' '
}

certbot_run() {
    (cd "$INSTALL_DIR/deploy" && \
        DOMAIN="${DOMAIN:-localhost}" docker compose run --rm --entrypoint certbot certbot "$@")
}

if [[ ! -d "$INSTALL_DIR/deploy" ]]; then
    [[ "$MODE" == "request" ]] && rm -f "$REQUEST_FILE"
    write_status "failed" "APP_INSTALL_DIR=${INSTALL_DIR} does not contain deploy/"
    exit 1
fi

exec 9>"$LOCK_FILE"

# ---------------------------------------------------------------------------
# --all: scheduled renewal of every certificate in the volume.
# ---------------------------------------------------------------------------
if [[ "$MODE" == "all" ]]; then
    # Wait for a running "Renew now" instead of skipping: the timer fires
    # only twice a day, so a skipped run would cost twelve hours.
    flock -w 900 9 || { echo "Another renewal is still running — giving up after 15 min." >&2; exit 1; }

    log="$(mktemp)"
    rc=0
    # --webroot on renew overrides each certificate's stored authenticator,
    # so the servicedesk's first certificate (issued --standalone before
    # nginx ran) renews through nginx too. The timer already spreads runs
    # with RandomizedDelaySec, so certbot's own random sleep is skipped.
    certbot_run renew --webroot -w /var/www/certbot \
        --non-interactive --no-random-sleep-on-renew \
        --deploy-hook "touch /etc/letsencrypt/${RENEWED_MARKER}" > "$log" 2>&1 || rc=$?
    cat "$log"

    renewed=no
    if docker run --rm -v "${CERTS_VOLUME}:/etc/letsencrypt" alpine \
            sh -c "test -f /etc/letsencrypt/${RENEWED_MARKER} && rm -f /etc/letsencrypt/${RENEWED_MARKER}" 2>/dev/null; then
        renewed=yes
    fi

    # certbot renews what it can and exits non-zero if any certificate
    # failed, so a partial run still reloads nginx for the renewed ones.
    detail="Renewed automatically; nginx reloaded."
    if [[ "$renewed" == "yes" ]]; then
        relax_letsencrypt_perms
        if ! reload_nginx; then
            detail="Renewed automatically; nginx HUP failed — run: docker compose restart nginx"
        fi
    fi
    if [[ $rc -ne 0 ]]; then
        write_status "failed" "Scheduled renewal failed: $(log_tail "$log")"
    elif [[ "$renewed" == "yes" ]]; then
        write_status "success" "$detail"
    fi
    rm -f "$log"
    exit "$rc"
fi

# ---------------------------------------------------------------------------
# request (default): the Health page "Renew now" action.
# ---------------------------------------------------------------------------

# Single-flight guard — rapid clicks should fold into one certbot run, not
# a queue. Non-blocking flock: a later invocation exits 0 without touching
# the status so the in-progress run's state stays authoritative.
if ! flock -n 9; then
    rm -f "$REQUEST_FILE"
    exit 0
fi

# Clear the request file immediately so the next click re-arms the
# IN_CLOSE_WRITE trigger on the path unit. Lock + status together serialize
# concurrent clicks into one run.
rm -f "$REQUEST_FILE"

if [[ -z "$DOMAIN" ]]; then
    write_status "failed" "SERVICEDESK_TlsCert__Domain not set in ${ENV_CONF}"
    exit 1
fi
if [[ -z "$EMAIL" ]]; then
    write_status "failed" "APP_LE_EMAIL not set in ${ENV_CONF}"
    exit 1
fi

write_status "running" "certbot starting…"

# Webroot challenge — nginx continues to serve on :80 and :443 throughout
# the renewal; Let's Encrypt hits /.well-known/acme-challenge/<token> on :80
# which nginx routes to the acme-webroot volume the certbot container also
# mounts. `docker compose run --rm` is one-shot; no long-running sidecar.
log="$(mktemp)"
if certbot_run certonly --webroot -w /var/www/certbot \
        -d "$DOMAIN" \
        --email "$EMAIL" \
        --agree-tos --non-interactive --no-eff-email > "$log" 2>&1; then
    relax_letsencrypt_perms
    if reload_nginx; then
        write_status "success" "Renewed; nginx reloaded."
    else
        write_status "success" "Renewed; nginx HUP failed — run: docker compose restart nginx"
    fi
    rm -f "$log"
    exit 0
else
    tail_log="$(log_tail "$log")"
    write_status "failed" "certbot exit non-zero: ${tail_log:-(see journalctl -u servicedesk-cert-renew)}"
    rm -f "$log"
    exit 1
fi

#!/usr/bin/env bash
# cert-add.sh — request a Let's Encrypt certificate for an extra domain.
#
# For other apps on this host that are served through the servicedesk nginx
# (see /etc/servicedesk/nginx-sites.d/). The certificate lands in the same
# certs volume as the servicedesk's own, so nginx reads it at
#   /etc/letsencrypt/live/<domain>/fullchain.pem
#   /etc/letsencrypt/live/<domain>/privkey.pem
# and servicedesk-cert-renew-all.timer renews it with every other certificate.
#
# Usage:  sudo /opt/servicedesk/deploy/cert-add.sh <domain> [email]
#         (email defaults to APP_LE_EMAIL from /etc/servicedesk/env.conf)
#
# Requirements: a TLS install (the servicedesk nginx answers the HTTP-01
# challenge on port 80 for every host name) and DNS for <domain> pointing at
# this host. Re-running for a domain that already has a valid certificate is
# a no-op (--keep-until-expiring).

set -euo pipefail

readonly NGINX_CONTAINER="servicedesk-nginx-1"
readonly ENV_CONF="/etc/servicedesk/env.conf"
DEPLOY_DIR="$(cd "$(dirname "$(readlink -f "$0")")" && pwd)"
readonly DEPLOY_DIR

die() { echo "cert-add.sh: $*" >&2; exit 1; }

[[ $EUID -eq 0 ]] || die "must run as root (it uses the docker socket)."
[[ $# -ge 1 && $# -le 2 ]] || die "usage: $0 <domain> [email]"

domain="${1,,}"
if [[ ! "$domain" =~ ^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$ ]]; then
    die "'$1' is not a valid domain name."
fi

email="${2:-}"
if [[ -z "$email" && -f "$ENV_CONF" ]]; then
    email="$(grep -oE '^APP_LE_EMAIL=[^[:space:]]+' "$ENV_CONF" | cut -d= -f2- || true)"
fi
[[ -n "$email" ]] || die "no email given and APP_LE_EMAIL is not set in ${ENV_CONF}."
[[ "$email" =~ ^[^[:space:]@]+@[^[:space:]@]+\.[^[:space:]@]+$ ]] || die "'${email}' is not a valid email address."

if [[ "$(docker inspect -f '{{.State.Running}}' "$NGINX_CONTAINER" 2>/dev/null || echo false)" != "true" ]]; then
    die "${NGINX_CONTAINER} is not running — nginx must answer the challenge on port 80."
fi
if ! docker exec "$NGINX_CONTAINER" grep -q 'acme-challenge' /etc/nginx/conf.d/default.conf 2>/dev/null; then
    die "this install runs the http-only nginx config, which does not answer Let's Encrypt challenges."
fi

echo "Requesting a certificate for ${domain} …"
(cd "$DEPLOY_DIR" && docker compose run --rm --entrypoint certbot certbot \
    certonly --webroot -w /var/www/certbot \
    -d "$domain" \
    --email "$email" \
    --agree-tos --non-interactive --no-eff-email --keep-until-expiring)

if ! systemctl is-active --quiet servicedesk-cert-renew-all.timer 2>/dev/null; then
    echo "WARNING: servicedesk-cert-renew-all.timer is not active — run the servicedesk update.sh so this certificate gets renewed." >&2
fi

cat <<EOF
Certificate ready for ${domain}. In the site file, use:
    ssl_certificate     /etc/letsencrypt/live/${domain}/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/${domain}/privkey.pem;
then apply it with: sudo ${DEPLOY_DIR}/nginx-reload.sh
EOF

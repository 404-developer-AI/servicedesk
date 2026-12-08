#!/usr/bin/env bash
# nginx-reload.sh — validate the live nginx config, then reload it.
#
# For other apps on this host that drop a site file into the extra-sites
# directory (/etc/servicedesk/nginx-sites.d/, mounted read-only into the
# servicedesk nginx container). Always reload through this script: it runs
# `nginx -t` inside the container first and only reloads when the whole config
# — the servicedesk's own server blocks plus every extra site — is valid. A
# failing test leaves the running nginx untouched and prints the error.
#
# Usage:  sudo /opt/servicedesk/deploy/nginx-reload.sh
#
# Exit codes: 0 reloaded, 1 config invalid (nothing changed), 2 nginx not
# running or not root.

set -euo pipefail

readonly NGINX_CONTAINER="servicedesk-nginx-1"

if [[ $EUID -ne 0 ]]; then
    echo "nginx-reload.sh must run as root (it uses the docker socket)." >&2
    exit 2
fi

if [[ "$(docker inspect -f '{{.State.Running}}' "$NGINX_CONTAINER" 2>/dev/null || echo false)" != "true" ]]; then
    echo "Container ${NGINX_CONTAINER} is not running — nothing to reload." >&2
    exit 2
fi

if ! out="$(docker exec "$NGINX_CONTAINER" nginx -t 2>&1)"; then
    printf '%s\n' "$out" >&2
    echo "nginx config test FAILED — nginx was NOT reloaded; the running config is unchanged." >&2
    echo "Fix or remove the offending file in /etc/servicedesk/nginx-sites.d/ and run this script again." >&2
    exit 1
fi

docker exec "$NGINX_CONTAINER" nginx -s reload
echo "nginx config OK — reloaded."

# Deployment runbook

Step-by-step for installing, updating, and rolling back a Servicedesk production install. The target host is always Ubuntu 22.04 or 24.04 LTS. All commands run as root.

---

## 1. Fresh install (one-liner)

### Prerequisites
- Ubuntu 22.04 or 24.04 server, root access, internet-facing.
- A domain (only needed for TLS — if you pick `SSL=no` you can install on a private IP or VPN-only host).
- The domain's A/AAAA record already points to this host **before** running the installer — Let's Encrypt validates on port 80 during the first-issue step.

### Command

```bash
bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/install.sh)
```

The script is tty-safe: `bash <(curl …)` keeps stdin attached to your terminal so interactive prompts work. Piping with `curl | bash` will NOT work because prompts get consumed by curl.

### Prompts

| Prompt | What it controls | Accept default? |
|---|---|---|
| Enable TLS via Let's Encrypt? | If yes, Certbot issues a cert on first run. If no, nginx serves only `:80`. | Production: yes. Dev demo: no. |
| Public domain | Used for both the Let's Encrypt cert and the `server_name` directive in nginx. | Type your real hostname. |
| Email for Let's Encrypt | Goes on the cert registration. Let's Encrypt emails 20 days before expiry. | Use an ops address. |
| Postgres app role | The DB role the app connects as. Used in `secrets.env` + `pg_hba.conf`. | `servicedesk_app` unless you have a convention. |
| App-database password | Enter blank → `openssl rand` generates a 32-char password. Or type your own. | Blank (auto-generate) — stored in `secrets.env`. |

### Non-interactive install

For CI / automation:

```bash
DOMAIN=sd.example.com \
EMAIL=ops@example.com \
SSL=yes \
DB_USER=servicedesk_app \
DB_PASSWORD="" \
CONFIRM=Y \
bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/install.sh)
```

Optional Postgres tuning overrides (v0.0.101), same env-var style: `PG_SHARED_BUFFERS`, `PG_EFFECTIVE_CACHE_SIZE`, `PG_WORK_MEM`, `PG_MAINTENANCE_WORK_MEM`, `PG_RANDOM_PAGE_COST` (set `4` for spinning disks), `PG_EFFECTIVE_IO_CONCURRENCY`, `PG_LOG_MIN_DURATION_MS` (slow-query log threshold, default 500). Unset = derived from host RAM (see step 3 below). The same variables are honoured by `update.sh`.

### What the script does

1. Verifies Ubuntu 22.04/24.04 + root.
2. Installs Docker + compose-plugin if absent.
3. Installs PostgreSQL 16 if absent, configures `listen_addresses` for the docker-gateway IP (172.17.0.1) and `max_connections = 200` (v0.0.99 — the app pins its Npgsql pool to 80, so the budget leaves room for pgAdmin/backups/update overlap), adds a `pg_hba.conf` line for the 172.17.0.0/16 bridge (scram-sha-256). Since v0.0.101 the same managed block also carries RAM-derived memory/planner tuning (`shared_buffers` 25 % of RAM capped at 8 GB, `effective_cache_size` 75 %, `work_mem` 16 MB, `maintenance_work_mem` RAM/16, SSD planner costs, `wal_compression`), preloads `pg_stat_statements` and sets `log_min_duration_statement` (default 500 ms); step 4 then creates the `pg_stat_statements` extension in the app database as superuser.
4. Creates the Postgres role + `servicedesk` database (idempotent — separate psql calls because `CREATE DATABASE` can't run in a transaction).
5. Generates `/etc/servicedesk/secrets.env` (mode 600 root:root) with the three required `SERVICEDESK_` env-vars. Skips this if the file already exists.
6. Creates `/etc/servicedesk/nginx-sites.d/` and the shared Docker network `edge` if they are missing (see section 6), then clones the repo into `/opt/servicedesk` (override via `INSTALL_DIR`).
7. Picks the right nginx template based on SSL yes/no.
8. Builds the image + starts the app container, waits for healthy.
9. Applies `REVOKE UPDATE, DELETE ON audit_log FROM <role>` — the hash-chain invariant can then only be broken by direct superuser access.
10. First-issue Let's Encrypt (standalone mode on :80) if SSL=yes.
11. Starts nginx and (SSL=yes) installs the certificate renewal units: the twice-daily `servicedesk-cert-renew-all.timer` and the Health-page "Renew now" bridge (section 5).
12. Writes `/root/servicedesk-install-summary.txt` (mode 600) with the setup URL, DB credentials, and a delete-reminder. Prints the same content to stdout.

### After install

1. Open `https://<domain>/setup` in a browser → run the setup wizard to create the first admin account.
2. Copy the contents of `/root/servicedesk-install-summary.txt` to a password manager.
3. Securely delete the summary file: `shred -u /root/servicedesk-install-summary.txt`.
4. Bookmark `https://<domain>/settings/health` — it's the admin-only dashboard for every background subsystem.
5. **Set the display timezone**: Settings → General → **Localization**. Pick an IANA zone (e.g. `Europe/Brussels`). Empty = fall back to the container's `TZ` env-var (auto-detected from the host during install). The "Currently resolved" subblock shows the zone + UTC offset the server is actually returning so you can verify without a refresh. This drives the sidebar clock, audit-log timestamps, and every timeline — SLA and business-hours calculations keep using their own per-schema zone and are unaffected.
6. **Review security-activity thresholds**: Settings → Health → **Security activity monitoring** (collapsible card). Defaults are intentionally non-alarmist (login_failed=10/h, csrf_rejected=5/h, rate_limited=50/h, login_locked_out=3/h, microsoft_login_rejected=5/h; Critical at 3× threshold). Tune down on quiet installs that want early warning, up on public-portal installs that legitimately see higher login-failure volume. `Acknowledge` acts as "counter reset" — subsequent ticks only count post-ack events, so a sustained attack still re-fires when fresh events cross the threshold.

### Configuration files

Two env-files sit on the host. They are separate on purpose: one is secret-grade, the other is free to back up in cleartext.

| Path | Mode | Contains | Backup OK? |
|---|---|---|---|
| `/etc/servicedesk/secrets.env` | 600 root:root | `SERVICEDESK_ConnectionStrings__Postgres`, `SERVICEDESK_Audit__HashKey`, `SERVICEDESK_DataProtection__MasterKey`, Graph client-secret, any other credential | **No — never copy in cleartext.** |
| `/etc/servicedesk/env.conf` | 644 root:root | `TZ`, `SERVICEDESK_TlsCert__Domain`, `APP_LE_EMAIL`, `APP_INSTALL_DIR`, `SERVICEDESK_AllowedHosts` | Yes — non-secret by design. |

Both files are loaded by the `app` service in `docker-compose.yml` (`env_file:` list). `env.conf` is also read by the host-side `servicedesk-cert-renew.service` via `EnvironmentFile=` — that's how the renewal helper gets `DOMAIN` + `APP_LE_EMAIL` without parsing anything.

`install.sh` and `update.sh` both do **append-only backfill** on `env.conf`: missing keys get added, existing keys are never overwritten. Safe to edit by hand between updates.

#### Host-header pinning (`SERVICEDESK_AllowedHosts`)

`install.sh` writes this key automatically with the single domain you entered. It pins Kestrel's `Host:` header validation — requests with a `Host` header that doesn't match are rejected before the request hits any controller. This blocks Host-header injection if nginx is ever bypassed (SSRF, misconfigured reverse proxy).

Override scenarios (edit `/etc/servicedesk/env.conf`, then `docker compose restart app`):

```bash
# CDN terminates TLS at a different hostname and forwards to your origin:
SERVICEDESK_AllowedHosts=desk.example.com;origin.example.com

# Multi-hostname install (vanity domain + default):
SERVICEDESK_AllowedHosts=help.example.com;support.example.com

# Internal-only install reached by IP (not recommended, dev only):
SERVICEDESK_AllowedHosts=*
```

Semicolon-separated. Wildcard `*` reverts to the dev-friendly default and disables Host-header validation — only do this behind a trusted internal network.

---

## 2. Update a running install (one-liner)

```bash
bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/update.sh)
```

### What it does

1. Preflight: confirms `/etc/servicedesk/secrets.env` + `/opt/servicedesk/.git` exist. Recovers the DB role from secrets.env.
2. Prompts to run `backup.sh` first (default Y — say yes, the extra 30 seconds is worth it).
3. Snapshots the current git SHA for rollback.
4. `git fetch --tags` + checkout the latest `v*` tag (or `REPO_REF=…` override).
5. Diffs `.env.example` against `secrets.env` for new `SERVICEDESK_*` vars; prompts for each one.
5b. Ensures Postgres `max_connections >= 200` (v0.0.99): if the effective value is lower, writes it into the servicedesk-managed `postgresql.conf` block and restarts Postgres (~2 s, restart-only parameter) while the old app is still running — Npgsql re-opens its pooled connections transparently. Skipped when the value is already ≥ 200 or no local Postgres is reachable via `psql`.
5c. Postgres server tuning (v0.0.101): the same step writes the RAM-derived memory/planner values, `wal_compression`, the slow-query threshold and `pg_stat_statements` (appended to any existing `shared_preload_libraries`) into the managed block — but **only for keys that are still at the Postgres default and not already in the block**, so a hand-tuned host is left alone. `max_connections` is only ever raised. Postgres is restarted once, only if the file changed, then `CREATE EXTENSION IF NOT EXISTS pg_stat_statements` runs in the app database. Both 5b/5c are skipped when no local Postgres is reachable via `psql`.
5d. Creates `/etc/servicedesk/nginx-sites.d/` and the `edge` network when missing, and installs/refreshes the certificate renewal units (timer included) when a certificate exists.
6. `docker compose build app` + stop/start.
7. Waits 120 s for the new container to become healthy.
8. **On health-fail → automatic rollback**: checks out the previous SHA, rebuilds, starts. You end up back on the version you started from; the failing version's container is gone.
9. Pulls the pinned nginx image and recreates nginx when the image or `deploy/nginx/*` changed — but only after `nginx -t` passes on the new config including every extra site. A failing test keeps the running nginx as-is and prints the error.
9b. Removes the servicedesk's own superseded images (label `be.steaan.app=servicedesk`, or `servicedesk/app:*` for images built before the label) and build cache older than a week. Other apps' images are never touched.
10. Re-applies the `REVOKE UPDATE, DELETE ON audit_log` (idempotent — safe even on a no-op update).
11. Prints a summary with the git range + landed commits.

### Update options

```bash
# Skip the backup prompt (not recommended — only for CI testing):
SKIP_BACKUP=1 bash <(curl -sSL .../update.sh)

# Target a specific tag instead of latest:
REPO_REF=v0.0.14 bash <(curl -sSL .../update.sh)

# Full non-interactive (CI):
NO_PROMPT=1 REPO_REF=v0.0.15 bash <(curl -sSL .../update.sh)
```

---

## 3. Manual rollback

If the automatic rollback already fired (health-check failed), you're already on the previous version. Just investigate the container logs:

```bash
docker logs servicedesk-app-1 --tail 200
```

If you need to roll back a version that DID come up healthy but is still broken (e.g. a logic regression caught only in production), re-run the updater pointed at the previous SHA:

```bash
# Find the previous release tag:
git -C /opt/servicedesk tag -l 'v*' | sort -V | tail -5

# Run the updater with it as the target:
REPO_REF=v0.0.14 bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/update.sh)
```

This follows the same flow as a normal update, including a fresh backup of the broken-but-running DB (recommended — the regression may have written bad rows you want to inspect later).

---

## 4. Troubleshooting

### `nginx` won't start — "SSL certificate not found"
Let's Encrypt cert failed during install. Check the install log output — typical causes:
- A-record doesn't point to this host.
- Port 80 was blocked by a firewall during standalone-mode issuing.
- Rate-limit on the Let's Encrypt endpoint (5 certs / week / domain).

Fix: solve the root cause, then re-run just the certbot step:

```bash
cd /opt/servicedesk/deploy
docker compose run --rm --service-ports --entrypoint certbot certbot \
    certonly --standalone -d <DOMAIN> --email <EMAIL> --agree-tos --non-interactive
docker compose up -d nginx
```

### App container crash-loops on boot
Check the retry-loop messages in `docker logs servicedesk-app-1`. Common causes:
- Postgres not reachable from the container. Verify `host.docker.internal` resolves to the host gateway: `docker exec servicedesk-app-1 getent hosts host.docker.internal`.
- `postgresql.conf` missing `listen_addresses = 'localhost,172.17.0.1'`. Check with `sudo -u postgres psql -tAc "SHOW listen_addresses"`.
- `pg_hba.conf` missing the docker-bridge host rule (`host servicedesk <role> 172.17.0.0/16 scram-sha-256`).

### "audit_log REVOKE" appears after every update
Expected. It's idempotent; re-applying a REVOKE that's already in place is a no-op.

### DataProtection-keyring errors at boot
This means Postgres is unreachable and DataProtection couldn't read the keyring. Retry-loop in `DatabaseBootstrapper` tolerates a slow-starting Postgres (2-min deadline). If it exceeds that, Postgres is genuinely offline — `systemctl status postgresql`.

### TLS card stays on "monitoring disabled" after adding a domain
The `tls-cert` subsystem is keyed on `SERVICEDESK_TlsCert__Domain` in `env.conf`. If you filled a domain during install but the card still reports "monitoring disabled":

```bash
# Confirm the key is present:
grep TlsCert /etc/servicedesk/env.conf

# If missing or wrong, edit it, then restart:
docker compose -f /opt/servicedesk/deploy/docker-compose.yml restart app
```

The reader parses `/etc/letsencrypt/live/<domain>/fullchain.pem`. If that path doesn't exist (SSL=no install, or cert never issued), the card flips to Warning with "Certificate not found" rather than "monitoring disabled" — that signals the domain is configured but the cert isn't there yet.

### TLS card flips to Warning even though the cert was just renewed
Check cert-file read permission for uid 10001 (the app container user):

```bash
docker exec servicedesk-app-1 ls -la /etc/letsencrypt/live/<domain>/fullchain.pem
```

`fullchain.pem` should be mode 644 (world-readable). Let's Encrypt sets that by default; only `privkey.pem` is 600. If perms drifted (custom symlinks, manual copy), restore the mode and restart the app.

### Security-activity card stays on "Waiting for first evaluation cycle…"
The monitor ticks every `Health.SecurityActivity.IntervalSeconds` (default 60s). On a fresh boot the card shows the waiting message until the first tick completes. If it persists beyond 2 minutes:

- Check `Health.SecurityActivity.Enabled` at `/settings/health` — `false` forces Ok + "Disabled" detail, never populates the counts.
- Check the app logs for an exception in `SecurityActivityMonitor.TickAsync` (usually a DB-read failure on `audit_log`).
- Drop `IntervalSeconds` to 10s temporarily to force a fast first tick, then restore.

### Security-activity keeps firing toasts on normal traffic
Thresholds are too low for your install's baseline. The upward-transition guard means each attack-episode triggers at most one Warning + one Critical toast — if you're seeing more, the card is genuinely crossing Ok→Warning repeatedly. Pull the 1h audit-log counts:

```sql
SELECT event_type, count(*)
FROM audit_log
WHERE utc > now() - interval '1 hour'
  AND event_type IN (
    'login_failed',
    'login_locked_out',
    'csrf_rejected',
    'rate_limited',
    'auth.microsoft.login.rejected_unknown',
    'auth.microsoft.login.rejected_disabled',
    'auth.microsoft.login.rejected_customer',
    'auth.microsoft.login.rejected_inactive',
    'auth.microsoft.login.failed_callback'
  )
GROUP BY event_type;
```

Raise the matching threshold at `/settings/health` → Security activity monitoring until the baseline sits comfortably below it. No restart needed — the monitor re-reads settings each tick.

### `53300: remaining connection slots are reserved for roles with the SUPERUSER attribute`
Postgres ran out of connection slots; the error lands in whichever worker opened next (typically `MailPollingService cycle crashed — will retry`) and API calls fail at the same moment. Check who holds the slots:

```sql
SELECT usename, application_name, state, count(*)
FROM pg_stat_activity
GROUP BY 1, 2, 3
ORDER BY 4 DESC;
```

Since v0.0.99 the budget is `max_connections = 200` (managed block in `postgresql.conf`, retrofitted by `update.sh`) against an app pool of 80 (`Maximum Pool Size`, override via `SERVICEDESK_Database__MaxPoolSize` in `secrets.env` — restart the app after changing). Verify with `sudo -u postgres psql -tAc "SHOW max_connections"`; if it still says 100 the update step was skipped (remote DB, or `psql` unavailable) — add `max_connections = 200` to `postgresql.conf` by hand and `systemctl restart postgresql`. If the app is the culprit at steady state, lower the health poll pressure first: Settings → Health → *Polling & report cache* (`Health.ReportCacheSeconds` up, `Health.PollIntervalSeconds` up) and Settings → General → Global search (`Search.MaxConcurrentSources` down).

### `trigger_runs` is huge / the DB dashboard shows a big spike every minute
Pre-v0.0.100 installs could accumulate one `skipped_no_match` row per minute per ticket whose reminder timer had elapsed but could never match (tickets that left Pending via merge or a trigger action). Since v0.0.100 the scheduler clears such elapsed timers and sweeps `skipped_*` rows older than `Triggers.SkippedRunRetentionDays` (default 30) in batches — a multi-million-row backlog drains within minutes of the first tick after the update (watch for `Trigger run retention: swept …` in the app log). Postgres reuses the freed pages after autovacuum but the table file does not shrink by itself; to hand the disk back, during a quiet moment:

```bash
sudo -u postgres psql -d servicedesk -c "VACUUM (FULL, ANALYZE) trigger_runs;"
```

`VACUUM FULL` takes an exclusive lock on the table for its duration (seconds to a minute at 1–2 GB) — trigger evaluation and the run-history page wait, tickets keep working. Verify with `SELECT pg_size_pretty(pg_total_relation_size('trigger_runs'));`.

### Which queries are slow? (`pg_stat_statements`, v0.0.101)
`install.sh`/`update.sh` preload `pg_stat_statements` and create the extension in the app database. Top offenders by total time:

```bash
sudo -u postgres psql -d servicedesk -c "SELECT calls, round(total_exec_time::numeric/1000,1) AS total_s, round(mean_exec_time::numeric,1) AS mean_ms, rows, left(query,120) AS query FROM pg_stat_statements ORDER BY total_exec_time DESC LIMIT 20;"
```

Reset the counters with `SELECT pg_stat_statements_reset();` to measure a fresh window. Individual statements slower than `log_min_duration_statement` (default 500 ms, `PG_LOG_MIN_DURATION_MS` at install/update time) also land in `journalctl -u postgresql` / `/var/log/postgresql/`. If the extension is missing (`relation "pg_stat_statements" does not exist`), the update step was skipped (remote DB / no `psql`) — add `shared_preload_libraries = 'pg_stat_statements'` to `postgresql.conf`, restart, and run `CREATE EXTENSION pg_stat_statements;` in the `servicedesk` database as superuser.

Verify the memory tuning landed with `sudo -u postgres psql -tAc "SHOW shared_buffers"` (expected ≈ 25 % of RAM, not `128MB`).

---

## 5. TLS certificate renewal

Every certificate in the `certs` volume renews automatically: `servicedesk-cert-renew-all.timer` runs `certbot renew` twice a day (03:00 and 15:00 plus up to an hour of random delay). certbot only renews certificates within 30 days of expiry, and nginx is HUP'd only when one was actually renewed. The Health page's **Renew now** stays available for an immediate renewal of the servicedesk's own certificate. No certbot sidecar.

### Scheduled renewal

```bash
systemctl list-timers servicedesk-cert-renew-all.timer   # next run
journalctl -u servicedesk-cert-renew-all                 # certbot output of past runs
systemctl start servicedesk-cert-renew-all.service       # run it now
```

A scheduled run writes to `renew.status` (and so to the Health card's "Last renew attempt") only when it renewed something ("Renewed automatically") or failed; a run with nothing due leaves the last result alone. It covers extra domains added with `deploy/cert-add.sh` too (section 6). It uses the webroot challenge for every certificate, including the first one `install.sh` issued in standalone mode.

### Normal flow

1. Open Settings → Health. The **TLS certificate** card shows the current cert's `Expires` and `Days remaining`. The card flips amber at <14 days and red at <7 days (or expired).
2. Click **Renew now**. Confirm the prompt.
3. The card updates within a second to "Last renew attempt: running …". After certbot finishes (typically 5–15 s) the line flips to "success" or "failed".
4. On success, nginx is HUP'd in-place — no dropped connections, no manual restart.

### What runs under the hood

The app drops `/var/lib/servicedesk/cert-renew/renew.request`. A `servicedesk-cert-renew.path` systemd unit watches the file (inotify `IN_CLOSE_WRITE`) and triggers the oneshot service that runs `docker compose run --rm --entrypoint certbot certbot certonly --webroot …` — same `certs`-profile container the installer used for first-issue, just with the webroot challenge so nginx keeps serving traffic. On success the helper sends `SIGHUP` to the nginx container; on failure the helper writes the error tail to `renew.status` for the Health card.

### Inspecting a failed renewal

```bash
# Live view of the helper's output:
journalctl -fu servicedesk-cert-renew

# Most-recent attempt (status file in the bind mount):
cat /var/lib/servicedesk/cert-renew/renew.status

# Full certbot log inside the container:
docker compose -f /opt/servicedesk/deploy/docker-compose.yml run --rm --entrypoint sh certbot \
    -c "tail -n 200 /var/log/letsencrypt/letsencrypt.log"
```

Common failure causes:
- **A-record drifted off this host** → certbot's webroot challenge can't be fetched. Fix DNS, retry from the Health page.
- **nginx :80 not serving** `/.well-known/acme-challenge/` → check `docker logs servicedesk-nginx-1` and confirm the active template is `default.conf.template` (not the http-only variant — that one omits the ACME location).
- **Let's Encrypt rate-limited** (5 renewals / week / cert) → wait it out; manual renewal isn't urgent until <7 days remain.

### Bypassing the bridge (manual renewal)

If the systemd unit itself is broken and you need to renew anyway:

```bash
cd /opt/servicedesk/deploy
DOMAIN=<your-domain> docker compose run --rm --entrypoint certbot certbot \
    certonly --webroot -w /var/www/certbot -d <your-domain> \
    --email <ops-email> --agree-tos --non-interactive --no-eff-email
docker kill -s HUP servicedesk-nginx-1
```

### Migrating from pre-v0.0.18 manual cron renewal

Installs created before v0.0.18 used a host-side cron entry (typically `@daily certbot renew` or a custom wrapper) to renew the Let's Encrypt cert. From v0.0.18 onward, renewal runs through the UI-triggered systemd.path bridge — the cron entry is no longer needed.

**Migration is safe to defer.** The systemd.path unit and an existing cron don't interfere with each other — certbot itself is idempotent and Let's Encrypt will short-circuit a renewal that's not yet due (<30 days to expiry). Leave both paths running through the first post-upgrade renewal cycle if you want a safety net.

**Steps (after `update.sh` has run at least once on the new version):**

1. Confirm the bridge is active:

   ```bash
   systemctl status servicedesk-cert-renew.path
   # Expect: active (waiting) — Condition: start condition met
   ```

2. Trigger a test-renewal from **Settings → Health → TLS certificate → Renew now**. Watch the card flip to "running" and then "success" within ~15 s. Certbot will return "Certificate not yet due for renewal" if you're still >30 days out; that counts as a successful dry-run of the bridge.

3. Remove the old cron entry. Common locations:

   ```bash
   # Root crontab:
   crontab -l | grep -i certbot
   crontab -e                    # delete the certbot line

   # Cron.d / cron.daily drop-ins (check all three):
   ls /etc/cron.d/ | grep -i certbot
   ls /etc/cron.daily/ | grep -i certbot
   ls /etc/cron.weekly/ | grep -i certbot

   # Certbot's own systemd timer (if installed via apt):
   systemctl list-timers | grep certbot
   systemctl disable --now certbot.timer     # only if found
   ```

4. Verify nothing else is still scheduled to touch `/etc/letsencrypt`:

   ```bash
   grep -rI letsencrypt /etc/cron.* /etc/systemd/system/ /var/spool/cron/ 2>/dev/null
   ```

Your remaining renewal paths should now be `servicedesk-cert-renew-all.timer` (scheduled) and the `servicedesk-cert-renew.path` unit (admin click).

### Disabling the bridge

If for some reason you want to revert to manual / cron-based renewal:

```bash
systemctl disable --now servicedesk-cert-renew-all.timer
systemctl disable --now servicedesk-cert-renew.path
```

Note that `update.sh` re-enables both on the next update.

The Health card's "Renew now" button still POSTs the renew request — the request file just sits unprocessed. The card will still show the live `Days remaining` based on the cert file directly.

## 6. Other apps on the same host

The servicedesk can share its host with other Docker apps. Its nginx stays the only process on ports 80/443 and serves their sites too; each app keeps its own containers, database and backups.

### What belongs to the servicedesk

| Item | Owner | Notes |
|---|---|---|
| `/opt/servicedesk`, `/etc/servicedesk/{secrets.env,env.conf}`, `/var/lib/servicedesk/` | servicedesk | |
| Docker network `servicedesk` (172.28.0.0/16), volumes `servicedesk_certs`, `servicedesk_acme-webroot` | servicedesk | Other apps' certificates live in `servicedesk_certs` too (see below). |
| Images labelled `be.steaan.app=servicedesk` / named `servicedesk/app` | servicedesk | Only these are pruned by `update.sh`. |
| `/etc/servicedesk/nginx-sites.d/*.conf` | the other apps | Created by `install.sh`/`update.sh`, contents never touched. Mounted read-only into nginx. |
| Docker network `edge` | shared | External; nginx joins it, other apps attach their container. Never removed by the servicedesk. |
| PostgreSQL | shared | The installer only rewrites its own marked block in `postgresql.conf` / `pg_hba.conf`; `max_connections` is only ever raised. `backup.sh` dumps only the `servicedesk` database. A PostgreSQL major-version upgrade affects every database on the host — plan it as such. |

### Adding a site

1. Point DNS for the new domain at the host.
2. Attach the app's container to the `edge` network (compose: a network `edge` with `external: true`).
3. Request a certificate — it is renewed with the others from then on:

   ```bash
   sudo /opt/servicedesk/deploy/cert-add.sh app.example.com            # email defaults to APP_LE_EMAIL
   ```

4. Copy `deploy/nginx/extra-site.conf.example` to `/etc/servicedesk/nginx-sites.d/<app>.conf`, fill in the domain and the container name, then apply:

   ```bash
   sudo /opt/servicedesk/deploy/nginx-reload.sh
   ```

   The script runs `nginx -t` first and only reloads when the whole config is valid; otherwise the running nginx stays as it was.

Rules for a site file:
- **443 only.** The servicedesk's port-80 server answers the ACME challenge and redirects to https for every host name.
- **Never `default_server`** — unknown host names keep landing on the servicedesk.
- **`proxy_pass` through a variable** with `resolver 127.0.0.11` (as in the example). A literal host name is resolved when nginx starts: if that app's container is down at that moment (a reboot, an update), nginx refuses to start and the servicedesk goes offline with it.
- Don't redefine `sd_timing`, `$connection_upgrade` or the `auth` rate-limit zone — reuse them.
- Always apply changes with `nginx-reload.sh`. A broken file that is never reloaded still breaks the next nginx start; `update.sh` tests the config before it recreates nginx and leaves the old one running if the test fails.

### Disk space

`update.sh` and `backup.sh` check the free space on the disk they write to, so space taken by other apps counts against the same limits (`UPDATE_MIN_FREE_GB`, `BACKUP_MIN_FREE_PERCENT`).

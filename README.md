# Servicedesk

A self-hosted helpdesk for IT service teams. One install per organisation, on a single Ubuntu host, with Microsoft 365 mail built in. Tickets, mail, attachments and the audit trail stay on your own server.

![Ticket view](docs/screenshots/ticket.jpg)

<p align="center">
  <img src="docs/screenshots/ticket-list.jpg" alt="Ticket list" width="49%">
  <img src="docs/screenshots/dashboard.jpg" alt="Dashboard" width="49%">
</p>

## Features

**Tickets and mail**
- Mail to your support mailbox becomes a ticket; replies thread back onto it, in both directions.
- Note, Mail and Call buttons on every ticket — internal notes, outgoing mail and logged phone calls, each with its own templates.
- Checklists per ticket (from admin templates) that can block closing until the required steps are done.
- Interactive forms (text, choices, dates, agents, contacts, queues, articles with quantities) that agents fill in from the composer; saved as an internal note, versioned, and listed in the ticket's side panel. Triggers can act on a saved form — for example move the ticket to the queue, owner and date filled in on it.
- Reply to and like internal notes, with threaded replies and notifications for the author.
- Group tags: @@-tag a group of agents; the group shares one tag until a member acknowledges it, or — for groups set to personal acknowledgement — until every member has marked it as read. Hovering a tag in the sidebar shows the full note it sits in.
- Follow tickets: followed tickets are listed in the sidebar, marked as soon as something happens on them, and can carry a personal note on why you follow them.
- A back office work list for forms that need follow-up: open the ticket on top of the list, see who is working on what, mark a form handled with a note, and let triggers decide what happens on the ticket.
- Optional Outlook calendar planning from forms: appointments per technician or a Teams meeting with invitees, over one or several days, with a live double-booking check (Microsoft 365, `Calendars.ReadWrite` application permission).
- Calendar schedules: recurring daily duties planned a week at a time from shared templates, with the agent per appointment or per day, synced to each agent's Outlook calendar.
- Views can split their tickets into tabs per category.
- Project tickets that group related tickets, with their logged time rolled up.
- Campaigns: mail many tickets at once — for example a planned-maintenance request — with one personalised mail per ticket, sent from that ticket. Schedule a round for later, let customers approve, decline or ask for another moment through a link in the mail, follow up who answered, and let tickets wait for the customer until a pending date.
- A separate marketing address list: import addresses from CSV, group them with tags and segments, and let recipients unsubscribe per mail category. Design mail templates from blocks in your own logo and colours with a live preview and test mails, or let the optional AI design a mail from a briefing, a web page and your images. Send a mailing now or at a planned moment at a controlled pace, follow deliveries, opens and clicks per recipient, add buttons that create a ticket, and let answers become tickets. Test two versions of a mail before the rest goes out, and let people sign up through a public form that they confirm by mail.
- A maintenance planner for recurring interventions (for example a half-yearly firewall update): link the customers a plan applies to, and ahead of every intervention each of them gets a new ticket and the request mail, with the answers followed in that round's campaign.
- Triggers, SLA targets, call-back and research flags, merge and split, and bulk actions on many tickets at once.

**Finding things**
- Saved views with their own filters, grouping, column layout and an optional search box. Each agent chooses on their profile which groups start collapsed, per view, with a red dot on a collapsed group that holds New or Open tickets.
- Global search (Ctrl/Cmd+K) across tickets, contacts, companies, knowledge base and settings — always limited to what the user may see.

**For your customers**
- A customer portal where contacts follow their tickets, reply and open new requests. Sign-in requires an authenticator app; new registrations are approved by your team.

**For your team**
- Time tracking on tickets, with a monthly overview, hours per customer and export.
- A knowledge base for step-by-step guides (headings, numbered steps, callouts, tables, sized screenshots with click-to-zoom and an on-page outline; articles can be exported and imported as a package, images included), dashboards and Insights reports.
- Live updates: see who is working on a ticket, and lists refresh by themselves.
- A mobile version for phones and tablets: views, ticket detail, search, notes, logged calls and @@-mentions, installable on the home screen (online only).
- A list of your signed-in devices, so a lost or shared phone can be signed out from elsewhere.

**Integrations** (each optional and off by default)
- Microsoft 365 — mail (Microsoft Graph) and single sign-on for staff.
- Accounting sync (Wolters Kluwer Adsolut), Telavox call pop-ups and caller name lookup in the Telavox app, Tactical RMM assets, and a one-time import from Zammad.
- TD SYNNEX order tracking: open orders, expected ship dates and deliveries on an Order Management page, linked to tickets; a change on a linked order can run triggers.

**Administration**
- Everything tunable lives on a searchable Settings page — no config files to edit.
- A health page, a tamper-evident audit log, and a performance page that shows where time is spent.
- Two themes per user: *Steaan* (flat and light, the default) and *Nebula* (light or dark).

## Screenshots

**Customer portal** — customers see the tickets of their company and follow the conversation.

<p align="center">
  <img src="docs/screenshots/portal-tickets.jpg" alt="Customer portal: ticket list" width="49%">
  <img src="docs/screenshots/portal-ticket.jpg" alt="Customer portal: ticket conversation" width="49%">
</p>

**Settings** — every option lives on one searchable Settings page, each with a short explanation.

<p align="center">
  <img src="docs/screenshots/settings-tickets.jpg" alt="Ticket settings" width="49%">
  <img src="docs/screenshots/settings-portal.jpg" alt="Customer portal settings" width="49%">
</p>

**Performance** — shows where time is spent, from the server to the browser.

![Performance page](docs/screenshots/performance.jpg)

*All screenshots use anonymised demo data.*

## Built with

ASP.NET Core 10 (C#) · PostgreSQL · React 19 + TypeScript · Tailwind CSS · SignalR · Docker Compose + Nginx

## Requirements

- **Ubuntu 24.04 LTS** (`x86_64`), with root or passwordless `sudo`.
- A public DNS record pointing at the host, with ports `80` and `443` open (for Let's Encrypt).
- Optional: a Microsoft 365 tenant for mail and sign-in — can be set up after installation.

## Install

One command on a fresh host:

```bash
bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/install.sh)
```

The installer asks for the domain, an admin email and a few database details, then sets up Docker, PostgreSQL (on the host), the app with Nginx, and TLS certificates. It can be re-run safely. At the end it prints a one-time link to create the first admin account.

The host firewall and SSH configuration are left untouched — open `80` and `443` (and `22` for yourself) on whatever firewall you use.

TLS certificates renew automatically. Other Docker apps can run on the same host and be served by the same Nginx, each with its own certificate — see [other apps on the same host](docs/deployment-runbook.md#6-other-apps-on-the-same-host).

More detail: [deployment runbook](docs/deployment-runbook.md) · [Microsoft Graph setup](docs/microsoft-graph-setup.md)

## Update

```bash
bash <(curl -sSL https://raw.githubusercontent.com/404-developer-AI/servicedesk/main/deploy/update.sh)
```

Offers a backup first and rolls back automatically if the new version does not start cleanly. Users who have the app open are moved to the new version on their own, without losing their session.

## Backup and restore

```bash
sudo /opt/servicedesk/deploy/backup.sh
sudo /opt/servicedesk/deploy/restore.sh /var/backups/servicedesk/<timestamp>
```

A backup holds the database and the stored files together, so a restore is always consistent. Unchanged files are shared with the previous backup, and the newest 5 backups are kept (`BACKUP_RETAIN`). Keep backups off the server's own disk — `sudo BACKUP_ROOT=/mnt/backup/servicedesk /opt/servicedesk/deploy/backup.sh` — so they survive losing it. A backup or update that would not fit on the disk stops before it changes anything. See the [backup runbook](docs/backup-runbook.md).

## Local development

No Docker needed: PostgreSQL runs natively, the API on Kestrel and the frontend on Vite.

```bash
# 1. Create a PostgreSQL database and role; the schema is created on first run.

# 2. Development secrets (user-secrets, not .env):
dotnet user-secrets --project src/Servicedesk.Api set "ConnectionStrings:Postgres" "Host=localhost;Database=servicedesk_demo;Username=sd_dev;Password=..."
dotnet user-secrets --project src/Servicedesk.Api set "Audit:HashKey"            "$(openssl rand -base64 32)"
dotnet user-secrets --project src/Servicedesk.Api set "DataProtection:MasterKey" "$(openssl rand -base64 32)"

# 3. API on :5080
dotnet run --project src/Servicedesk.Api

# 4. Frontend on :5173 (proxies /api and /hubs to the API)
cd src/Servicedesk.Web
npm install
npm run dev
```

## Security

- Parameterised SQL only; input validated at every boundary.
- Argon2id passwords, TOTP two-factor authentication, Microsoft 365 sign-in for staff.
- HTTPS with HSTS, Content-Security-Policy, CSRF protection and rate limiting.
- Secrets and sensitive fields encrypted at rest.
- Append-only, hash-chained audit log.
- Suspicious addresses (vulnerability-scanner probes, abuse bursts) are raised for an admin to block or whitelist; obvious scanners are blocked temporarily straight away.

To report a vulnerability, see [SECURITY.md](SECURITY.md).

## License

Apache License 2.0 — see [LICENSE](LICENSE). Provided as is, without warranty of any kind.

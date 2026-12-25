# Sigil (سجل)

Self-hosted error monitoring platform. An open developer-friendly alternative to Sentry.

Sigil ingests events from **Sentry-compatible SDKs**, groups errors into issues using intelligent fingerprinting, and provides a web interface for debugging and triage while giving you full control over your data and infrastructure.

Built with .NET 11, PostgreSQL, and Blazor.

---

## Quick Start
Run the following line in your terminal and then follow the on-screen instructions:
```bash
curl -fsSL https://raw.githubusercontent.com/alaa13212/Sigil/refs/heads/master/deploy/install.sh | bash
```

Open **http://localhost:8080** and complete the setup wizard to create your admin account and first project.

---

## Features

### Event Ingestion & Processing

- **Sentry-compatible ingestion API**: accepts envelopes from any Sentry SDK
- **Message normalization**: Customized regex rules to strip dynamic values (UUIDs, IPs, numbers, hashes) for consistent issue grouping
- **Multi-level LRU caching**: Projects, Releases, Issues, Tags, EventUsers cached to reduce a database load
- **Release health**: sessions reported by the SDKs are added to hourly totals per release and environment; no single session is stored
- **Cron monitoring**: scheduled jobs that report through the SDK (`Sentry.withMonitor`, `captureCheckIn`) appear by themselves, with the schedule the SDK sends. Sigil notices runs that fail, start late, never start or never end
- **SDK losses**: events an SDK dropped before sending, as its client reports count them, are listed with the other ingestion problems of the project
- **Two-phase pipeline**: envelopes are buffered and written in batches, then digested asynchronously into issues, buckets and tag aggregates
- **Crash-safe**: raw envelopes are retained and can be replayed through re-ingestion if processing fails
- **Failure visibility**: a digestion monitor groups the envelopes that failed to process by error, and retries them per group

### Issue Grouping

- **Fingerprint-based grouping**: events are deduplicated and grouped into issues by fingerprint (exception type + message + stack trace)
- **Occurrence tracking**: first seen, last seen, and occurrence count per issue
- **Issue Merge**: allows for merging issues with different fingerprints into a single issue
- **Merge sets**: a group of issues tracked as one aggregate, kept fresh during ingestion and merge operations
- **Hourly event buckets** power the activity sparklines on issue and release views

### Triage & Workflow

- Issue status: open / resolved / ignored, with reopen
- **Ignore until** a time, a number of events, a number of affected users, or until the issue escalates: twice as many events in a day as on its busiest day of the week before, and at least 20. The issue then opens again by itself
- Priority per issue, set automatically and adjustable
- No assignees or comments: work is followed in your issue tracker, and the ticket is linked from the issue
- Activity log recording status changes, priority changes and merges
- **Recommendations engine**: background analyzers surface project-level setup problems (see below)
- **Shared links**: give external collaborators read-only access to a single issue via a token URL, with an expiry
- **Issue tracker integration**: create and optionally two-way sync linked tickets. Resolving or ignoring an issue closes its ticket, but ignoring it only until later leaves the ticket open

### Alerting

- **Channels**: Slack and generic webhook
- **Seven trigger types**:
  - `NewIssue` — first occurrence of a new issue
  - `IssueRegression` — a resolved issue starts receiving events again, or an ignored one reaches its limit
  - `ThresholdExceeded` — an issue exceeds N events within a time window
  - `NewHighSeverity` — a new issue at or above a minimum severity
  - `UsersAffected` — an issue affects N different users within a time window
  - `EventIncrease` — an issue has N percent more events than in the period before, or at the same time a day or a week earlier, with a minimum event count
  - `MonitorFailure` — a scheduled job fails, does not start in time or does not finish
- **Conditions** per rule on the environment or any other tag, such as production only. A rule for new issues then fires when an issue first reaches production, even if it is known from staging
- Ignored issues send no alerts
- **Minimum severity** gate and **cooldown period** per rule, so a flapping issue does not spam a channel
- **Delivery history**: every attempt is recorded with its delivery status and any error message, viewable from the admin area

### Data Hygiene

- **Sensitive data scrubbing** — passwords, tokens, keys, cookies, card numbers and the like are replaced with `[Filtered]` as an event arrives, before anything is stored. It is on by default. **Project settings → Sensitive data** adds more field names and patterns, keeps fields that only look secret, and shows what happens to a sample event. It applies to new events only. Lines of source code around a stack frame are searched for secret text but not for field names, and attached files are stored as they are.

The other four are per-project, rule-based, and applied during digestion.

- **Normalization rules** — ordered regex `pattern` → `replacement` pairs applied to event messages before fingerprinting. This is what keeps a UUID or a memory address in a message from splitting one issue into a thousand.
- **Inbound filters** — field/operator/value conditions that **reject** unwanted events at the door (for example dropping health-check or debug traffic). Operators: equals, contains, starts-with, ends-with, regex.
- **Stack trace filters** — conditions that drop frames or whole events out of the stack trace, so noisy framework internals stop dominating a group.
- **Auto-tag rules** — when a condition matches, apply a tag automatically, so common slices stay filterable without asking every team to remember to tag.

### Source Code & Debugging

- **Source code integration**: connect GitHub, GitLab or Bitbucket, link repositories to a project, and read the offending source snippet inline in the stack trace viewer
- **Likely commits**: with a repository linked, an issue names the commits that changed a file of its stack trace between the release it came with and the one before, with their author. A ticket created from the issue lists them too. Nobody is assigned. It needs release names that hold a commit or a tag of the repository, such as `shop@1.4.0`
- **Source maps**: `sentry-cli` and the Sentry bundler plugins upload them with an upload token from the project settings. Events whose SDK sends debug IDs show and group by the original files, functions and lines; for others, the frames are resolved by release and path when you open them. An event says when a source map is missing, and re-ingesting it after the upload makes it readable
- **Native, mobile and Unity crashes**: with the optional Symbolicator container, addresses and shortened names of iOS, Android (NDK, R8 and ProGuard), Linux, Windows and Unity IL2CPP apps become functions and lines. Minidumps of Breakpad and Crashpad are read too. See [Native and mobile apps](#native-and-mobile-apps)
- **Upload tokens**: belong to one project, only upload, and stop working when you delete them
- **In-app frame highlighting** in the stack trace viewer
- **Breadcrumbs viewer**: vertical timeline of the actions leading up to the error, with relative timestamps and expandable data
- **Event timeline** with navigation between occurrences
- **Attachments**: files the SDK sends with an event, such as screenshots, logs and view hierarchies, are shown on the event or offered for download
- **User and context sections**, plus a raw JSON viewer with copy and download

### Authentication & Access Control

- **Email/password authentication** with cookie-based sessions for the UI
- **Passkey Authentication**: login with a one-time passkey or with a **YubiKey**
- **Single sign-on**: sign in through an external SAML or OpenID Connect identity provider (Okta, Entra ID, Keycloak, ADFS, …)
- **Teams and projects**: group projects under a team and grant per-user roles (`Owner`, `Admin`, `Member`)
- **Project-scoped authorization** enforced on every mutating API route
- **Read-only API tokens**: create a token in **Settings → API Tokens** and present it as `Authorization: Bearer <token>`. A token authorizes `GET` and `HEAD` requests under `/api` only, never carries the admin role, and is refused by the endpoints that return a secret.
- **Audit log**: who changed which setting, access right or key, and when, with the values before and after. Administrators see all of it under **Admin settings → Audit log**, and team admins see that of their projects in the project settings. Secrets are only listed as changed, and team roles that single sign-on assigns at sign-in are not listed
- **Invite-only onboarding**: an admin creates an invite link per user, and the recipient activates
  their own account from it. There is no open self-registration.

### Reliability Limits

- **Ingestion rate limits**: a sliding-window limiter with a global cap, a default per-project cap, and a per-project override. Only events count towards these caps; a separate request cap covers everything else the SDKs send, such as sessions, or traces, which Sigil counts and drops. Over-limit traffic is rejected rather than allowed to degrade the database.
- **Retention**: a background worker enforces a maximum age for events and session totals and a maximum event count, with global defaults and per-project overrides. Failed raw envelopes have their own, shorter, retention window.
- **Prometheus metrics**: a `/metrics` endpoint exports issue counts, severity-separated event volumes over 5m/15m/1h/24h windows, ingestion counters, digestion backlog and oldest-pending age, release info, new-issue counts, alert deliveries and build info, gated by a dedicated token or a CIDR allow-list.

### Web UI

**Issue Management**
- Issue list with filtering by status (open/resolved/ignored, with counts), severity (fatal/error/warning/info/debug), and free-text search
- `key:value` search grammar over tags, alongside free text, with `is:unviewed` and `is:bookmarked`
- Search suggestions for tag names, tag values and `is:` filters as you type
- Notice of new activity while the list is open, applied when you choose
- Sort by last seen, first seen, occurrence count, or priority
- Activity sparkline and affected user count per issue row
- Issues without a place in the code show the transaction, logger, release and environment of their representative event
- Titles show the message of a representative event instead of its normalized form; the issue page also shows the pattern that groups them
- Bulk triage: select several issues to resolve, ignore, reopen or prioritize them at once, with undo for status changes
- "Needs attention": the most important open issues, calculated from severity, recent events, affected users and regressions, next to the latest, the regressed and the most active ones

**Overviews**
- One for every project: issues that need attention, events with a mark for each release, release health, and problems with the setup or with events that were refused, lost or failed
- One for every team: the same across its projects, events split by project, projects that need the most attention first, and those that stopped sending events
- One across all of your projects

**Issue Detail**
- Representative event with inline stack trace viewer (in-app frame highlighting; when the SDK marked no frame as in-app, the likely starting point stands out and logging and runtime frames are folded)
- Event summary (request, environment, release, user, browser, system, runtime), and copying the event as Markdown
- Event timeline with navigation between events
- List of all events that shows what differs between them: request, user, browser, environment and release
- Breadcrumbs viewer: vertical timeline showing the trail of actions before the error, relative timestamps, expandable data
- Status actions: resolve, resolve in the next release, ignore, ignore until, reopen
- Previous and next issue of the filtered list, without going back to it
- Create a ticket in the connected tracker, or open the linked one; the ticket and its status also show in the issue list
- Priority selector
- Activity log: status and priority changes, merges
- Tag display grouped by key with occurrence frequency

**Event Detail**
- Full stack trace viewer with in-app frame highlighting
- Breadcrumbs timeline
- Tags table (key/value)
- User info
- HTTP request (credential headers hidden) and SDK contexts; both are left out of links shared without an account
- Attachments: screenshots, text files and view hierarchies are shown, everything else can be downloaded. Links shared without an account do not include them
- Raw JSON viewer copy to clipboard and download

**Project & Navigation**
- Project selector in sidebar: supports multiple projects
- Project settings, split into focused pages for alerts, normalization, inbound filters, auto-tags, stack trace filters, source code, source maps, issue tracker integrations, re-ingestion, limits and recommendations
- Guided SDK setup on a new project, with a test event and a live wait for the first real one
- DSN display and copy, API key rotation
- Releases list and release detail with per-issue activity, crash-free sessions and users, and adoption in the last 24 hours
- A release that crashes clearly more often than the one before it, in the same environment, is flagged under "Needs attention"
- Command palette (`Ctrl+K`) for issues, releases, tags and pages
- Home dashboard: activity, events, open issues and last event of every project
- Keyboard shortcuts for triage: `J`/`K` to move, `X` to select, `E` to resolve, `I` to ignore, `N`/`P` for the next and previous issue; press `?` for the full list
- Light and dark themes, following the system by default

### Project Recommendations

A background analyzer periodically inspects each project and raises actionable recommendations, surfaced on the project's recommendations page. Current analyzers cover:

- No alerts configured
- Missing `environment` tag
- Missing user context
- Anonymous users everywhere
- High-cardinality tags
- High volume with no grouping in place
- Log-level-only events (everything sharing one fingerprint)
- Low event diversity
- No in-app frames
- No semver releases
- Release never changes

Each recommendation carries a severity, a description, an action link, and can be dismissed.

### First-Time Setup Wizard

- Auto-detected on first run
- Step-by-step flow:
  1. Welcome screen
  2. Database connection check and migration runner
  3. App configuration (host URL)
  4. Admin account creation
  5. First team and project creation with platform selection
  6. Integration guide with DSN and SDK code snippets
- Setup route is disabled after completion

---

## Command Line

`sigil` reads issues, events and releases from a terminal, a script or a coding agent. It cannot change
issues, projects or settings.

### Install

Download the archive for your system from the [latest release](https://github.com/alaa13212/Sigil/releases/latest)
and put `sigil` on your `PATH`. It needs no .NET installation. The archives are `sigil-cli-<system>`, for
`linux-x64`, `linux-arm64`, `osx-x64`, `osx-arm64`, `win-x64` and `win-arm64`.

```bash
curl -fsSL https://github.com/alaa13212/Sigil/releases/latest/download/sigil-cli-linux-x64.tar.gz | sudo tar -xz -C /usr/local/bin sigil
```

### Connect

```bash
sigil login --url https://sigil.example.com
```

This opens Sigil in your browser, where you sign in as usual and approve the code that the terminal shows.
On a machine without a browser, open the address it prints on any other device. The login lasts 90 days and
appears in **Settings → API Tokens**. `sigil logout` revokes it.

To use a token you created in **Settings → API Tokens** instead, run `sigil login --with-token`, or pipe the
token in.

The token is stored in your user profile, readable only by you. A script can set `SIGIL_URL` and
`SIGIL_TOKEN` instead, which take precedence. `SIGIL_PROJECT` sets the default for `--project`.

### Use

```bash
sigil project list
sigil issue list --project Shop --since 24h --level error
sigil issue list -p Shop is:unviewed environment:production timeout
sigil issue view 42                 # with the stack trace of an example event
sigil issue view "https://sigil.example.com/projects/1/issues/42?event=1234"
sigil event list --issue 42
sigil event view 1234 --all-frames  # library frames are left out otherwise
sigil release list -p Shop
sigil issue view 42 --json          # every command that lists or shows data takes --json
```

Wherever a command takes the id of an issue, event or release, it also takes the link from the browser or an
alert. Put it in quotes, since shells give `&` and `?` a meaning of their own.

To let a coding agent investigate a link you paste, add this to its instructions, such as `AGENTS.md`:

```markdown
For a Sigil link, run `sigil issue view "<link>"`. `sigil event list --issue "<link>"` lists the other events.
Add `--json` for all details.
```

`sigil issue list` shows open issues unless `--status` says otherwise, and its search is the one of the web
interface. `sigil <command> --help` lists all options. A failure exits with a code other than 0 and explains
itself on the error stream.

As in the web interface, opening an issue or a list marks it as viewed for the owner of the token.

---

## SDK Integration

Sigil accepts events from any Sentry SDK. After creating a project, copy its DSN from the project settings page or the setup wizard.

## Configuration

### Single Sign-On

Identity providers are configured at runtime in **Settings → Single Sign-On**, no restart or redeploy needed.
Set the host url first, since the URLs given to the identity provider are derived from it.

#### SAML

Sigil acts as a SAML service provider:

1. Add a connection with the identity provider's entity id and metadata URL. The metadata is downloaded
   immediately and refreshed every 30 minutes, so certificate rollovers are picked up automatically.
2. Register Sigil with the identity provider using the values shown on the same page:

   | Value         | URL                                    |
   |---------------|----------------------------------------|
   | Metadata URL  | `{host url}/saml/sp`                   |
   | ACS URL       | `{host url}/saml/sp/Acs`               |
   | Entity id     | `{host url}/saml/sp`                   |

#### OpenID Connect

1. Register a confidential web application with the identity provider, using the authorization code flow.
2. Add a connection with the issuer URL (https), the client id and the client secret. PKCE is always used.
   The issuer must match the one in `{issuer}/.well-known/openid-configuration`.
3. Register the redirect URI shown on the connection: `{host url}/oidc/callback/{connection id}`.

The default scopes are `openid profile email`. Add the scope your provider needs to return groups, if any.
Users are identified by their `sub` claim, and sign-in is refused when `email_verified` is false.

#### Access

Map identity provider groups to Sigil teams and roles on the connection. Teams are created on demand when a
group references a team that does not exist yet, and a group can grant the global admin role. Group names are
matched as a whole, so distinguished names can be used.

Sign-in is offered for every enabled connection on the login page. A user signing in for the first time is
created with pending access and has to be approved by an administrator in **Settings → Single Sign-On**. An
account is tied to the connection it was approved for; other connections cannot sign in to it.

Mark a connection as trusted to skip the approval. Everyone the provider signs in then gets access right away,
including to an existing Sigil account with the same email address, so only trust a provider that controls or
verifies the addresses it sends. People already waiting get access the next time they sign in. Rejected people
stay rejected, and accounts tied to another connection stay tied to it.

> Serve the instance over HTTPS when a SAML identity provider is on another site. Browsers only send the
> cross-site assertion cookie over HTTPS, so a plain HTTP instance can only complete a sign-in with an
> identity provider that shares the same site.

Configuration via environment variables (see `.env.example`):

| Variable            | Default              | Description                  |
|---------------------|----------------------|------------------------------|
| `POSTGRES_USER`     | `sigil`              | PostgreSQL username          |
| `POSTGRES_PASSWORD` | `sigil_dev_password` | PostgreSQL password          |
| `POSTGRES_DB`       | `sigil`              | Database name                |
| `SIGIL_PORT`        | `8080`               | Host port to expose Sigil on |

#### File storage

Attached files are kept outside of the database: on the local disk by default, or in any S3-compatible service.
Set these for the `sigil` service, for example in `.env`:

| Variable | Default | Description |
|---|---|---|
| `Storage__Type` | `Local` | `Local` or `S3` |
| `Storage__Path` | `data/files` | Directory for `Local`. In the container it is `/app/data/files`, which the compose file keeps in the volume `sigil-data` |
| `Storage__S3__Bucket` | | Bucket, which has to exist |
| `Storage__S3__Region` | | Region of the bucket |
| `Storage__S3__ServiceUrl` | | Address of a service other than Amazon S3, such as `https://minio.example.com` |
| `Storage__S3__AccessKey`, `Storage__S3__SecretKey` | | Credentials. Without them, the usual AWS sources are used, such as the role of the machine |
| `Storage__S3__Prefix` | | Folder inside of the bucket |

Changing the storage does not move the files that are stored already. Back up the directory or the bucket together
with the database.

#### Native and mobile apps

Crashes of native code hold addresses instead of functions, and R8 or ProGuard shortens the names in an Android app.
Sigil makes them readable with [Symbolicator](https://github.com/getsentry/symbolicator), a service that runs next to
it in its own container. It is optional: without it, Sigil stores these events as the SDK sent them.

1. Put [`docker-compose.symbolicator.yml`](deploy/docker-compose.symbolicator.yml) next to your `docker-compose.yml`, add this
   line to `.env` (with `;` instead of `:` on Windows) and run `docker compose up -d`. It needs Docker Compose 2.23.1 or newer.

   ```
   COMPOSE_FILE=docker-compose.yml:docker-compose.symbolicator.yml
   ```

2. Create a token in **Project settings → Uploads**, and upload the debug files in your build with the commands shown there.

An event says which debug files are missing. Re-ingest it after uploading them.

| Variable | Default | Description |
|---|---|---|
| `Symbolicator__Url` | | Address of Symbolicator. Empty turns it off. The compose file above sets it |
| `Symbolicator__SigilUrl` | `http://sigil:8080` | Address at which Symbolicator reaches Sigil, to fetch debug files |
| `Symbolicator__UseMicrosoftSymbols` | `false` | Fetches the symbols of Windows libraries from the public server of Microsoft, which sees their names and versions |
| `Symbolicator__TimeoutSeconds` | `60` | How long one event may take before it is stored as it is |
| `Symbolicator__MaxDebugFilesMegabytes` | `20480` | Room for the debug files of one project. Above it, the oldest are deleted |

- Frames of the system libraries of Apple and Android stay addresses unless you upload their symbols as well, for iOS from
  `~/Library/Developer/Xcode/iOS DeviceSupport` on the Mac that built the app.
- For lines in C#, Unity has to build with the IL2CPP argument `--emit-source-mapping`, and with debug symbols set to
  **Full**. Jobs that Burst compiled show their names only.
- Crashpad can send minidumps to `/api/<project id>/minidump/?sentry_key=<public key>`, the address of Sentry.
- Symbolicator is made by Sentry and comes under its own licence, [FSL-1.1-MIT](https://github.com/getsentry/symbolicator/blob/master/LICENSE.md).
  It allows everything but offering a competing product, and is not part of Sigil.

Batch worker tuning in `appsettings.json`:

```json
{
  "BatchWorkers": {
    "EventIngestion": {
      "BatchSize": 50,
      "Cap": 1000,
      "FlushTimeout": "00:00:02"
    }
  }
}
```

Sign-in session lifetime in `appsettings.json`:

```json
{
  "Auth": {
    "SessionDays": 30
  }
}
```

The sign-in cookie is persistent and slides on every authenticated request, so a session stays alive for
`SessionDays` days of inactivity.

Runtime limits are stored in the database rather than in configuration files, so they are editable
from the admin settings page and overridable per project. Defaults shown are what a fresh install uses:

| Setting | Global default | Per-project override | Description |
|---|---|---|---|
| `rate_limit_global_limit` | 50,000 | — | Global event cap per window |
| `rate_limit_default_project_limit` | 50,000 | `rate_limit_max_events_per_window` | Per-project event cap per window |
| `rate_limit_project_request_limit` | 100,000 | — | Requests per project per window, whatever they hold. Never lower than the event cap of the project |
| `rate_limit_window_seconds` | 60 | — | Rate limit window |
| `retention_default_max_age_days` | 90 | `retention_max_age_days` | Maximum event age |
| `retention_default_max_events` | 250,000 | `retention_max_event_count` | Maximum events retained per project |
| `retention_check_interval_minutes` | 60 | — | Retention sweep interval |
| `retention_failed_envelope_max_age_days` | 7 | — | Retention for failed raw envelopes |
| `attachment_default_max_file_mb` | 20 | `attachment_max_file_mb` | Largest attached file that is stored, `0` for none. A request can hold at most 50 MB |
| `attachment_default_max_total_mb` | 1,024 | `attachment_max_total_mb` | Size of all attached files of a project. Above it, the oldest are deleted |

### Operational Endpoints

| Endpoint | Purpose |
|---|---|
| `/health` | Health check, mapped for container orchestrators |
| `/metrics` | Prometheus metrics, token- or CIDR-gated (see [Metrics](#metrics)) |
| `/api/*` | REST API consumed by the Blazor client and available for scripting |

### Metrics

`GET /metrics` returns metrics in the Prometheus text exposition format. Metrics cover issue
counts, event volumes, ingestion health, digestion backlog, alert delivery outcomes and build
information:

| Metric | Type | Labels | Meaning |
|---|---|---|---|
| `sigil_issues` | gauge | `project`, `status`, `level` | Current issue count |
| `sigil_events` | gauge | `project`, `level`, `window` | Events received within the window (`5m`, `15m`, `1h`, `24h`) |
| `sigil_events_ingested_total` | counter | — | Events accepted into the ingestion pipeline since process start |
| `sigil_events_dropped_total` | counter | — | Events discarded during digestion since process start |
| `sigil_envelopes_discarded_total` | counter | `type` | Items dropped on arrival since process start because Sigil does not process their type |
| `sigil_digestion_backlog` | gauge | — | Envelopes awaiting digestion |
| `sigil_alert_deliveries_total` | counter | `channel`, `status` | Alert deliveries recorded |
| `sigil_last_ingestion_timestamp_seconds` | gauge | — | Unix time of the last ingested event, for staleness alerts |
| `sigil_build_info` | gauge | `version` | Running build version, always `1` |

Label cardinality is bounded by design: only project names and enum values are ever used as
labels. Issue identifiers, fingerprints and tag values are never exported. `sigil_events` emits
one series per project, severity and window — `projects × 5 × 4` — and emits them even when the
count is zero, so a series never disappears when a severity goes quiet.

#### Severity and time windows

`sigil_events` is a **gauge**, not a counter. Its value is the number of events inside a sliding
window that ends at scrape time, so it rises and falls. Do not wrap it in `rate()` or
`increase()`: those functions assume a monotonically increasing series and report a number that is
not an event rate. Compare it against a threshold instead.

Each severity is its own series, so an error count is never mixed with a warning or info count.
The `window` label selects the span — `5m`, `15m`, `1h` or `24h`. The windows are nested, so the
5-minute count is always a subset of the 24-hour count.

`sigil_events_ingested_total` and `sigil_events_dropped_total` carry no `level` label: ingestion
counts raw envelopes before parsing, and dropped events are parse failures whose severity is
often unknown. Use `sigil_events` when you need severity-aware volume.

#### Alerting on severity

Severity values are `debug`, `info`, `warning`, `error` and `fatal`. `error` and `fatal` are
separate series, so a query for "errors" has to ask for both:

```promql
# New errors in the last 5 minutes, errors and fatals together.
sigil_events{level=~"fatal|error", window="5m"} > 0

# New errors in the last 5 minutes, per project.
sum by (project) (sigil_events{level=~"fatal|error", window="5m"}) > 0

# Warnings in the last hour, counted separately from errors.
sum by (project) (sigil_events{level="warning", window="1h"}) > 100

# Errors currently open, never mixed with resolved or ignored issues.
sigil_issues{status="open", level=~"fatal|error"} > 0
```

`sigil_issues` is a gauge of the current issue state, so it answers "how many errors are open
right now". `sigil_events` answers "how many error events arrived in the last N minutes" — pick
the `window` that matches the intent of the alert.

#### Access control

The endpoint is closed by default. It does **not** use UI sessions, so a scraper never needs a
cookie. Configure at least one of these two database-backed settings, editable from
**Settings → Metrics Access** in the admin area:

| Setting | Purpose |
|---|---|
| `metrics_token` | Shared secret. Send it as `Authorization: Bearer <token>` or `?token=<token>`. Compared in constant time. |
| `metrics_allowed_cidrs` | Comma-separated CIDR ranges allowed to scrape without a token, e.g. `10.0.0.0/8,192.168.0.0/16`. |

With neither configured, `/metrics` returns `403` — an unauthenticated scrape is rejected rather
than served. A presented token that does not match returns `403`; a request with no token at all
returns `401`.

#### Prometheus scrape config

```yaml
scrape_configs:
  - job_name: sigil
    metrics_path: /metrics
    scheme: https
    static_configs:
      - targets: ['sigil.example.com']
    authorization:
      # Sent as 'Authorization: Bearer <token>'
      credentials: <metrics_token_value>
      type: Bearer
```

When Sigil runs behind a reverse proxy, the CIDR allow-list matches against the forwarded
client address (`X-Forwarded-For`) rather than the proxy's own address.

---

## Development

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- PostgreSQL 17+
- Docker — the Infrastructure test suite runs against a real PostgreSQL container via Testcontainers

### Build & Run

```bash
# Build
dotnet build

# Run
dotnet watch --project src/Sigil.Server/Sigil.Server.csproj
```

Make sure Tailwinds is running

```bash
src/Sigil.Server/Tools/tailwindcss -i src/Sigil.Server/Styles/input.css -o src/Sigil.Server/wwwroot/css/site.css --watch
```

### Tests

```bash
dotnet test Sigil.slnx
```

`Sigil.Domain.Tests`, `Sigil.Application.Tests` and `Sigil.Cli.Tests` are pure unit tests and run anywhere.
`Sigil.Infrastructure.Tests` needs Docker, because it exercises EF Core against a real PostgreSQL
container rather than an in-memory substitute.

### CI

`.github/workflows/ci.yml` runs on every pull request and on pushes to `master`, in two jobs: a fast
job that builds and runs the Domain, Application and CLI suites, and a slower job that runs the
Infrastructure suite with Docker available.

### Database Migrations

```bash
# Create a new migration
dotnet ef migrations add <Name> \
  --project src/Sigil.Infrastructure \
  --startup-project src/Sigil.Server

# Apply migrations
dotnet ef database update \
  --project src/Sigil.Infrastructure \
  --startup-project src/Sigil.Server
```

---

## Architecture

```
Sigil.Server ─┬─> Sigil.Infrastructure ─> Sigil.Application ─> Sigil.Domain
              └─> Sigil.Server.Client ───> Sigil.Application
Sigil.Cli ───────────────────────────────> Sigil.Application
```

| Layer | Responsibility |
|---|---|
| **Domain** | Entities, enums, interfaces, value objects |
| **Application** | Business logic, service interfaces, enrichers |
| **Infrastructure** | EF Core/PostgreSQL, parsing, caching, background workers |
| **Server** | ASP.NET Core host, Blazor UI, API controllers |
| **Server.Client** | Blazor UI components, typed HTTP client services |
| **Cli** | The `sigil` command, a client of the API |

The UI is a Blazor Web App. `Sigil.Server` hosts the app and the API; `Sigil.Server.Client` holds the
components and the typed client services that talk to the API over HTTP. **No component talks to
`HttpClient` directly** — each feature exposes an interface in `Sigil.Application`, implemented in
`Sigil.Infrastructure` for the server side and again in `Sigil.Server.Client` as a thin HTTP wrapper
over the matching controller. That is what lets the same interface be served from a local database in
tests and over the wire in the browser.

---

## License

See [LICENSE](LICENSE) for details.

# Sigil v0.13.0

Overviews that show what needs a look, release health, cron monitoring, attachments, readable
crashes of minified, native, mobile and Unity apps, and a log of who changed what.

**This version deletes all assignees and comments on issues, and that cannot be undone.** See
[Upgrading](#upgrading) before you apply the migrations.

**2163 → 2597 tests · thirteen migrations · one new volume in the compose file.**

---

## Removed: assignees and comments

Tasks belong in your issue tracker, so Sigil no longer keeps a second copy of that work. The
migration deletes the existing assignees and comments for good. The filters `is:mine`,
`is:assigned` and `is:unassigned`, and the matching parts of the API and the CLI, are gone too.

**Create ticket**, or the linked ticket, is now the main action on an issue. The issue list
shows the ticket and its status.

## Overviews

- A project and a team open on an overview: issues that need attention, events over time with
  releases, and for a team its projects, worst first.
- **Most important** ranks open issues by severity, recent events, affected users and
  regressions.
- Sigil shows events that were rate limited, lost or dropped by the SDK.

## Release health

Releases show crash-free sessions, crash-free users and adoption, from the sessions the Sentry
SDKs already send. A release that crashes clearly more than the one before needs attention.

A release now exists from its first session on, so "resolve in next release" completes earlier.
An issue resolved that way opens again only with an event of a later release, or of none.

## Alerts and ignoring

- Alert rules can be limited to an environment or another tag.
- New triggers: users affected, and an increase over an earlier period.
- Ignore an issue until a time, a number of events or users, or until it escalates.
- Ignored issues no longer send alerts. Event-count rules still fired for them before.

## Cron monitoring

Scheduled jobs that report through a Sentry SDK appear by themselves. Sigil notices runs that
fail, start late, never start or never end, and can send alerts.

## Attachments

Screenshots, logs, view hierarchies and other files are shown on their event. They are kept on
the local disk or in an S3-compatible service.

## Readable stack traces

- Builds can upload source maps with `sentry-cli` or the Sentry bundler plugins, with an upload
  token from the project settings. Events with debug IDs are grouped by the original code.
- With Symbolicator, an optional extra container, crashes of iOS, Android, Linux, Windows and
  Unity IL2CPP apps show functions and lines, and minidumps are read. See
  [Native and mobile apps](https://github.com/alaa13212/Sigil#native-and-mobile-apps).
- An event says which files are missing. Upload them and re-ingest.
- With a repository linked, an issue names the commits that likely caused it.

## Sensitive data and audit log

- Passwords, tokens, cookies, card numbers and the like are removed from new events before they
  are stored. **This is on by default.** Change it in **Project settings → Sensitive data**.
- The audit log lists who changed which setting, access right or key.

## Trusted single sign-on connections

Turn on **Trust this provider and skip approval** on a connection, and everyone who signs in
through it gets access right away. It is off for all existing connections.

- Group mappings and the default team apply on the first sign-in.
- Somebody whose email already has a Sigil account signs in to that account, with all of its
  current access. Only trust a provider that controls or verifies the addresses it sends.
- People who already wait for approval get access the next time they sign in.
- Rejected people stay rejected, and an account tied to another connection stays tied to it.
- Turning trust off again does not remove access that people already have.

## `sigil login` in the browser

- `sigil login` opens Sigil in your browser. Sign in as usual, with single sign-on too, and
  approve the code that the terminal shows.
- On a machine without a browser, open the address it prints on any other device.
- The login can only read, lasts 90 days and is listed in **Settings → API Tokens**.
  `sigil logout` revokes it.
- To use a token you created yourself, run `sigil login --with-token` or pipe the token in.

Download the new `sigil` below to use this. Only approve a login that you just started.

## Fixed

- A resolved issue opens again when its error comes back. Before, it stayed resolved.
- Events of the native SDK (C, C++) were never stored, because their ids have dashes.
- Events with an attachment or a zero character were not stored.
- Unsupported items, such as traces and replays, no longer use up the event limit or fill the
  list of failed envelopes.

---

## Upgrading

The Docker image is published as `ghcr.io/alaa13212/sigil:0.13.0` and `:latest`.

1. **Back up the database.** It is the only way to get assignees and comments back.
2. Make sure that an administrator can sign in with a password or a passkey. Single sign-on
   does not work until the migrations are applied.
3. If you have your own compose file, add a volume for attachments and uploaded files, or they
   are lost with the container:

   ```yaml
   services:
     sigil:
       volumes:
         - sigil-data:/app/data
   volumes:
     sigil-data:
   ```

4. Start the new version, sign in as an administrator, and apply the thirteen migrations that
   Sigil offers.

Sigil now runs on .NET 11, which needs a processor with x86-64-v2, as nearly all since 2009
have. Download the new `sigil` below as well.

When you come from a version before v0.10.0, follow the
[upgrade steps of v0.10.0](https://github.com/alaa13212/Sigil/releases/tag/v0.10.0) as well.

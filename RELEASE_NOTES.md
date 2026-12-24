# Sigil v0.10.0

A redesigned interface for triage, consistent project access, and grouping rules that
reach existing projects.

**Upgrading is recommended for every installation with more than one user.** See
[Security](#security) and [Upgrading](#upgrading).

**1564 → 2003 tests · no new runtime service.**

---

## Finding what needs attention

- The overview lists the most active, new, regressed and assigned issues across your
  projects, with an activity chart and a trend per project.
- The issue list has status counts, sortable headers, an owner filter, affected users and
  a trend per issue. It announces new activity without moving the rows.
- Search suggests tags, values and `is:` filters, and finds parts of dotted names.
- Each project charts its own event activity.

## Working through issues

- Resolve, ignore, bookmark, assign or prioritize several issues at once.
- Keyboard shortcuts: `j` and `k` move through the list, `r` resolves, `?` lists them all.
- Status changes can be undone. Destructive actions ask first, and every change reports
  whether it worked.

## Understanding an event

- An event starts with a summary that fits the project: the request for a server, the
  device and screen for an app.
- "All events" shows what differs between the events of an issue. The tag panel separates
  tags that differ from tags that are always the same.
- Frames of logging libraries are collapsed and no longer named as the cause.
- Long messages are shortened, with the full text one click away.

## Everywhere

- A light theme, layouts that work on phones, and accessibility fixes on all pages.
- New projects show setup steps with their DSN and can send a test event.
- Fonts, icons and the highlighter ship with Sigil instead of coming from a CDN.
- Users see only the actions their role allows.

---

## Grouping rules reach existing projects

Projects keep their own copy of the default normalization rules, so corrections never
reached projects that already existed, and one error could split into several issues
(#64).

**Settings → Normalization** now lists default rules that are missing or outdated and
applies them. Choose **Update rules and regroup issues** to combine existing duplicates as
well. Comments, owners, bookmarks and links are kept. Rules you edited are left alone.

---

## Behaviour changes

- The dashboard lists only the projects you have access to. A project without a team is
  visible to administrators only, and only administrators can create projects.
- Team members can comment on issues and re-ingest events.
- Items that belong to a project you cannot access answer with 404.
- Releases and event users belong to one project. Projects that use the same release name
  no longer share a release.

---

## Security

Access to issues, events, releases and other project data is now decided by the project
that owns them, on every endpoint. API keys are shown only to users who may manage the
project.

If your installation has users who should not have access to every project, upgrade soon
and rotate the API keys of your projects afterwards.

---

## Upgrading

The Docker image is published as `ghcr.io/alaa13212/sigil:0.10.0` and `:latest`.

One migration is included, `ScopeReleasesAndEventUsersToProject`. Back up the database
first. Apply the migration right after upgrading: sign in as an administrator and Sigil
offers it. Events that arrive before that are stored and processed once it is applied.
Pages that show events or releases can fail until then.

Afterwards, open **Settings → Normalization** in each project to bring its grouping rules
up to date.

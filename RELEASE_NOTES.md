# Sigil v0.12.0

`sigil`, a command that reads issues, events and releases from a terminal, a script or a
coding agent.

**2086 → 2161 tests · no migration · nothing changes on the server.**

---

## The `sigil` command

- List and search issues, events and releases with the search of the web interface, and
  filter by level and time.
- See an issue with the stack trace of an example event, or a single event with its tags
  and breadcrumbs.
- Paste a link from the browser or an alert in place of an id. Put it in quotes.
- Add `--json` to use the result in a script.

```bash
sigil login --url https://sigil.example.com
sigil issue list --project Shop --since 24h --level error
sigil issue view "https://sigil.example.com/projects/1/issues/42"
```

It connects with an API token from **Settings → API Tokens** and cannot change issues,
projects or settings. As in the web interface, opening an issue or a list marks it as
viewed for the owner of the token.

The [README](https://github.com/alaa13212/Sigil/blob/v0.12.0/README.md#command-line)
describes all of it, including how to let a coding agent investigate a link you paste.

## Install

Download the archive for your system below and put `sigil` on your `PATH`. It needs no
.NET installation. There are archives for Linux, macOS and Windows, each for x64 and
arm64, and `sigil-cli-checksums.txt` holds their SHA-256 checksums.

---

## Upgrading

The Docker image is published as `ghcr.io/alaa13212/sigil:0.12.0` and `:latest`.

There is no new migration when you come from v0.10.0 or later. When you come from an older
version, follow the [upgrade steps of v0.10.0](https://github.com/alaa13212/Sigil/releases/tag/v0.10.0)
as well.

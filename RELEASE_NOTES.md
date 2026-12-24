# Sigil v0.13.0

Single sign-on without approvals for providers you trust, and a `sigil login` that opens
your browser instead of asking for a token.

**Single sign-on stops working after the upgrade until you apply the migration.** See
[Upgrading](#upgrading).

**2163 → 2200 tests · one migration · no configuration change.**

---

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

---

## Upgrading

The Docker image is published as `ghcr.io/alaa13212/sigil:0.13.0` and `:latest`.

One migration is included, `AddTrustedIdentityProviders`. Back up the database first. Apply
the migration right after upgrading: sign in as an administrator and Sigil offers it.

Until then nobody can sign in through single sign-on. Before you upgrade, make sure that an
administrator can sign in with a password or a passkey.

When you come from a version before v0.10.0, follow the
[upgrade steps of v0.10.0](https://github.com/alaa13212/Sigil/releases/tag/v0.10.0) as well.

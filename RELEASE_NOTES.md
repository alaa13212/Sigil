# Sigil v0.12.1

Signing in with single sign-on works from the login page again.

**2161 → 2163 tests · no migration · no configuration change.**

---

## Fixed

- **Sign in with…** on the login page returned to the login page instead of opening your
  identity provider. This affected SAML and OpenID Connect connections in v0.9.0 to v0.12.0.

---

## Upgrading

The Docker image is published as `ghcr.io/alaa13212/sigil:0.12.1` and `:latest`.

There is no new migration when you come from v0.10.0 or later. When you come from an older
version, follow the [upgrade steps of v0.10.0](https://github.com/alaa13212/Sigil/releases/tag/v0.10.0)
as well.

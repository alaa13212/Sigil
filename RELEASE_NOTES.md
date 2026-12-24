# Sigil v0.9.0

Single sign-on through SAML 2.0 and OpenID Connect.

Users can sign in through an external identity provider such as Okta, Entra ID, Keycloak
or ADFS. Providers are configured in the interface, and Sigil keeps issuing its own
session, so roles and team permissions work as before.

**1484 → 1564 tests · two new runtime dependencies: `Sustainsys.Saml2.AspNetCore2` and
`Microsoft.AspNetCore.Authentication.OpenIdConnect`.**

---

## Single sign-on

### Providers are configured at runtime

An administrator adds identity providers in **Settings → Single Sign-On**, without a
restart. Every enabled provider appears as a button on the sign-in page, next to
email and password and passkeys.

- **SAML 2.0**: Sigil acts as a service provider. The metadata of the identity provider
  is downloaded when the connection is saved and refreshed every 30 minutes, so a
  certificate rollover is picked up automatically.
- **OpenID Connect**: the authorization code flow with PKCE. The issuer must use https.
  The client secret is stored encrypted and is never shown again.

The values to register with the identity provider are shown on the same page.

### An administrator approves every new user

A user signing in for the first time is created with pending access and appears under
**Access Requests** until an administrator approves or rejects them. A request for an
email that already has a Sigil account is flagged, because approving it lets the
identity provider sign in to that account.

An approval holds for one connection. Another identity provider that asserts the same
email cannot sign in to the account. With OpenID Connect the subject has to match as
well, and an email the provider reports as unverified is refused.

### Groups map to teams and roles

Identity provider groups grant team memberships, roles and the global admin role. Teams
are created on demand, and a default team can be set for users without a matching group.
The access is reconciled on every sign-in, so it is revoked when a user leaves a group.
Access granted by an administrator is left untouched.

### Limits

- Serve Sigil over HTTPS when a SAML identity provider is on another site. Browsers only
  send the cross-site cookie it needs over HTTPS.
- Signing out ends the Sigil session only, not the one at the identity provider.
- Moving a user to another connection requires deleting the old connection.

---

## Security

The session cookie is `SameSite=Lax` instead of `Strict`. With `Strict` the browser
withheld it after the redirect from an identity provider, and when Sigil was opened from
a link on another site. `Lax` still withholds it from cross-site POST requests.

---

## Upgrading

The Docker image is published as `ghcr.io/alaa13212/sigil:0.9.0` and `:latest`.

One migration is included, `AddIdentityProviders`. It is applied by the setup wizard or by
the maintenance migration endpoint, exactly as before. Apply it right after upgrading:
sign in as an administrator and Sigil offers it.

Existing installations need no configuration change. Set the host url before adding an
identity provider, since the URLs to register are derived from it.

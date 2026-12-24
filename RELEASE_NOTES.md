# Sigil v0.11.0

Stack traces that show where to look, less repetition on the issue page, and stricter
rules for team owners.

**Upgrading is recommended for every installation with teams.** See [Security](#security).

**2003 → 2086 tests · no migration · no new dependencies.**

---

## Stack traces

- When the SDK marks no frame as your own code, the frames that probably are stand out in
  bold. If there are none, the first frame outside of logging and the runtime does. This
  covers .NET, Unity, Java, Android, Python, Node.js, PHP and Go.
- Frames of logging libraries and of the runtime, such as thread pools and async
  machinery, are folded, and so is the end of a long trace.
- Each frame shows its type and method on one line. Turn off **Short names** for the full
  signature.

## Issue page

- Facts are no longer repeated: the tag panel leaves out what the event already says.
- An issue with activity in only one or two periods gets a one-line chart, which expands.

## Issue lists

- Exception types are shown without their namespace, so more of the message fits. The full
  name is on the issue page and in the tooltip.
- Issues made from a plain message show their transaction, logger, release and environment.
- The time range moved into the filter row, and the owner column appears only when a listed
  issue has an owner.

## Also improved

- Every page names the signed-in user the same way. If the menu still shows your email,
  sign in again.
- Dates on shared issue pages are in UTC.
- Disabled buttons are readable, and long choices no longer run under the arrow of a list.

---

## Security

Only owners of a team and administrators can now make somebody an owner, change the role
of an owner, or remove one. Admins of a team still manage all other members.

After upgrading, check that the owners of your teams are the people you expect.

---

## Upgrading

The Docker image is published as `ghcr.io/alaa13212/sigil:0.11.0` and `:latest`.

There is no new migration when you come from v0.10.0. When you come from an older version,
follow the [upgrade steps of v0.10.0](https://github.com/alaa13212/Sigil/releases/tag/v0.10.0)
as well.

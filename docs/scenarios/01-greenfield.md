# Scenario 1 — Greenfield: create a link and redirect to it

## Requirement

From nothing, an owner can turn a long URL into a short code, and a visitor who requests that code is sent to the original URL. The owner can turn the link off. Two owners do not see each other's links.

## What was ambiguous, and what was fixed before coding

"URL shortener" is often implemented as "store a row and return JSON." That is a lookup API, not a shortener. The visitor path is `302` with `Location`. The lookup API still exists, at `GET /api/v1/resolve/{code}`, because an interactive console cannot follow a redirect cleanly. Both call `LinkService.ResolveAsync`.

## Decomposition

1. Value objects that reject a bad code or URL before any I/O.
2. `ShortLink` status rule: active and not yet expired, with disabled winning when both apply.
3. `LinkService` over ports, tested without a host.
4. SQLite mapping. The unique index is the only alias lock.
5. Endpoints that map `Result` to status codes and add no business branches of their own.

## Execution

`POST /api/v1/links` accepts `url`, an optional `alias`, and an optional `expiresAt`. Generated codes are 7 cryptographic base62 characters. Custom aliases are 4–32 characters and are case-sensitive, so `Abcd` and `abcd` are different links. Reserved words are rejected before the length check, because `api` would otherwise be reported as "too short" when the real problem is that it is banned.

The create transaction inserts the link and, when the caller sent `Idempotency-Key`, the idempotency row. If the idempotency insert loses a race, the transaction rolls back, so the loser does not leave an orphan link, and the winner's row is returned. A generated-code collision rolls back and retries. Three failures become `503`, not `409`: the caller did nothing wrong, and the key space is about 3.5 trillion values at length 7.

Deactivate is a soft update. Repeating it returns `204`. The row stays so the daily counts still have a parent.

## Validation

- Unit: status edges, reserved-before-format, fragment preserved on the target URL, alias conflict, idempotent replay, owner isolation, generation retry and exhaustion.
- Integration: create, then `GET /{code}` with auto-redirect disabled, expecting `302`, the fragment still on `Location`, and `Cache-Control` containing `no-store`. Case-sensitive aliases. Second delete still `204`, then `410` with `link_disabled`.

## Rejected

- Returning the URL as the body of `GET /{code}`. It makes Swagger pleasant and makes the product wrong. The JSON route is the smaller fix.
- Hard delete. Stats would either cascade away or dangle.
- Check-then-insert for aliases. It is incorrect under two concurrent requests. An integration-level unique index is the check.

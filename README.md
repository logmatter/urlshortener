# URL Shortener

A small URL shortener: an owner creates a link, a visitor who opens the short URL is redirected, and the owner can see how often it was used.

The service is the prototype. The documents under `docs/` are the engineering record the assignment asks for: how the requirement was interpreted, how the work was split, what was accepted or rejected, and how it was checked.

| Deliverable | Where |
| --- | --- |
| Working prototype | this service, `dotnet test`, then `dotnet run` |
| Architecture, control flow, decisions | [docs/architecture.md](docs/architecture.md) |
| Task decomposition and sequencing | [docs/decomposition.md](docs/decomposition.md) |
| Greenfield scenario | [docs/scenarios/01-greenfield.md](docs/scenarios/01-greenfield.md) |
| Brownfield scenario | [docs/scenarios/02-brownfield-analytics.md](docs/scenarios/02-brownfield-analytics.md) |
| Ambiguous scenario | [docs/scenarios/03-ambiguous-redirect-and-safety.md](docs/scenarios/03-ambiguous-redirect-and-safety.md) |
| AI-assisted execution record | [docs/ai-traceability.md](docs/ai-traceability.md) |
| Testing, limitations, trade-offs | [docs/testing.md](docs/testing.md) |
| Final engineering summary | [docs/engineering-summary.md](docs/engineering-summary.md) |

An earlier implementation in `HomeExam-URLShortener` was reviewed and left in place. This solution is separate. The review notes are in the traceability document.

## Run

You need the .NET 10 SDK. Nothing else.

```powershell
cd shortener
dotnet test
dotnet run --project src/Shortener.Api
```

The API listens on `http://localhost:5088`. Swagger is at `http://localhost:5088/swagger` in Development. The SQLite file `shortener.db` is created on first start.

Development ships with one demo key so the prototype runs. The key is `demo-key-change-me`, sent as `X-Api-Key`. It is a local convenience, not a secret worth protecting, and it is not present in the base `appsettings.json`. Without at least one key the process refuses to start.

On PowerShell, call `curl.exe`. `curl` is an alias for `Invoke-WebRequest` and does not accept these flags.

```powershell
curl.exe -s -X POST http://localhost:5088/api/v1/links `
  -H "X-Api-Key: demo-key-change-me" `
  -H "Content-Type: application/json" `
  -d '{"url":"https://example.com/docs"}'

curl.exe -s -D - -o NUL http://localhost:5088/THE_CODE
```

The second command is the product check. The status line is `302 Found` and `Location` is the original URL. The browser follows it. `GET /api/v1/resolve/THE_CODE` returns the same decision as JSON for Swagger and scripts.

```bash
curl -s -X POST http://localhost:5088/api/v1/links \
  -H 'X-Api-Key: demo-key-change-me' \
  -H 'Content-Type: application/json' \
  -d '{"url":"https://example.com/docs"}'

curl -s -D - -o /dev/null http://localhost:5088/THE_CODE
```

To run a published build on another machine:

```powershell
dotnet publish src/Shortener.Api -c Release -o ./publish
$env:ASPNETCORE_URLS = "http://0.0.0.0:5088"
$env:Shortener__BaseUrl = "http://192.168.1.54:5088"
$env:Auth__Keys__0__Name = "demo"
$env:Auth__Keys__0__OwnerId = "demo"
$env:Auth__Keys__0__Key = "demo-key-change-me"
./publish/Shortener.Api.exe
```

`Shortener__BaseUrl` is the origin written into new short links. It must be the address visitors can actually reach, and it must not include a path.

## API

Management calls require `X-Api-Key`. Redirects do not. A missing key and a wrong key return the same `401`. A link owned by someone else returns `404`, the same response as a missing code.

| Action | Request | Result |
| --- | --- | --- |
| Create | `POST /api/v1/links` | `201`, or `200` when `Idempotency-Key` replays |
| List own links | `GET /api/v1/links?page&pageSize` | `200` |
| Metadata, no click | `GET /api/v1/links/{code}` | `200` |
| Deactivate | `DELETE /api/v1/links/{code}` | `204`, including a repeat |
| Stats | `GET /api/v1/links/{code}/stats?from&to` | `200` |
| Redirect | `GET /{code}` | `302` |
| JSON resolve | `GET /api/v1/resolve/{code}` | `200` with `{ "url" }` |
| Liveness | `GET /health/live` | `200` if the process is up |
| Readiness | `GET /health/ready` | `200` or `503` |

Errors are `application/problem+json`. Branch on `code`. `detail` is prose. `correlationId` matches `X-Correlation-Id`.

| HTTP | `code` | Meaning |
| --- | --- | --- |
| 400 | — | The body is not valid JSON. The host answers this one, with no problem document. |
| 401 | `unauthorized` | Missing or unknown API key |
| 404 | `link_not_found` | Unknown code, or not owned by this caller |
| 409 | `alias_taken`, `idempotency_conflict` | Alias taken, or the idempotency key was reused for a different body |
| 410 | `link_expired`, `link_disabled`, `link_blocked` | The code existed and must not redirect |
| 422 | `url_*`, `code_*`, `expiry_*`, `range_*` | The request is invalid |
| 429 | `rate_limited` | Wait for `Retry-After` |
| 503 | `code_generation_exhausted`, `dependency_unavailable` | Safe to retry |

`Idempotency-Key` on create is optional. It must be 8–128 printable ASCII characters. The same owner, key, and body returns the original link. The same key with a different body returns `409`. A failed validation does not consume the key.

## What a request does

Creating a link checks the URL, checks the safety rules, then inserts. The unique index on `links.Code` decides alias races. Generated codes retry up to three times and then return `503`. There is no check-then-insert.

A redirect reads through a short in-memory cache, decides whether the link is active and unexpired, and only then queues a click. The response does not wait for that write. `Cache-Control: no-store` is set because a `301` would be cached by browsers after the link was turned off. `307` is not used either: a short link is a navigation, and a preserved POST must not be replayed at the destination.

## Safety

- Management endpoints require a key. The presented key is hashed and compared with `CryptographicOperations.FixedTimeEquals`. Configured keys may be plaintext (`Key`) or already hashed (`KeySha256`), never both.
- Create allows only absolute `http` and `https` URLs, up to 2048 characters, with no embedded credentials.
- Literal private, loopback, link-local, and metadata addresses are refused, along with names such as `localhost` and `*.local`. The check does not resolve DNS. The service never fetches the target.
- `Security:DeniedHosts` blocks a host and its subdomains without a redeploy.
- Development sets `Security:AllowPrivateNetworkTargets` to true so local destinations work on a workstation. Any other environment keeps the default, false.
- Rate limits are read on the request, not at registration. Writes are tighter than redirects. The limiter keys management calls by a hash of the API key, not by the raw key. `X-Forwarded-For` is ignored until a trusted proxy is configured.
- Target URLs are not written at information level. EF command logging is warning by default so parameter values stay out of ordinary logs.
- The service does not claim to detect phishing or malware. Any public URL can still be a phishing page. The controls are an authenticated creator, a denylist, and rate limits.

## Tests

```powershell
dotnet test
```

53 tests, 0 failures on the last run: 41 unit tests with no database, 12 integration tests that boot the real host and send HTTP. The build treats warnings as errors. Details, including what was not tested, are in [docs/testing.md](docs/testing.md).

## Limits worth knowing before a review

- One process. The cache, the rate limiter, and the click queue are in memory. A second instance needs a shared store for all three.
- Clicks still in the queue are lost if the process is killed. The loss is counted (`shortener.clicks.dropped` and `shortener.clicks.persist_failed`). A redirect still succeeds.
- Stats are eventually consistent. `totalClicks` is all-time. `clicksByDay` is the requested window, defaulting to the last 30 UTC days, capped at 366.
- Schema update on startup is on by default (`Database:AutoMigrate`). Turn it off when more than one instance boots together.
- No load test was run. The hot path is a cache read plus a non-blocking queue write. That is a design claim, not a measured throughput number.

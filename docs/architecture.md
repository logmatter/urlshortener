# Architecture

## What this is

One ASP.NET Core process. Three projects. The dependency direction is checked by a test: `Shortener.Core` references neither ASP.NET Core, Entity Framework, nor `Microsoft.Extensions`.

```text
Shortener.Api              HTTP, auth filter, rate limits, problem details, health
        |
        v
Shortener.Infrastructure   SQLite, cache, code generator, click queue, options
        |
        v
Shortener.Core             rules, use cases, ports
```

Core is the part that has to be right when the database and the web server are absent. Unit tests construct `LinkService` with fakes and a clock set to a chosen instant.

## Request control flow

```mermaid
flowchart TB
    visitor["Visitor"] -->|"GET /{code}"| edge
    owner["Owner client"] -->|"X-Api-Key"| edge

    subgraph process["Shortener.Api"]
        edge["Correlation id, security headers, exception handler, rate limit"]
        redirect["302 redirect or JSON resolve"]
        manage["Create, list, get, deactivate, stats"]
        cache[("Memory cache")]
        queue["Bounded click queue"]
        writer["Background writer"]
    end

    edge --> redirect
    edge --> manage
    redirect --> cache
    cache -.->|"miss"| db[("SQLite")]
    redirect -->|"after the decision"| queue
    queue --> writer
    writer --> db
    manage --> db
    manage -->|"remove entry after commit"| cache
```

Middleware order is deliberate. The correlation id is first, so the error handler can return it. The exception handler is next, so later failures become problem documents. The rate limiter runs before the endpoint, so a flood does not reach the handler.

`GET /{code}` is registered last. Literal routes such as `/health/live` and `/api/v1/...` still win, because a literal segment outranks a parameter. Reserved words (`api`, `health`, `swagger`, and the rest in `ShortCode`) are a second check so those words cannot be created as aliases.

## Resolve path

```mermaid
sequenceDiagram
    participant C as Caller
    participant E as Resolve endpoint
    participant S as LinkService
    participant K as Cache
    participant Q as Click queue

    C->>E: GET /{code}
    E->>S: Resolve
    S->>K: lookup
    alt cached
        K-->>S: link, or a short-lived miss
    else miss
        S->>S: read SQLite, then cache it
    end
    S->>S: active, unexpired, still allowed
    alt not usable
        S-->>C: 404 or 410
    else usable
        E->>Q: TryWrite, do not wait
        E-->>C: 302 Location, Cache-Control no-store
    end
```

The click is recorded only after the service has already decided. `TryWrite` on a Wait-mode channel returns false when the queue is full. Drop mode would report success while discarding the item, which hides the only signal that matters. A failed or slow database write cannot change the status code of a redirect that already completed.

`LinkService` does not know the queue exists. The endpoint calls `IClickSink` after a successful resolve. That split is what lets analytics be added, replaced, or fail without editing the rule that decides whether a link redirects.

## Data

| Table | Role |
| --- | --- |
| `links` | Owner, code, target, active flag, expiry, all-time `ClickCount`. `Code` is unique. |
| `click_daily` | `(LinkId, Day)` counts. Stats read this, not a scan of every click. |
| `idempotency_keys` | `(OwnerId, Key)` unique, plus a hash of the canonical request. |

Expiry is not a stored boolean. `ShortLink.StatusAt` computes it from `IsActive`, `ExpiresAt`, and the clock. A background job cannot leave the row disagreeing with the current time. Disabled wins over expired: the owner turned it off, and that is the fact the caller can act on.

Click totals are updated in the same `SaveChanges` as the daily row. They can lag the redirect by the time the queue takes to flush. They cannot disagree with the daily rows from a partial update, because both changes commit together. Raw click rows are not stored. The stats API does not return referrers or user agents, so collecting them would keep data the product does not use.

## Components that are meant to be replaced

| Port | Today | Replacement |
| --- | --- | --- |
| `ILinkRepository` | SQLite through a cache decorator | PostgreSQL, same unique-index contract |
| `IStatsRepository` | Daily rollup query | A warehouse, without touching resolve |
| `ILinkCache` | In-process memory, 5 minutes, 30-second negative entries | Redis, if more than one instance runs |
| `IShortCodeGenerator` | 7 cryptographic base62 characters | A different alphabet in one class |
| `IClickSink` | Bounded channel, capacity 10,000 | A durable queue |
| `IClock` | System UTC | A fake clock in tests |
| `IUrlSafetyRule` | Private-network rule, denylist | Another rule, registered once |
| `IApiKeyAuthenticator` | Keys from configuration, hashed in memory | A secret store or an identity gateway |

Settings that affect a request are read through `IOptionsMonitor` at use time. The connection string is read when the `DbContext` is created, not while the service collection is being built. Reading earlier silently keeps the value from the first configuration source and ignores environment variables and test overrides.

## Execution approach

The engineer owns the outcome. The assistant was used inside bounded tasks, each with an intent, constraints, and a check. The sequence is in [decomposition.md](decomposition.md). What was kept, changed, or rejected is in [ai-traceability.md](ai-traceability.md).

Quality gates that actually ran:

1. `dotnet build` with warnings as errors. The last clean build reported 0 warnings.
2. `dotnet test`. 41 unit tests and 12 integration tests, 0 failures.
3. A live `302` against `http://localhost:5088` after the tests, recorded in the summary once that check was repeated.

No load test was run. No third-party vulnerability feed was queried beyond the compiler and the test suite.

## Decisions

| Decision | Why | Cost |
| --- | --- | --- |
| `302` for `GET /{code}`, JSON on `/api/v1/resolve/{code}` | A short link has to navigate. Swagger and scripts still need a body they can read. | Two routes share one use case. |
| API key on management, public redirect | A short link is useless if opening it requires a credential. Creating links without one is an open redirect factory. | Operators must distribute keys. The demo key is development-only. |
| Owner scope, and `404` for someone else's code | A global list leaks every target URL. Saying "not yours" confirms the code exists. | Callers cannot tell a typo from a permissions miss. |
| Unique index as the race referee | A pre-check lets two alias claims both pass. | A rare generated collision becomes a retry, then `503`. |
| Computed expiry | A stored "expired" flag drifts until a job runs. | Every read evaluates the rule. That is cheap. |
| Clicks off the request path, daily rollup | The redirect must not wait on SQLite. Counting by scanning events gets slower forever. | In-flight clicks die with the process. Stats lag by a flush. |
| No DNS lookup, no fetch of the target | A name can change between the check and the click. A lookup would also make create depend on the network. | A public name can still point at a private address. Documented, not papered over. |
| No implicit deduplication of URLs | Two owners, two campaigns, and two expiries are different links. Deduping would also hand one owner another owner's code. | Retries need `Idempotency-Key` or they mint a new code. |
| SQLite | The prototype runs with the SDK alone. The mapping is ordinary EF, not SQLite-only SQL, except the busy-timeout pragma. | Write concurrency is limited. PostgreSQL is a provider change, not a rewrite of Core. |
| Live and ready are different | A database outage should remove the instance from a pool. Restarting it does not fix the database, so liveness stays green. | The probe must call `/health/ready`, not only `/health/live`. |
| Fail closed with no keys | An open management API is the largest hole in a shortener. | A misconfigured deploy does not boot. That is the intended failure. |

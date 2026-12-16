# Engineering summary

## Plan and rationale

The assignment grades two things at once: a URL shortener that behaves like one, and evidence that an engineer directed the work. The plan was to read the implementation already in the workspace, keep the design ideas that were actually right, replace the product and security decisions that were not, and write the decomposition, the three scenarios, and this record so a reviewer can see the choices without a walkthrough.

The service is one process and three projects. Core holds the rules. Infrastructure holds SQLite, the cache, and the click queue. The API is a thin edge: authenticate, rate-limit, map a `Result` to a status code, and on the visitor path return `302`.

That shape is small on purpose. A message bus, a Redis cache, and a user directory would add failure modes this prototype cannot justify. The ports are the seams where those would attach. They are not implemented speculatively.

## Artifacts

| Artifact | Path |
| --- | --- |
| Service | `src/Shortener.Api`, `src/Shortener.Core`, `src/Shortener.Infrastructure` |
| Tests | `tests/Shortener.UnitTests`, `tests/Shortener.IntegrationTests` |
| Schema migration | `src/Shortener.Infrastructure/Persistence/Migrations` |
| Run instructions | `README.md` |
| Architecture and decisions | `docs/architecture.md` |
| Task order | `docs/decomposition.md` |
| Three scenarios | `docs/scenarios/` |
| Assistant trace | `docs/ai-traceability.md` |
| Test scope | `docs/testing.md` |

Last gates: build with 0 warnings, 53 tests passed (41 unit, 12 integration). A live `GET /rYl4Dvx` returned `302` to `https://example.com/docs#section`, and the stats call then showed those clicks.

## Risks and how they are handled

| Risk | What happens | What is still true |
| --- | --- | --- |
| Open creation of redirects | Process will not start without a key. Creates require that key and are rate-limited. | Any public URL the owner is allowed to shorten can still be a phishing page. |
| Redirect to internal infrastructure | Literal private and metadata targets are rejected. The service does not fetch them. | A hostname can resolve to a private address later. DNS is not checked, on purpose. |
| Alias race | Unique index. The loser gets `409`. | — |
| Database down during a redirect of a cached link | The cache serves the link until its TTL, up to 5 minutes. | An uncached code fails. Ready becomes unhealthy so a pool can stop sending new traffic. |
| Database down during create | `503 dependency_unavailable`. | The client must retry. Idempotency-Key makes that retry safe. |
| Click queue full or writer failing | The click is dropped and counted. The visitor still gets `302`. | Counts are low until the queue recovers. Alert on the drop and persist-failed counters. |
| Process killed with a non-empty queue | Those clicks are lost. Shutdown drains for up to 5 seconds. | There is no durable outbox. |
| Browser caches a redirect | `302` and `no-store`, not `301`. | A client that ignores `Cache-Control` can still remember a redirect. |
| Several instances | Not supported for the cache, limiter, or queue. | Documented. Do not scale out this build as-is. |
| Startup migration race | `Database:AutoMigrate` defaults to true. | Set it false and migrate in the release step when more than one instance starts together. |
| Demo key in development settings | It is obvious and it is not in the base settings file. | Replace it before any shared environment. Do not expose the development host. |

## Assumptions

- One team, one key, one owner id. The validator rejects a duplicate owner id so the prototype does not pretend to support key rotation. Rotation means replacing the configured key.
- Visitors are anonymous. There is no account on the redirect.
- "Analytics" means an all-time total and a daily series, not a funnel, a map, or a device breakdown.
- UTC is the only calendar. Daily buckets use the UTC date of the click.
- The public base URL has no path. Codes are served from the site root. Configuration that includes a path fails at startup.
- Operators will terminate TLS at a gateway. The app does not redirect HTTP to HTTPS itself.

## Limitations

- SQLite is the right database for "clone and run." It is the wrong database for a busy public shortener. Moving storage is a provider change plus a real migration process, not a claim that it has already been done.
- The cache can serve a link for a moment after deactivation if a resolve read the old row and repopulated the cache after the delete removed it. The window is one overlapping request. It is not papered over with a lock.
- Idempotency keys are kept for the life of the row. There is no expiry job. A long-lived deployment should add one before the table grows without bound.
- Page size is clamped, not rejected. A client that asks for 10,000 rows gets the maximum page.
- `X-Forwarded-For` is not trusted. Behind a proxy every visitor looks like the proxy until forwarded headers are configured. Rate limits would then be wrong. That configuration is not guessed.
- No performance test. Do not quote a requests-per-second figure from this repository.

## Decisions taken

These six are the high-impact choices. Each row is the best fit for this review: a prototype that runs from the SDK alone, behaves like a shortener, and does not claim a control it does not have. All six are implemented and covered by the tests named in the scenario notes.

| Choice | Best fit | Why this one |
| --- | --- | --- |
| What a visitor receives | `302` and `Location`, with `Cache-Control: no-store`. JSON stays on `GET /api/v1/resolve/{code}`. | A short link has to navigate. `301` stays cached after deactivation. `307` would replay a POST at the destination. A JSON body on `GET /{code}` is easy in Swagger and wrong in a browser. |
| Who may create links | An API key, owner-scoped. Another owner's code is `404`. An empty key list refuses to boot. | An open create endpoint is an open-redirect factory. `404` does not confirm that a code exists. Failing closed is safer than a forgotten key in a shared environment. |
| The development key | `demo-key-change-me` lives only in `appsettings.Development.json`. | The prototype has to start on a workstation. The base settings file stays empty, so a non-Development host cannot inherit a published secret. |
| What may fail | A redirect is served even when the click queue is full or the writer is behind. The click may be lost. | Losing a count is recoverable. Failing a visitor because SQLite is busy is not. Alert on `shortener.clicks.dropped` and `shortener.clicks.persist_failed`. |
| What analytics stores | All-time `ClickCount` plus one `click_daily` row per link per UTC day. No referrer, no user agent, no raw click log. | The stats API has no field for those. A referrer often carries a token. A per-click table makes every stats read slower without bound. |
| How it runs | One process, one in-memory cache, one SQLite file. | Redis, PostgreSQL, and a durable bus are real systems this prototype cannot justify. The ports are the seam. Scaling this build out as-is would be a false claim. |

Changing any row means changing its tests in the same edit. The places to start are `ResolveEndpoints`, `ApiKeyAuthenticator`, `ClickWriter`, `EfStatsRepository`, and the options validators.

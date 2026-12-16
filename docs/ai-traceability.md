# AI-assisted execution record

This file is the trace the assignment asks for: task intent, constraints, and what was generated, edited, or rejected, with a reason. It describes the session that produced `shortener/`. It is not a reconstructed diary of prompts that were not sent.

The engineer asked for a stronger solution than the implementation already in `HomeExam-URLShortener`, aimed at the assignment's grading criteria rather than at a longer feature list. The assistant reviewed that code, proposed the divergences below, and wrote this tree. The six high-impact choices are accepted in the engineering summary under "Decisions taken."

## How the assistant was used

Inside one task at a time: interpret, then domain and use cases, then persistence, then HTTP, then tests, then the record. The assistant did not get a blank "build a URL shortener" with no constraints. The constraints that were held the whole way:

- Core does not reference the host or the database.
- Visitor `GET /{code}` redirects with `302`.
- Management calls require an API key and are scoped to that owner.
- A click write cannot change a redirect's status code.
- Warnings are errors.
- Do not claim a control the code does not implement. In particular, do not claim phishing detection or a measured throughput number.
- Do not copy the reviewed tree. Keep an idea only when it is still the right idea here, and write it again.

## Reviewed implementation — kept

These were already sound. They were re-implemented, not imported.

| Idea | Why it stayed |
| --- | --- |
| Status computed from the row and the clock | A stored expired flag drifts. |
| Unique index decides alias races | A pre-check is wrong under concurrency. |
| Collision exhaustion is `503`, not `409` | The client should retry. The key space is not "full" in any normal sense. |
| Negative cache with a short TTL | Guessing codes must not become a query per guess. A long TTL would hide a link created just after a miss. |
| Reserved words checked before the shape rule | Otherwise `api` is rejected for the wrong reason. |
| Options read at use, not during service registration | The reviewed README documents two real bugs from reading too early. The same constraint is in this code. |
| Wait-mode channel | Drop mode reports success while discarding the click. |
| Problem documents with a stable `code` | Callers can branch. Prose can change. |
| Soft deactivate | Counts keep a parent row. |

## Reviewed implementation — rejected

| Their choice | Why it was not carried over |
| --- | --- |
| `GET /{code}` returns the URL as JSON and does not redirect | The reason given is Swagger. That is a tooling problem. A separate JSON route solves it without giving up navigation. |
| No authentication, and a global list of every link | The largest hole, and it was left open on purpose. This tree refuses to boot with an empty key list. |
| Stats by scanning every click event | Correct, and slower without bound. A daily rollup keeps the read cheap. The all-time total is a column updated in the same transaction as the rollup. |
| Storing referrer host and a browser family | The stats API in that design can use them. This stats API does not, so the columns would be retained personal data with no reader. |
| Database failures fall through to `500` while the docs talk about `503` | `DbException` and `TimeoutException`, including when wrapped, map to `503` with `dependency_unavailable`. A unit test covers the mapping. |
| One `/health` that includes the database | Liveness and readiness are split so a database outage is not a restart loop. |
| HTTPS redirection inside the app outside Development | Behind a proxy that already terminated TLS, the app redirecting to HTTPS can loop or break plain HTTP on the private network. TLS belongs at the gateway. The app sets `nosniff`, `DENY` framing, and a referrer policy instead. |

## Task briefs and outcomes

### Interpret and review

- Intent: turn the assignment into a build list, using the existing tree as evidence of what a careful attempt already did.
- Constraint: do not treat that tree as the spec.
- Outcome: accepted the keep-list above. Rejected the JSON-only redirect, the open API, scan-all stats, and the stored referrer. Edited the safety story so it does not say "we prevent phishing."

### Domain and use cases

- Intent: rules that tests can run in milliseconds.
- Constraint: no web and no EF types in Core.
- Outcome: generated `ShortCode`, `TargetUrl`, `ShortLink`, `LinkService`, `StatsService`, and the safety rules. Edited during the build so `Result<T>` could call a protected base constructor (the first version was private and did not compile). Acceptance: the domain and service tests.

### Persistence and idempotency

- Intent: one transaction for "create link" and "remember this idempotency key."
- Constraint: a lost race must not leave an extra link.
- Outcome: generated `EfLinkRepository`. The unique-violation handler rolls the transaction back and, for an idempotency conflict, re-reads the winner. Acceptance: the integration replay test.

### HTTP, auth, limits, health

- Intent: a thin edge over the use cases.
- Constraint: rate-limit numbers come from `IOptionsMonitor` on the request, and the raw API key is never the partition key.
- Outcome: generated the endpoints, the key filter, and the limiter. Edited two missing usings (`OnRejectedContext`, `HealthCheckOptions`) found by the build. Acceptance: `401`, owner isolation, `429` on the third create when the limit is 2, live and ready both `200` when the database is up.

### Analytics

- Intent: the brownfield change in scenario 2.
- Constraint: `LinkService` stays unaware of clicks. The sink cannot throw.
- Outcome: generated the channel, the writer, and the rollup. No referrer columns, by the rejection above. Acceptance: full-queue unit test and the stats integration test.

### Record

- Intent: documents a reviewer can grade without reading every file first, that still match the code.
- Constraint: no invented prompt log, no test count that was not observed, no performance number.
- Outcome: this file, the scenario notes, the architecture note, and the summary. The test count is whatever `dotnet test` printed last.

## Gates

| Gate | Result |
| --- | --- |
| `dotnet build`, warnings as errors | 0 warnings, 0 errors |
| `dotnet test` | 41 unit + 12 integration, 0 failed |
| Live redirect | Run after the docs, against `http://localhost:5088` |

A warning-free build was not free. The first compile failed on the `Result` constructor, then on two missing namespaces. Those were fixed and rebuilt. They are recorded so the gate is a real one, not a claim that generation was clean on the first try.

## What the assistant must not be trusted for

Correctness of the unique-index race beyond the tests that were written. The transaction shape is the standard one and the sequential replay test passes. A hostile parallel hammer against SQLite was not run as a long soak.

Anything about production traffic, key distribution, or the legal basis for storing even daily counts. Those are the engineer's call before this leaves a laptop.

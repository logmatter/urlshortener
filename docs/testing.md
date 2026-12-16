# Testing

## What runs

```powershell
dotnet test
```

The last run was 53 tests, 0 failures:

- 41 unit tests in `Shortener.UnitTests`. No database and no web host, except the exception mapper, which is a pure function in the API project.
- 12 integration tests in `Shortener.IntegrationTests`. `WebApplicationFactory` boots the real composition root, applies migrations to a temporary SQLite file, and sends HTTP. Redirects are not followed, so a `302` is visible.

Warnings are errors solution-wide (`Directory.Build.props`). A clean test run is also a clean compile.

## What the unit tests pin

| Area | Cases |
| --- | --- |
| Codes | Reserved words fail as reserved, including short ones. Shape errors are separate. Equality is case-sensitive. |
| URLs | Fragment kept. `javascript:`, embedded credentials, and a non-URL rejected. |
| Link status | Disabled beats expired. Expiry at the current instant is expired. A future instant is active. |
| Safety | Loopback, RFC 1918, link-local metadata, IPv6 loopback, `localhost`, metadata hostname, denylist plus a near-miss host, and the development override. |
| Use cases | Create, alias conflict, two collisions then success, exhaustion as `503`, idempotent replay versus a conflicting body, `404` / `410` / expiry via the fake clock, owner isolation, denylist applied at resolve time, repeat deactivate. |
| Cache | Second read does not query. Deactivate removes the entry so the next read sees the store. |
| Queue | A full sink returns false. |
| Options | A base URL with a path is invalid. An empty key list fails and the message says the process will not start. |
| Failures | A wrapped `DbException` and a `TimeoutException` map to `503`. Any other exception maps to `500`. |
| Architecture | The Core assembly's references do not include EF, ASP.NET Core, or `Microsoft.Extensions`. |

## What the integration tests pin

| Case | Why it is not a unit test |
| --- | --- |
| Body is not JSON | The host returns `400` and does not let the application replace it with a `500`. |
| No API key | The filter and the problem body are HTTP. |
| `302` plus JSON resolve, fragment, `no-store` | Routing, headers, and both endpoints. |
| Click becomes `totalClicks` | Writer, database, and stats route together. |
| Other owner gets `404` and cannot delete | Real query filter, and the redirect still works afterward. |
| Delete twice, then `410 link_disabled` | Soft delete and the public path. |
| Metadata IP, userinfo, denylist, reserved alias, short alias | Model binding through to `422` and the stable `code`. |
| `Abcd` and `abcd` both created, then a duplicate `abcd` is `409` | SQLite collation and the unique index. |
| Idempotency replay header and conflict | Transaction and response header. |
| `/health/live`, `/health/ready`, OpenAPI document contains the key header and `302` | Host wiring. |
| Good correlation id echoed, bad one replaced | Middleware. |
| Third create rejected when the limit is 2, with `Retry-After` | The limiter saw the test's setting, which is the regression the "read options too early" bug would hide. |

Each test host uses its own database file under the temp directory and deletes it afterward. The rate-limit test uses a second host so the tight limit does not affect the others.

## What was not done

- No load test, soak, or throughput number. The hot path is a cache read and a non-blocking write. That is all that should be said about speed.
- No browser-cache experiment across hours. `no-store` and `302` are the controls; they are not a proof that every client obeys them.
- No multi-instance test. The in-memory cache and limiter are single-process by design.
- No chaos test that kills the process mid-flush. The loss mode is implemented and counted, not demonstrated by crashing a process in CI.
- No dependency CVE scan beyond what the SDK restore reported. Nothing reported a failure. That is not a security audit.
- The parallel alias race is covered by the unique index and the repository's handling of unique violations. A tight loop of competing clients was not left in the suite, because SQLite lock timing makes that kind of test flaky without adding a stronger assertion than the unique index already provides.

## How a failure should be read

A unit failure in `LinkService` or the domain is a rule change. An integration failure on status codes is a contract change. A failure only in the stats poll means the writer stopped committing, not that redirect is wrong — unless the redirect assertion failed too. Those are different defects and the tests are split so they stay different.

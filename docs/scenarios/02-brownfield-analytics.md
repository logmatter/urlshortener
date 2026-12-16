# Scenario 2 — Brownfield: add analytics without slowing the redirect

## Requirement

Count how often each link is used, and let the owner query that count. Do it on the service that already redirects, without putting a database write on the visitor path.

## Impact, named before the change

| Module | Change | Must not change |
| --- | --- | --- |
| `LinkService.ResolveAsync` | None. It still returns a link or an error. | No queue, no SQL, no click types. |
| `ResolveEndpoints` | After a successful decision, call `IClickSink.TryRecord`. | Status code and `Location` stay the same if the sink returns false. |
| `links` | New `ClickCount` column, maintained by the writer. | Create and redirect do not increment it inline. |
| New `click_daily` | Writer upserts one row per link per UTC day. | Stats does not scan a per-click table, because there isn't one. |
| `StatsService` and `GET /api/v1/links/{code}/stats` | New read model, owner-scoped. | A visitor cannot read it. |
| `ClickWriter` | Hosted service, own DI scope, own `DbContext` per batch. | Not a scoped context captured by a singleton. |
| `/health/ready` | Degraded, not unhealthy, when the queue is deep. | A slow writer must not make the orchestrator restart a process that is still redirecting. |
| Cache | Not updated with click counts. | Stats reads SQLite, so a cached link cannot serve a stale total. |

The data flow that was already there is: endpoint → `LinkService` → repository decorator → SQLite or cache. The new flow leaves that chain and adds a side channel after the decision.

## Decomposition

1. A sink that cannot throw and cannot block the caller. Capacity 10,000. Wait mode so a full queue is a false return, not a silent drop.
2. A writer that batches up to 200 notices, adds them to `ClickCount` and `click_daily` in one save, and logs a failure without stopping the process.
3. A stats query by owner, code, and a date window. `totalClicks` is all-time. `clicksInRange` sums the window. Default window is 30 days. Maximum is 366.
4. Tests that pin the guardrail: a full sink refuses another click, and a real redirect eventually increments `totalClicks`.

## Execution

`ClickNotice` carries a link id and a timestamp. It does not carry an IP address, a referrer, or a user agent. Those were considered because the reviewed implementation stores a referrer host and a coarse browser family. They were left out. The stats response has no field for them, and a referrer often contains a token in the path even when only the host is kept. Collecting less was the privacy control.

On shutdown the writer stops accepting, drains what is still queued, and gives the last save `WriteTimeoutSeconds` (default 5). What does not flush is logged and counted. It is not retried forever. A poison batch must not wedge the process in stopping.

## Validation

- Unit: the second `TryRecord` on a capacity-1 sink is false, and `Depth` is 1. This is the guardrail that a full queue cannot fail the redirect, because the endpoint ignores the false return except to count it.
- Integration: create a link, `GET /{code}`, poll `.../stats` until `totalClicks` is at least 1. The poll bound is about two seconds. The writer persists as soon as an item is available, so this is a functional check of the pipeline, not a timer tuned to hide a race.
- Architecture: `LinkService` still lives in an assembly that does not reference EF or ASP.NET Core, so the analytics types cannot leak back into the decision.

## Trade-off

The redirect is durable. The click is not, until the writer commits. That is the right failure direction. Losing a count is recoverable. Failing a redirect because SQLite is busy is not. The metric to alert on is `shortener.clicks.dropped` together with `shortener.clicks.persist_failed`. A non-zero rate means counts are being lost while visitors are still being served.

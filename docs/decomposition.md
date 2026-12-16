# Task decomposition

The assignment states a product ("URL shortener with core APIs, analytics, and reliability") and a way of working (engineer-led, AI inside tasks, evidence of decomposition, brownfield reasoning, and validation). Those were split before the code was filled in. Later tasks depend on earlier ones. Analytics was deliberately after the redirect worked, so it could be treated as a change to a running path rather than as part of the first sketch.

## Sequence

| # | Task | Depends on | Done when |
| --- | --- | --- | --- |
| 1 | Interpret the requirement and write down the ambiguities | — | Redirect, safety, and dedup have a chosen meaning. See scenario 3. |
| 2 | Review the existing implementation and record what to keep or reject | 1 | Traceability note lists each item with a reason. |
| 3 | Domain model: code, URL, link status, owner | 1 | Invalid values cannot be constructed. Expiry is computed. Unit tests cover the edges. |
| 4 | Ports and `LinkService` create / resolve / deactivate | 3 | Service tests pass with a fake repository and a fake clock. |
| 5 | Persistence, unique index, idempotency transaction | 4 | Two alias claims cannot both commit. Replay returns the same link. |
| 6 | HTTP edge: `302`, JSON resolve, problem details, correlation id | 4, 5 | Integration test sees `302` and `Location` without following it. |
| 7 | API keys and owner scope | 6 | No key is `401`. Another owner's code is `404`. Empty key list fails validation. |
| 8 | Safety rules | 3, 6 | Private literals, userinfo, and the denylist return `422`. A later denylist change stops an existing link. |
| 9 | Cache decorator | 5, 6 | A second read does not hit the store. Deactivate drops the entry after the write. |
| 10 | Click queue and daily stats | 6 | Brownfield scenario. Redirect still returns when the queue is full. A click becomes `totalClicks`. |
| 11 | Rate limits, health split, options validation | 6, 10 | Limits are read on the request. `/health/live` does not touch the database. |
| 12 | Gates and the engineering record | 1–11 | Build is clean, tests pass, docs match the code. |

Tasks 6 and 10 are the greenfield and brownfield scenarios. Task 1 is the ambiguous scenario. The code for all three is in the tree; the write-ups are under `docs/scenarios/`.

## What was intentionally not a task

- User accounts, password login, or OAuth. A configured key is enough to show ownership and fail-closed behavior. A gateway can replace `IApiKeyAuthenticator`.
- Fetching the target, malware scanning, or a phishing classifier. Those need a different system and a different honesty bar. The safety rules say what they actually check.
- Redis, PostgreSQL, and a durable bus. The ports are there. Adding them without a second instance to justify them would be ceremony.
- A UI beyond Swagger. The product surface is HTTP.

## Ordering constraint that mattered

The click writer is a hosted service that uses a `DbContext` from a scope it creates per batch. It is not injected as a scoped context into a singleton. That mistake would have passed a single-request test and failed under load. It was called out as a constraint on task 10 before the writer was written.

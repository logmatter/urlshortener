# Scenario 3 — Ambiguous requirements

Three phrases in the brief do not pick a design by themselves. Each one is restated as the decision that was implemented, with the readings that were turned down.

## 1. "Resolve a short code"

| Reading | Consequence | Decision |
| --- | --- | --- |
| `200` and the URL in the body | Easy to read in Swagger. A browser that opens the short link shows text and does not navigate. | Rejected as the visitor behavior. |
| `301` | Aggressively cached. A deactivated link keeps redirecting from the browser cache. | Rejected. |
| `307` | Preserves the method. A POST to the short URL would be replayed at the destination. | Rejected. |
| `302` with `Cache-Control: no-store`, plus `GET /api/v1/resolve/{code}` for a JSON body | Browsers navigate. Tools can still read the URL. A turned-off link is not a cached permanent redirect. | **Chosen.** |

Validation: the integration test disables auto-redirect and asserts `302`, the fragment on `Location`, and `no-store`. The same test asserts the JSON route returns the URL. Swagger's description points operators at the JSON route for "Try it out."

## 2. "Do not allow dangerous URLs"

This can mean malware scanning, phishing detection, SSRF protection, or an open-redirect policy. They are different systems.

What is true of this service:

- It never requests the target. SSRF against the shortener process does not arise from a fetch that does not exist.
- It does redirect browsers. A trusted short domain aimed at `http://169.254.169.254` or `http://127.0.0.1` is still a useful trick, so literal private, loopback, link-local, and metadata addresses are refused, as are names like `localhost` and `*.local`.
- Credentials in the URL (`https://user:pass@host`) are refused.
- Only `http` and `https` are accepted, which drops `javascript:` and `data:`.
- A configured denylist matches a host and its subdomains. Changing the denylist makes an existing link return `410 link_blocked` on the next resolve. That was a unit test: create, then change the setting object the rule already holds, then resolve.
- DNS is not resolved. A name that is public at create time can point at a private address later. A lookup would be stale and would add a network dependency to create. The residual risk is stated in the README rather than covered by a check that does not hold.

What this service does not do, on purpose: it does not classify phishing or malware. Any public `https` URL can be a credential-harvesting page. The controls that actually exist are "only an authenticated owner can create," a denylist, and a write rate limit. Claiming more would be a false control.

Validation: unit cases for `127.0.0.1`, `10.0.0.0/8`, `192.168.0.0/16`, `172.16.0.0/12`, `169.254.169.254`, `::1`, `localhost`, the metadata hostname, and a denylist that does not match `notevil.example`. Integration cases for the metadata address, userinfo, the denylist, and reserved aliases.

Development sets `AllowPrivateNetworkTargets` so a workstation can shorten `http://localhost:...`. The base configuration does not. The rule reads the setting when it runs, so a test can flip it without rebuilding the object graph.

## 3. "The same URL should not create duplicates"

| Reading | Consequence | Decision |
| --- | --- | --- |
| Always return the existing code for a URL | Two owners share a code. Campaigns and expiries collide. The second caller learns that the URL was already shortened. | Rejected. It is a privacy bug as much as a product bug. |
| Silently dedupe per owner | Retries are safe, but a second campaign cannot exist, and a changed expiry is ambiguous. | Rejected. |
| No dedupe. `Idempotency-Key` is how a client makes a retry safe. | Clients that omit the key get a new code on every successful create. | **Chosen.** |

The key is stored with a hash of the canonical URL, the alias, and the UTC expiry. The same key and body replay as `200` with `Idempotency-Replayed: true`. A different body is `409 idempotency_conflict`. Validation that fails does not store the key, so the client can correct the request and reuse it.

Validation: unit test that two creates with one key produce one list entry, and that a changed URL conflicts. Integration test of the same behavior, including the response header.

## How the ambiguity was closed

Each item above is a product decision with a test, not a comment. If a reviewer disagrees, the test name shows which behavior would have to change with the decision. The places to start are `ResolveEndpoints`, `PrivateNetworkRule`, and the idempotency branch in `EfLinkRepository.AddAsync`.

# Beam upload gateway (optional Cloudflare Worker)

A minimal, optional Cloudflare Worker that Beam can use instead of direct Cloudflare R2
access when the owner needs guarantees that direct R2 cannot provide:

| Need | Direct R2 mode | Gateway mode (this Worker) |
| --- | --- | --- |
| Server-enforced upload rate limit | No — Beam throttles on the client only | Yes — Workers Rate Limiting binding (approximate, per Cloudflare location) |
| Exact 30-day link expiry | No — presigned URLs last at most 7 days; lifecycle rules delete approximately | Yes — checked on every read, plus a daily purge |
| Immediate effect of remote deletion | Presigned: yes. Public custom domain: only after the CDN cache is purged | Yes — responses are `Cache-Control: no-store` |
| Credentials in Beam | R2 Access Key ID + Secret Access Key | One personal API key |

Direct R2 remains Beam's preferred/default provider. The gateway is opt-in, is **never
deployed by Beam, its build or CI**, and stays unused until the owner deploys it and enters
its URL and API key in Beam. The owner-facing setup guide is
[docs/cloud/r2-setup.md](../../docs/cloud/r2-setup.md); the decision record is
[ADR 0007](../../docs/adr/0007-cloud-sharing.md).

## Files

| Path | Purpose |
| --- | --- |
| `src/index.js` | The Worker (ES module, plain JavaScript with JSDoc types, no build step, no dependencies). |
| `wrangler.toml.example` | Configuration template with placeholders. Copy to `wrangler.toml` (git-ignored). |
| `.dev.vars.example` | Local `wrangler dev` variables template. Copy to `.dev.vars` (git-ignored). |
| `test/*.test.js` | `node:test` suites using in-memory R2, rate limiter and execution-context mocks. |
| `test-support/mocks.js` | Test doubles and synthetic PNG builders (outside `test/` so it is not run as a test file). |

## HTTP contract (version 1)

All responses except image bodies and `204` are JSON with `Cache-Control: no-store`.
Requests whose URL is not `https:` get `400 {"error":"https_required"}` unless the variable
`ALLOW_HTTP_FOR_LOCAL_DEV` is exactly `"true"` (local development only).

Authentication for `/api/v1/*`: `Authorization: Bearer <key>`. The presented key and
`BEAM_API_KEY` are both SHA-256 hashed and the digests compared in constant time. Missing,
malformed or wrong keys — and a Worker without `BEAM_API_KEY` configured — get
`401 {"error":"unauthorized"}`. The key is never logged.

| Method and path | Auth | Result |
| --- | --- | --- |
| `GET /api/v1/health` | Yes | `200 {"ok":true,"service":"beam-gateway","version":"1"}` |
| `POST /api/v1/images` (`Content-Type: image/png`) | Yes | `201 {"id","url","expiresAt"}` — see below |
| `DELETE /api/v1/images/<id>` | Yes | `204` (idempotent, also when the object does not exist); `400 {"error":"invalid_id"}` if `<id>` does not match `^[A-Za-z0-9_-]{22}$` |
| `GET` or `HEAD /i/<id>.png` | No (public link) | `200` PNG, or `404 {"error":"not_found"}` if the id is malformed, unknown or expired |
| anything else | — | `404 {"error":"not_found"}` — there are no listing endpoints of any kind |

### Upload (`POST /api/v1/images`)

Checks run in this order:

1. Authentication → `401`.
2. Rate limit: `UPLOAD_RATE_LIMITER.limit({ key: "upload:" + hex(SHA-256(key)) })` →
   `429 {"error":"rate_limited"}` with `Retry-After: 60`. If the binding is missing or fails,
   uploads fail closed with `503 {"error":"rate_limiter_unavailable"}`.
3. `Content-Type` must be `image/png` → otherwise `415 {"error":"unsupported_media_type"}`.
4. Size: `Content-Length` above `MAX_UPLOAD_BYTES`, or an actual body that grows beyond it
   while streaming → `413 {"error":"payload_too_large"}`.
5. PNG validation → `400 {"error":"invalid_png"}` unless: valid signature; well-formed chunk
   framing; `IHDR` first with valid fields; only known critical chunks; `PLTE`/`tRNS` rules;
   one consecutive run of `IDAT`; `IEND` last with no trailing bytes. CRCs are verified for
   `IHDR`, `PLTE`, `tRNS` and `IEND`; `IDAT` CRCs are not recomputed (to bound CPU time on
   large images — `IDAT` bytes are stored verbatim) and ancillary chunks are discarded unread.
6. Metadata stripping (defense in depth; Beam already uploads metadata-free PNGs): only
   `IHDR`, `PLTE`, `tRNS`, `IDAT` and `IEND` are kept, byte-for-byte and in order. Every
   ancillary chunk — `tEXt`, `iTXt`, `zTXt`, `eXIf`, `tIME`, `iCCP`, `gAMA`, `cHRM`, `sRGB`,
   `pHYs`, … — is removed. Colour-management chunks are removed too; Beam's PNGs are sRGB.
7. Store at `i/<id>.png` with `httpMetadata.contentType = "image/png"` and
   `customMetadata = { expiresAt, createdAt }` (ISO-8601 UTC). `<id>` is 16 bytes from
   `crypto.getRandomValues`, base64url without padding (22 characters, 128 bits).

Response: `201 {"id":"<id>","url":"<request origin>/i/<id>.png","expiresAt":"<ISO-8601 UTC>"}`
where `expiresAt = upload time + LINK_TTL_DAYS days`.

### Reads (`GET`/`HEAD /i/<id>.png`)

Expired means `now >= expiresAt` (if `expiresAt` metadata is missing or malformed, upload
time + `LINK_TTL_DAYS` is used). An expired object returns `404` and is deleted in the
background with `ctx.waitUntil`. A live object is streamed with:

```
Content-Type: image/png
Cache-Control: no-store
X-Content-Type-Options: nosniff
Content-Security-Policy: default-src 'none'
Referrer-Policy: no-referrer
Content-Disposition: inline; filename="<id>.png"
X-Robots-Tag: noindex, nofollow, noarchive
```

`HEAD` returns the same status and headers without a body.

### Scheduled purge

The `scheduled` handler (daily cron, see `wrangler.toml.example`) lists the `i/` prefix page
by page with `include: ["customMetadata"]` and deletes expired objects in batches. Expiry is
already enforced on every read; the purge only reclaims storage. Only object counts are
logged, never ids or keys.

## Configuration

| Name | Kind | Default | Notes |
| --- | --- | --- | --- |
| `BEAM_BUCKET` | R2 bucket binding | — | Dedicated private bucket; no public access, no custom domain. |
| `BEAM_API_KEY` | Secret | — | Set with `npx wrangler secret put BEAM_API_KEY`. Unset → every authenticated call returns 401. |
| `UPLOAD_RATE_LIMITER` | Rate Limiting binding | — | e.g. 10 uploads per 60 s per API key. Unset → uploads return 503. |
| `LINK_TTL_DAYS` | Var | `"30"` | Integer 1–3650; invalid values fall back to 30. |
| `MAX_UPLOAD_BYTES` | Var | `"26214400"` (25 MiB) | Positive integer; invalid values fall back to the default. |
| `ALLOW_HTTP_FOR_LOCAL_DEV` | Var | `"false"` | Only `"true"` disables the HTTPS check. Never set it on a deployed Worker. |

## Limitations (read before relying on the gateway)

- **Rate limiting is approximate.** The Workers Rate Limiting API counts per Cloudflare
  location and is eventually consistent, so bursts can exceed the configured limit and
  requests served from different locations have separate counters. It bounds abuse of a
  leaked key; it is not a strict global quota. A strict limit would need a Durable Object.
- Unauthenticated requests are not rate limited by the Worker (they are rejected before any
  storage access). Use a long random key (≥ 32 random bytes) so guessing is infeasible.
- **Single personal key.** There are no per-device keys; rotating the key requires updating
  every Beam installation that uses the gateway.
- **Anyone with a link can view the image until it expires or is deleted.** Links are
  bearer capabilities; ids are 128-bit random values and are never listed.
- `Cache-Control: no-store` stops Cloudflare and browsers from caching responses, so deletion
  and expiry take effect on the next request. Copies already downloaded, screenshotted or
  re-hosted by recipients (or by link-preview services) cannot be revoked.
- The purge runs once a day; expired objects remain in storage (unreachable) until then.
- Deleting history entries in Beam does not delete remote objects implicitly; remote
  deletion is a separate manual action that calls `DELETE /api/v1/images/<id>`.

## Local testing

Requires Node.js 22 or later (developed with Node 24). No `npm install` is needed — there are
no dependencies:

```powershell
cd cloud\worker
node --test          # or: npm test
```

The suites use in-memory mocks of the R2 bucket, the rate limiter and the execution context,
and synthetic PNGs built in the tests. They never contact Cloudflare.

Optional, not performed in this repository: running the Worker locally with Wrangler's
simulated R2 (`npx wrangler dev` after copying `wrangler.toml.example` → `wrangler.toml` and
`.dev.vars.example` → `.dev.vars`). Local mode does not need a Cloudflare login. Trigger the
scheduled handler locally with `curl "http://localhost:8787/cdn-cgi/local/scheduled"`.

## Deployment (owner, manual — NOT performed by Beam, CI or this repository)

> Nothing here has been deployed. These steps create billable Cloudflare resources in the
> owner's account and must only be run by the owner, deliberately. Review
> [Cloudflare pricing](https://developers.cloudflare.com/workers/platform/pricing/) and
> [R2 pricing](https://developers.cloudflare.com/r2/pricing/) first.

1. Install Wrangler 4.36.0 or later (`npm install --global wrangler`, or use `npx wrangler`)
   and sign in with `npx wrangler login`.
2. Create a dedicated private bucket: `npx wrangler r2 bucket create <bucket-name>`.
   Do not enable public access or a custom domain on it.
3. `copy wrangler.toml.example wrangler.toml` and replace every `REPLACE_WITH_*` value
   (Worker name, bucket name, a unique rate-limit `namespace_id` integer).
4. Generate a long random key on a trusted machine, for example in PowerShell:

   ```powershell
   $bytes = [byte[]]::new(32); [Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
   [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
   ```

5. `npx wrangler secret put BEAM_API_KEY` and paste the key at the prompt (avoid putting it
   on the command line or in files).
6. `npx wrangler deploy`.
7. Verify: `curl -H "Authorization: Bearer <key>" https://<worker-host>/api/v1/health`
   should return `{"ok":true,"service":"beam-gateway","version":"1"}`.
8. In Beam, open Settings > Cloud, choose the gateway provider and enter the Worker URL and
   the API key (Beam stores the key in Windows Credential Manager).

Key rotation, cost caveats and the full verification checklist are in
[docs/cloud/r2-setup.md](../../docs/cloud/r2-setup.md).

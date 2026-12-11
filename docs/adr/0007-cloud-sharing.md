# ADR 0007: Cloud sharing architecture

- Status: Accepted
- Date: 2026-12-11
- Scope: Cloud upload/share providers, credentials, link expiry, rate limiting, deletion

## Context

Requirements (REQUIREMENTS.md, BUILD-ALL.md V3 cloud decision):

- **EXP-03** — Cloudflare R2 via direct integration with user-supplied scoped credentials,
  available once configured. BUILD-ALL.md keeps direct R2 as the preferred provider, using an
  access key ID and secret protected by Windows, a private bucket, random ≥ 128-bit object
  keys and no public listing.
- **EXP-04** — Upload only after explicit confirmation with a preview of the final flattened
  image; HTTPS only; strip metadata; manual retry after failure.
- **EXP-05** — Anyone with the unguessable link may view; no public listing; 30-day
  expiration; manual remote deletion from history.
- **EXP-06** — Rate-limit the upload API.
- **SEC-01** — A personal API key configured once, reconciled with R2's access key ID +
  secret; Windows credential protection; never embed secrets in binaries or the repository.
- **SEC-04** — No automatic cloud upload; the local workflow must not depend on the network;
  rate limits and private-bucket/public-delivery design must be resolved before cloud release.

The conflict: R2's S3-compatible API authenticates with an access key ID and secret, not a
single arbitrary API key; direct R2 cannot enforce an application-specific server-side upload
rate limit (any holder of the credentials can call R2 directly, and client throttling is not
enforcement); and S3 SigV4 presigned GET URLs are limited to 7 days, so a private bucket with
presigned links cannot deliver 30-day links. Public delivery via a custom domain can deliver
long-lived links, but expiry then depends on bucket lifecycle rules (asynchronous, typically
within 24 hours after expiry) and deletions are delayed by CDN caching unless the cache is
purged or bypassed.

## Options considered

1. **Direct R2, private bucket, presigned GET links.** No extra infrastructure; bucket stays
   private; deletion is immediate. Links last at most 7 days; no server-side rate limit;
   rotating the access key is expected to invalidate links signed with it.
2. **Direct R2, public custom domain + 30-day lifecycle rule.** Long-lived links; no
   listing (R2 public buckets do not list contents). Expiry is approximate; cached copies
   survive deletion until purged; every object in the bucket is world-readable by name; no
   server-side rate limit.
3. **Minimal Cloudflare Worker gateway** (`cloud/worker`). Authenticated uploads with a
   single personal API key, a server-side rate limit (Workers Rate Limiting binding),
   server-side PNG validation and metadata stripping, public reads that enforce an exact
   expiry on every request, `Cache-Control: no-store`, manual deletion and a daily purge.
   Requires the owner to deploy and operate a Worker; rate limiting is approximate and
   per Cloudflare location.

## Decision

- Beam supports **both providers**: direct R2 (options 1 and 2, selected by whether an
  optional public base URL is configured) and the optional gateway (option 3).
- **Direct R2 is the preferred/default provider.** The gateway is opt-in for owners who need
  a server-enforced upload rate limit, exact 30-day expiry or immediately effective deletion
  on long-lived links.
- Cloud sharing is **disabled until configured**. Beam never uploads automatically, never
  deploys or modifies Cloudflare resources, and never runs network or disk I/O for cloud
  sharing on the capture path.
- Credentials (SEC-01 reconciliation): **direct mode** uses the R2 Access Key ID + Secret
  Access Key of a token scoped to Object Read & Write on one dedicated bucket; **gateway
  mode** uses the single personal API key (the Worker's `BEAM_API_KEY` secret). Beam stores
  secrets in Windows Credential Manager (user- and machine-bound, not portable); they never
  appear in settings JSON, logs, binaries or the repository.
- The gateway HTTP contract (version 1) is fixed in `cloud/worker/README.md`: `GET
  /api/v1/health`, `POST /api/v1/images` (PNG only, rate limited, validated, stripped),
  `DELETE /api/v1/images/<id>`, public `GET`/`HEAD /i/<id>.png`, and 404 for everything else.
  Object ids are 16 random bytes encoded as 22 base64url characters.
- Both modes use random 128-bit object identifiers, HTTPS only, metadata-free PNGs and no
  public listing.

## Consequences and limitations

- Direct mode cannot enforce upload rate limits server-side; Beam applies client-side
  throttling only and must not describe it as enforcement. A leaked R2 credential allows
  uploads (and cost) until revoked.
- Direct mode with presigned links shares links valid for at most 7 days, not 30. Direct mode
  with a public custom domain gives approximate 30-day expiry via the lifecycle rule, and
  deletions require a CDN cache purge (or a bypass-cache rule) to take effect immediately.
- Gateway rate limiting is approximate and counted per Cloudflare location; it bounds abuse
  but is not a strict global quota (that would need a Durable Object).
- The gateway uses one key for all devices; rotation requires updating every Beam installation.
  Share links do not depend on the key and survive rotation.
- In both modes anyone holding a link can view the image until expiry or deletion; copies
  already downloaded or cached by recipients cannot be revoked.
- Remote objects are never deleted implicitly (history cleanup, uninstall); remote deletion
  is an explicit user action.
- Owners bear Cloudflare costs; setup, lifecycle, cache invalidation, credential rotation and
  billing caveats are documented in `docs/cloud/r2-setup.md`.

## Verification status (what is NOT verified)

- No live Cloudflare resources were created, used or deployed. `wrangler deploy` was not run
  and no Cloudflare login was performed.
- The gateway is covered by automated `node:test` suites (`cloud/worker`, run with
  `node --test`) against in-memory mocks of the R2 binding, the Rate Limiting binding and
  the execution context, using synthetic PNGs. Mocks may differ from the real runtime.
- Not verified: real R2 presigned-URL behaviour, lifecycle timing, custom-domain caching and
  purge, real rate-limiter accuracy, cron execution, Worker CPU/time limits with large
  uploads, and behaviour after credential revocation. These require explicitly authorized
  test resources and the checklist in `docs/cloud/r2-setup.md` §4.

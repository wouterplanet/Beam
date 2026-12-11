# Cloudflare R2 setup for Beam cloud sharing

Beam can upload a previewed, flattened, metadata-free PNG and copy a share link. Cloud
sharing is **off until you configure it**; Beam never uploads automatically and never
creates, deploys or changes Cloudflare resources for you. Everything below is done by the
owner, deliberately, in the owner's own Cloudflare account.

There are two providers. Pick one:

| | 1. Direct R2 (default, preferred) | 2. Gateway (optional Cloudflare Worker) |
| --- | --- | --- |
| What Beam talks to | R2's S3-compatible API | The Beam gateway Worker in [`cloud/worker`](../../cloud/worker/README.md) |
| Credentials in Beam | Account ID, Access Key ID, Secret Access Key | Gateway URL and one personal API key |
| Link lifetime | Presigned: at most **7 days**. Public custom domain: until deleted; lifecycle rule deletes after ~30 days (approximate) | **Exactly 30 days** (enforced on every read) |
| Upload rate limit | **Client-side throttling only** — not server enforced | **Server enforced** (approximate, per Cloudflare location) |
| Remote deletion | Immediate for presigned links; custom domain needs a cache purge | Immediate (`Cache-Control: no-store`) |
| Extra infrastructure | None | One Worker + cron trigger |

See [ADR 0007](../adr/0007-cloud-sharing.md) for why both exist.

Common rules for both modes:

- Use a **dedicated** bucket for Beam. Do not reuse a bucket that holds anything else, and
  use separate buckets for direct mode and gateway mode.
- Object names are random 128-bit identifiers; there is no public listing in either mode.
  Anyone who has a link can view that image until it expires or is deleted.
- Uploaded PNGs contain no metadata (Beam strips it; the gateway strips again server-side).
- All traffic is HTTPS.
- Deleting a Beam history entry does not delete the remote object. Remote deletion is a
  separate, explicit action in Beam's history window.
- Beam stores secrets (the R2 Secret Access Key or the gateway API key) in **Windows
  Credential Manager**, bound to the current Windows user on the current machine. They are
  not written to the settings JSON and do **not** travel with a portable installation; enter
  them again on each machine or Windows account.

---

## 1. Direct R2 mode

### 1.1 Create a dedicated private bucket

1. Cloudflare dashboard → **R2 object storage** → **Create bucket**.
2. Name it something unguessable-but-recognisable, e.g. `beam-shares-<random suffix>`.
   Location: automatic. Leave the default storage class.
3. In the bucket's **Settings**, confirm that **Public Development URL (r2.dev)** is
   **disabled** and that there are no **Custom Domains** (unless you choose the public
   custom-domain option in 1.5).

If you create the bucket in a jurisdiction (e.g. EU), you must use the matching endpoint
in 1.3 (`https://<ACCOUNT_ID>.eu.r2.cloudflarestorage.com`).

### 1.2 Create a scoped R2 API token

1. **R2 object storage** → **Account Details** → **API Tokens** → **Manage**.
2. **Create Account API token** (or a User API token if you prefer it to be tied to your
   user).
3. Permissions: **Object Read & Write**.
4. Scope: **Apply to specific buckets only** → select only the bucket from 1.1.
5. Optional but recommended: set a TTL (expiry) and plan to rotate before it lapses.
6. Create the token and record, once:
   - **Account ID** (also shown on the R2 overview page),
   - **Access Key ID**,
   - **Secret Access Key** — shown only once.

Never paste these values into issues, chats, screenshots, scripts committed to git or the
Beam settings JSON.

### 1.3 Configure Beam

Beam → **Settings** → **Cloud** → choose **Cloudflare R2 (direct)** and enter:

| Field | Value |
| --- | --- |
| Account ID | Your Cloudflare account ID |
| Bucket | The bucket name from 1.1 |
| Access Key ID | From 1.2 |
| Secret Access Key | From 1.2 (stored in Windows Credential Manager) |
| Endpoint | `https://<ACCOUNT_ID>.r2.cloudflarestorage.com` (jurisdictional endpoint if applicable) |
| Region | `auto` |
| Public base URL | Leave empty for presigned links (1.4); set only for 1.5 |

### 1.4 Links: presigned URLs (default, private bucket)

With no public base URL, Beam shares an S3 **presigned GET URL** for the object. Facts to
understand:

- The AWS Signature Version 4 maximum — and R2's limit — is **7 days (604,800 seconds)**.
  Direct mode therefore **cannot** produce a 30-day link in this configuration; the link
  stops working after at most 7 days even though the object may still exist.
- The bucket stays private. A presigned link grants only `GET` on that single object.
- A presigned link is signed with your access key. If you revoke or rotate the key, links
  signed with it are expected to stop working.
- Add the lifecycle rule from 1.6 so objects do not accumulate after their links expire.

### 1.5 Links: optional public custom domain (permanent until deleted)

If 7-day links are too short, you can expose the bucket on a custom domain and configure that
domain as Beam's **Public base URL** (e.g. `https://share.example.com`). Then:

- Links are **permanent until the object is deleted** (by you, or by the lifecycle rule).
- The domain must be a zone in the same Cloudflare account. Bucket → **Settings** →
  **Custom Domains** → **Add**. Keep **r2.dev** disabled.
- R2 public buckets do not list contents at the domain root, so there is still no public
  listing; but every object in the bucket becomes readable by anyone who knows its name.
- **Caching:** PNG is cached by Cloudflare's CDN by default on custom domains. After you
  delete an object (manually or via lifecycle), cached copies can keep being served until
  their cache TTL expires. After every manual deletion, purge the URL: zone → **Caching** →
  **Configuration** → **Purge Cache** → **Custom Purge** → URL. Alternatively create a Cache
  Rule for the share hostname with **Bypass cache** so deletions take effect immediately (at
  the cost of every view being an R2 read operation).
- Expiry is **approximate**: it depends on the lifecycle rule in 1.6, and R2 typically
  removes objects within 24 hours after they expire — not at an exact instant. Combined with
  CDN caching, a link can remain viewable for some time after 30 days.

### 1.6 Lifecycle rule (both direct options)

Bucket → **Settings** → **Object Lifecycle Rules** → **Add rule**:

- Apply to the whole bucket (it is dedicated to Beam).
- Action: **Delete objects** after **30 days**.

Or with Wrangler (owner action): `npx wrangler r2 bucket lifecycle add <bucket-name>` and
follow the prompts. Lifecycle deletion is asynchronous (typically within 24 hours of
expiry).

### 1.7 Rate limiting in direct mode

There is **no server-side rate limiting** in direct mode. Beam throttles uploads on the
client only, which protects against accidental bursts from Beam itself but **is not
enforcement**: anyone holding the Access Key ID and Secret Access Key can upload as fast as
R2 allows, and costs accrue to your account. Mitigations: keep the token scoped to the one
bucket, give it a TTL, rotate it on any suspicion of exposure, and set up Cloudflare billing
notifications. If you need a server-enforced limit, use gateway mode.

### 1.8 Rotating direct-mode credentials

Routine rotation (no suspected leak):

1. Create a new R2 API token exactly as in 1.2 (same permission, same single bucket).
2. Beam → Settings → Cloud: enter the new Access Key ID and Secret Access Key on every
   machine/Windows account that uses Beam. Upload a test image to confirm.
3. Revoke the old token in **R2 → API Tokens**.
4. Existing presigned links signed with the old key are expected to stop working; re-share
   any that are still needed. Public custom-domain links are unaffected.

Suspected leak: revoke the old token **first**, then create and enter a new one. Review the
bucket in the dashboard for objects you did not upload, delete them, and purge the CDN cache
if a custom domain is enabled. Check R2 usage/billing for unexpected activity.

---

## 2. Gateway mode (optional Worker)

The gateway adds what direct R2 cannot: a server-enforced upload rate limit, exact 30-day
expiry, and immediately effective deletion. It is not deployed by Beam, its installer, CI or
this repository. Full contract and limitations: [cloud/worker/README.md](../../cloud/worker/README.md).

### 2.1 Deploy (owner, manual)

1. Install Wrangler 4.36.0 or later and run `npx wrangler login`.
2. Create a dedicated private bucket (separate from any direct-mode bucket):
   `npx wrangler r2 bucket create <bucket-name>`. Do **not** enable r2.dev or a custom
   domain on it — all reads must go through the Worker so expiry is enforced.
3. In `cloud/worker`, copy `wrangler.toml.example` to `wrangler.toml` (git-ignored) and
   replace the placeholders: Worker name, bucket name, and a rate-limit `namespace_id`
   (a positive integer unique in your account). Adjust `limit`/`period` if desired
   (`period` must be 10 or 60 seconds).
4. Generate a long random API key on a trusted machine (≥ 32 random bytes), e.g. PowerShell:

   ```powershell
   $bytes = [byte[]]::new(32); [Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
   [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
   ```

5. `npx wrangler secret put BEAM_API_KEY` and paste the key at the prompt.
6. `npx wrangler deploy`. The daily cron trigger is deployed with it.
7. Optional: attach a custom domain/route to the Worker. The Worker's responses are
   `no-store`, so CDN caching does not delay deletions.

### 2.2 Configure Beam

Beam → **Settings** → **Cloud** → choose **Beam gateway** and enter the gateway URL
(e.g. `https://<worker-name>.<your-subdomain>.workers.dev`) and the API key. The key is
stored in Windows Credential Manager.

### 2.3 Behaviour

- Uploads: `POST /api/v1/images` with the API key; rate limited per key (approximate, per
  Cloudflare location — not a strict global quota); PNG validated and stripped server-side.
- Links: `https://<gateway>/i/<id>.png`, public to anyone with the link, valid for exactly
  `LINK_TTL_DAYS` (30) days. After that the Worker returns 404 and deletes the object.
- A daily cron purge deletes expired objects that nobody requested again.
- Deletion from Beam calls `DELETE /api/v1/images/<id>` and takes effect immediately.

### 2.4 Rotating the gateway API key

1. Generate a new key (2.1 step 4).
2. `npx wrangler secret put BEAM_API_KEY` with the new key. This replaces the old key
   immediately; Beam installations using the old key will get `401` until updated.
3. Beam → Settings → Cloud: enter the new key on every machine/Windows account. Confirm
   with a test upload or
   `curl -H "Authorization: Bearer <new key>" https://<gateway>/api/v1/health`.
4. Existing share links keep working — reads do not use the API key.

Suspected leak: rotate immediately (the rate limit bounds, but does not prevent, abuse in the
meantime). Review the bucket in the dashboard for objects you did not upload and delete them
(`npx wrangler r2 object delete <bucket-name>/i/<id>.png --remote`); deletions are effective
immediately for gateway links.

---

## 3. Costs and billing (read before enabling either mode)

- Beam does not create or deploy anything and cannot incur charges by itself; but once you
  configure cloud sharing, uploads, reads, storage and Worker invocations are billed to
  **your** Cloudflare account according to Cloudflare's current pricing.
- Review before enabling: [R2 pricing](https://developers.cloudflare.com/r2/pricing/)
  (storage, Class A operations such as uploads and lists, Class B operations such as reads)
  and, for gateway mode, [Workers pricing](https://developers.cloudflare.com/workers/platform/pricing/)
  (requests, CPU time, plan limits; cron runs count as invocations).
- R2 requires a purchased/enabled R2 subscription before API tokens can be created, even if
  your usage stays within any free allowance.
- Public custom-domain mode: uncached views generate R2 read operations; a bypass-cache rule
  makes every view one.
- Direct mode has no server-side rate limit, so a leaked credential can generate cost until
  revoked. Set up billing notifications in the Cloudflare dashboard.
- Pricing, free allowances and plan limits change; this document intentionally does not
  quote numbers.

---

## 4. Verification checklist (authorized test resources only)

Run these only against a **test** bucket/Worker that the owner has explicitly authorized
for testing, with throw-away synthetic images (never real screenshots). None of these
checks have been executed as part of the Beam repository work; automated tests use mocks
only.

Direct R2 mode:

- [ ] Bucket has r2.dev disabled and (unless using 1.5) no custom domain.
- [ ] Token permission is **Object Read & Write** scoped to only the test bucket.
- [ ] Beam upload succeeds; the object name is a random identifier; the object has no
      PNG metadata chunks (inspect the downloaded file's chunk list).
- [ ] The presigned link opens in a browser; its `X-Amz-Expires` is ≤ 604800.
- [ ] A request to the bucket endpoint without a signature is denied (no listing, no read).
- [ ] Lifecycle rule "delete after 30 days" is visible on the bucket.
- [ ] Remote deletion from Beam removes the object; the presigned link then fails.
- [ ] (Custom domain only) After deletion the URL still serves from cache until purged;
      after a Custom Purge (or with a bypass-cache rule) it returns 404.
- [ ] After revoking the test token, uploads fail with a clear error and local capture,
      clipboard and save keep working.

Gateway mode:

- [ ] `GET /api/v1/health` with the key → 200 `{"ok":true,"service":"beam-gateway","version":"1"}`;
      without/with a wrong key → 401.
- [ ] `http://` request to the Worker → 400 (or redirected to HTTPS by the zone).
- [ ] Upload from Beam → 201; the link opens; response headers include
      `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`,
      `Content-Security-Policy: default-src 'none'`, `Referrer-Policy: no-referrer`.
- [ ] A PNG uploaded with `tEXt`/`eXIf` chunks (e.g. with curl) is stored without them.
- [ ] `GET /`, `GET /i/`, `GET /api/v1/images` → 404 (no listing).
- [ ] More than the configured number of uploads within 60 s → 429 with `Retry-After: 60`
      (approximate; bursts may slightly exceed the limit).
- [ ] Remote deletion from Beam → 204, and the link returns 404 immediately.
- [ ] Expiry: on a test Worker with `LINK_TTL_DAYS = "1"`, the link returns 404 after 24 h
      and the object is gone; `wrangler dev` + `/cdn-cgi/local/scheduled` exercises the purge
      locally.
- [ ] After rotating `BEAM_API_KEY`, the old key gets 401 and existing links still work.
- [ ] The Worker's own log output contains no API keys, image ids or image content. If
      Workers Logs/observability is enabled, review which request metadata (such as URLs,
      which contain image ids) Cloudflare records and its retention.

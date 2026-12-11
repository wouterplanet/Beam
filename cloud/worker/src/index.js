// @ts-check
/**
 * Beam optional upload gateway (Cloudflare Worker, ES module syntax, no build step).
 *
 * Provides authenticated, server-side rate-limited PNG uploads into a private R2 bucket,
 * public reads by unguessable link with an exact expiry enforced at read time,
 * manual remote deletion and a scheduled purge of expired objects.
 * There are intentionally no listing endpoints.
 *
 * This file is never deployed automatically. See ../README.md.
 */

/**
 * @typedef {object} R2HttpMetadataLike
 * @property {string} [contentType]
 */

/**
 * @typedef {object} R2ObjectLike
 * @property {string} key
 * @property {number} size
 * @property {Date} [uploaded]
 * @property {R2HttpMetadataLike} [httpMetadata]
 * @property {Record<string, string>} [customMetadata]
 * @property {ReadableStream<Uint8Array>} [body] Present on objects returned by get().
 */

/**
 * @typedef {object} R2ListResultLike
 * @property {R2ObjectLike[]} objects
 * @property {boolean} truncated
 * @property {string} [cursor]
 */

/**
 * Subset of the Workers R2 bucket binding used by the gateway.
 * @typedef {object} R2BucketLike
 * @property {(key: string, value: Uint8Array, options?: { httpMetadata?: R2HttpMetadataLike, customMetadata?: Record<string, string> }) => Promise<unknown>} put
 * @property {(key: string) => Promise<R2ObjectLike | null>} get
 * @property {(key: string) => Promise<R2ObjectLike | null>} head
 * @property {(keys: string | string[]) => Promise<void>} delete
 * @property {(options?: { prefix?: string, cursor?: string, limit?: number, include?: string[] }) => Promise<R2ListResultLike>} list
 */

/**
 * Workers Rate Limiting API binding.
 * @typedef {object} RateLimiterLike
 * @property {(options: { key: string }) => Promise<{ success: boolean }>} limit
 */

/**
 * @typedef {object} Env
 * @property {R2BucketLike} BEAM_BUCKET
 * @property {string} [BEAM_API_KEY] Secret; set with `wrangler secret put BEAM_API_KEY`.
 * @property {RateLimiterLike} [UPLOAD_RATE_LIMITER]
 * @property {string} [LINK_TTL_DAYS]
 * @property {string} [MAX_UPLOAD_BYTES]
 * @property {string} [ALLOW_HTTP_FOR_LOCAL_DEV]
 */

/**
 * @typedef {object} ExecutionContextLike
 * @property {(promise: Promise<unknown>) => void} waitUntil
 */

/**
 * @typedef {object} HandlerOptions
 * @property {() => number} [now] Clock in epoch milliseconds; injectable for tests.
 */

export const SERVICE_NAME = 'beam-gateway';
export const API_VERSION = '1';
export const OBJECT_PREFIX = 'i/';
export const DEFAULT_LINK_TTL_DAYS = 30;
export const MAX_LINK_TTL_DAYS = 3650;
export const DEFAULT_MAX_UPLOAD_BYTES = 26214400;
export const RETRY_AFTER_SECONDS = 60;
export const ID_PATTERN = /^[A-Za-z0-9_-]{22}$/;

const DAY_MS = 24 * 60 * 60 * 1000;
const LIST_PAGE_LIMIT = 1000;
const PUBLIC_IMAGE_PATH = /^\/i\/([A-Za-z0-9_-]{22})\.png$/;
const DELETE_PATH_PREFIX = '/api/v1/images/';

// ---------------------------------------------------------------------------
// Generic helpers
// ---------------------------------------------------------------------------

/**
 * Encodes bytes as base64url without padding.
 * @param {Uint8Array} bytes
 * @returns {string}
 */
export function base64UrlEncode(bytes) {
  let binary = '';
  for (const b of bytes) {
    binary += String.fromCharCode(b);
  }
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

/**
 * Generates a share id from 16 cryptographically random bytes (128 bits) encoded as
 * 22 base64url characters.
 * @returns {string}
 */
export function generateId() {
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  return base64UrlEncode(bytes);
}

/**
 * @param {unknown} id
 * @returns {id is string}
 */
export function isValidId(id) {
  return typeof id === 'string' && ID_PATTERN.test(id);
}

/**
 * @param {string} id
 * @returns {string}
 */
export function objectKeyFor(id) {
  return `${OBJECT_PREFIX}${id}.png`;
}

/**
 * @param {string} text
 * @returns {Promise<Uint8Array>}
 */
export async function sha256(text) {
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(text));
  return new Uint8Array(digest);
}

/**
 * Compares two byte arrays without data-dependent early exit. Callers pass fixed-length
 * SHA-256 digests so the length check does not reveal anything about the secret.
 * @param {Uint8Array} a
 * @param {Uint8Array} b
 * @returns {boolean}
 */
export function timingSafeEqual(a, b) {
  if (a.length !== b.length) {
    return false;
  }
  let diff = 0;
  for (let i = 0; i < a.length; i++) {
    diff |= a[i] ^ b[i];
  }
  return diff === 0;
}

/**
 * @param {Uint8Array} bytes
 * @returns {string}
 */
function toHex(bytes) {
  let hex = '';
  for (const b of bytes) {
    hex += b.toString(16).padStart(2, '0');
  }
  return hex;
}

/**
 * Parses a positive integer setting, falling back to the default when absent or invalid.
 * @param {string | undefined} raw
 * @param {number} fallback
 * @param {number} max
 * @returns {number}
 */
export function readPositiveInt(raw, fallback, max = Number.MAX_SAFE_INTEGER) {
  if (typeof raw !== 'string' || !/^\s*\d+\s*$/.test(raw)) {
    return fallback;
  }
  const value = Number(raw.trim());
  return Number.isSafeInteger(value) && value > 0 && value <= max ? value : fallback;
}

/**
 * @param {Env} env
 * @returns {number}
 */
function linkTtlDays(env) {
  return readPositiveInt(env.LINK_TTL_DAYS, DEFAULT_LINK_TTL_DAYS, MAX_LINK_TTL_DAYS);
}

/**
 * Returns the expiry instant of a stored object in epoch milliseconds. Uses the
 * `expiresAt` custom metadata written at upload; if that is missing or malformed it falls
 * back to upload time + TTL, and if that is unavailable too the object is treated as expired.
 * @param {R2ObjectLike} object
 * @param {number} ttlDays
 * @returns {number}
 */
export function resolveExpiryMs(object, ttlDays) {
  const raw = object.customMetadata?.expiresAt;
  if (typeof raw === 'string') {
    const parsed = Date.parse(raw);
    if (Number.isFinite(parsed)) {
      return parsed;
    }
  }
  const uploaded = object.uploaded instanceof Date ? object.uploaded.getTime() : Number.NaN;
  return Number.isFinite(uploaded) ? uploaded + ttlDays * DAY_MS : 0;
}

// ---------------------------------------------------------------------------
// PNG validation and metadata stripping
// ---------------------------------------------------------------------------

export const PNG_SIGNATURE = Uint8Array.of(0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a);

/** Chunks kept by the server; every other (ancillary) chunk is discarded. */
export const KEPT_PNG_CHUNKS = Object.freeze(['IHDR', 'PLTE', 'tRNS', 'IDAT', 'IEND']);

const KNOWN_CRITICAL_CHUNKS = new Set(['IHDR', 'PLTE', 'IDAT', 'IEND']);
const KEPT_CHUNK_SET = new Set(KEPT_PNG_CHUNKS);
const MAX_CHUNK_LENGTH = 0x7fffffff;

/** @type {Record<number, number[]>} */
const ALLOWED_BIT_DEPTHS = {
  0: [1, 2, 4, 8, 16],
  2: [8, 16],
  3: [1, 2, 4, 8],
  4: [8, 16],
  6: [8, 16],
};

/** @type {Uint32Array | undefined} */
let crcTable;

/**
 * CRC-32 (ISO-HDLC) as used by PNG.
 * @param {Uint8Array} bytes
 * @param {number} [start]
 * @param {number} [end]
 * @returns {number}
 */
export function crc32(bytes, start = 0, end = bytes.length) {
  if (!crcTable) {
    crcTable = new Uint32Array(256);
    for (let n = 0; n < 256; n++) {
      let c = n;
      for (let k = 0; k < 8; k++) {
        c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
      }
      crcTable[n] = c >>> 0;
    }
  }
  let crc = 0xffffffff;
  for (let i = start; i < end; i++) {
    crc = crcTable[(crc ^ bytes[i]) & 0xff] ^ (crc >>> 8);
  }
  return (crc ^ 0xffffffff) >>> 0;
}

/**
 * @param {Uint8Array} bytes
 * @param {number} offset
 * @returns {number}
 */
function readUint32(bytes, offset) {
  return ((bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3]) >>> 0;
}

/**
 * @param {number} b
 * @returns {boolean}
 */
function isAsciiLetter(b) {
  return (b >= 65 && b <= 90) || (b >= 97 && b <= 122);
}

/**
 * @typedef {object} PngChunk
 * @property {string} type
 * @property {number} offset Offset of the chunk's length field.
 * @property {number} length Data length (excluding length, type and CRC fields).
 */

/**
 * Parses and structurally validates a PNG: signature, chunk framing, IHDR first with valid
 * fields, IEND last with nothing after it, at least one IDAT (consecutive), known critical
 * chunks only, PLTE/tRNS ordering and sizes. CRCs are verified for every chunk that is kept
 * except IDAT (skipped to bound CPU time on large images; IDAT bytes are stored verbatim).
 * Ancillary chunks are not CRC-checked because they are discarded.
 * @param {Uint8Array} bytes
 * @returns {PngChunk[] | null} Chunks in file order, or null when the input is not a valid PNG.
 */
export function parsePng(bytes) {
  if (!(bytes instanceof Uint8Array) || bytes.length < PNG_SIGNATURE.length) {
    return null;
  }
  for (let i = 0; i < PNG_SIGNATURE.length; i++) {
    if (bytes[i] !== PNG_SIGNATURE[i]) {
      return null;
    }
  }

  /** @type {PngChunk[]} */
  const chunks = [];
  let offset = PNG_SIGNATURE.length;
  let colorType = -1;
  let paletteEntries = 0;
  let sawPlte = false;
  let sawTrns = false;
  let idatState = 0; // 0 = none yet, 1 = inside the IDAT run, 2 = after the IDAT run
  let sawIend = false;

  while (offset < bytes.length) {
    if (sawIend || offset + 12 > bytes.length) {
      return null;
    }
    const length = readUint32(bytes, offset);
    if (length > MAX_CHUNK_LENGTH || offset + 12 + length > bytes.length) {
      return null;
    }
    const typeBytes = bytes.subarray(offset + 4, offset + 8);
    if (!typeBytes.every(isAsciiLetter)) {
      return null;
    }
    const type = String.fromCharCode(...typeBytes);
    const dataStart = offset + 8;
    const dataEnd = dataStart + length;
    const isCritical = (typeBytes[0] & 0x20) === 0;

    if (chunks.length === 0 && type !== 'IHDR') {
      return null;
    }
    if (isCritical && !KNOWN_CRITICAL_CHUNKS.has(type)) {
      return null;
    }
    if (KEPT_CHUNK_SET.has(type) && type !== 'IDAT') {
      if (crc32(bytes, offset + 4, dataEnd) !== readUint32(bytes, dataEnd)) {
        return null;
      }
    }

    if (type === 'IDAT') {
      if (idatState === 2) {
        return null;
      }
      idatState = 1;
    } else if (idatState === 1) {
      idatState = 2;
    }

    switch (type) {
      case 'IHDR': {
        if (chunks.length !== 0 || length !== 13) {
          return null;
        }
        const width = readUint32(bytes, dataStart);
        const height = readUint32(bytes, dataStart + 4);
        const bitDepth = bytes[dataStart + 8];
        colorType = bytes[dataStart + 9];
        const compression = bytes[dataStart + 10];
        const filter = bytes[dataStart + 11];
        const interlace = bytes[dataStart + 12];
        const depths = ALLOWED_BIT_DEPTHS[colorType];
        if (
          width === 0 || height === 0 || width > MAX_CHUNK_LENGTH || height > MAX_CHUNK_LENGTH ||
          !depths || !depths.includes(bitDepth) || compression !== 0 || filter !== 0 || interlace > 1
        ) {
          return null;
        }
        break;
      }
      case 'PLTE':
        if (sawPlte || idatState !== 0 || sawTrns || colorType === 0 || colorType === 4) {
          return null;
        }
        if (length === 0 || length % 3 !== 0 || length / 3 > 256) {
          return null;
        }
        sawPlte = true;
        paletteEntries = length / 3;
        break;
      case 'tRNS':
        if (sawTrns || idatState !== 0) {
          return null;
        }
        if (
          (colorType === 0 && length !== 2) ||
          (colorType === 2 && length !== 6) ||
          (colorType === 3 && (!sawPlte || length > paletteEntries)) ||
          colorType === 4 || colorType === 6
        ) {
          return null;
        }
        sawTrns = true;
        break;
      case 'IEND':
        if (length !== 0) {
          return null;
        }
        sawIend = true;
        break;
      default:
        break;
    }

    chunks.push({ type, offset, length });
    offset = dataEnd + 4;
  }

  if (!sawIend || idatState === 0 || (colorType === 3 && !sawPlte)) {
    return null;
  }
  return chunks;
}

/**
 * Validates a PNG and returns a copy containing only IHDR, PLTE, tRNS, IDAT and IEND chunks
 * (byte-for-byte, original order). All ancillary metadata such as tEXt, iTXt, zTXt, eXIf,
 * tIME, iCCP, gAMA and pHYs is removed. Returns null when the input is not a valid PNG.
 * @param {Uint8Array} bytes
 * @returns {Uint8Array | null}
 */
export function sanitizePng(bytes) {
  const chunks = parsePng(bytes);
  if (!chunks) {
    return null;
  }
  const kept = chunks.filter((c) => KEPT_CHUNK_SET.has(c.type));
  const total = PNG_SIGNATURE.length + kept.reduce((sum, c) => sum + c.length + 12, 0);
  const out = new Uint8Array(total);
  out.set(PNG_SIGNATURE, 0);
  let position = PNG_SIGNATURE.length;
  for (const c of kept) {
    const end = c.offset + c.length + 12;
    out.set(bytes.subarray(c.offset, end), position);
    position += c.length + 12;
  }
  return out;
}

// ---------------------------------------------------------------------------
// HTTP helpers
// ---------------------------------------------------------------------------

/**
 * @param {number} status
 * @param {unknown} body
 * @param {Record<string, string>} [extraHeaders]
 * @returns {Response}
 */
function jsonResponse(status, body, extraHeaders = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: {
      'Content-Type': 'application/json; charset=utf-8',
      'Cache-Control': 'no-store',
      'X-Content-Type-Options': 'nosniff',
      ...extraHeaders,
    },
  });
}

const notFound = () => jsonResponse(404, { error: 'not_found' });
const unauthorized = () => jsonResponse(401, { error: 'unauthorized' }, { 'WWW-Authenticate': 'Bearer' });
const payloadTooLarge = () => jsonResponse(413, { error: 'payload_too_large' });

/**
 * Authenticates `Authorization: Bearer <key>` against BEAM_API_KEY by comparing SHA-256
 * digests in constant time. Fails closed when no key is configured. Never logs the key.
 * @param {Request} request
 * @param {Env} env
 * @returns {Promise<Uint8Array | null>} Digest of the presented key when authenticated.
 */
async function authenticate(request, env) {
  const configured = typeof env.BEAM_API_KEY === 'string' ? env.BEAM_API_KEY.trim() : '';
  const header = request.headers.get('Authorization');
  if (configured.length === 0 || !header) {
    return null;
  }
  const match = /^Bearer[ \t]+(\S+)$/i.exec(header.trim());
  if (!match) {
    return null;
  }
  const [presented, expected] = await Promise.all([sha256(match[1]), sha256(configured)]);
  return timingSafeEqual(presented, expected) ? presented : null;
}

/**
 * Reads the request body, aborting as soon as it exceeds maxBytes.
 * @param {Request} request
 * @param {number} maxBytes
 * @returns {Promise<Uint8Array | null>} The body, or null when it is larger than maxBytes.
 */
async function readBodyWithLimit(request, maxBytes) {
  if (!request.body) {
    return new Uint8Array(0);
  }
  const reader = request.body.getReader();
  /** @type {Uint8Array[]} */
  const parts = [];
  let total = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) {
      break;
    }
    total += value.byteLength;
    if (total > maxBytes) {
      await reader.cancel().catch(() => {});
      return null;
    }
    parts.push(value);
  }
  const body = new Uint8Array(total);
  let position = 0;
  for (const part of parts) {
    body.set(part, position);
    position += part.byteLength;
  }
  return body;
}

/**
 * @param {string | null} contentType
 * @returns {boolean}
 */
function isPngContentType(contentType) {
  return contentType !== null && contentType.split(';')[0].trim().toLowerCase() === 'image/png';
}

/**
 * @param {unknown} error
 * @returns {string}
 */
function describeError(error) {
  return error instanceof Error ? `${error.name}: ${error.message}` : 'unknown error';
}

// ---------------------------------------------------------------------------
// Route handlers
// ---------------------------------------------------------------------------

/**
 * @param {Request} request
 * @param {Env} env
 * @param {URL} url
 * @param {() => number} now
 * @returns {Promise<Response>}
 */
async function handleUpload(request, env, url, now) {
  const keyDigest = await authenticate(request, env);
  if (!keyDigest) {
    return unauthorized();
  }

  const limiter = env.UPLOAD_RATE_LIMITER;
  if (!limiter || typeof limiter.limit !== 'function') {
    // Fail closed: without the binding the server cannot enforce its rate limit.
    console.error('beam-gateway: UPLOAD_RATE_LIMITER binding is not configured');
    return jsonResponse(503, { error: 'rate_limiter_unavailable' });
  }
  let outcome;
  try {
    outcome = await limiter.limit({ key: `upload:${toHex(keyDigest)}` });
  } catch (error) {
    console.error(`beam-gateway: rate limiter failed (${describeError(error)})`);
    return jsonResponse(503, { error: 'rate_limiter_unavailable' });
  }
  if (!outcome || outcome.success !== true) {
    return jsonResponse(429, { error: 'rate_limited' }, { 'Retry-After': String(RETRY_AFTER_SECONDS) });
  }

  if (!isPngContentType(request.headers.get('Content-Type'))) {
    return jsonResponse(415, { error: 'unsupported_media_type' });
  }

  const maxBytes = readPositiveInt(env.MAX_UPLOAD_BYTES, DEFAULT_MAX_UPLOAD_BYTES);
  const declaredLength = request.headers.get('Content-Length');
  if (declaredLength !== null && /^\s*\d+\s*$/.test(declaredLength) && Number(declaredLength) > maxBytes) {
    return payloadTooLarge();
  }
  const body = await readBodyWithLimit(request, maxBytes);
  if (body === null) {
    return payloadTooLarge();
  }

  const sanitized = sanitizePng(body);
  if (!sanitized) {
    return jsonResponse(400, { error: 'invalid_png' });
  }

  const id = generateId();
  const createdMs = now();
  const createdAt = new Date(createdMs).toISOString();
  const expiresAt = new Date(createdMs + linkTtlDays(env) * DAY_MS).toISOString();
  try {
    await env.BEAM_BUCKET.put(objectKeyFor(id), sanitized, {
      httpMetadata: { contentType: 'image/png' },
      customMetadata: { expiresAt, createdAt },
    });
  } catch (error) {
    console.error(`beam-gateway: storing upload failed (${describeError(error)})`);
    return jsonResponse(500, { error: 'storage_error' });
  }

  return jsonResponse(201, { id, url: `${url.origin}/i/${id}.png`, expiresAt });
}

/**
 * @param {Request} request
 * @param {Env} env
 * @param {string} rawId
 * @returns {Promise<Response>}
 */
async function handleDelete(request, env, rawId) {
  if (!(await authenticate(request, env))) {
    return unauthorized();
  }
  if (!isValidId(rawId)) {
    return jsonResponse(400, { error: 'invalid_id' });
  }
  await env.BEAM_BUCKET.delete(objectKeyFor(rawId));
  return new Response(null, { status: 204, headers: { 'Cache-Control': 'no-store' } });
}

/**
 * @param {Request} request
 * @param {Env} env
 * @param {ExecutionContextLike | undefined} ctx
 * @param {string} id
 * @param {() => number} now
 * @returns {Promise<Response>}
 */
async function handleRead(request, env, ctx, id, now) {
  const key = objectKeyFor(id);
  const isHead = request.method === 'HEAD';
  const object = isHead ? await env.BEAM_BUCKET.head(key) : await env.BEAM_BUCKET.get(key);
  if (!object) {
    return notFound();
  }

  if (now() >= resolveExpiryMs(object, linkTtlDays(env))) {
    if (object.body) {
      object.body.cancel().catch(() => {});
    }
    const deletion = env.BEAM_BUCKET.delete(key).catch((error) => {
      console.error(`beam-gateway: deleting expired object failed (${describeError(error)})`);
    });
    if (ctx && typeof ctx.waitUntil === 'function') {
      ctx.waitUntil(deletion);
    } else {
      await deletion;
    }
    return notFound();
  }

  return new Response(isHead ? null : object.body ?? null, {
    status: 200,
    headers: {
      'Content-Type': 'image/png',
      'Cache-Control': 'no-store',
      'X-Content-Type-Options': 'nosniff',
      'Content-Security-Policy': "default-src 'none'",
      'Referrer-Policy': 'no-referrer',
      'Content-Disposition': `inline; filename="${id}.png"`,
      'X-Robots-Tag': 'noindex, nofollow, noarchive',
    },
  });
}

/**
 * Routes a request. Every path/method not listed in the contract returns 404; there are no
 * listing endpoints.
 * @param {Request} request
 * @param {Env} env
 * @param {ExecutionContextLike} [ctx]
 * @param {HandlerOptions} [options]
 * @returns {Promise<Response>}
 */
export async function handleRequest(request, env, ctx, options = {}) {
  const now = options.now ?? Date.now;
  let response;
  try {
    response = await route(request, env, ctx, now);
  } catch (error) {
    console.error(`beam-gateway: unhandled error (${describeError(error)})`);
    response = jsonResponse(500, { error: 'internal_error' });
  }
  if (request.method === 'HEAD' && response.body) {
    await response.body.cancel().catch(() => {});
    return new Response(null, { status: response.status, headers: response.headers });
  }
  return response;
}

/**
 * @param {Request} request
 * @param {Env} env
 * @param {ExecutionContextLike | undefined} ctx
 * @param {() => number} now
 * @returns {Promise<Response>}
 */
async function route(request, env, ctx, now) {
  const url = new URL(request.url);
  if (url.protocol !== 'https:' && env.ALLOW_HTTP_FOR_LOCAL_DEV !== 'true') {
    return jsonResponse(400, { error: 'https_required' });
  }

  const method = request.method.toUpperCase();
  const path = url.pathname;

  if (path === '/api/v1/health' && method === 'GET') {
    if (!(await authenticate(request, env))) {
      return unauthorized();
    }
    return jsonResponse(200, { ok: true, service: SERVICE_NAME, version: API_VERSION });
  }

  if (path === '/api/v1/images' && method === 'POST') {
    return handleUpload(request, env, url, now);
  }

  if (method === 'DELETE' && path.startsWith(DELETE_PATH_PREFIX) && path.length > DELETE_PATH_PREFIX.length) {
    return handleDelete(request, env, path.slice(DELETE_PATH_PREFIX.length));
  }

  if (method === 'GET' || method === 'HEAD') {
    const match = PUBLIC_IMAGE_PATH.exec(path);
    if (match) {
      return handleRead(request, env, ctx, match[1], now);
    }
  }

  return notFound();
}

/**
 * Deletes every object under `i/` whose expiry has passed. Paginates through the whole
 * prefix and requests custom metadata so `expiresAt` is available without extra reads.
 * @param {Env} env
 * @param {number} nowMs
 * @returns {Promise<{ scanned: number, deleted: number }>}
 */
export async function purgeExpired(env, nowMs) {
  const ttlDays = linkTtlDays(env);
  let scanned = 0;
  let deleted = 0;
  /** @type {string | undefined} */
  let cursor;
  do {
    const page = await env.BEAM_BUCKET.list({
      prefix: OBJECT_PREFIX,
      cursor,
      limit: LIST_PAGE_LIMIT,
      include: ['customMetadata'],
    });
    scanned += page.objects.length;
    const expired = page.objects.filter((o) => nowMs >= resolveExpiryMs(o, ttlDays)).map((o) => o.key);
    if (expired.length > 0) {
      await env.BEAM_BUCKET.delete(expired);
      deleted += expired.length;
    }
    cursor = page.truncated ? page.cursor : undefined;
  } while (cursor);
  return { scanned, deleted };
}

export default {
  /**
   * @param {Request} request
   * @param {Env} env
   * @param {ExecutionContextLike} ctx
   * @returns {Promise<Response>}
   */
  fetch(request, env, ctx) {
    return handleRequest(request, env, ctx);
  },

  /**
   * Daily purge (see [triggers] in wrangler.toml.example).
   * @param {{ scheduledTime?: number }} _controller
   * @param {Env} env
   * @param {ExecutionContextLike} _ctx
   * @returns {Promise<void>}
   */
  async scheduled(_controller, env, _ctx) {
    const { scanned, deleted } = await purgeExpired(env, Date.now());
    console.log(`beam-gateway: purge scanned ${scanned} object(s), deleted ${deleted} expired`);
  },
};

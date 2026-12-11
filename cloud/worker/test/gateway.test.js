import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import worker, { handleRequest, purgeExpired } from '../src/index.js';
import {
  MemoryR2Bucket,
  chunk,
  createContext,
  createRateLimiter,
  ihdr,
  png,
  rawChunks,
  rgbaImageData,
  simplePng,
} from '../test-support/mocks.js';

// Obvious test-only placeholder; not a credential.
const API_KEY = 'test-only-placeholder-key-0123456789abcdefghijklmnop';
const ORIGIN = 'https://gateway.example.test';
const NOW = Date.parse('2026-12-11T08:00:00.000Z');
const DAY_MS = 24 * 60 * 60 * 1000;
const VALID_UNUSED_ID = 'AAAAAAAAAAAAAAAAAAAAAA';

function setup({ allowed, env: overrides = {}, maxPageSize } = {}) {
  const bucket = new MemoryR2Bucket({ maxPageSize });
  const limiter = createRateLimiter(allowed);
  const env = {
    BEAM_BUCKET: bucket,
    BEAM_API_KEY: API_KEY,
    UPLOAD_RATE_LIMITER: limiter,
    LINK_TTL_DAYS: '30',
    MAX_UPLOAD_BYTES: '26214400',
    ...overrides,
  };
  const ctx = createContext();
  let clock = NOW;
  const call = (path, init = {}, origin = ORIGIN) =>
    handleRequest(new Request(origin + path, init), env, ctx, { now: () => clock });
  const upload = (body, headers = {}) =>
    call('/api/v1/images', {
      method: 'POST',
      headers: { ...auth(), 'Content-Type': 'image/png', ...headers },
      body,
    });
  return {
    bucket,
    limiter,
    env,
    ctx,
    call,
    upload,
    setClock(value) {
      clock = value;
    },
  };
}

function auth(key = API_KEY) {
  return { Authorization: `Bearer ${key}` };
}

async function assertJson(response, status, body) {
  assert.equal(response.status, status);
  assert.match(response.headers.get('Content-Type') ?? '', /^application\/json/);
  assert.deepEqual(await response.json(), body);
}

function streamOf(bytes, chunkSize = 16) {
  return new ReadableStream({
    start(controller) {
      for (let i = 0; i < bytes.length; i += chunkSize) {
        controller.enqueue(bytes.subarray(i, i + chunkSize));
      }
      controller.close();
    },
  });
}

test('authentication failures return 401 unauthorized', async () => {
  const { call } = setup();
  const attempts = [
    {},
    { Authorization: '' },
    { Authorization: 'Bearer' },
    { Authorization: `Basic ${Buffer.from(`beam:${API_KEY}`).toString('base64')}` },
    { Authorization: API_KEY },
    auth('wrong-key'),
    auth(`${API_KEY}x`),
    auth(API_KEY.slice(0, -1)),
    { Authorization: `Bearer ${API_KEY} extra` },
  ];
  for (const headers of attempts) {
    const response = await call('/api/v1/health', { headers });
    await assertJson(response, 401, { error: 'unauthorized' });
  }

  for (const missing of [undefined, '', '   ']) {
    const { call: callWithoutKey } = setup({ env: { BEAM_API_KEY: missing } });
    await assertJson(await callWithoutKey('/api/v1/health', { headers: auth('') }), 401, { error: 'unauthorized' });
    await assertJson(await callWithoutKey('/api/v1/health', { headers: { Authorization: 'Bearer ' } }), 401, {
      error: 'unauthorized',
    });
  }
});

test('protected endpoints require authentication and unauthenticated uploads do not touch storage', async () => {
  const { call, bucket, limiter } = setup();
  const uploadResponse = await call('/api/v1/images', {
    method: 'POST',
    headers: { 'Content-Type': 'image/png', ...auth('nope') },
    body: simplePng(),
  });
  await assertJson(uploadResponse, 401, { error: 'unauthorized' });
  await assertJson(await call(`/api/v1/images/${VALID_UNUSED_ID}`, { method: 'DELETE' }), 401, { error: 'unauthorized' });
  assert.equal(bucket.objects.size, 0);
  assert.equal(limiter.keys.length, 0);
});

test('GET /api/v1/health returns the service descriptor', async () => {
  const { call } = setup();
  const response = await call('/api/v1/health', { headers: auth() });
  await assertJson(response, 200, { ok: true, service: 'beam-gateway', version: '1' });
  assert.equal(response.headers.get('Cache-Control'), 'no-store');

  const lowerScheme = await call('/api/v1/health', { headers: { Authorization: `bearer ${API_KEY}` } });
  assert.equal(lowerScheme.status, 200);
});

test('POST /api/v1/images stores the PNG and returns id, url and exact 30-day expiry', async () => {
  const { upload, bucket, limiter } = setup();
  const response = await upload(simplePng());
  assert.equal(response.status, 201);
  const body = await response.json();
  assert.deepEqual(Object.keys(body).sort(), ['expiresAt', 'id', 'url']);
  assert.match(body.id, /^[A-Za-z0-9_-]{22}$/);
  assert.equal(body.url, `${ORIGIN}/i/${body.id}.png`);
  assert.equal(body.expiresAt, new Date(NOW + 30 * DAY_MS).toISOString());
  assert.equal(body.expiresAt, '2027-01-10T08:00:00.000Z');

  const stored = bucket.objects.get(`i/${body.id}.png`);
  assert.ok(stored, 'object stored at i/<id>.png');
  assert.equal(bucket.objects.size, 1);
  assert.deepEqual(stored.httpMetadata, { contentType: 'image/png' });
  assert.deepEqual(stored.customMetadata, {
    expiresAt: body.expiresAt,
    createdAt: new Date(NOW).toISOString(),
  });
  assert.deepEqual(Buffer.from(stored.bytes), Buffer.from(simplePng()));

  const expectedKey = `upload:${createHash('sha256').update(API_KEY).digest('hex')}`;
  assert.deepEqual(limiter.keys, [expectedKey]);
  assert.ok(!limiter.keys[0].includes(API_KEY), 'raw API key is never used as the rate-limit key');
});

test('LINK_TTL_DAYS controls expiry and invalid values fall back to 30 days', async () => {
  const sevenDays = setup({ env: { LINK_TTL_DAYS: '7' } });
  const short = await (await sevenDays.upload(simplePng())).json();
  assert.equal(short.expiresAt, new Date(NOW + 7 * DAY_MS).toISOString());

  for (const value of [undefined, '', 'abc', '0', '-5', '1.5']) {
    const fallback = setup({ env: { LINK_TTL_DAYS: value } });
    const created = await (await fallback.upload(simplePng())).json();
    assert.equal(created.expiresAt, new Date(NOW + 30 * DAY_MS).toISOString(), String(value));
  }
});

test('uploads receive unique ids', async () => {
  const { upload, bucket } = setup();
  const ids = new Set();
  for (let i = 0; i < 25; i++) {
    const { id } = await (await upload(simplePng())).json();
    assert.match(id, /^[A-Za-z0-9_-]{22}$/);
    ids.add(id);
  }
  assert.equal(ids.size, 25);
  assert.equal(bucket.objects.size, 25);
});

test('uploads are stripped of metadata chunks server-side with IDAT preserved byte-for-byte', async () => {
  const { upload, bucket } = setup();
  const header = ihdr(3, 2);
  const idat = chunk('IDAT', rgbaImageData(3, 2));
  const iend = chunk('IEND');
  const input = png(
    header,
    chunk('tEXt', Buffer.from('Author\0Jane Doe')),
    chunk('eXIf', Buffer.from('Exif\0\0MM\0*GPS 52.37N 4.89E')),
    idat,
    chunk('tIME', Buffer.from([7, 234, 12, 11, 8, 30, 0])),
    iend,
  );

  const response = await upload(input);
  assert.equal(response.status, 201);
  const { id } = await response.json();
  const stored = Buffer.from(bucket.objects.get(`i/${id}.png`).bytes);
  const chunks = rawChunks(stored);
  assert.deepEqual(chunks.map((c) => c.type), ['IHDR', 'IDAT', 'IEND']);
  assert.deepEqual(chunks[1].raw, idat);
  assert.deepEqual(chunks[0].raw, header);
  assert.ok(!stored.toString('latin1').includes('Jane Doe'));
  assert.ok(!stored.toString('latin1').includes('GPS'));
});

test('invalid PNG bodies return 400 invalid_png and store nothing', async () => {
  const { upload, bucket } = setup();
  const bodies = [
    new Uint8Array(0),
    new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0, 16, 0x4a, 0x46, 0x49, 0x46]),
    new TextEncoder().encode('<svg xmlns="http://www.w3.org/2000/svg"></svg>'),
    simplePng().subarray(0, 40),
    png(ihdr(2, 2), chunk('IEND')),
  ];
  for (const body of bodies) {
    await assertJson(await upload(body), 400, { error: 'invalid_png' });
  }
  assert.equal(bucket.objects.size, 0);
});

test('uploads require Content-Type image/png', async () => {
  const { upload, bucket } = setup();
  for (const type of ['image/jpeg', 'application/octet-stream', 'text/plain']) {
    await assertJson(await upload(simplePng(), { 'Content-Type': type }), 415, { error: 'unsupported_media_type' });
  }
  assert.equal((await upload(simplePng(), { 'Content-Type': 'IMAGE/PNG' })).status, 201);
  assert.equal(bucket.objects.size, 1);
});

test('oversized uploads return 413 based on Content-Length and on actual length', async () => {
  const valid = simplePng();
  const exact = setup({ env: { MAX_UPLOAD_BYTES: String(valid.length) } });
  assert.equal((await exact.upload(valid)).status, 201, 'exactly MAX_UPLOAD_BYTES is accepted');

  const small = setup({ env: { MAX_UPLOAD_BYTES: String(valid.length - 1) } });
  await assertJson(await small.upload(valid), 413, { error: 'payload_too_large' });

  const declared = setup({ env: { MAX_UPLOAD_BYTES: '1000' } });
  await assertJson(await declared.upload(valid, { 'Content-Length': '5000' }), 413, { error: 'payload_too_large' });

  // Chunked body without Content-Length that exceeds the limit.
  const streamed = setup({ env: { MAX_UPLOAD_BYTES: '50' } });
  const response = await streamed.call('/api/v1/images', {
    method: 'POST',
    headers: { ...auth(), 'Content-Type': 'image/png' },
    body: streamOf(png(ihdr(8, 8), chunk('IDAT', rgbaImageData(8, 8)), chunk('IEND'))),
    duplex: 'half',
  });
  await assertJson(response, 413, { error: 'payload_too_large' });

  for (const ctx of [small, declared, streamed]) {
    assert.equal(ctx.bucket.objects.size, 0);
  }
});

test('rate limited uploads return 429 with Retry-After before any validation', async () => {
  const { upload, bucket } = setup({ allowed: 2 });
  assert.equal((await upload(simplePng())).status, 201);
  assert.equal((await upload(simplePng())).status, 201);
  const limited = await upload(simplePng());
  assert.equal(limited.headers.get('Retry-After'), '60');
  await assertJson(limited, 429, { error: 'rate_limited' });
  assert.equal(bucket.objects.size, 2);

  const exhausted = setup({ allowed: 0 });
  const invalidBody = await exhausted.upload(new Uint8Array([1, 2, 3]), { 'Content-Type': 'text/plain' });
  await assertJson(invalidBody, 429, { error: 'rate_limited' });
});

test('uploads fail closed when the rate limiter binding is missing or failing', async () => {
  const missing = setup({ env: { UPLOAD_RATE_LIMITER: undefined } });
  const failing = setup({
    env: {
      UPLOAD_RATE_LIMITER: {
        async limit() {
          throw new Error('limiter down');
        },
      },
    },
  });
  const originalError = console.error;
  console.error = () => {};
  try {
    await assertJson(await missing.upload(simplePng()), 503, { error: 'rate_limiter_unavailable' });
    await assertJson(await failing.upload(simplePng()), 503, { error: 'rate_limiter_unavailable' });
  } finally {
    console.error = originalError;
  }
  assert.equal(missing.bucket.objects.size, 0);
  assert.equal(failing.bucket.objects.size, 0);
});

test('storage failures return 500 without logging the API key', async () => {
  const { upload, bucket } = setup();
  bucket.failPut = true;
  const logged = [];
  const originalError = console.error;
  const originalLog = console.log;
  console.error = (...args) => logged.push(args.join(' '));
  console.log = (...args) => logged.push(args.join(' '));
  try {
    await assertJson(await upload(simplePng()), 500, { error: 'storage_error' });
  } finally {
    console.error = originalError;
    console.log = originalLog;
  }
  assert.ok(logged.length > 0);
  assert.ok(logged.every((line) => !line.includes(API_KEY)));
});

test('GET /i/<id>.png streams the image with hardened headers; HEAD omits the body', async () => {
  const { upload, call, bucket } = setup();
  const created = await (await upload(simplePng())).json();
  const path = new URL(created.url).pathname;

  const response = await call(path);
  assert.equal(response.status, 200);
  assert.equal(response.headers.get('Content-Type'), 'image/png');
  assert.equal(response.headers.get('Cache-Control'), 'no-store');
  assert.equal(response.headers.get('X-Content-Type-Options'), 'nosniff');
  assert.equal(response.headers.get('Content-Security-Policy'), "default-src 'none'");
  assert.equal(response.headers.get('Referrer-Policy'), 'no-referrer');
  assert.equal(response.headers.get('Content-Disposition'), `inline; filename="${created.id}.png"`);
  assert.deepEqual(Buffer.from(await response.arrayBuffer()), Buffer.from(bucket.objects.get(`i/${created.id}.png`).bytes));

  const head = await call(path, { method: 'HEAD' });
  assert.equal(head.status, 200);
  assert.equal(head.headers.get('Content-Type'), 'image/png');
  assert.equal(head.headers.get('Cache-Control'), 'no-store');
  assert.equal(head.body, null);
});

test('reads are public: no Authorization header required', async () => {
  const { upload, call } = setup();
  const created = await (await upload(simplePng())).json();
  const response = await call(new URL(created.url).pathname, { headers: { Authorization: 'Bearer wrong' } });
  assert.equal(response.status, 200);
});

test('expired links return 404 and the object is deleted via waitUntil', async () => {
  const { upload, call, bucket, ctx, setClock } = setup();
  const created = await (await upload(simplePng())).json();
  const path = new URL(created.url).pathname;
  const key = `i/${created.id}.png`;

  setClock(Date.parse(created.expiresAt) - 1);
  assert.equal((await call(path)).status, 200, 'still readable 1 ms before expiry');
  assert.equal(ctx.pending.length, 0);

  setClock(Date.parse(created.expiresAt));
  await assertJson(await call(path), 404, { error: 'not_found' });
  assert.equal(ctx.pending.length, 1, 'deletion scheduled with ctx.waitUntil');
  await ctx.settle();
  assert.equal(bucket.objects.has(key), false);
  await assertJson(await call(path), 404, { error: 'not_found' });

  // HEAD on an expired object behaves the same.
  const again = await (await upload(simplePng())).json();
  setClock(Date.parse(again.expiresAt) + DAY_MS);
  const head = await call(new URL(again.url).pathname, { method: 'HEAD' });
  assert.equal(head.status, 404);
  assert.equal(head.body, null);
  await ctx.settle();
  assert.equal(bucket.objects.has(`i/${again.id}.png`), false);
});

test('objects without expiresAt metadata expire 30 days after upload', async () => {
  const { call, bucket, ctx, setClock } = setup();
  const id = 'BBBBBBBBBBBBBBBBBBBBBB';
  bucket.seed(`i/${id}.png`, simplePng(), {}, new Date(NOW));
  setClock(NOW + 30 * DAY_MS - 1);
  assert.equal((await call(`/i/${id}.png`)).status, 200);
  setClock(NOW + 30 * DAY_MS);
  assert.equal((await call(`/i/${id}.png`)).status, 404);
  await ctx.settle();
  assert.equal(bucket.objects.size, 0);
});

test('unknown or malformed image ids return 404', async () => {
  const { call } = setup();
  const paths = [
    `/i/${VALID_UNUSED_ID}.png`,
    '/i/short.png',
    `/i/${'a'.repeat(23)}.png`,
    `/i/${'a'.repeat(21)}=.png`,
    `/i/${VALID_UNUSED_ID}.jpg`,
    `/i/${VALID_UNUSED_ID}`,
    `/i/${VALID_UNUSED_ID}.png/`,
    `/i/%2e%2e%2fsecret.png`,
  ];
  for (const path of paths) {
    await assertJson(await call(path), 404, { error: 'not_found' });
  }
});

test('DELETE /api/v1/images/<id> deletes immediately and is idempotent', async () => {
  const { upload, call, bucket } = setup();
  const created = await (await upload(simplePng())).json();
  const path = new URL(created.url).pathname;

  const first = await call(`/api/v1/images/${created.id}`, { method: 'DELETE', headers: auth() });
  assert.equal(first.status, 204);
  assert.equal(first.body, null);
  assert.equal(bucket.objects.size, 0);
  await assertJson(await call(path), 404, { error: 'not_found' });

  assert.equal((await call(`/api/v1/images/${created.id}`, { method: 'DELETE', headers: auth() })).status, 204);
  assert.equal((await call(`/api/v1/images/${VALID_UNUSED_ID}`, { method: 'DELETE', headers: auth() })).status, 204);

  for (const bad of ['short', `${'a'.repeat(23)}`, 'a'.repeat(21) + '.', `${VALID_UNUSED_ID}.png`, `${VALID_UNUSED_ID}/x`]) {
    await assertJson(await call(`/api/v1/images/${bad}`, { method: 'DELETE', headers: auth() }), 400, {
      error: 'invalid_id',
    });
  }
});

test('unauthenticated DELETE leaves the object in place', async () => {
  const { upload, call, bucket } = setup();
  const created = await (await upload(simplePng())).json();
  await assertJson(await call(`/api/v1/images/${created.id}`, { method: 'DELETE', headers: auth('bad') }), 401, {
    error: 'unauthorized',
  });
  assert.equal(bucket.objects.size, 1);
});

test('there are no listing endpoints; every other path or method returns 404', async () => {
  const { upload, call, bucket } = setup();
  const created = await (await upload(simplePng())).json();
  const requests = [
    ['GET', '/'],
    ['GET', '/i/'],
    ['GET', '/i'],
    ['GET', '/api/v1/images'],
    ['GET', '/api/v1/images/'],
    ['GET', '/api/v1/images?prefix=i/'],
    ['GET', `/api/v1/images/${created.id}`],
    ['GET', '/api/v1'],
    ['GET', '/api/v1/health/'],
    ['POST', '/api/v1/health'],
    ['PUT', '/api/v1/images'],
    ['PATCH', `/api/v1/images/${created.id}`],
    ['DELETE', '/api/v1/images'],
    ['DELETE', '/api/v1/images/'],
    ['POST', '/i/'],
    ['PUT', `/i/${created.id}.png`],
    ['DELETE', `/i/${created.id}.png`],
    ['GET', '/favicon.ico'],
    ['GET', '/robots.txt'],
  ];
  for (const [method, path] of requests) {
    const response = await call(path, { method, headers: auth() });
    await assertJson(response, 404, { error: 'not_found' });
  }
  assert.equal(bucket.calls.filter((c) => c.op === 'list').length, 0, 'fetch handler never lists the bucket');
  assert.equal(bucket.objects.size, 1);
});

test('non-HTTPS requests are rejected unless ALLOW_HTTP_FOR_LOCAL_DEV is "true"', async () => {
  const strict = setup();
  const httpOrigin = 'http://gateway.example.test';
  await assertJson(await strict.call('/api/v1/health', { headers: auth() }, httpOrigin), 400, { error: 'https_required' });
  const uploadResponse = await strict.call(
    '/api/v1/images',
    { method: 'POST', headers: { ...auth(), 'Content-Type': 'image/png' }, body: simplePng() },
    httpOrigin,
  );
  await assertJson(uploadResponse, 400, { error: 'https_required' });
  assert.equal(strict.bucket.objects.size, 0);
  assert.equal(strict.limiter.keys.length, 0);

  const created = await (await strict.upload(simplePng())).json();
  assert.equal((await strict.call(new URL(created.url).pathname, {}, httpOrigin)).status, 400);

  for (const value of ['false', 'TRUE', '1']) {
    const notEnabled = setup({ env: { ALLOW_HTTP_FOR_LOCAL_DEV: value } });
    assert.equal((await notEnabled.call('/api/v1/health', { headers: auth() }, httpOrigin)).status, 400, value);
  }

  const dev = setup({ env: { ALLOW_HTTP_FOR_LOCAL_DEV: 'true' } });
  const local = 'http://127.0.0.1:8787';
  assert.equal((await dev.call('/api/v1/health', { headers: auth() }, local)).status, 200);
  const devUpload = await dev.call(
    '/api/v1/images',
    { method: 'POST', headers: { ...auth(), 'Content-Type': 'image/png' }, body: simplePng() },
    local,
  );
  assert.equal(devUpload.status, 201);
  assert.equal((await devUpload.json()).url.startsWith(`${local}/i/`), true);
});

test('default export wires fetch and strips bodies from HEAD responses', async () => {
  const bucket = new MemoryR2Bucket();
  const env = { BEAM_BUCKET: bucket, BEAM_API_KEY: API_KEY, UPLOAD_RATE_LIMITER: createRateLimiter() };
  const ctx = createContext();
  const health = await worker.fetch(new Request(`${ORIGIN}/api/v1/health`, { headers: auth() }), env, ctx);
  await assertJson(health, 200, { ok: true, service: 'beam-gateway', version: '1' });

  const head = await worker.fetch(new Request(`${ORIGIN}/nothing-here`, { method: 'HEAD' }), env, ctx);
  assert.equal(head.status, 404);
  assert.equal(head.body, null);
});

test('scheduled purge paginates through i/ and deletes only expired objects', async () => {
  const bucket = new MemoryR2Bucket({ maxPageSize: 2 });
  const env = { BEAM_BUCKET: bucket, BEAM_API_KEY: API_KEY, UPLOAD_RATE_LIMITER: createRateLimiter() };
  const now = Date.now();
  const past = new Date(now - 1000).toISOString();
  const future = new Date(now + DAY_MS).toISOString();
  const key = (n) => `i/${String(n).padStart(22, 'x')}.png`;

  const expired = [1, 2, 3, 4, 5].map(key);
  const valid = [6, 7, 8].map(key);
  for (const k of expired) bucket.seed(k, simplePng(), { expiresAt: past, createdAt: past });
  for (const k of valid) bucket.seed(k, simplePng(), { expiresAt: future, createdAt: past });
  const legacyExpired = key(9);
  bucket.seed(legacyExpired, simplePng(), {}, new Date(now - 31 * DAY_MS));
  const legacyValid = key(10);
  bucket.seed(legacyValid, simplePng(), {}, new Date(now - 29 * DAY_MS));
  bucket.seed('other/not-managed.png', simplePng(), { expiresAt: past });

  const logs = [];
  const originalLog = console.log;
  console.log = (...args) => logs.push(args.join(' '));
  try {
    await worker.scheduled({ scheduledTime: now, cron: '17 3 * * *' }, env, createContext());
  } finally {
    console.log = originalLog;
  }

  assert.deepEqual([...bucket.objects.keys()].sort(), [...valid, legacyValid, 'other/not-managed.png'].sort());
  const lists = bucket.calls.filter((c) => c.op === 'list');
  assert.ok(lists.length >= 5, `expected multiple pages, got ${lists.length}`);
  for (const { args } of lists) {
    assert.equal(args.prefix, 'i/');
    assert.deepEqual(args.include, ['customMetadata']);
  }
  assert.equal(lists[0].args.cursor, undefined);
  assert.ok(lists.slice(1).every((c) => typeof c.args.cursor === 'string'));
  assert.ok(logs.some((line) => line.includes('deleted 6')));
});

test('purgeExpired reports counts and treats now >= expiresAt as expired', async () => {
  const bucket = new MemoryR2Bucket({ maxPageSize: 1 });
  const env = { BEAM_BUCKET: bucket };
  const boundary = new Date(NOW).toISOString();
  bucket.seed('i/AAAAAAAAAAAAAAAAAAAAAA.png', simplePng(), { expiresAt: boundary });
  bucket.seed('i/BBBBBBBBBBBBBBBBBBBBBB.png', simplePng(), { expiresAt: new Date(NOW + 1).toISOString() });
  assert.deepEqual(await purgeExpired(env, NOW), { scanned: 2, deleted: 1 });
  assert.deepEqual([...bucket.objects.keys()], ['i/BBBBBBBBBBBBBBBBBBBBBB.png']);
  assert.deepEqual(await purgeExpired(env, NOW), { scanned: 1, deleted: 0 });
});

// Test doubles for the Workers runtime bindings used by the gateway. Kept outside test/ so
// `node --test` does not execute this module as a test file.
import { deflateSync, crc32 as zlibCrc32 } from 'node:zlib';

/**
 * In-memory stand-in for the Workers R2 bucket binding: put/get/head/delete/list with
 * lexicographic ordering, cursor pagination, httpMetadata/customMetadata and `include`
 * semantics (customMetadata is only returned by list() when requested).
 */
export class MemoryR2Bucket {
  /** @param {{ maxPageSize?: number }} [options] */
  constructor({ maxPageSize = 1000 } = {}) {
    this.maxPageSize = maxPageSize;
    /** @type {Map<string, { bytes: Uint8Array, httpMetadata: object, customMetadata: Record<string, string>, uploaded: Date }>} */
    this.objects = new Map();
    /** @type {Array<{ op: string, args: any }>} */
    this.calls = [];
    this.failPut = false;
  }

  async put(key, value, options = {}) {
    this.calls.push({ op: 'put', args: { key, options } });
    if (this.failPut) {
      throw new Error('simulated R2 failure');
    }
    const bytes = value instanceof Uint8Array ? new Uint8Array(value) : new Uint8Array(await new Response(value).arrayBuffer());
    const record = {
      bytes,
      httpMetadata: { ...(options.httpMetadata ?? {}) },
      customMetadata: { ...(options.customMetadata ?? {}) },
      uploaded: new Date(),
    };
    this.objects.set(key, record);
    return this.#describe(key, record, true);
  }

  async get(key) {
    this.calls.push({ op: 'get', args: { key } });
    const record = this.objects.get(key);
    if (!record) {
      return null;
    }
    const bytes = record.bytes;
    return {
      ...this.#describe(key, record, true),
      body: new ReadableStream({
        start(controller) {
          controller.enqueue(new Uint8Array(bytes));
          controller.close();
        },
      }),
    };
  }

  async head(key) {
    this.calls.push({ op: 'head', args: { key } });
    const record = this.objects.get(key);
    return record ? this.#describe(key, record, true) : null;
  }

  async delete(keys) {
    this.calls.push({ op: 'delete', args: { keys } });
    for (const key of Array.isArray(keys) ? keys : [keys]) {
      this.objects.delete(key);
    }
  }

  async list({ prefix = '', cursor, limit = 1000, include = [] } = {}) {
    this.calls.push({ op: 'list', args: { prefix, cursor, limit, include } });
    const pageSize = Math.min(limit, this.maxPageSize);
    const after = cursor === undefined ? undefined : Buffer.from(cursor, 'base64url').toString('utf8');
    const keys = [...this.objects.keys()]
      .filter((k) => k.startsWith(prefix) && (after === undefined || k > after))
      .sort();
    const page = keys.slice(0, pageSize);
    const truncated = keys.length > page.length;
    const withCustom = include.includes('customMetadata');
    return {
      objects: page.map((k) => this.#describe(k, this.objects.get(k), withCustom)),
      truncated,
      cursor: truncated ? Buffer.from(page[page.length - 1], 'utf8').toString('base64url') : undefined,
      delimitedPrefixes: [],
    };
  }

  /** Seeds an object directly, bypassing the Worker. */
  seed(key, bytes, customMetadata = {}, uploaded = new Date()) {
    this.objects.set(key, {
      bytes: new Uint8Array(bytes),
      httpMetadata: { contentType: 'image/png' },
      customMetadata: { ...customMetadata },
      uploaded,
    });
  }

  #describe(key, record, withCustomMetadata) {
    return {
      key,
      size: record.bytes.length,
      uploaded: record.uploaded,
      httpMetadata: { ...record.httpMetadata },
      customMetadata: withCustomMetadata ? { ...record.customMetadata } : undefined,
    };
  }
}

/** Mock of the Workers Rate Limiting binding allowing `allowed` calls, then failing. */
export function createRateLimiter(allowed = Number.POSITIVE_INFINITY) {
  const keys = [];
  return {
    keys,
    async limit({ key }) {
      keys.push(key);
      return { success: keys.length <= allowed };
    },
  };
}

/** Fake ExecutionContext that records waitUntil promises. */
export function createContext() {
  const pending = [];
  return {
    pending,
    waitUntil(promise) {
      pending.push(promise);
    },
    passThroughOnException() {},
    async settle() {
      await Promise.all(pending);
    },
  };
}

// --- PNG builders (independent of the implementation under test; CRC from node:zlib) ---

export const PNG_SIGNATURE = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

/** Builds one PNG chunk with a correct CRC. */
export function chunk(type, data = Buffer.alloc(0)) {
  const typeBytes = Buffer.from(type, 'latin1');
  const payload = Buffer.from(data);
  const length = Buffer.alloc(4);
  length.writeUInt32BE(payload.length);
  const crc = Buffer.alloc(4);
  crc.writeUInt32BE(zlibCrc32(Buffer.concat([typeBytes, payload])) >>> 0);
  return Buffer.concat([length, typeBytes, payload, crc]);
}

export function ihdr(width, height, bitDepth = 8, colorType = 6, interlace = 0) {
  const data = Buffer.alloc(13);
  data.writeUInt32BE(width, 0);
  data.writeUInt32BE(height, 4);
  data[8] = bitDepth;
  data[9] = colorType;
  data[12] = interlace;
  return chunk('IHDR', data);
}

/** Deflated scanlines for a width x height RGBA image (filter type 0). */
export function rgbaImageData(width, height) {
  const rows = [];
  for (let y = 0; y < height; y++) {
    const row = Buffer.alloc(1 + width * 4);
    for (let x = 0; x < width; x++) {
      row.set([(x * 40) & 0xff, (y * 60) & 0xff, 200, 255], 1 + x * 4);
    }
    rows.push(row);
  }
  return deflateSync(Buffer.concat(rows));
}

export function png(...chunks) {
  return new Uint8Array(Buffer.concat([PNG_SIGNATURE, ...chunks]));
}

/** A minimal valid 2x2 RGBA PNG. */
export function simplePng() {
  return png(ihdr(2, 2), chunk('IDAT', rgbaImageData(2, 2)), chunk('IEND'));
}

/** Splits a PNG into raw chunks ({ type, raw }) without using the implementation under test. */
export function rawChunks(bytes) {
  const buf = Buffer.from(bytes);
  const chunks = [];
  let offset = 8;
  while (offset + 8 <= buf.length) {
    const length = buf.readUInt32BE(offset);
    chunks.push({ type: buf.toString('latin1', offset + 4, offset + 8), raw: buf.subarray(offset, offset + 12 + length) });
    offset += 12 + length;
  }
  return chunks;
}

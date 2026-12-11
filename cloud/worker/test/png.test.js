import { test } from 'node:test';
import assert from 'node:assert/strict';
import { deflateSync } from 'node:zlib';
import { generateId, isValidId, parsePng, sanitizePng, ID_PATTERN } from '../src/index.js';
import { chunk, ihdr, png, rawChunks, rgbaImageData, simplePng, PNG_SIGNATURE } from '../test-support/mocks.js';

const IEND = chunk('IEND');

function exifPayload() {
  return Buffer.concat([Buffer.from('Exif\0\0MM\0*'), Buffer.from('GPS 52.37N 4.89E Camera=SecretPhone')]);
}

test('generateId returns 22-char base64url ids from 128 random bits, all unique', () => {
  const ids = new Set();
  for (let i = 0; i < 10000; i++) {
    const id = generateId();
    assert.match(id, /^[A-Za-z0-9_-]{22}$/);
    assert.ok(isValidId(id));
    ids.add(id);
  }
  assert.equal(ids.size, 10000);
  // 22 base64url chars carry 132 bits; the last char of a 16-byte encoding only uses 2 bits.
  assert.equal(Buffer.from(generateId(), 'base64url').length, 16);
});

test('isValidId rejects anything but exactly 22 base64url characters', () => {
  for (const bad of ['', 'short', 'a'.repeat(21), 'a'.repeat(23), 'a'.repeat(21) + '=', 'a'.repeat(21) + '/', 'a'.repeat(21) + '.', null, 42]) {
    assert.equal(isValidId(bad), false, String(bad));
  }
  assert.ok(ID_PATTERN.test('AbC_-0123456789xyzXYZ_'));
});

test('sanitizePng removes metadata chunks and keeps IHDR/IDAT/IEND byte-for-byte', () => {
  const header = ihdr(4, 3);
  const data = rgbaImageData(4, 3);
  const idat1 = chunk('IDAT', data.subarray(0, 10));
  const idat2 = chunk('IDAT', data.subarray(10));
  const input = png(
    header,
    chunk('gAMA', Buffer.from([0, 0, 0xb1, 0x8f])),
    chunk('iCCP', Buffer.concat([Buffer.from('Profile\0\0'), Buffer.from('fake-profile')])),
    chunk('tEXt', Buffer.from('Author\0Jane Doe')),
    chunk('eXIf', exifPayload()),
    chunk('pHYs', Buffer.alloc(9)),
    idat1,
    idat2,
    chunk('tIME', Buffer.from([7, 234, 12, 11, 8, 30, 0])),
    chunk('iTXt', Buffer.from('Comment\0\0\0\0\0Secret window title')),
    chunk('zTXt', Buffer.from('Software\0\0xyz')),
    IEND,
  );

  const output = sanitizePng(input);
  assert.ok(output);
  assert.deepEqual(rawChunks(output).map((c) => c.type), ['IHDR', 'IDAT', 'IDAT', 'IEND']);
  assert.deepEqual(Buffer.from(output), Buffer.concat([PNG_SIGNATURE, header, idat1, idat2, IEND]));
  const text = Buffer.from(output).toString('latin1');
  for (const secret of ['Jane Doe', 'GPS', 'SecretPhone', 'Secret window title', 'Exif', 'Profile']) {
    assert.ok(!text.includes(secret), `output still contains ${secret}`);
  }
  assert.ok(parsePng(output), 'sanitized output is itself a valid PNG');
});

test('sanitizePng keeps PLTE and tRNS for palette images', () => {
  const header = ihdr(1, 1, 8, 3);
  const plte = chunk('PLTE', Buffer.from([255, 0, 0, 0, 255, 0]));
  const trns = chunk('tRNS', Buffer.from([0, 255]));
  const idat = chunk('IDAT', deflateSync(Buffer.from([0, 1])));
  const input = png(header, chunk('sRGB', Buffer.from([0])), plte, trns, chunk('eXIf', exifPayload()), idat, IEND);

  const output = sanitizePng(input);
  assert.ok(output);
  assert.deepEqual(Buffer.from(output), Buffer.concat([PNG_SIGNATURE, header, plte, trns, idat, IEND]));
});

test('sanitizePng discards ancillary chunks even when their CRC is corrupt', () => {
  const bad = Buffer.from(chunk('tEXt', Buffer.from('k\0v')));
  bad[bad.length - 1] ^= 0xff;
  const output = sanitizePng(png(ihdr(2, 2), bad, chunk('IDAT', rgbaImageData(2, 2)), IEND));
  assert.ok(output);
  assert.deepEqual(rawChunks(output).map((c) => c.type), ['IHDR', 'IDAT', 'IEND']);
});

test('parsePng/sanitizePng reject malformed or non-PNG input', () => {
  const idat = chunk('IDAT', rgbaImageData(2, 2));
  const corruptIhdr = Buffer.from(ihdr(2, 2));
  corruptIhdr[corruptIhdr.length - 1] ^= 0x01;
  const valid = simplePng();

  const cases = {
    empty: new Uint8Array(0),
    jpeg: new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0, 16, 0x4a, 0x46, 0x49, 0x46, 0, 1]),
    'signature only': png(),
    'bad signature': (() => { const b = simplePng(); b[1] = 0x51; return b; })(),
    'truncated chunk': valid.subarray(0, valid.length - 6),
    'IHDR not first': png(chunk('tEXt', Buffer.from('a\0b')), ihdr(2, 2), idat, IEND),
    'missing IEND': png(ihdr(2, 2), idat),
    'data after IEND': png(ihdr(2, 2), idat, IEND, Buffer.from('trailing-payload')),
    'chunk after IEND': png(ihdr(2, 2), idat, IEND, chunk('tEXt', Buffer.from('a\0b'))),
    'no IDAT': png(ihdr(2, 2), IEND),
    'non-consecutive IDAT': png(ihdr(2, 2), idat, chunk('tEXt', Buffer.from('a\0b')), idat, IEND),
    'bad IHDR CRC': png(corruptIhdr, idat, IEND),
    'zero width': png(ihdr(0, 2), idat, IEND),
    'invalid bit depth': png(ihdr(2, 2, 4, 6), idat, IEND),
    'duplicate IHDR': png(ihdr(2, 2), ihdr(2, 2), idat, IEND),
    'unknown critical chunk': png(ihdr(2, 2), chunk('ABCD', Buffer.from([1])), idat, IEND),
    'invalid chunk type': png(ihdr(2, 2), chunk('a1b2', Buffer.from([1])), idat, IEND),
    'palette image without PLTE': png(ihdr(1, 1, 8, 3), idat, IEND),
    'PLTE after IDAT': png(ihdr(1, 1, 8, 3), idat, chunk('PLTE', Buffer.from([0, 0, 0])), IEND),
    'tRNS on RGBA image': png(ihdr(2, 2), chunk('tRNS', Buffer.from([0, 0, 0, 0, 0, 0])), idat, IEND),
    'IEND with data': png(ihdr(2, 2), idat, chunk('IEND', Buffer.from([0]))),
    'huge declared length': png(ihdr(2, 2), Buffer.from([0xff, 0xff, 0xff, 0xff, 0x49, 0x44, 0x41, 0x54])),
  };

  for (const [name, bytes] of Object.entries(cases)) {
    assert.equal(parsePng(bytes), null, name);
    assert.equal(sanitizePng(bytes), null, name);
  }
  assert.ok(sanitizePng(valid), 'control case is valid');
});

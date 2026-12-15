// Unpacks a zip downloaded by Muninn (the sound library) into a folder. Free of Electron imports so the unit tests can load it.
//
// Only what a plain archive needs: stored and deflated entries, read through the central directory, each checked against its CRC-32 and
// sizes. Nothing can land outside the target folder (no absolute path, `..`, backslash or drive), links and encrypted entries are refused,
// and the number of entries and the bytes unpacked are capped, so a damaged or hostile archive stops with an error instead of filling the disk.
import { promises as fs } from 'node:fs';
import path from 'node:path';
import { promisify } from 'node:util';
import * as zlib from 'node:zlib';
import { isSafeRelativePath } from '../shared/models';

const inflate = promisify(zlib.inflateRaw);
/** Node's own CRC-32 (compiled: a song of 8 MB takes 1 ms and not 30), which older builds lack. */
const nativeCrc = (zlib as { crc32?: (data: Uint8Array) => number }).crc32;

export class ZipError extends Error {
  constructor(readonly detail: string) {
    super(`zip: ${detail}`);
  }
}

export interface ZipEntry {
  name: string;
  method: number;
  crc: number;
  compressedSize: number;
  size: number;
  localOffset: number;
  directory: boolean;
}

export interface ZipLimits {
  maxEntries: number;
  maxBytes: number;
  /** Largest single entry, packed or unpacked: each one is read whole into memory (the library holds songs and sounds, a few MB each). */
  maxEntryBytes?: number;
}

export const DEFAULT_LIMITS: ZipLimits = { maxEntries: 20000, maxBytes: 4 * 1024 * 1024 * 1024, maxEntryBytes: 512 * 1024 * 1024 };

let crcTable: Uint32Array | null = null;

/** CRC-32 (the zip one). `start` goes on from an earlier piece. */
export function crc32(data: Uint8Array, start = 0): number {
  if (nativeCrc && start === 0) {
    return nativeCrc(data);
  }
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
  let c = ~start >>> 0;
  for (let i = 0; i < data.length; i++) {
    c = (crcTable[(c ^ (data[i] as number)) & 0xff] as number) ^ (c >>> 8);
  }
  return ~c >>> 0;
}

async function readAt(handle: fs.FileHandle, offset: number, length: number): Promise<Buffer> {
  const buf = Buffer.alloc(length);
  const { bytesRead } = await handle.read(buf, 0, length, offset);
  if (bytesRead !== length) {
    throw new ZipError('archive cut short');
  }
  return buf;
}

/** The entries of the archive, from its central directory. */
export async function listZip(handle: fs.FileHandle, limits: ZipLimits = DEFAULT_LIMITS): Promise<ZipEntry[]> {
  const { size } = await handle.stat();
  if (size < 22) {
    throw new ZipError('not a zip');
  }
  // End of central directory: the last 22 bytes plus a comment of up to 64 KiB.
  const tailLength = Math.min(size, 22 + 0xffff);
  const tail = await readAt(handle, size - tailLength, tailLength);
  let eocd = -1;
  for (let i = tail.length - 22; i >= 0; i--) {
    if (tail.readUInt32LE(i) === 0x06054b50) {
      eocd = i;
      break;
    }
  }
  if (eocd < 0) {
    throw new ZipError('not a zip');
  }
  const count = tail.readUInt16LE(eocd + 10);
  const dirSize = tail.readUInt32LE(eocd + 12);
  const dirOffset = tail.readUInt32LE(eocd + 16);
  if (count === 0xffff || dirOffset === 0xffffffff) {
    throw new ZipError('zip64 archives are not supported');
  }
  if (count > limits.maxEntries) {
    throw new ZipError('too many entries');
  }
  if (dirOffset + dirSize > size) {
    throw new ZipError('bad central directory');
  }
  const dir = await readAt(handle, dirOffset, dirSize);
  const entries: ZipEntry[] = [];
  let p = 0;
  let total = 0;
  for (let n = 0; n < count; n++) {
    if (p + 46 > dir.length || dir.readUInt32LE(p) !== 0x02014b50) {
      throw new ZipError('bad central directory');
    }
    const flags = dir.readUInt16LE(p + 8);
    const method = dir.readUInt16LE(p + 10);
    const crc = dir.readUInt32LE(p + 16);
    const compressedSize = dir.readUInt32LE(p + 20);
    const entrySize = dir.readUInt32LE(p + 24);
    const nameLength = dir.readUInt16LE(p + 28);
    const extraLength = dir.readUInt16LE(p + 30);
    const commentLength = dir.readUInt16LE(p + 32);
    const madeBy = dir.readUInt16LE(p + 4) >> 8;
    const external = dir.readUInt32LE(p + 38);
    const localOffset = dir.readUInt32LE(p + 42);
    const name = dir.subarray(p + 46, p + 46 + nameLength).toString('utf8');
    p += 46 + nameLength + extraLength + commentLength;
    if (flags & 0x1) {
      throw new ZipError(`encrypted entry: ${name}`);
    }
    // Unix «made by» with a mode that is not a regular file or a folder (a link, a device): refused.
    const mode = external >>> 16;
    if (madeBy === 3 && mode !== 0 && (mode & 0o170000) !== 0o100000 && (mode & 0o170000) !== 0o040000) {
      throw new ZipError(`not a plain file: ${name}`);
    }
    const directory = name.endsWith('/');
    const clean = directory ? name.slice(0, -1) : name;
    if (!isSafeRelativePath(clean)) {
      throw new ZipError(`unsafe path: ${name}`);
    }
    if (!directory && method !== 0 && method !== 8) {
      throw new ZipError(`unsupported compression in ${name}`);
    }
    // The sizes come from the zip itself: an entry must lie before the central directory and fit the limits before anything is allocated.
    const maxEntry = limits.maxEntryBytes ?? DEFAULT_LIMITS.maxEntryBytes!;
    if (compressedSize > maxEntry || entrySize > maxEntry) {
      throw new ZipError(`entry too big: ${name}`);
    }
    if (localOffset + 30 + compressedSize > dirOffset || (method === 0 && compressedSize !== entrySize)) {
      throw new ZipError(`bad entry sizes: ${name}`);
    }
    total += entrySize;
    if (total > limits.maxBytes) {
      throw new ZipError('too big once unpacked');
    }
    entries.push({ name: clean, method, crc, compressedSize, size: entrySize, localOffset, directory });
  }
  return entries;
}

/** The bytes of one entry, inflated and checked against its size and CRC-32. */
async function entryData(handle: fs.FileHandle, entry: ZipEntry): Promise<Buffer> {
  const header = await readAt(handle, entry.localOffset, 30);
  if (header.readUInt32LE(0) !== 0x04034b50) {
    throw new ZipError(`bad entry header: ${entry.name}`);
  }
  const start = entry.localOffset + 30 + header.readUInt16LE(26) + header.readUInt16LE(28);
  if (start + entry.compressedSize > (await handle.stat()).size) {
    throw new ZipError(`bad entry sizes: ${entry.name}`);
  }
  const raw = entry.compressedSize === 0 ? Buffer.alloc(0) : await readAt(handle, start, entry.compressedSize);
  let data: Buffer;
  if (entry.method === 0) {
    data = raw;
  } else {
    try {
      data = await inflate(raw, { maxOutputLength: Math.max(1, entry.size) });
    } catch {
      throw new ZipError(`damaged entry: ${entry.name}`);
    }
  }
  if (data.length !== entry.size || crc32(data) !== entry.crc) {
    throw new ZipError(`damaged entry: ${entry.name}`);
  }
  return data;
}

/** Unpacks `zipFile` into `target` (created). Returns the paths written, relative to `target`, with `/`. */
export async function extractZip(zipFile: string, target: string, options: { limits?: ZipLimits; signal?: AbortSignal; onEntry?: (done: number, total: number) => void } = {}): Promise<string[]> {
  const handle = await fs.open(zipFile, 'r');
  try {
    const entries = await listZip(handle, options.limits ?? DEFAULT_LIMITS);
    const root = path.resolve(target);
    await fs.mkdir(root, { recursive: true });
    const written: string[] = [];
    let done = 0;
    for (const entry of entries) {
      options.signal?.throwIfAborted();
      const dest = path.resolve(root, ...entry.name.split('/'));
      if (!dest.startsWith(root + path.sep)) {
        throw new ZipError(`unsafe path: ${entry.name}`);
      }
      if (entry.directory) {
        await fs.mkdir(dest, { recursive: true });
      } else {
        const data = await entryData(handle, entry);
        await fs.mkdir(path.dirname(dest), { recursive: true });
        await fs.writeFile(dest, data);
        written.push(entry.name);
      }
      options.onEntry?.(++done, entries.length);
    }
    return written;
  } finally {
    await handle.close();
  }
}

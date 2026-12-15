// The sound library as a package downloaded with a button (point 12 of Pedro's notes, 2026-12-14): the zip reader, the installer and the package entry.
import { createHash } from 'node:crypto';
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync, mkdirSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { deflateRawSync } from 'node:zlib';
import { afterEach, describe, expect, it } from 'vitest';
import { LIBRARY_PACKAGE, libraryAsPack, libraryDownloadable, type LibraryPackage } from '../shared/library';
import { installLibrary, LibraryDownloadManager, type LibraryResult } from '../electron/libraryInstaller';
import { crc32, extractZip, ZipError } from '../electron/zipExtract';

interface Entry {
  name: string;
  data?: string | Buffer;
  stored?: boolean;
  /** Unix mode in the external attributes (a link is 0o120777). */
  mode?: number;
  /** Lie about the CRC (a damaged entry). */
  badCrc?: boolean;
}

/** A small zip writer for the tests (stored or deflated entries, central directory, end record). */
function makeZip(entries: Entry[]): Buffer {
  const locals: Buffer[] = [];
  const centrals: Buffer[] = [];
  let offset = 0;
  for (const e of entries) {
    const name = Buffer.from(e.name, 'utf8');
    const data = typeof e.data === 'string' ? Buffer.from(e.data) : (e.data ?? Buffer.alloc(0));
    const method = e.stored || data.length === 0 ? 0 : 8;
    const body = method === 8 ? deflateRawSync(data) : data;
    const crc = e.badCrc ? (crc32(data) ^ 1) >>> 0 : crc32(data);
    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(20, 4);
    local.writeUInt16LE(method, 8);
    local.writeUInt32LE(crc, 14);
    local.writeUInt32LE(body.length, 18);
    local.writeUInt32LE(data.length, 22);
    local.writeUInt16LE(name.length, 26);
    locals.push(local, name, body);
    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE((3 << 8) | 20, 4);
    central.writeUInt16LE(20, 6);
    central.writeUInt16LE(method, 10);
    central.writeUInt32LE(crc, 16);
    central.writeUInt32LE(body.length, 20);
    central.writeUInt32LE(data.length, 24);
    central.writeUInt16LE(name.length, 28);
    central.writeUInt32LE(((e.mode ?? (e.name.endsWith('/') ? 0o040755 : 0o100644)) << 16) >>> 0, 38);
    central.writeUInt32LE(offset, 42);
    centrals.push(central, name);
    offset += local.length + name.length + body.length;
  }
  const dir = Buffer.concat(centrals);
  const end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0);
  end.writeUInt16LE(entries.length, 8);
  end.writeUInt16LE(entries.length, 10);
  end.writeUInt32LE(dir.length, 12);
  end.writeUInt32LE(offset, 16);
  return Buffer.concat([...locals, dir, end]);
}

const dirs: string[] = [];
function tmp(): string {
  const d = mkdtempSync(path.join(os.tmpdir(), 'muninn-lib-'));
  dirs.push(d);
  return d;
}
afterEach(() => {
  for (const d of dirs.splice(0)) {
    rmSync(d, { recursive: true, force: true });
  }
});

const LIBRARY_ZIP = (): Buffer =>
  makeZip([
    { name: 'music/' },
    { name: 'manifest.json', data: JSON.stringify({ version: 1, items: [{ id: 'evening', kind: 'music', file: 'music/evening.mp3' }] }) },
    { name: 'music/evening.mp3', data: Buffer.alloc(5000, 7) },
    { name: 'CREDITS.md', data: '"Evening" Kevin MacLeod (incompetech.com), CC BY 4.0', stored: true },
  ]);

function packageFor(zip: Buffer): LibraryPackage {
  return { file: 'lib.zip', url: 'https://example.org/lib.zip', sha256: createHash('sha256').update(zip).digest('hex'), size: zip.length };
}

const serve = (zip: Buffer): typeof fetch => (async () => new Response(new Uint8Array(zip), { status: 200 })) as unknown as typeof fetch;

describe('extractZip', () => {
  it('unpacks stored and deflated entries, folders included', async () => {
    const d = tmp();
    writeFileSync(path.join(d, 'a.zip'), LIBRARY_ZIP());
    const written = await extractZip(path.join(d, 'a.zip'), path.join(d, 'out'));
    expect(written.sort()).toEqual(['CREDITS.md', 'manifest.json', 'music/evening.mp3']);
    expect(readFileSync(path.join(d, 'out', 'music', 'evening.mp3'))).toEqual(Buffer.alloc(5000, 7));
    expect(readFileSync(path.join(d, 'out', 'CREDITS.md'), 'utf8')).toContain('CC BY 4.0');
  });

  it.each([
    ['a path that climbs out', [{ name: '../evil.txt', data: 'x' }]],
    ['an absolute path', [{ name: '/etc/evil', data: 'x' }]],
    ['a backslash path', [{ name: 'a\\..\\evil', data: 'x' }]],
    ['a link', [{ name: 'link', data: '/etc/passwd', mode: 0o120777 }]],
    ['a damaged entry', [{ name: 'a.txt', data: 'hello', badCrc: true }]],
  ])('refuses %s and writes nothing outside', async (_label, entries) => {
    const d = tmp();
    writeFileSync(path.join(d, 'a.zip'), makeZip(entries as Entry[]));
    await expect(extractZip(path.join(d, 'a.zip'), path.join(d, 'out'))).rejects.toBeInstanceOf(ZipError);
    expect(existsSync(path.join(d, 'evil.txt'))).toBe(false);
  });

  it('refuses what is not a zip, and archives over the limits', async () => {
    const d = tmp();
    writeFileSync(path.join(d, 'no.zip'), 'just text, long enough to have a tail of twenty-two bytes');
    await expect(extractZip(path.join(d, 'no.zip'), path.join(d, 'out'))).rejects.toBeInstanceOf(ZipError);
    writeFileSync(path.join(d, 'a.zip'), LIBRARY_ZIP());
    await expect(extractZip(path.join(d, 'a.zip'), path.join(d, 'o2'), { limits: { maxEntries: 2, maxBytes: 1e9 } })).rejects.toThrow(/too many/);
    await expect(extractZip(path.join(d, 'a.zip'), path.join(d, 'o3'), { limits: { maxEntries: 100, maxBytes: 1000 } })).rejects.toThrow(/too big/);
  });

  it('refuses an entry whose sizes do not fit the file before reading it (R1-21)', async () => {
    const d = tmp();
    const zip = makeZip([{ name: 'a.bin', data: Buffer.alloc(100, 1), stored: true }]);
    // the central directory claims 3 GB packed for an entry of 100 bytes
    const dir = zip.indexOf(Buffer.from([0x50, 0x4b, 0x01, 0x02]));
    zip.writeUInt32LE(3_000_000_000, dir + 20);
    writeFileSync(path.join(d, 'a.zip'), zip);
    await expect(extractZip(path.join(d, 'a.zip'), path.join(d, 'out'))).rejects.toThrow(/too big|bad entry sizes/);
    zip.writeUInt32LE(5000, dir + 20);
    zip.writeUInt32LE(5000, dir + 24);
    writeFileSync(path.join(d, 'b.zip'), zip);
    await expect(extractZip(path.join(d, 'b.zip'), path.join(d, 'out2'))).rejects.toThrow(/bad entry sizes/);
    writeFileSync(path.join(d, 'c.zip'), LIBRARY_ZIP());
    await expect(extractZip(path.join(d, 'c.zip'), path.join(d, 'out3'), { limits: { maxEntries: 100, maxBytes: 1e9, maxEntryBytes: 1000 } })).rejects.toThrow(/entry too big/);
  });

  it('computes the zip CRC-32', () => {
    expect(crc32(Buffer.from('123456789'))).toBe(0xcbf43926);
  });
});

describe('installLibrary', () => {
  it('downloads, checks and unpacks the package into the library folder, and cleans up', async () => {
    const d = tmp();
    const zip = LIBRARY_ZIP();
    const lib = path.join(d, 'tools', 'library');
    const phases = new Set<string>();
    await installLibrary({ libraryDir: lib, pkg: packageFor(zip), fetchImpl: serve(zip), freeSpace: async () => null, onProgress: (p) => phases.add(p.phase) });
    expect(existsSync(path.join(lib, 'manifest.json'))).toBe(true);
    expect(existsSync(path.join(lib, 'music', 'evening.mp3'))).toBe(true);
    expect(existsSync(`${lib}.download`)).toBe(false);
    expect(existsSync(`${lib}.new`)).toBe(false);
    expect([...phases]).toEqual(['download', 'unpack']);
  });

  it('replaces half a library left by hand', async () => {
    const d = tmp();
    const zip = LIBRARY_ZIP();
    const lib = path.join(d, 'library');
    mkdirSync(path.join(lib, 'music'), { recursive: true });
    writeFileSync(path.join(lib, 'music', 'stale.mp3'), 'x');
    await installLibrary({ libraryDir: lib, pkg: packageFor(zip), fetchImpl: serve(zip), freeSpace: async () => null });
    expect(existsSync(path.join(lib, 'music', 'stale.mp3'))).toBe(false);
    expect(existsSync(path.join(lib, 'manifest.json'))).toBe(true);
    expect(existsSync(`${lib}.old`)).toBe(false);
  });

  it('does not unpack bytes whose SHA-256 is not the published one', async () => {
    const d = tmp();
    const zip = LIBRARY_ZIP();
    const lib = path.join(d, 'library');
    const pkg = { ...packageFor(zip), sha256: '0'.repeat(64) };
    await expect(installLibrary({ libraryDir: lib, pkg, fetchImpl: serve(zip), freeSpace: async () => null })).rejects.toThrow(/sha-mismatch/);
    expect(existsSync(lib)).toBe(false);
  });

  it('refuses a package without a manifest, leaving the old library alone', async () => {
    const d = tmp();
    const zip = makeZip([{ name: 'music/a.mp3', data: 'x' }]);
    const lib = path.join(d, 'library');
    mkdirSync(lib);
    writeFileSync(path.join(lib, 'manifest.json'), '{"items":[]}');
    await expect(installLibrary({ libraryDir: lib, pkg: packageFor(zip), fetchImpl: serve(zip), freeSpace: async () => null })).rejects.toThrow(/bad-package/);
    expect(readFileSync(path.join(lib, 'manifest.json'), 'utf8')).toBe('{"items":[]}');
  });
});

describe('the manager', () => {
  it('says «not published» while the package has no hash, without fetching anything', async () => {
    const sent: [string, unknown][] = [];
    let fetched = false;
    const manager = new LibraryDownloadManager({
      getDir: async () => tmp(),
      send: (c, p) => sent.push([c, p]),
      pkg: { ...LIBRARY_PACKAGE, sha256: null, size: null },
      fetchImpl: (async () => {
        fetched = true;
        return new Response('');
      }) as unknown as typeof fetch,
    });
    const result: LibraryResult = await manager.start();
    expect(result).toEqual({ ok: false, cancelled: false, code: 'not-published' });
    expect(fetched).toBe(false);
    expect(sent.at(-1)).toEqual(['library:finished', result]);
  });

  it('installs and reports', async () => {
    const d = tmp();
    const zip = LIBRARY_ZIP();
    const sent: string[] = [];
    const manager = new LibraryDownloadManager({ getDir: async () => path.join(d, 'library'), send: (c) => sent.push(c), pkg: packageFor(zip), fetchImpl: serve(zip), freeSpace: async () => null });
    expect(await manager.start()).toEqual({ ok: true });
    expect(sent).toContain('library:progress');
    expect(sent.at(-1)).toBe('library:finished');
    expect(manager.current()).toBeNull();
  });
});

describe('the package entry', () => {
  it('points at the library-1 release of this repository, over https', () => {
    expect(LIBRARY_PACKAGE.url).toBe('https://github.com/Vadere-Intelligence/muninn-studio/releases/download/library-1/muninn-audio-library-1.zip');
    expect(LIBRARY_PACKAGE.url.endsWith(`/${LIBRARY_PACKAGE.file}`)).toBe(true);
  });

  it('is published: pinned by its SHA-256 and size', () => {
    expect(libraryDownloadable()).toBe(true);
    expect(libraryAsPack()?.files[0]).toMatchObject({ sha256: LIBRARY_PACKAGE.sha256, size: LIBRARY_PACKAGE.size });
  });

  it('is downloadable only with a real SHA-256 and size', () => {
    expect(libraryDownloadable({ ...LIBRARY_PACKAGE, sha256: null, size: null })).toBe(false);
    expect(libraryDownloadable({ ...LIBRARY_PACKAGE, sha256: 'abc', size: 10 })).toBe(false);
    expect(libraryDownloadable({ ...LIBRARY_PACKAGE, sha256: 'a'.repeat(64), size: 10 })).toBe(true);
    expect(libraryAsPack({ ...LIBRARY_PACKAGE, sha256: null, size: null })).toBeNull();
    expect(libraryAsPack({ ...LIBRARY_PACKAGE, sha256: 'a'.repeat(64), size: 10 })?.files[0]?.path).toBe(LIBRARY_PACKAGE.file);
  });
});

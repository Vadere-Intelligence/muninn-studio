import { describe, expect, it } from 'vitest';
import { defaultTileCache, looksLikeTile, MAX_TILE_BYTES } from '../src/map/tileFetch.js';

describe('map tiles that are kept on disk (SE-9)', () => {
  it('only PNG or JPEG bytes count as a tile', () => {
    expect(looksLikeTile(Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0]))).toBe(true);
    expect(looksLikeTile(Buffer.from([0xff, 0xd8, 0xff, 0xe0]))).toBe(true);
    expect(looksLikeTile(Buffer.from('<html>blocked</html>'))).toBe(false);
    expect(looksLikeTile(Buffer.alloc(0))).toBe(false);
  });
  it('a tile is small', () => {
    expect(MAX_TILE_BYTES).toBe(1024 * 1024);
  });
});

describe('the tile cache lives in the platform cache folder', () => {
  it('uses the same root as every other cache on each system', () => {
    expect(defaultTileCache('linux', {}, '/home/ana')).toBe('/home/ana/.cache/muninn/tiles');
    expect(defaultTileCache('linux', { XDG_CACHE_HOME: '/var/c' }, '/home/ana')).toBe('/var/c/muninn/tiles');
    expect(defaultTileCache('win32', { LOCALAPPDATA: 'C:\\Users\\Ana\\AppData\\Local' }, 'C:\\Users\\Ana')).toBe('C:\\Users\\Ana\\AppData\\Local\\Muninn\\tiles');
    expect(defaultTileCache('darwin', {}, '/Users/ana')).toBe('/Users/ana/Library/Caches/Muninn/tiles');
    expect(defaultTileCache('darwin', { MUNINN_TILE_CACHE: '/x/tiles' }, '/Users/ana')).toBe('/x/tiles');
  });
});

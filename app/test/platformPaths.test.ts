import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { appCacheDir, bundledBinDir, cacheRoot, dataRoot, pathFromUrlPathname, serverExecutable, shadersDir, type PlatformEnv } from '../electron/platformPaths';
import { fileUrl } from '../src/lib/rpc';

const env = (platform: NodeJS.Platform, vars: Record<string, string> = {}, home = platform === 'win32' ? 'C:\\Users\\a' : '/home/a'): PlatformEnv => ({ platform, arch: 'x64', env: vars, home });

describe('platform folders', () => {
  it('keeps the XDG layout on Linux', () => {
    expect(cacheRoot(env('linux'))).toBe('/home/a/.cache/muninn');
    expect(cacheRoot(env('linux', { XDG_CACHE_HOME: '/x' }))).toBe('/x/muninn');
    expect(dataRoot(env('linux'))).toBe('/home/a/.local/share/muninn');
    expect(appCacheDir(env('linux'))).toBe('/home/a/.cache/muninn/app');
    expect(shadersDir(env('linux'))).toBe('/home/a/.local/share/muninn/shaders');
  });

  it('uses %LOCALAPPDATA% and %APPDATA% on Windows', () => {
    expect(cacheRoot(env('win32', { LOCALAPPDATA: 'C:\\L' }))).toBe('C:\\L\\Muninn');
    expect(dataRoot(env('win32', { APPDATA: 'C:\\R' }))).toBe('C:\\R\\Muninn');
    expect(cacheRoot(env('win32'))).toBe('C:\\Users\\a\\AppData\\Local\\Muninn');
  });

  it('uses ~/Library on macOS', () => {
    expect(cacheRoot(env('darwin'))).toBe('/home/a/Library/Caches/Muninn');
    expect(dataRoot(env('darwin'))).toBe('/home/a/Library/Application Support/Muninn');
  });

  it('lets MUNINN_* variables win', () => {
    expect(appCacheDir(env('win32', { MUNINN_APP_CACHE: 'D:\\c' }))).toBe('D:\\c');
    expect(shadersDir(env('darwin', { MUNINN_SHADERS: '/s' }))).toBe('/s');
  });
});

describe('bundled binaries and server', () => {
  it('names the bin folder like electron-builder does', () => {
    expect(bundledBinDir('/res', 'linux', 'x64')).toBe('/res/bin/linux-x64');
    expect(bundledBinDir('C:\\res', 'win32', 'x64')).toBe('C:\\res\\bin\\win-x64');
    expect(bundledBinDir('/res', 'darwin', 'arm64')).toBe('/res/bin/mac-arm64');
  });

  it('adds .exe to the server on Windows only', () => {
    expect(serverExecutable('C:\\res', 'win32')).toBe('C:\\res\\server\\muninn-server.exe');
    expect(serverExecutable('/res', 'linux')).toBe('/res/server/muninn-server');
  });
});

describe('muninn-file URLs', () => {
  it('turns a Windows path into a URL path and back', () => {
    const url = new URL(fileUrl('C:\\Users\\a\\cache\\x y.jpg'));
    expect(url.host).toBe('local');
    expect(url.pathname).toBe('/C:/Users/a/cache/x%20y.jpg');
    expect(pathFromUrlPathname(decodeURIComponent(url.pathname), 'win32')).toBe('C:/Users/a/cache/x y.jpg');
  });

  it('leaves POSIX paths alone', () => {
    expect(fileUrl('/home/a/c.jpg')).toBe('muninn-file://local/home/a/c.jpg');
    expect(pathFromUrlPathname('/home/a/c.jpg', 'linux')).toBe('/home/a/c.jpg');
    expect(path.posix.isAbsolute(pathFromUrlPathname('/home/a/c.jpg', 'darwin'))).toBe(true);
  });
});

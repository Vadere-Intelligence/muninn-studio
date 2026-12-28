import { describe, expect, it } from 'vitest';
import { defaultToolsRoot, inputOptions, locateTool, resolveTool, toolEnvName, type ToolEnv } from '../src/host/toolPath.js';

const env = (platform: NodeJS.Platform, vars: Record<string, string>, files: string[], home = platform === 'win32' ? 'C:\\Users\\ana' : '/home/ana'): ToolEnv => ({
  platform,
  env: vars,
  home,
  isFile: (f) => files.includes(f),
});

describe('the exporter finds ffmpeg like the server does (ToolLocator)', () => {
  it('names the override variable like the server', () => {
    expect(toolEnvName('ffmpeg')).toBe('MUNINN_FFMPEG');
    expect(toolEnvName('whisper-cli')).toBe('MUNINN_WHISPER_CLI');
  });

  it('prefers MUNINN_FFMPEG, then the bundled folder, then the tools folder, then PATH', () => {
    const vars = { MUNINN_FFMPEG: '/opt/ff/ffmpeg', MUNINN_BIN: '/app/resources/bin/linux-x64', MUNINN_TOOLS: '/tools', PATH: '/usr/bin:/bin' };
    const all = ['/opt/ff/ffmpeg', '/app/resources/bin/linux-x64/ffmpeg', '/tools/bin/ffmpeg', '/usr/bin/ffmpeg'];
    expect(locateTool('ffmpeg', env('linux', vars, all))).toBe('/opt/ff/ffmpeg');
    expect(locateTool('ffmpeg', env('linux', vars, all.slice(1)))).toBe('/app/resources/bin/linux-x64/ffmpeg');
    expect(locateTool('ffmpeg', env('linux', vars, all.slice(2)))).toBe('/tools/bin/ffmpeg');
    expect(locateTool('ffmpeg', env('linux', vars, all.slice(3)))).toBe('/usr/bin/ffmpeg');
    expect(locateTool('ffmpeg', env('linux', vars, []))).toBeNull();
  });

  it('ignores an override that points at nothing', () => {
    const vars = { MUNINN_FFMPEG: '/missing/ffmpeg', PATH: '/usr/bin' };
    expect(locateTool('ffmpeg', env('linux', vars, ['/usr/bin/ffmpeg']))).toBe('/usr/bin/ffmpeg');
  });

  it('adds .exe and splits PATH on ; on Windows (the installer folder)', () => {
    const bin = 'C:\\Program Files\\Muninn\\resources\\bin\\win-x64';
    expect(locateTool('ffprobe', env('win32', { MUNINN_BIN: bin, MUNINN_TOOLS: 'C:\\none' }, [`${bin}\\ffprobe.exe`]))).toBe(`${bin}\\ffprobe.exe`);
    expect(locateTool('ffmpeg', env('win32', { MUNINN_TOOLS: 'C:\\none', PATH: 'C:\\Windows;C:\\ff\\bin' }, ['C:\\ff\\bin\\ffmpeg.exe']))).toBe('C:\\ff\\bin\\ffmpeg.exe');
  });

  it('finds the macOS bundle copy although a Finder-launched app has no Homebrew on PATH', () => {
    const bin = '/Applications/Muninn.app/Contents/Resources/bin/mac-arm64';
    expect(locateTool('ffmpeg', env('darwin', { MUNINN_BIN: bin, PATH: '/usr/bin:/bin' }, [`${bin}/ffmpeg`]))).toBe(`${bin}/ffmpeg`);
  });

  it('falls back to the tools folder of the app data', () => {
    expect(locateTool('ffmpeg', env('linux', { PATH: '' }, ['/home/ana/.local/share/muninn/tools/ffmpeg']))).toBe('/home/ana/.local/share/muninn/tools/ffmpeg');
    expect(locateTool('ffmpeg', env('linux', { PATH: '', XDG_DATA_HOME: '/data' }, ['/data/muninn/tools/bin/ffmpeg']))).toBe('/data/muninn/tools/bin/ffmpeg');
    expect(defaultToolsRoot(env('win32', { LOCALAPPDATA: 'C:\\L' }, []))).toBe('C:\\L\\Muninn\\tools');
    expect(defaultToolsRoot(env('darwin', {}, [], '/Users/ana'))).toBe('/Users/ana/Library/Application Support/Muninn/tools');
  });

  it('does not use the developer layout any more', () => {
    expect(locateTool('ffmpeg', env('linux', { PATH: '' }, ['/home/ana/projects/photostory-tools/ffmpeg']))).toBeNull();
  });

  it('keeps a path and returns the bare name when nothing is found', () => {
    expect(resolveTool('/usr/local/bin/ffmpeg')).toBe('/usr/local/bin/ffmpeg');
    expect(resolveTool('muninn-tool-that-does-not-exist')).toBe('muninn-tool-that-does-not-exist');
  });
});

describe('the limits of the agent server', () => {
  it('go before each input, and there are none in the app', () => {
    expect(inputOptions('a.mp4', { MUNINN_INPUT_OPTIONS: '-protocol_whitelist file,pipe' })).toEqual(['-protocol_whitelist', 'file,pipe']);
    expect(inputOptions('a.mp4', {})).toEqual([]);
    const limits = { MUNINN_INPUT_OPTIONS: '-format_whitelist mov,image2,image2pipe' };
    expect(inputOptions('50%.tif', limits)).toEqual(['-format_whitelist', 'mov,image2,image2pipe']);
    expect(inputOptions('x%03d.tif', limits)).toEqual(['-format_whitelist', 'mov,image2pipe']);
  });
});

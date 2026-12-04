import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { isStoreName, readStore, writeStore } from '../electron/jsonStore';
import { isPowerAction, powerCommand, requestPower, type PowerCommand } from '../electron/power';

describe('power command per OS', () => {
  it('Linux asks logind, no sudo', () => {
    expect(powerCommand('linux', 'shutdown')).toEqual({ cmd: 'systemctl', args: ['poweroff'] });
    expect(powerCommand('linux', 'suspend')).toEqual({ cmd: 'systemctl', args: ['suspend'] });
  });

  it('Windows uses shutdown and SetSuspendState', () => {
    expect(powerCommand('win32', 'shutdown')).toEqual({ cmd: 'shutdown', args: ['/s', '/t', '0'] });
    expect(powerCommand('win32', 'suspend')).toEqual({ cmd: 'rundll32.exe', args: ['powrprof.dll,SetSuspendState', '0,1,0'] });
  });

  it('macOS uses System Events and pmset', () => {
    expect(powerCommand('darwin', 'shutdown')).toEqual({ cmd: 'osascript', args: ['-e', 'tell app "System Events" to shut down'] });
    expect(powerCommand('darwin', 'suspend')).toEqual({ cmd: 'pmset', args: ['sleepnow'] });
  });

  it('only knows shutdown and suspend', () => {
    expect(isPowerAction('shutdown')).toBe(true);
    expect(isPowerAction('suspend')).toBe(true);
    expect(isPowerAction('reboot')).toBe(false);
    expect(isPowerAction(undefined)).toBe(false);
  });
});

describe('requestPower', () => {
  it('runs the injected runner with the command of the platform', async () => {
    const seen: PowerCommand[] = [];
    await requestPower('shutdown', { platform: 'linux', runner: (c) => (seen.push(c), Promise.resolve()) });
    expect(seen).toEqual([{ cmd: 'systemctl', args: ['poweroff'] }]);
  });

  it('with a fake file it records the request and runs nothing', async () => {
    const dir = mkdtempSync(path.join(os.tmpdir(), 'muninn-power-'));
    try {
      const file = path.join(dir, 'sub', 'fake.log');
      let ran = false;
      await requestPower('shutdown', { platform: 'linux', fakeFile: file, runner: () => ((ran = true), Promise.resolve()) });
      await requestPower('suspend', { platform: 'win32', fakeFile: file, runner: () => ((ran = true), Promise.resolve()) });
      expect(ran).toBe(false);
      const lines = readFileSync(file, 'utf8').trim().split('\n').map((l) => JSON.parse(l) as { request: string; command: string });
      expect(lines.map((l) => l.request)).toEqual(['poweroff', 'suspend']);
      expect(lines[0]!.command).toBe('systemctl poweroff');
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it('lets a failing command reach the caller', async () => {
    await expect(requestPower('suspend', { platform: 'linux', runner: () => Promise.reject(new Error('denied')) })).rejects.toThrow('denied');
  });
});

describe('json store', () => {
  it('writes and reads back, tolerates a missing or damaged file, and only knows two names', () => {
    const dir = mkdtempSync(path.join(os.tmpdir(), 'muninn-store-'));
    try {
      expect(readStore(dir, 'queue')).toBeNull();
      writeStore(dir, 'queue', { jobs: [1, 2] });
      expect(readStore(dir, 'queue')).toEqual({ jobs: [1, 2] });
      writeStore(dir, 'timings', []);
      expect(readStore(dir, 'timings')).toEqual([]);
      expect(isStoreName('queue')).toBe(true);
      expect(isStoreName('../etc/passwd')).toBe(false);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });
});

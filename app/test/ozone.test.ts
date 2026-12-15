import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { decideOzone, startCommand, switchValue, waylandSocket, withFeature, withPlatform, type OzoneDecision } from '../electron/ozone';

const SOCKET = '/run/user/1000/wayland-1';
const session = { XDG_RUNTIME_DIR: '/run/user/1000', WAYLAND_DISPLAY: 'wayland-1', DISPLAY: ':0' };
const decide = (env: Record<string, string | undefined>, args: string[] = [], platform: NodeJS.Platform = 'linux'): OzoneDecision =>
  decideOzone({ platform, argv: ['/opt/muninn', ...args], env, isSocket: (f) => f === SOCKET || f === '/run/user/1000/wayland-0' });

describe('Wayland or X11', () => {
  it('starts again in Wayland when the compositor is there but XDG_SESSION_TYPE does not say so (Electron alone takes XWayland)', () => {
    for (const type of [undefined, 'tty', 'x11']) {
      expect(decide({ ...session, XDG_SESSION_TYPE: type })).toMatchObject({ restartWith: 'wayland' });
    }
  });

  it('goes on, watching the start, when Electron already takes Wayland', () => {
    expect(decide({ ...session, XDG_SESSION_TYPE: 'wayland' })).toEqual({ restartWith: null, guard: true, reason: 'as-wanted' });
  });

  it('uses X11 when the Wayland socket is not there, where Electron would crash', () => {
    expect(decide({ ...session, WAYLAND_DISPLAY: 'gone', XDG_SESSION_TYPE: 'wayland' }).restartWith).toBe('x11');
    expect(decide({ ...session, WAYLAND_DISPLAY: 'gone', MUNINN_OZONE: 'wayland' }).restartWith).toBeNull();
    expect(decide({ ...session, WAYLAND_DISPLAY: undefined })).toEqual({ restartWith: null, guard: false, reason: 'as-wanted' });
  });

  it('never starts again twice, and watches only the Wayland start', () => {
    expect(decide({ ...session, MUNINN_OZONE_STAGE: 'wayland' })).toEqual({ restartWith: null, guard: true, reason: 'already-restarted' });
    for (const stage of ['x11', 'fallback']) {
      expect(decide({ ...session, XDG_SESSION_TYPE: 'wayland', MUNINN_OZONE_STAGE: stage })).toEqual({ restartWith: null, guard: false, reason: 'already-restarted' });
    }
  });

  it('obeys the command line, then MUNINN_OZONE', () => {
    expect(decide(session, ['--ozone-platform=x11'])).toEqual({ restartWith: null, guard: false, reason: 'command-line' });
    expect(decide({ ...session, MUNINN_OZONE: 'x11' }).restartWith).toBeNull();
    expect(decide({ ...session, MUNINN_OZONE: 'x11', XDG_SESSION_TYPE: 'wayland' }).restartWith).toBe('x11');
    expect(decide({ ...session, MUNINN_OZONE: 'nonsense' }).restartWith).toBe('wayland');
    expect(decide({ ...session, MUNINN_OZONE: 'wayland' }, ['--ozone-platform-hint=x11']).restartWith).toBeNull();
    expect(decide({ ...session, MUNINN_OZONE: 'x11' }, ['--ozone-platform-hint=auto']).restartWith).toBe('wayland');
  });

  it('leaves alone tests and debuggers, other systems and a machine without display', () => {
    expect(decide(session, ['--inspect=0', '--remote-debugging-port=0']).reason).toBe('automation');
    expect(decide(session, [], 'darwin').reason).toBe('not-linux');
    expect(decide({}).reason).toBe('no-display');
  });

  it('has no X11 to go back to without DISPLAY', () => {
    expect(decide({ ...session, DISPLAY: undefined, MUNINN_OZONE: 'x11' })).toMatchObject({ restartWith: 'wayland' });
    expect(decide({ ...session, DISPLAY: undefined, XDG_SESSION_TYPE: 'wayland' }).guard).toBe(false);
  });

  it('finds the socket as libwayland does', () => {
    const any = (): boolean => true;
    expect(waylandSocket(session, any)).toBe(SOCKET);
    expect(waylandSocket({ WAYLAND_DISPLAY: '/tmp/w' }, any)).toBe('/tmp/w');
    expect(waylandSocket({ XDG_SESSION_TYPE: 'wayland', XDG_RUNTIME_DIR: '/run/user/1000' }, any)).toBe('/run/user/1000/wayland-0');
    expect(waylandSocket({ WAYLAND_DISPLAY: 'wayland-1' }, any)).toBeNull();
    expect(waylandSocket({ XDG_RUNTIME_DIR: '/run/user/1000' }, any)).toBeNull();
  });

  it('reads and replaces switches without touching the files of the command line', () => {
    expect(switchValue(['m', '--a=1', '--a=2'], 'a')).toBe('2');
    expect(switchValue(['m', '--', '--a=1'], 'a')).toBeNull();
    expect(withPlatform(['--no-sandbox', '--ozone-platform=wayland', 'Mi viaje.muninn'], 'x11')).toEqual(['--ozone-platform=x11', '--no-sandbox', 'Mi viaje.muninn']);
  });

  it('adds the window decorations to the features of the person, unless they decided about them', () => {
    expect(withFeature('', '', 'W')).toBe('W');
    expect(withFeature('A,B', '', 'W')).toBe('A,B,W');
    expect(withFeature('W:x/1', '', 'W')).toBeNull();
    expect(withFeature('', 'W', 'W')).toBeNull();
  });

  it('opens the AppImage again, not its mounted files, and only when it is ours', () => {
    const env = { APPIMAGE: '/home/p/Muninn.AppImage', APPDIR: '/tmp/.mount_Mun1' };
    expect(startCommand(env, '/tmp/.mount_Mun1/muninn')).toBe('/home/p/Muninn.AppImage');
    expect(startCommand(env, '/opt/electron/electron')).toBe('/opt/electron/electron');
    expect(startCommand({}, '/opt/muninn')).toBe('/opt/muninn');
  });

  it('is decided before the app loads, and never for the exporter', () => {
    // a checkout on Windows has CRLF line ends
    const entry = readFileSync(path.join(__dirname, '..', 'electron', 'entry.ts'), 'utf8').replaceAll('\r\n', '\n');
    expect(entry).toMatch(/require\(exporter\);\n\} else \{\n {2}startOnRightPlatform\(\);\n {2}require\(/);
    expect(readFileSync(path.join(__dirname, '..', 'electron', 'main.ts'), 'utf8')).not.toContain("appendSwitch('ozone-platform");
  });
});

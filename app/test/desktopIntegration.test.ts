// The AppImage launcher (.desktop + icon under ~/.local/share): its content, where it goes and when Muninn writes it.
import { describe, expect, it } from 'vitest';
import { desktopEntry, desktopPaths, ICON_SIZES, iconFile, installedState, projectMimeXml, execArg, launcherState, refreshCommands, launcherTarget, removeLauncher, runningAppImage, settingsAction, startAction, writeLauncher, type LauncherFs, type LauncherIcon } from '../electron/desktopIntegration';

const APP = '/home/pedro/Applications/Muninn-1.1.0-x86_64.AppImage';
const ICONS: LauncherIcon[] = ICON_SIZES.map((size) => ({ size, png: new Uint8Array([size % 256, 2, 3]) }));

function memFs(files: Record<string, string | Uint8Array> = {}): LauncherFs & { files: Record<string, string | Uint8Array> } {
  return {
    files,
    readText: (f) => (typeof files[f] === 'string' ? (files[f] as string) : null),
    readBytes: (f) => (files[f] instanceof Uint8Array ? (files[f] as Uint8Array) : null),
    write: (f, d) => {
      files[f] = d;
    },
    remove: (f) => {
      delete files[f];
    },
  };
}

describe('desktopPaths', () => {
  it('puts the launcher and the icon under ~/.local/share by default', () => {
    expect(desktopPaths({}, '/home/pedro')).toEqual({
      desktopFile: '/home/pedro/.local/share/applications/muninn.desktop',
      iconTheme: '/home/pedro/.local/share/icons/hicolor',
      mimeFile: '/home/pedro/.local/share/mime/packages/muninn.xml',
      mimeDir: '/home/pedro/.local/share/mime',
    });
  });

  it('puts each size of the icon in its folder of the hicolor theme', () => {
    const paths = desktopPaths({}, '/home/pedro');
    expect(iconFile(paths, 48)).toBe('/home/pedro/.local/share/icons/hicolor/48x48/apps/muninn.png');
    // where 1.1.0 left the old «M»: this one has to be overwritten
    expect(ICON_SIZES.map((s) => iconFile(paths, s))).toContain('/home/pedro/.local/share/icons/hicolor/512x512/apps/muninn.png');
  });

  it('respects XDG_DATA_HOME, and ignores a relative one as the spec says', () => {
    expect(desktopPaths({ XDG_DATA_HOME: '/data/me' }, '/home/pedro').desktopFile).toBe('/data/me/applications/muninn.desktop');
    expect(desktopPaths({ XDG_DATA_HOME: 'rel' }, '/home/pedro').desktopFile).toBe('/home/pedro/.local/share/applications/muninn.desktop');
  });
});

describe('desktopEntry', () => {
  it('opens the AppImage with the icon and window class of the app', () => {
    const e = desktopEntry(APP);
    expect(e.startsWith('[Desktop Entry]\n')).toBe(true);
    // %F: local paths, never file:// URLs (R1-2)
    expect(e).toContain(`Exec="${APP}" %F`);
    expect(e).toContain('Keywords[es]=fotos;');
    expect(e).toMatch(/\nKeywords=.*munnin;/);
    expect(e).toContain('Icon=muninn\n');
    expect(e).toContain('StartupWMClass=muninn\n');
    expect(e).toContain('Categories=AudioVideo;\n');
    expect(e).toContain('Comment[es]=Fotos, vídeos y música hechos película');
    expect(e).toContain('Type=Application\n');
    // a double click on a .muninn opens it in Muninn
    expect(e).toContain('MimeType=application/x-muninn-project;\n');
  });

  it('quotes paths with spaces and the reserved characters', () => {
    expect(execArg('/home/a b/M.AppImage')).toBe('"/home/a b/M.AppImage"');
    // `$` is escaped inside the quotes (\$) and the backslash doubled for the string value (\\$).
    expect(execArg('/home/$x/M')).toBe('"/home/\\\\$x/M"');
    expect(execArg('/a"b')).toBe('"/a\\\\"b"');
    // a lone % starts a field code: it is doubled
    expect(execArg('/home/p/Muninn%20(1).AppImage')).toBe('"/home/p/Muninn%%20(1).AppImage"');
    expect(desktopEntry('/home/p/Muninn%20(1).AppImage')).toContain('Exec="/home/p/Muninn%%20(1).AppImage" %F');
  });

  it('the switch of Settings never writes over nor removes a launcher Muninn did not write', () => {
    expect(settingsAction(true, 'foreign')).toBe('nothing');
    expect(settingsAction(false, 'foreign')).toBe('nothing');
    expect(settingsAction(true, 'missing')).toBe('write');
    expect(settingsAction(true, 'moved')).toBe('write');
    expect(settingsAction(false, 'current')).toBe('remove');
  });

  it('refuses a path with a line break (it would add a line to the launcher)', () => {
    expect(() => execArg('/home/p/a\nX-Evil=1/M.AppImage')).toThrow();
    expect(launcherState('[Desktop Entry]\nX-Muninn-AppImage=/a\nb\n', '/a\nb')).toBe('moved');
  });

  it('records the AppImage it opens, even with odd characters', () => {
    for (const p of [APP, '/home/a b/$weird\\name.AppImage']) {
      expect(launcherTarget(desktopEntry(p))).toBe(p);
    }
    expect(launcherTarget('[Desktop Entry]\nName=Other\n')).toBeNull();
  });
});

describe('launcherState and startAction', () => {
  it('tells our launcher (current or moved) from a missing or foreign one', () => {
    expect(launcherState(null, APP)).toBe('missing');
    expect(launcherState('', APP)).toBe('missing');
    expect(launcherState(desktopEntry(APP), APP)).toBe('current');
    expect(launcherState(desktopEntry('/tmp/old.AppImage'), APP)).toBe('moved');
    expect(launcherState('[Desktop Entry]\nExec=/usr/bin/muninn\n', APP)).toBe('foreign');
  });

  it('asks once, then follows the answer; a moved AppImage is updated without asking', () => {
    expect(startAction(undefined, 'missing')).toBe('ask');
    expect(startAction('yes', 'missing')).toBe('write');
    expect(startAction('yes', 'moved')).toBe('write');
    expect(startAction('yes', 'current')).toBe('nothing');
    expect(startAction(undefined, 'moved')).toBe('write');
    expect(startAction(undefined, 'current')).toBe('nothing');
    expect(startAction('no', 'missing')).toBe('nothing');
    expect(startAction('no', 'moved')).toBe('nothing');
  });

  it('never touches a launcher it did not write', () => {
    expect(startAction(undefined, 'foreign')).toBe('nothing');
    expect(startAction('yes', 'foreign')).toBe('nothing');
  });
});

describe('writeLauncher and removeLauncher', () => {
  const paths = desktopPaths({}, '/home/pedro');

  it('writes every file, the launcher last, and removes them again', () => {
    const fs = memFs();
    writeLauncher(fs, paths, APP, ICONS);
    expect(Object.keys(fs.files).at(-1)).toBe(paths.desktopFile);
    expect(fs.files[paths.desktopFile]).toBe(desktopEntry(APP));
    for (const { size, png } of ICONS) {
      expect(fs.files[iconFile(paths, size)]).toEqual(png);
    }
    expect(fs.files[paths.mimeFile]).toBe(projectMimeXml());
    expect(projectMimeXml()).toContain('<glob pattern="*.muninn"/>');
    expect(projectMimeXml()).toContain('<sub-class-of type="application/zip"/>');
    expect(removeLauncher(fs, paths)).toBe(true);
    expect(Object.keys(fs.files)).toHaveLength(0);
  });

  it('leaves someone else’s launcher alone', () => {
    const fs = memFs({ [paths.desktopFile]: '[Desktop Entry]\nName=Mine\n' });
    expect(removeLauncher(fs, paths)).toBe(false);
    expect(fs.files[paths.desktopFile]).toBeDefined();
  });
});

describe('the icon of an earlier version', () => {
  const paths = desktopPaths({}, '/home/pedro');
  const old = new Uint8Array([77]);
  /** What 1.1.0 left: the launcher and only the 512 px icon, the «M». */
  const installedBy110 = (): ReturnType<typeof memFs> => memFs({ [paths.desktopFile]: desktopEntry(APP), [iconFile(paths, 512)]: old });

  it('is replaced on start when the new AppImage has another name', () => {
    const fs = installedBy110();
    const next = APP.replace('1.1.0', '1.1.1');
    expect(startAction('yes', installedState(fs, paths, next, ICONS))).toBe('write');
    writeLauncher(fs, paths, next, ICONS);
    expect(fs.files[iconFile(paths, 512)]).toEqual(ICONS.at(-1)?.png);
    expect(installedState(fs, paths, next, ICONS)).toBe('current');
  });

  it('is replaced on start when the new AppImage took the place of the old one', () => {
    const fs = installedBy110();
    expect(launcherState(fs.readText(paths.desktopFile), APP)).toBe('current');
    expect(startAction('yes', installedState(fs, paths, APP, ICONS))).toBe('write');
    writeLauncher(fs, paths, APP, ICONS);
    expect(startAction('yes', installedState(fs, paths, APP, ICONS))).toBe('nothing');
    // one size gone is enough to write them again
    fs.remove(iconFile(paths, 16));
    expect(installedState(fs, paths, APP, ICONS)).toBe('moved');
  });

  it('stays when the launcher is not ours or the answer was no', () => {
    const foreign = memFs({ [paths.desktopFile]: '[Desktop Entry]\nName=Mine\n', [iconFile(paths, 512)]: old });
    expect(startAction('yes', installedState(foreign, paths, APP, ICONS))).toBe('nothing');
    expect(startAction('no', installedState(installedBy110(), paths, APP, ICONS))).toBe('nothing');
    expect(installedState(memFs(), paths, APP, ICONS)).toBe('missing');
  });

  it('refreshes the icon cache only where there is one', () => {
    const tools = (cache: boolean): string[] => refreshCommands(paths, cache).map(([tool]) => tool);
    expect(tools(false)).toEqual(['update-mime-database', 'update-desktop-database']);
    expect(refreshCommands(paths, true).at(-1)).toEqual(['gtk-update-icon-cache', ['-q', '-t', '-f', paths.iconTheme]]);
  });
});

describe('runningAppImage', () => {
  it('is the APPIMAGE path on Linux only', () => {
    expect(runningAppImage('linux', { APPIMAGE: APP })).toBe(APP);
    expect(runningAppImage('linux', {})).toBeNull();
    expect(runningAppImage('linux', { APPIMAGE: 'rel.AppImage' })).toBeNull();
    expect(runningAppImage('win32', { APPIMAGE: APP })).toBeNull();
  });
});

import { describe, expect, it } from 'vitest';
import { baseName, clock, plural, songTitle, timeAgo } from '../src/lib/format';
import { spread } from '../src/lib/media';
import { errorMessage, fileUrl, isCancelled } from '../src/lib/rpc';
import { packRpcError } from '../shared/rpcError';

describe('format', () => {
  it('says how long ago in plain Spanish', () => {
    const now = new Date(2026, 11, 2, 12, 0).getTime();
    const ago = (ms: number): string => timeAgo(now - ms, now);
    expect(ago(30_000)).toBe('hace un momento');
    expect(ago(5 * 60_000)).toBe('hace 5 minutos');
    expect(ago(3 * 3_600_000)).toBe('hace 3 horas');
    expect(ago(26 * 3_600_000)).toBe('ayer');
    expect(ago(2 * 86_400_000)).toBe('hace 2 días');
    expect(ago(15 * 86_400_000)).toBe('hace 2 semanas');
    expect(ago(60 * 86_400_000)).toMatch(/^\d{2}\/\d{2}\/2026$/);
  });

  it('formats clock times', () => {
    expect(clock(0)).toBe('0:00');
    expect(clock(65.9)).toBe('1:05');
    expect(clock(3725)).toBe('1:02:05');
  });
  it('builds readable names', () => {
    expect(baseName('/a/b/c.mp3')).toBe('c.mp3');
    expect(songTitle('/music/Mi_viaje - 2.mp3')).toBe('Mi viaje - 2');
    // Windows paths (review #5): the name, not the whole path.
    expect(baseName('C:\\Users\\Ana\\Music\\song one.mp3')).toBe('song one.mp3');
    expect(songTitle('C:\\Users\\Ana\\Music\\Mi_viaje.mp3')).toBe('Mi viaje');
    expect(plural(1, 'foto', 'fotos')).toBe('1 foto');
    expect(plural(3, 'foto', 'fotos')).toBe('3 fotos');
  });
});

describe('media helpers', () => {
  it('spreads picks over the whole list', () => {
    const items = Array.from({ length: 100 }, (_, i) => i);
    const picks = spread(items, 4);
    expect(picks).toEqual([0, 25, 50, 75]);
    expect(spread([1, 2], 5)).toEqual([1, 2]);
  });
});

describe('rpc helpers', () => {
  it('encodes cache paths for the file protocol', () => {
    expect(fileUrl('/home/u/.cache/muninn/app/a b#1.jpg')).toBe('muninn-file://local/home/u/.cache/muninn/app/a%20b%231.jpg');
  });
  it('recognises cancellation by its code and strips the IPC wrapper', () => {
    const packed = packRpcError({ message: 'Cancelado.', code: -32800, data: { code: 'cancelled' } });
    expect(isCancelled(new Error(`Error invoking remote method 'rpc:call': Error: ${packed}`))).toBe(true);
    // the words alone never count (RB-31)
    expect(isCancelled(new Error("Error invoking remote method 'rpc:call': Error: Cancelled."))).toBe(false);
    expect(isCancelled(new Error('boom'))).toBe(false);
    expect(errorMessage(new Error("Error invoking remote method 'rpc:call': Error: The folder does not exist"))).toBe('The folder does not exist');
  });
});

describe('shortcut texts name the key of the keyboard (review #17)', () => {
  it('says ⌘ on macOS and Ctrl elsewhere, in both languages', async () => {
    const { modKey, setLocale, t } = await import('../src/lib/i18n');
    expect(modKey(true)).toBe('⌘');
    expect(modKey(false)).toBe('Ctrl');
    setLocale('en');
    expect(t('editor.shortcuts.undoKeys')).toBe(`${modKey()} + Z`);
    expect(t('editor.toast.nothingCopiedHint')).toContain(`${modKey()}+C`);
    setLocale('es');
    expect(t('editor.shortcuts.redoKeys')).toBe(`${modKey()} + Mayús + Z`);
    expect(t('timeline.zoomHint')).not.toContain('{mod}');
  });
});

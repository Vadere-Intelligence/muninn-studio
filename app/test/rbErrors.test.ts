import { describe, expect, it } from 'vitest';
import { safeFileName, MAX_NAME_BYTES } from '../shared/fileName';
import { packRpcError, unpackRpcError } from '../shared/rpcError';
import { errorCode, errorDetails, errorLogFile, friendlyError } from '../src/lib/errors';
import { errorMessage, isCancelled, MuninnError, toMuninnError } from '../src/lib/rpc';

const ipc = (packed: string): Error => new Error(`Error invoking remote method 'rpc:call': Error: ${packed}`);

describe('server errors across IPC', () => {
  it('keeps the code, the Spanish message and the data', () => {
    const packed = packRpcError({ message: 'Faltan 3 archivos de la película (por ejemplo «a.jpg»).', code: -32000, data: { code: 'missing-files', files: ['/a.jpg', '/b.jpg', '/c.mp3'], detail: '3 files not found', logFile: '/c/logs/server.log' } });
    expect(unpackRpcError(packed)?.data?.files).toHaveLength(3);
    const e = toMuninnError(ipc(packed));
    expect(e).toBeInstanceOf(MuninnError);
    expect((e as MuninnError).errorCode).toBe('missing-files');
    expect(errorMessage(ipc(packed))).toBe('Faltan 3 archivos de la película (por ejemplo «a.jpg»).');
    expect(friendlyError(ipc(packed))).toBe('Faltan 3 archivos de la película (por ejemplo «a.jpg»).');
    expect(errorCode(ipc(packed))).toBe('missing-files');
    expect(errorDetails(ipc(packed))).toContain('3 files not found');
    expect(errorLogFile(ipc(packed))).toBe('/c/logs/server.log');
    expect(isCancelled(ipc(packed))).toBe(false);
  });

  it('translates an old English message that has no catalogue code', () => {
    const packed = packRpcError({ message: "Unknown codec 'x': use h264 or hevc.", code: -32602, data: { code: 'invalid-params' } });
    expect(friendlyError(ipc(packed))).toMatch(/^Algo ha fallado/);
  });

  it('never shows an ffmpeg command or a .NET text to people', () => {
    expect(friendlyError(new Error('ffmpeg failed with exit code 1: ffmpeg -v error -i /a.mp4'))).not.toMatch(/ffmpeg -v/);
    expect(friendlyError(new Error('Object reference not set to an instance of an object.'))).toMatch(/^Algo ha fallado/);
  });
});

describe('proposed file names', () => {
  it('cleans separators, dots and reserved names', () => {
    expect(safeFileName('../../etc/passwd')).toBe('etc passwd');
    expect(safeFileName('Viaje: Roma/Nápoles?')).toBe('Viaje Roma Nápoles');
    expect(safeFileName('CON')).toBe('CON_');
    expect(safeFileName('   ')).toBe('Muninn');
    expect(safeFileName('   ', 'My film')).toBe('My film');
  });

  it('shortens long titles without cutting a letter or an emoji', () => {
    const name = safeFileName('Año Nuevo en Ñuñoa 😀 '.repeat(30));
    expect(new TextEncoder().encode(name).length).toBeLessThanOrEqual(MAX_NAME_BYTES);
    expect(name).not.toContain('�');
    expect(name.startsWith('Año Nuevo en Ñuñoa')).toBe(true);
  });
});

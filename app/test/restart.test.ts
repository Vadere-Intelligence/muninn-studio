import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { restartApp } from '../electron/restart';

const source = (file: string): string => readFileSync(path.join(__dirname, '..', file), 'utf8');

describe('starting Muninn again', () => {
  it('cleans up like a quit, then relaunches and leaves, even when a cleanup fails', () => {
    const calls: string[] = [];
    restartApp({
      cleanups: [
        () => calls.push('cancel downloads'),
        () => {
          throw new Error('engine already gone');
        },
        () => calls.push('stop engine'),
      ],
      relaunch: () => calls.push('relaunch'),
      exit: (code) => calls.push(`exit ${code}`),
    });
    expect(calls).toEqual(['cancel downloads', 'stop engine', 'relaunch', 'exit 0']);
  });

  it('is reachable from the page as window.muninn.restart, through app:restart', () => {
    expect(source('electron/preload.ts')).toContain("restart: () => ipcRenderer.invoke('app:restart')");
    const main = source('electron/main.ts');
    expect(main).toContain("ipcMain.handle('app:restart'");
    expect(main).toMatch(/restartApp\(\{ cleanups: \[\(\) => modelsManager\.cancel\(\), \(\) => rpc\?\.stop\(\)\]/);
  });

  it('opens the AppImage again, not the program mounted from it, which is gone when Muninn closes', () => {
    expect(source('electron/main.ts')).toContain('app.relaunch({ execPath: startCommand(process.env, process.execPath), args: process.argv.slice(1) })');
  });

  it('lets a page whose WebGL context was lost make a new one: 3D blocking is off before the app is ready', () => {
    const main = source('electron/main.ts');
    const call = main.indexOf('app.disableDomainBlockingFor3DAPIs();');
    expect(call).toBeGreaterThan(-1);
    // a top-level call, made while the module loads, well before whenReady
    expect(call).toBeLessThan(main.indexOf('void app.whenReady()'));
    expect(main.lastIndexOf('\n', call)).toBe(call - 1);
  });
});

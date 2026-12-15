import { describe, expect, it } from 'vitest';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { argumentPath, isProjectArgument, PendingOpen, projectFromArgs } from '../electron/openFiles';

describe('project files handed over by the system', () => {
  it('knows both kinds of project file', () => {
    expect(isProjectArgument('/home/p/Trip.muninn')).toBe(true);
    expect(isProjectArgument('C:\\films\\Trip.MUNINN')).toBe(true);
    expect(isProjectArgument('/home/p/Trip.muninn.json')).toBe(true);
    expect(isProjectArgument('/home/p/photo.jpg')).toBe(false);
    expect(isProjectArgument('/home/p/data.json')).toBe(false);
  });

  it('takes the project from the program arguments, skipping switches and missing files', () => {
    const exists = (f: string): boolean => f !== '/gone/Old.muninn';
    expect(projectFromArgs(['/opt/Muninn/muninn', '--no-sandbox', '/home/p/Trip.muninn'], exists)).toBe('/home/p/Trip.muninn');
    expect(projectFromArgs(['/opt/Muninn/muninn', '/gone/Old.muninn'], exists)).toBeNull();
    expect(projectFromArgs(['/opt/Muninn/muninn', '--x=/a.muninn'], exists)).toBeNull();
    expect(projectFromArgs(['/opt/Muninn/muninn'], exists)).toBeNull();
    // the program itself is never taken for a project
    expect(projectFromArgs(['/weird/path.muninn'], exists)).toBeNull();
  });

  it('takes file:// URLs as the desktop passes them (GNOME, Thunar, Nemo), spaces and accents included', () => {
    const file = path.resolve('/home/pedro/Mi viaje à Óbidos.muninn');
    const url = pathToFileURL(file).href;
    expect(url).toContain('Mi%20viaje');
    const exists = (f: string): boolean => f === file;
    expect(projectFromArgs(['/opt/Muninn/muninn', url], exists)).toBe(file);
    expect(projectFromArgs(['/opt/Muninn/muninn', '--no-sandbox', url.toUpperCase().replace('FILE:', 'file:')], () => false)).toBeNull();
    // other URLs and file URLs of other computers are not files here
    expect(argumentPath('https://example.com/a.muninn')).toBeNull();
    expect(argumentPath('file://otherhost/share/a.muninn')).toBe(process.platform === 'win32' ? '\\\\otherhost\\share\\a.muninn' : null);
  });

  it('resolves a relative path against the folder the second instance was started in', () => {
    const cwd = path.resolve('/home/pedro/films');
    const file = path.join(cwd, 'Trip.muninn');
    expect(projectFromArgs(['/opt/Muninn/muninn', 'Trip.muninn'], (f) => f === file, cwd)).toBe(file);
    expect(argumentPath('Trip.muninn')).toBe('Trip.muninn');
  });

  it('on the first start too, a relative path is taken from the folder Muninn was started in (R2-12)', () => {
    const file = path.join(process.cwd(), 'Viaje.muninn');
    expect(projectFromArgs(['/opt/Muninn/muninn', 'Viaje.muninn'], (f) => f === file)).toBe(file);
  });

  it('keeps a file asked for before the page listens, and hands later ones over at once', () => {
    const pending = new PendingOpen();
    pending.request('/a.muninn');
    pending.request('/b.muninn');
    const got: string[] = [];
    pending.attach((f) => got.push(f));
    expect(got).toEqual(['/b.muninn']);
    pending.request('/c.muninn');
    expect(got).toEqual(['/b.muninn', '/c.muninn']);
    pending.detach();
    pending.request('/d.muninn');
    expect(got).toHaveLength(2);
    expect(pending.take()).toBe('/d.muninn');
    expect(pending.take()).toBeNull();
  });
});

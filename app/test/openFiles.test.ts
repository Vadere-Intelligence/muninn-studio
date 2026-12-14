import { describe, expect, it } from 'vitest';
import { isProjectArgument, PendingOpen, projectFromArgs } from '../electron/openFiles';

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

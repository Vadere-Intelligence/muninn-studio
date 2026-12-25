import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { freePaths } from '../electron/freePaths';

describe('names for one video per section', () => {
  it('never writes over a file nor uses a name twice', () => {
    const there = new Set([path.join('/v', 'Boda.mp4'), path.join('/v', 'Boda (2).mp4')]);
    expect(freePaths('/v', ['Boda', 'Viaje', 'viaje'], 'mp4', (f) => there.has(f)).map((f) => path.basename(f))).toEqual(['Boda (3).mp4', 'Viaje.mp4', 'viaje (2).mp4']);
  });
});

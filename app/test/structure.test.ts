import { describe, expect, it } from 'vitest';
import { structureApplies, structureOn } from '@/lib/structure';
import type { Film } from '@/lib/types';

const film = (extra: Partial<Film> = {}, timing: Partial<Film['timing']> = {}): Film => ({ timing: { photoSeconds: 'auto', transitionSeconds: 'auto', snapToBeat: true, ...timing }, ...extra }) as unknown as Film;

describe('song structure setting', () => {
  it('is off for a film that never had it', () => {
    expect(structureOn(undefined)).toBe(false);
    expect(structureOn(film())).toBe(false);
  });

  it('reads the film field', () => {
    expect(structureOn(film({ followSongStructure: true }))).toBe(true);
    expect(structureOn(film({ followSongStructure: false }))).toBe(false);
  });

  it('only changes the automatic pace', () => {
    expect(structureApplies(film())).toBe(true);
    expect(structureApplies(film({}, { photoSeconds: 4 }))).toBe(false);
    expect(structureApplies(film({}, { fitToMusic: true }))).toBe(false);
    expect(structureApplies(undefined)).toBe(false);
  });
});

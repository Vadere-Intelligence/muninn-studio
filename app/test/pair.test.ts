import { describe, expect, it } from 'vitest';
import { friendlyWhy, mapClip, removeClips, setKenBurns } from '../src/lib/edit';
import { canJoinNext, canvasAllowsPairs, companionClip, companionId, hostIdOf, isCompanionId, pairsOn, sceneClips, withCompanion } from '../src/lib/pair';
import type { Clip, KenBurns, PairSpec, Project } from '../src/lib/types';

const kb = (x: number): KenBurns => ({ from: { x: 0, y: 0, w: 1, h: 1 }, to: { x, y: 0, w: 0.8, h: 0.8 }, easing: 'ease-in-out' });

const single = (id: string, width = 1200, height = 1800): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: width, sourceHeight: height, duration: 4, fit: 'cover', transition: { name: 'fade', duration: 0.5 } });

const spec = (id: string): PairSpec => ({ source: `/p/${id}.jpg`, sourceWidth: 1200, sourceHeight: 1800, kenBurns: kb(0.1), look: { exposure: 0.3 }, fit: 'cover', why: ['Shown beside the previous portrait photo (taken close in time, same chapter)'] });

const project = (clips: Clip[], width = 1920, height = 1080): Project => ({
  version: 1,
  name: 'x',
  seed: 1,
  style: 'soft',
  output: { width, height, fps: { num: 25, den: 1 } },
  films: [{ id: 'f', name: 'x', tracks: { visual: clips, audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }],
});

const diptych = (): Clip => ({ ...single('a'), kenBurns: kb(0.2), look: { exposure: -0.2 }, pair: spec('b') });

describe('the right photo of a diptych', () => {
  it('is named after its scene and told apart from it', () => {
    expect(companionId('c001')).toBe('c001#pair');
    expect(isCompanionId('c001#pair')).toBe(true);
    expect(isCompanionId('c001')).toBe(false);
    expect(hostIdOf('c001#pair')).toBe('c001');
    expect(hostIdOf('c001')).toBe('c001');
  });

  it('is a photo scene of its own with its picture, framing and look', () => {
    const second = companionClip(diptych())!;
    expect(second.id).toBe('a#pair');
    expect(second.kind).toBe('photo');
    expect(second.source).toBe('/p/b.jpg');
    expect(second.kenBurns).toEqual(kb(0.1));
    expect(second.look).toEqual({ exposure: 0.3 });
    expect(companionClip(single('x'))).toBeNull();
  });

  it('is listed right after its scene for the editors that list scenes', () => {
    const film = project([single('z'), diptych(), single('y')]).films[0]!;
    expect(sceneClips(film).map((c) => c.id)).toEqual(['z', 'a', 'a#pair', 'y']);
  });

  it('writes an edited companion back into the pair and leaves the scene alone', () => {
    const host = diptych();
    const edited = withCompanion(host, { ...companionClip(host)!, look: { exposure: 0.9 }, kenBurns: null });
    expect(edited.pair!.look).toEqual({ exposure: 0.9 });
    expect(edited.pair!.kenBurns).toBeNull();
    expect(edited.pair!.source).toBe('/p/b.jpg');
    expect(edited.look).toEqual({ exposure: -0.2 });
    expect(edited.kenBurns).toEqual(kb(0.2));
  });
});

describe('editing a half through mapClip', () => {
  it('changes the look of the right photo only', () => {
    const p = project([diptych()]);
    const next = mapClip(p, 'a#pair', (c) => ({ ...c, look: { exposure: 0.5 } }));
    const clip = next.films[0]!.tracks.visual[0]!;
    expect(clip.pair!.look).toEqual({ exposure: 0.5 });
    expect(clip.look).toEqual({ exposure: -0.2 });
  });

  it('changes the camera of the right photo only, and the scene keeps its own', () => {
    const p = project([diptych()]);
    const next = setKenBurns(p, 'a#pair', kb(0.4));
    const clip = next.films[0]!.tracks.visual[0]!;
    expect(clip.pair!.kenBurns).toEqual(kb(0.4));
    expect(clip.kenBurns).toEqual(kb(0.2));
  });

  it('changes the left photo through the scene itself', () => {
    const p = project([diptych()]);
    const next = mapClip(p, 'a', (c) => ({ ...c, look: { exposure: 1 } }));
    expect(next.films[0]!.tracks.visual[0]!.look).toEqual({ exposure: 1 });
    expect(next.films[0]!.tracks.visual[0]!.pair!.look).toEqual({ exposure: 0.3 });
  });

  it('does nothing for a companion of a scene that has none', () => {
    const p = project([single('a')]);
    expect(mapClip(p, 'a#pair', (c) => ({ ...c, look: { exposure: 1 } }))).toEqual(p);
  });
});

describe('removing a diptych', () => {
  it('leaves both photos out, so each can be brought back', () => {
    const p = project([single('z'), diptych()]);
    const next = removeClips(p, ['a']);
    expect(next.films[0]!.excluded.map((e) => e.source)).toEqual(['/p/a.jpg', '/p/b.jpg']);
  });
});

describe('joining', () => {
  it('needs two portrait photos in a row on a landscape canvas', () => {
    const p = project([single('a'), single('b'), single('c', 1920, 1080)]);
    expect(canJoinNext(p, 0)).toBe(true);
    expect(canJoinNext(p, 1)).toBe(false);
    expect(canJoinNext(p, 2)).toBe(false);
  });

  it('never on a vertical, square or 4:5 canvas', () => {
    const clips = [single('a'), single('b')];
    expect(canJoinNext(project(clips, 1080, 1920), 0)).toBe(false);
    expect(canJoinNext(project(clips, 1080, 1080), 0)).toBe(false);
    expect(canJoinNext(project(clips, 1080, 1350), 0)).toBe(false);
    expect(canvasAllowsPairs(project(clips, 2520, 1080))).toBe(true);
    expect(canvasAllowsPairs(project(clips, 1440, 1080))).toBe(true);
    expect(canvasAllowsPairs(project(clips, 1080, 1080))).toBe(false);
  });

  it('is not offered for a scene that already has two photos or a panorama', () => {
    const p = project([diptych(), single('b'), { ...single('c'), panorama: 'pan' }, single('d')]);
    expect(canJoinNext(p, 0)).toBe(false);
    expect(canJoinNext(p, 2)).toBe(false);
  });
});

describe('the film setting and the reasons', () => {
  it('reads an older project as off', () => {
    expect(pairsOn(project([single('a')]).films[0])).toBe(false);
    expect(pairsOn({ ...project([single('a')]).films[0]!, pairPortraits: true })).toBe(true);
  });

  it('says in plain words why a scene has two photos', () => {
    const [first] = friendlyWhy(['Shown beside the next portrait photo (taken close in time, same chapter)'], 'photo');
    expect(first).toMatch(/portrait|vertical/i);
    expect(first).not.toMatch(/Shown beside/);
    expect(friendlyWhy(['Shown beside the previous portrait photo (taken close in time, same chapter)'], 'photo')[0]).not.toBe(first);
    expect(friendlyWhy(['Joined with the next portrait photo'], 'photo')[0]).toMatch(/joined|juntaste/i);
  });
});

import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { ARRANGES, READS, RuleError, RULES } from '../src/agent/rules';
import {
  addClip,
  addCue,
  DUCK_LEVELS,
  editCueText,
  newEffect,
  newVoice,
  removeClip,
  removeCue,
  setDucking,
  setMusicUnderVideo,
  setSceneMusicLevel,
  setSubtitles,
  setTrack,
  songFrom,
  songLasting,
  songLoop,
  subtitlePreset,
  updateClip,
  updateCue,
  updateSong,
  VOICE_GAP,
} from '../src/lib/audio';
import { applyTransitionToAll, cutTransitions, setTransitions, unlockTransitions } from '../src/lib/bulk';
import { CAMERA_PRESETS, facesMove, secondsForMove, withPoints } from '../src/lib/camera';
import { setDepth3d } from '../src/lib/depth3d';
import { duplicateClips, musicSongs, orderClips, pasteClips, removeClips, renameWithCover, sceneItems, setIntro, setKenBurns, setLength, setSongs, setTiming, splitScene, visibleSeconds } from '../src/lib/edit';
import { fullEq, moveEqHandle, setBandQ } from '../src/lib/eq';
import { fadeMusicEnd, fitOnce, fitReport, keepFitted, photosToLeaveOut, repeatMusic, setFitScope, trimMusicTo, wholeSongs } from '../src/lib/fitMusic';
import { setHighlightSettings, trimToRanges } from '../src/lib/highlights';
import { changeMusic, NEW_MUSIC, NEW_MUSIC_FITTED, notPlayed, songsOf, withAdded, withNotPlayed } from '../src/lib/musicEdit';
import { setFilmMotionMode, setMotionMode, setMotionSound, setMotionStabilize } from '../src/lib/motion';
import { setPanorama } from '../src/lib/panorama';
import { addFilms, moveScenes, moveSection, putBack, removeSection, renameSection, viewOf } from '../src/lib/sections';
import { markTheme } from '../src/lib/themes';
import { moveBlock, moveSong, removeScenes, shownScenes, trimScene } from '../src/lib/timeline';
import type { Clip, Project, Song, SongInfo } from '../src/lib/types';

// Each rule of the agent gives, for the same request, the project that the function of the app gives when a person asks for it.

const photo = (id: string, more: Partial<Clip> = {}): Clip => ({ id, kind: 'photo', source: `/in/${id}.jpg`, sourceWidth: 400, sourceHeight: 300, duration: 4, fit: 'cover', kenBurns: null, transition: { name: 'fade', duration: 1 }, ...more }) as Clip;
const video = (id: string, more: Partial<Clip> = {}): Clip => photo(id, { kind: 'video', source: `/in/${id}.mp4`, hasAudio: true, volume: 1, in: 2, duration: 5, ...more });

function film(clips: Clip[] = [photo('c001'), photo('c002'), video('c003'), photo('c004', { transition: null })]): Project {
  return {
    name: 'Summer',
    style: 'soft',
    version: 1,
    output: { width: 1920, height: 1080 },
    films: [
      {
        id: 'f1',
        name: 'Summer',
        timing: { photoSeconds: 'auto', transitionSeconds: 'auto', snapToBeat: true },
        tracks: {
          visual: clips,
          audio: [
            { id: 'music', kind: 'music', songs: [{ file: '/in/a.mp3', duration: 20 }, { file: '/in/b.mp3', duration: 30 }] },
            { id: 'voice', kind: 'voice', songs: [], clips: [{ id: 'v001', file: '/in/v.wav', start: 9, duration: 2 }] },
          ],
        },
        excluded: [],
        chapters: [],
        textItems: [{ id: 't001', anchor: 'clip', clipId: 'c002', start: 0.5, duration: 2, text: 'Hello' }],
        overlays: [],
      },
    ],
  } as unknown as Project;
}

const two = (): Project => addFilms(film(), { ...film(), name: 'Winter', films: [{ ...film().films[0]!, id: 'f2', name: 'Winter' }] } as Project).doc;
const run = (name: string, project: Project, args: Record<string, unknown>): ReturnType<(typeof RULES)[string]> => RULES[name]!(project, args);
const code = (fn: () => unknown): string => {
  try {
    fn();
  } catch (e) {
    expect(e).toBeInstanceOf(RuleError);
    return (e as RuleError).code;
  }
  return 'accepted';
};
/** What the engine says of the plan: scenes of 4, 4, 5 and 4 seconds that overlap by one. */
const starts = [0, 3, 6, 10].map((seconds, i) => ({ scene: `c00${i + 1}`, seconds }));
const ends = [4, 7, 11, 14].map((seconds, i) => ({ scene: `c00${i + 1}`, seconds }));
const endsMap = new Map(ends.map((e) => [e.scene, e.seconds]));

describe('the rules of the scenes', () => {
  it('move them as a drag does', () => {
    const p = film();
    expect(run('scene.move', p, { scenes: ['c004', 'c001'], before: 'c003' }).project).toEqual(orderClips(p, moveBlock(['c001', 'c002', 'c003', 'c004'], ['c004', 'c001'], 'c003')));
    expect(run('scene.move', p, { scenes: ['c004'] }).project).toBe(p);
    // in front of one of themselves: where that one was
    expect(run('scene.move', p, { scenes: ['c001', 'c002'], before: 'c002' }).project.films[0]!.tracks.visual.map((c) => c.id)).toEqual(['c001', 'c002', 'c003', 'c004']);
  });

  it('take them out as the button does, with what follows or without it', () => {
    const p = film();
    expect(run('scene.remove', p, { scenes: ['c002'], ends }).project).toEqual(removeScenes(p, ['c002'], shownScenes(p.films[0]!, ['c002'], endsMap)));
    expect(run('scene.remove', p, { scenes: ['c002'], ends }).project.films[0]!.tracks.audio[1]!.clips![0]!.start).toBeCloseTo(6);
    expect(run('scene.remove', p, { scenes: ['c002'], ends, keepTheRestInPlace: true }).project).toEqual(removeScenes(p, ['c002'], []));
    expect(code(() => run('scene.remove', p, { scenes: ['c001', 'c002', 'c003', 'c004'] }))).toBe('needs-a-scene');
  });

  it('cut and time them as the panels do', () => {
    const p = film();
    const cut = splitScene(p, 'c003', 2)!;
    expect(run('scene.split', p, { scene: 'c003', at: 2 })).toEqual({ project: cut.project, step: { kind: 'update', options: { durations: cut.durations } } });
    const long = setLength(p, ['c001', 'c002'], 6);
    expect(run('scene.length', p, { scenes: ['c001', 'c002'], seconds: 6 })).toEqual({ project: long.project, step: { kind: 'update', options: { durations: long.durations } } });
    // without names, all but the videos
    expect(Object.keys((run('scene.length', p, { seconds: 6 }).step as { options: { durations: object } }).options.durations)).toEqual(['c001', 'c002', 'c004']);
    expect(run('scene.length', p, { scenes: ['c003'] }).project).toEqual(setLength(p, ['c003'], null).project);
    const seconds = visibleSeconds(p.films[0]!, 2);
    const trimmed = trimScene(p, 'c003', 3, 1, { end: 10.5, change: 3 - seconds });
    expect(run('scene.trim', p, { scene: 'c003', from: 1, to: 4, sourceSeconds: 20, ends }).project).toEqual(trimmed.project);
    expect(code(() => run('scene.trim', p, { scene: 'c003', from: 1, to: 1.2, sourceSeconds: 20, ends }))).toBe('wrong-part');
    expect(code(() => run('scene.trim', film([video('c003', { video: { freeze: true } })]), { scene: 'c003', from: 1, to: 3, sourceSeconds: 20 }))).toBe('frozen');
  });

  it('move the camera as the editor of the camera does', () => {
    const p = film();
    expect(run('scene.camera', p, { scenes: ['c001'], move: 'tour' }).project).toEqual(setKenBurns(p, 'c001', CAMERA_PRESETS.find((x) => x.id === 'tour')!.move));
    expect(run('scene.camera', p, { scenes: ['c001'], move: 'still' }).project).toEqual(setKenBurns(p, 'c001', null));
    const whole = { x: 0, y: 0, w: 1, h: 1 };
    const byPoints = withPoints({ from: whole, to: whole, easing: 'ease-in-out' }, [{ rect: whole, hold: 0, speed: 1 }, { rect: { x: 0.5, y: 0.25, w: 0.5, h: 0.5 }, hold: 1, speed: 2 }]);
    const asked = run('scene.camera', p, { scenes: ['c001'], points: [{ x: 0.5, y: 0.5, size: 1 }, { x: 0.9, y: 0.5, size: 0.5, hold: 1, speed: 'fast' }], fitLength: true });
    expect(asked.project.films[0]!.tracks.visual[0]!.kenBurns).toEqual(byPoints);
    expect(asked.step).toEqual({ kind: 'update', options: { durations: { c001: secondsForMove(byPoints, 4 - visibleSeconds(p.films[0]!, 0)) } } });
    const faces = [{ x: 0.2, y: 0.2, w: 0.2, h: 0.3 }];
    expect(run('scene.camera', p, { scenes: ['c001'], move: 'faces', faces: [{ scene: 'c001', faces }] }).project).toEqual(setKenBurns(p, 'c001', facesMove(faces)));
    const paired = film([photo('c001', { pair: { source: '/in/x.jpg', sourceWidth: 300, sourceHeight: 400 } as Clip['pair'] }), photo('c002')]);
    expect(code(() => run('scene.camera', paired, { scenes: ['c001'], move: 'in' }))).toBe('no-camera-in-pair');
    expect(run('scene.camera', paired, { scenes: ['c001#pair'], move: 'still' }).project).toEqual(setKenBurns(paired, 'c001#pair', null));
  });

  it('show wide photos, clips and depth as their panels do', () => {
    const wide = film([photo('c001', { sourceWidth: 6000, sourceHeight: 2000 }), photo('c002', { sourceWidth: 4000, sourceHeight: 2000, panorama: 'pan' }), photo('c003', { motion: { seconds: 3, keyTime: 1, hasAudio: true, sound: false, volume: 1, stabilize: false } as Clip['motion'] })]);
    expect(run('scene.panorama', wide, { scene: 'c001', show: 'pan', rightToLeft: true }).project).toEqual(setPanorama(wide, 'c001', 'pan', true));
    expect(run('scene.panorama', wide, { scene: 'c002', show: 'planet' }).project).toEqual(setPanorama(wide, 'c002', 'planet'));
    expect(code(() => run('scene.panorama', wide, { scene: 'c001', show: 'planet' }))).toBe('not-360');
    // twice as wide as tall, but nothing in its file says that it goes all the way round
    const flat = film([photo('c001', { sourceWidth: 4000, sourceHeight: 2000 })]);
    expect(code(() => run('scene.panorama', flat, { scene: 'c001', show: 'planet' }))).toBe('not-360');
    expect(code(() => run('scene.panorama', flat, { scene: 'c001', show: 'pan' }))).toBe('not-wide');
    expect(run('scene.motion', wide, { scenes: ['c003'], show: 'motion', sound: true, volume: 0.5, stabilize: true }).project).toEqual(
      setMotionStabilize(setMotionSound(setMotionMode(wide, ['c003'], 'motion'), ['c003'], { sound: true, volume: 0.5 }), ['c003'], true),
    );
    expect(run('scene.motion', wide, { scenes: ['c003'], show: 'as-the-film' }).project).toEqual(setMotionMode(wide, ['c003'], null));
    // what would not be noticed is an error: the photo is what is shown, or something keeps it still
    const still = setMotionMode(wide, ['c003'], 'still');
    expect(code(() => run('scene.motion', still, { scenes: ['c003'], sound: true }))).toBe('clip-not-played');
    const blurred = { ...wide, films: [{ ...wide.films[0]!, tracks: { ...wide.films[0]!.tracks, visual: wide.films[0]!.tracks.visual.map((c) => ({ ...c, faceBlur: { enabled: true } }) as Clip) } }] };
    expect(code(() => run('scene.motion', blurred, { scenes: ['c003'], show: 'motion' }))).toBe('clip-kept-still');
    expect(run('scene.depth', wide, { scenes: ['c001'], on: true, amount: 0.8, motion: 'slide' }).project).toEqual(setDepth3d(wide, 'c001', { enabled: true, amount: 0.8, motion: 'slide' }));
    expect(run('scene.depth', wide, { scenes: ['c001'], on: false }).project).toEqual(setDepth3d(wide, 'c001', null));
    expect(code(() => run('scene.depth', wide, { scenes: ['c002'], on: true }))).toBe('no-depth');
  });

  it('change transitions, sound and opening as their panels do', () => {
    const p = film();
    expect(run('scene.transition', p, { scenes: ['c001', 'c004'], transition: 'wipe', seconds: 0.5 }).project).toEqual(setTransitions(p, ['c001'], { name: 'wipe', duration: 0.5 }));
    expect(run('scene.transition', p, { seconds: 0 }).project).toEqual(cutTransitions(p, ['c001', 'c002', 'c003']));
    const locked = run('scene.transition', p, { transition: 'wipe' }).project;
    expect(run('scene.transition', locked, { automatic: true }).project).toEqual(unlockTransitions(locked, ['c001', 'c002', 'c003']));
    const one = setTransitions(p, ['c002'], { name: 'wipe', duration: 2 });
    expect(run('scene.transition', one, { likeScene: 'c002' }).project).toEqual(applyTransitionToAll(one, one.films[0]!.tracks.visual[1]!.transition!));
    expect(run('scene.sound', p, { scenes: ['c003'], music: 0.3 }).project).toEqual(setSceneMusicLevel(p, 'c003', 0.3));
    expect(code(() => run('scene.sound', film([video('c001', { hasAudio: false })]), { scenes: ['c001'], volume: 1 }))).toBe('no-sound');
    expect(run('scene.opening', p, { show: true, title: 'Lights', subtitle: '2026' }).project).toEqual(setIntro(p, { enabled: true, place: 'Lights', date: '2026' }));
    expect(code(() => run('scene.opening', p, { transitionSeconds: 1 }))).toBe('no-opening');
    // a slide that has just been switched on has no transition yet, and takes the one it is given
    const opened = run('scene.opening', p, { show: true, title: 'Lights' }).project;
    expect(run('scene.opening', opened, { transition: 'wipe' }).project.films[0]!.intro!.transition).toEqual({ name: 'wipe', duration: 1, locked: true });
    expect(run('scene.opening', p, { show: true, title: 'Lights', transitionSeconds: 2 }).project.films[0]!.intro!.transition).toEqual({ name: 'fade', duration: 2, locked: true });
    expect(code(() => run('scene.opening', p, { show: false, transition: 'wipe' }))).toBe('no-opening');
    expect(run('scene.vary_transitions', p, { seed: 5 })).toEqual({ project: p, step: { kind: 'update', options: { shuffleTransitions: 5 } } });
  });

  it('never picks at random a transition that is not wanted', () => {
    const list = ['a', 'b', 'c', 'd', 'e'].map((name) => ({ name, family: name === 'e' ? '3D' : 'x', tags: [], weights: { soft: 1, travel: 1, energetic: 1 }, banned: false }));
    for (let i = 0; i < 20; i++) {
      const names = run('scene.transition', film(), { random: true, list, never: ['a', '3D'] }).project.films[0]!.tracks.visual.slice(0, 3).map((c) => c.transition!.name);
      expect(names).not.toContain('a');
      expect(names).not.toContain('e');
      expect(names[0]).not.toBe(names[1]);
    }
  });

  it('keep the parts of a video as «Mejores momentos» does', () => {
    const p = film();
    const parts = [{ start: 1, end: 3 }, { start: 6, end: 8 }];
    const done = trimToRanges(p, 'c003', parts)!;
    expect(run('scene.keep_moments', p, { scene: 'c003', parts })).toEqual({ project: done.project, step: { kind: 'update', options: { durations: done.durations } } });
    expect(code(() => run('scene.keep_moments', film([video('c001', { video: { reverse: true } })]), { scene: 'c001', parts }))).toBe('cannot-pick-moments');
    const fresh = film([video('c001', { in: 0 })]);
    expect(READS['scene.to_trim']!(fresh, { before: [] })).toEqual({ auto: true, seconds: 6, pieces: 1, longerThan: 30, videos: ['c001'] });
  });

  it('list a thousand scenes a few at a time, by seconds too', () => {
    const many = film(Array.from({ length: 1000 }, (_, i) => photo(`c${i + 1}`)));
    const at = many.films[0]!.tracks.visual.map((c, i) => ({ scene: c.id, seconds: i * 3 }));
    const until = at.map((x) => ({ ...x, seconds: x.seconds + 4 }));
    const list = (args: object): { count: number; next: number | null; scenes: { position: number }[] } => READS['scene.list']!(many, { starts: at, ends: until, most: 50, ...args }) as never;
    expect(list({})).toMatchObject({ count: 1000, next: 51 });
    expect(list({ fromPosition: 951 }).scenes).toHaveLength(50);
    expect(list({ fromPosition: 951 }).next).toBeNull();
    expect(list({ fromSeconds: 30, toSeconds: 36 }).scenes.map((s) => s.position)).toEqual([10, 11, 12]);
    expect(JSON.stringify(READS['scene.list']!(film(), { starts, ends, most: 50 }))).toContain('"start":3');
  });
});

describe('the rules of the sections', () => {
  const arrange = (name: string, p: Project, args: Record<string, unknown>): ReturnType<(typeof ARRANGES)[string]> => ARRANGES[name]!(p, args);

  it('do what the tabs of the editor do', () => {
    const p = two();
    const [first, second] = p.films;
    expect(p.films.map((f) => f.name)).toEqual(['Summer', 'Winter']);
    expect(arrange('section.rename', p, { section: 2, title: ' Snow ' }).document).toEqual(renameSection(p, second!.id, 'Snow'));
    expect(arrange('section.move', p, { section: 2, position: 1 }).document).toEqual(moveSection(p, second!.id, -1));
    expect(arrange('section.remove', p, { section: 1 }).document).toEqual(removeSection(p, first!.id));
    expect(code(() => arrange('section.remove', film(), { section: 1 }))).toBe('last-section');
    expect(code(() => arrange('section.move', p, { section: 1, position: 3 }))).toBe('bad-position');
  });

  it('pass scenes from one to another, moved or copied', () => {
    const p = two();
    const [first, second] = p.films;
    const moved = arrange('section.move_scenes', p, { section: 1, scenes: ['c002'], toSection: 2 });
    expect(moved).toEqual({ document: moveScenes(p, first!.id, ['c002'], second!.id), fit: [first!.id, second!.id] });
    const copied = pasteClips(viewOf(p, second!.id), [first!.tracks.visual[1]!], 'c001', sceneItems(first!, ['c002']));
    expect(arrange('scene.copy', p, { section: 1, scenes: ['c002'], toSection: 2, after: 'c001' })).toEqual({ document: putBack(p, second!.id, copied.project), fit: [second!.id] });
    expect(arrange('scene.copy', film(), { scenes: ['c002'] }).document).toEqual(duplicateClips(film(), ['c002']).project);
    expect(code(() => arrange('section.move_scenes', p, { section: 1, scenes: ['c001', 'c002', 'c003', 'c004'], toSection: 2 }))).toBe('all-scenes');
  });
});

describe('the settings of a film', () => {
  it('change as in the panel of settings', () => {
    const p = film();
    expect(run('settings.theme', p, { theme: 'cine' })).toEqual({ project: markTheme(p, 'cine'), step: { kind: 'update', options: { theme: 'cine' } } });
    expect(run('settings.theme', p, { theme: 'none' })).toEqual({ project: p, step: { kind: 'none' } });
    expect(run('settings.pace', p, { pace: 'travel' })).toEqual({ project: { ...p, style: 'travel' }, step: { kind: 'update', options: { style: 'travel' } } });
    const timing = { ...p.films[0]!.timing, photoSeconds: 5 };
    expect(run('settings.times', p, { photoSeconds: 5, transitionSeconds: null })).toEqual({ project: setTiming(p, timing), step: { kind: 'retime', timing } });
    expect(run('settings.motion_photos', p, { show: 'motion' }).project).toEqual(setFilmMotionMode(p, 'motion'));
    expect(run('settings.long_videos', p, { seconds: 9 }).project).toEqual(setHighlightSettings(p, { seconds: 9 }));
  });

  it('name the film, and its opening slide when it has one section', () => {
    const one = setIntro(film(), { enabled: true });
    const done = renameWithCover(one, 'Lights');
    expect(ARRANGES['settings.title']!(one, { title: ' Lights ' })).toEqual({ document: done.project, fit: done.cover ? ['f1'] : [] });
    const both = two();
    expect(ARRANGES['settings.title']!(both, { title: 'Year' }).document).toEqual({ ...both, name: 'Year' });
    expect(code(() => ARRANGES['settings.title']!(one, { title: ' ' }))).toBe('empty-value');
  });

  it('list the transitions by the families of the picker', () => {
    const list = [{ name: 'fade', family: 'Fundidos' }, { name: 'cube', family: '3D' }];
    const mine = [{ id: 'user:mine', kind: 'transition', label: 'Mine' }];
    const all = READS['effect.list']!(film(), { list, mine }) as { families: { id: string }[]; mine: unknown[] };
    expect(all.families.map((f) => f.id)).toEqual(['Fundidos', '3D']);
    expect(all.mine).toEqual([{ id: 'user:mine', name: 'Mine', kind: 'transition' }]);
    expect((READS['effect.list']!(film(), { list, mine, family: '3D' }) as typeof all).families).toHaveLength(1);
    expect(code(() => READS['effect.list']!(film(), { list, mine, family: 'none' }))).toBe('no-family');
  });
});

describe('the music', () => {
  /** What `changeMusic` leaves when the editor calls it, and what it asks the engine for. */
  const inTheEditor = (p: Project, change: (songs: Song[]) => Song[], step?: Parameters<typeof changeMusic>[2]): { project: Project; step: unknown } => {
    let left: { project: Project; step: unknown } = { project: p, step: { kind: 'none' } };
    changeMusic({ current: () => p, edit: (fn, asked) => (left = { project: fn(p), step: asked }) }, change, step);
    return left;
  };
  const songs = (p: Project): Song[] => musicSongs(p.films[0]!);
  const info: SongInfo = { file: '/in/c.mp3', title: 'C', artist: null, duration: 12 };

  it('changes as in the list of songs', () => {
    const p = film();
    expect(run('music.reorder', p, { order: [2, 1] })).toEqual(inTheEditor(p, (now) => moveSong(now, 1, 0)));
    expect(run('music.reorder', p, { order: [2, 1] }).step).toEqual(NEW_MUSIC);
    expect(run('music.reorder', p, { order: [1, 2] })).toEqual({ project: p, step: { kind: 'none' } });
    expect(run('music.add', p, { files: [info] })).toEqual(inTheEditor(p, (now) => withAdded(now, songsOf([info]))));
    expect(run('music.remove', p, { songs: [1] })).toEqual(inTheEditor(p, (now) => now.slice(1)));
    // put in its place, as when it is dragged there afterwards
    const first = run('music.add', p, { files: [info], before: 1 }).project;
    expect(songs(first).map((s) => [s.file, s.duration])).toEqual([['/in/c.mp3', 0], ['/in/a.mp3', 20], ['/in/b.mp3', 30]]);
    expect(songs(first)).toEqual(moveSong(songs(run('music.add', p, { files: [info] }).project), 2, 0).map((s, i) => (i === 2 ? { ...s, duration: 30 } : s)));
  });

  it('is heard as in the mix', () => {
    const p = film();
    const [a] = songs(p);
    expect(run('music.set', p, { song: 1, volume: 0.5, fadeIn: 1 })).toEqual({ project: updateSong(p, 0, { volume: 0.5, fadeIn: 1 }), step: { kind: 'none' } });
    expect(run('music.set', p, { song: 1, from: 5, fileSeconds: 60 })).toEqual({ project: updateSong(p, 0, songFrom(a!, 5, 60)), step: NEW_MUSIC });
    expect(run('music.set', p, { song: 1, seconds: 12, fileSeconds: 60 })).toEqual({ project: updateSong(p, 0, songLasting(12)), step: NEW_MUSIC });
    expect(run('music.set', p, { song: 1, repeat: {}, fileSeconds: 60 })).toEqual({ project: updateSong(p, 0, songLoop(a!, true)), step: NEW_MUSIC });
    expect(code(() => run('music.set', p, { song: 1, seconds: 90, fileSeconds: 60 }))).toBe('song-too-short');
    expect(code(() => run('music.set', p, { song: 1, repeat: { start: 3, end: 3.5 }, fileSeconds: 60 }))).toBe('wrong-repeat');
  });

  it('and the film fit as in its panel', () => {
    const p = film();
    expect(run('music.fit', p, { how: 'once' })).toEqual(fitOnce(p));
    expect(run('music.fit', p, { how: 'keep' })).toEqual(keepFitted(p, true));
    expect(run('music.fit', p, { givesWay: 'photos' })).toEqual(setFitScope(p, 'photos'));
    const kept = keepFitted(p, true).project;
    expect(run('music.fit', kept, { how: 'stop-keeping' })).toEqual(keepFitted(kept, false));
    const lengths = [{ file: '/in/a.mp3', duration: 90 }, { file: '/in/b.mp3', duration: 30 }];
    expect(run('music.fit', p, { how: 'whole-songs', lengths })).toEqual(inTheEditor(p, () => wholeSongs(p.films[0]!, new Map(lengths.map((l) => [l.file, l.duration])))!, NEW_MUSIC_FITTED));
    expect(run('music.fit', p, { how: 'fade-music' })).toEqual(inTheEditor(p, () => fadeMusicEnd(p.films[0]!)!, { kind: 'update' }));
    // many photos for little music
    const short = setSongs(film(Array.from({ length: 30 }, (_, i) => photo(`c${i + 1}`))), [{ file: '/in/a.mp3', duration: 20 }]);
    const report = fitReport(short.films[0]!);
    expect(report.problem).toBe('photosBelowMinimum');
    expect(run('music.fit', short, { how: 'leave-photos-out' })).toEqual({ project: removeClips(short, photosToLeaveOut(short.films[0]!, report.photosToDrop)), step: { kind: 'update', options: { fitNow: true } } });
    expect(run('music.fit', short, { how: 'repeat-music' })).toEqual(inTheEditor(short, () => repeatMusic(short.films[0]!)!, NEW_MUSIC_FITTED));
    // much music for few photos
    const long = setSongs(film([photo('c001')]), [{ file: '/in/a.mp3', duration: 200 }]);
    expect(run('music.fit', long, { how: 'shorten-music' })).toEqual(inTheEditor(long, () => trimMusicTo(long.films[0]!, fitReport(long.films[0]!).longest)!, NEW_MUSIC_FITTED));
    expect(code(() => run('music.fit', long, { how: 'repeat-music' }))).toBe('nothing-to-fit');
  });

  it('says what the engine left out, and «Alargar la película» brings it back', () => {
    const p = film();
    const asked = songs(p);
    const made = setSongs(p, [{ ...asked[0]!, duration: 15 }]);
    const report = READS['music.report']!(made, { asked }) as { leftOut: { file: string }[]; cut: { seconds: number } };
    expect(report.leftOut.map((s) => s.file)).toEqual(['/in/b.mp3']);
    expect(report.cut.seconds).toBe(15);
    const left = notPlayed(asked, made.films[0]!);
    expect(run('music.lengthen', made, { asked })).toEqual(inTheEditor(made, (now) => withNotPlayed(now, left), NEW_MUSIC_FITTED));
    expect(run('music.lengthen', p, { asked })).toEqual({ project: p, step: { kind: 'none' } });
  });
});

describe('the songs that Muninn repeats to fill the film', () => {
  const filled = (): Project => setSongs(film(), [{ file: '/in/a.mp3', duration: 20 }, { file: '/in/b.mp3', duration: 30 }, { file: '/in/a.mp3', duration: 9, repeat: true }] as Song[]);

  it('are not songs of the list', () => {
    const p = filled();
    const list = (READS['music.view']!(p, {}) as { songs: { position?: number; addedToFill?: boolean }[] }).songs;
    expect(list.map((s) => [s.position, s.addedToFill])).toEqual([[1, undefined], [2, undefined], [undefined, true]]);
    expect((READS['music.report']!(p, {}) as { songs: number }).songs).toBe(2);
    for (const [rule, args] of [['music.remove', { songs: [3] }], ['music.set', { song: 3, volume: 0.5 }]] as const) {
      expect(code(() => run(rule, p, args))).toBe('song-repeats');
    }
    expect(code(() => run('music.reorder', p, { order: [3, 1, 2] }))).toBe('bad-order');
    expect(code(() => run('music.remove', p, { songs: [1, 2] }))).toBe('needs-a-song');
    expect(run('music.reorder', p, { order: [1, 2] }).project).toBe(p);
    expect(musicSongs(run('music.reorder', p, { order: [2, 1] }).project.films[0]!).map((s) => s.file)).toEqual(['/in/b.mp3', '/in/a.mp3']);
    expect(musicSongs(run('music.add', p, { files: [{ file: '/in/c.mp3', title: 'C', artist: null, duration: 12 }], before: 2 }).project.films[0]!).map((s) => s.file)).toEqual(['/in/a.mp3', '/in/c.mp3', '/in/b.mp3']);
    expect(musicSongs(run('music.fit', p, { how: 'once' }).project.films[0]!)).toHaveLength(2);
  });
});

describe('the sound', () => {
  const filmSeconds = 14;

  it('has voices and sounds as from its tabs', () => {
    const p = film();
    const hello = { file: '/in/hello.wav', duration: 2, origin: 'import' as const, label: 'Hello' };
    const one = addClip(p, 'voice', newVoice(p.films[0]!, hello, 3));
    const two = addClip(one, 'voice', newVoice(one.films[0]!, hello, 5 + VOICE_GAP));
    expect(run('voice.place', p, { sounds: [hello, hello], at: 3, filmSeconds }).project).toEqual(two);
    const door = { id: '', file: '/lib/door.wav', start: 0, duration: 1, origin: 'library' as const };
    expect(run('sound.place', p, { clip: door, at: [2], filmSeconds }).project).toEqual(addClip(p, 'effects', newEffect(p.films[0]!, door, 2)));
    const spoken = updateClip(p, 'v001', { origin: 'speech', text: 'Hi', voice: 'a', volume: 0.5 });
    expect(run('voice.place', spoken, { insteadOf: 'v001', sounds: [{ file: '/new.wav', duration: 3, text: 'Hi', voice: 'b', origin: 'speech' }] }).project).toEqual(updateClip(spoken, 'v001', { file: '/new.wav', duration: 3, text: 'Hi', voice: 'b', in: 0 }));
    expect(code(() => run('voice.place', p, { sounds: [hello], at: 14, filmSeconds }))).toBe('outside-film');
    expect(code(() => run('voice.place', p, { insteadOf: 'v001', sounds: [hello] }))).toBe('not-spoken');
  });

  it('is mixed as in its tab', () => {
    const p = film();
    const eq = moveEqHandle(setBandQ(moveEqHandle(fullEq(null), 1, 1200, 4), 1, 2), 'high', 9000, 3);
    expect(run('audio.mix', p, { original: { volume: 0.5, enhance: 'warm' }, music: { equalizer: { bands: [{ band: 2, db: 4, width: 2 }], highHz: 9000, highDb: 3 } }, presets: [] }).project).toEqual(setTrack(setTrack(p, 'original', { volume: 0.5, enhance: 'warm' }), 'music', { eq }));
    expect(run('audio.mix', p, { lowerMusic: { amount: 'strong' }, musicUnderVideos: 0.4 }).project).toEqual(setMusicUnderVideo(setDucking(p, DUCK_LEVELS.strong), 0.4));
    expect(run('audio.remove', p, { pieces: ['v001', 'v001'] }).project).toEqual(removeClip(p, 'v001'));
    expect(run('audio.change', p, { piece: 'v001', at: 4.004, volume: 0.7, filmSeconds }).project).toEqual(updateClip(p, 'v001', { start: 4, volume: 0.7 }));
  });

  it('has subtitles as from their tab', () => {
    const p = film();
    const one = addCue(p, 1);
    const by = updateCue(editCueText(one, 's1', 'Hello'), 's1', { start: 1, end: 3 });
    const write = (from: Project, more: object = {}): Project => run('subtitles.write', from, { lines: [{ start: 1, end: 3, text: 'Hello' }], filmSeconds, ...more }).project;
    const inLanguage = (language: string): Project => setSubtitles(by, (s) => ({ ...s, language }));
    // the film that is exported says the language: that of the app is not that of a text that somebody else has written
    expect(write(p)).toEqual(inLanguage('und'));
    expect(write(p, { language: 'en' })).toEqual(inLanguage('en'));
    expect(write(inLanguage('fr')).films[0]!.subtitles?.language).toBe('fr');
    expect(write(inLanguage('fr'), { insteadOfAll: true })).toEqual(inLanguage('und'));
    expect(run('subtitles.style', by, { language: 'it' }).project).toMatchObject(inLanguage('it'));
    expect(run('subtitles.heard', by, { cues: by.films[0]!.subtitles!.cues, language: 'en' }).project).toEqual(inLanguage('en'));
    expect(run('subtitles.change', by, { changes: [{ subtitle: 's1', text: 'Bye' }], filmSeconds }).project).toEqual(editCueText(by, 's1', 'Bye'));
    expect(run('subtitles.remove', by, { subtitles: ['s1'] }).project).toEqual(removeCue(by, 's1'));
    expect(run('subtitles.style', by, { look: 'karaoke', burnedIn: true }).project).toEqual(setSubtitles(by, (s) => ({ ...s, burn: true, style: subtitlePreset('karaoke') })));
    expect(code(() => run('subtitles.write', p, { lines: [{ start: 3, end: 3, text: 'x' }], filmSeconds }))).toBe('subtitle-times');
  });
});

describe('the errors of the rules', () => {
  it.each(['sectionRules.ts', 'sceneRules.ts', 'settingsRules.ts', 'musicRules.ts', 'audioRules.ts'])('%s has a sentence for each, in both languages', (file) => {
    const root = path.resolve(__dirname, '..');
    const codes = [...readFileSync(path.join(root, 'src/agent', file), 'utf8').matchAll(/RuleError\('([\w-]+)'/g)].map((m) => `mcp.error.${m[1]}`);
    for (const language of ['en', 'es']) {
      const said = JSON.parse(readFileSync(path.join(root, `../src/Muninn.Core/Localization/${language}/mcp.json`), 'utf8')) as Record<string, string>;
      expect(codes.filter((c) => !said[c])).toEqual([]);
    }
  });
});

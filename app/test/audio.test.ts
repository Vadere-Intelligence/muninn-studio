import { describe, expect, it } from 'vitest';
import { addClip, addCue, addPoint, creditLines, cueAt, duckLevel, DUCK_LEVELS, editCueText, gainAt, heardSubtitles, moveClip, nextClipId, removeClip, removeCue, setDucking, setSubtitles, setTrack, trackAudible, trackOf, updateClip, updateSong } from '../src/lib/audio';
import { setLocale } from '../src/lib/i18n';
import type { AudioClip, Film, Project } from '../src/lib/types';

function film(): Film {
  return {
    id: 'f',
    name: 'Prueba',
    tracks: { visual: [], audio: [{ id: 'music', kind: 'music', volume: 1, songs: [{ file: '/a.mp3', duration: 30 }, { file: '/b.mp3', duration: 20 }] }] },
    chapters: [],
    timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
    excluded: [],
  };
}

const project = (f: Film = film()): Project => ({ version: 1, name: 'P', seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [f] });
const clip = (id: string, start = 0): AudioClip => ({ id, file: `/${id}.wav`, start, duration: 4 });

describe('tracks and clips', () => {
  it('creates the voice track the first time and keeps the music untouched', () => {
    const p = addClip(project(), 'voice', clip('v1', 2));
    const f = p.films[0]!;
    expect(trackOf(f, 'voice')?.clips).toHaveLength(1);
    expect(trackOf(f, 'music')?.songs).toHaveLength(2);
    expect(f.tracks.audio.map((t) => t.kind)).toEqual(['music', 'voice']);
  });

  it('keeps clips of voice and effects apart and gives ids that are free', () => {
    let p = addClip(project(), 'voice', clip('v1'));
    p = addClip(p, 'effects', clip('e1'));
    expect(nextClipId(p.films[0]!, 'v')).toBe('v2');
    expect(nextClipId(p.films[0]!, 'e')).toBe('e2');
    p = updateClip(p, 'e1', { volume: 0.4 });
    expect(trackOf(p.films[0]!, 'effects')?.clips?.[0]?.volume).toBe(0.4);
    expect(trackOf(p.films[0]!, 'voice')?.clips?.[0]?.volume).toBeUndefined();
    p = removeClip(p, 'v1');
    expect(trackOf(p.films[0]!, 'voice')?.clips).toHaveLength(0);
  });

  it('moves a clip inside the film', () => {
    const p = addClip(project(), 'voice', clip('v1', 2));
    expect(trackOf(moveClip(p, 'v1', -5, 60).films[0]!, 'voice')?.clips?.[0]?.start).toBe(0);
    expect(trackOf(moveClip(p, 'v1', 99, 60).films[0]!, 'voice')?.clips?.[0]?.start).toBe(59.5);
    expect(trackOf(moveClip(p, 'v1', 12.345, 60).films[0]!, 'voice')?.clips?.[0]?.start).toBe(12.35);
    expect(moveClip(p, 'nope', 3, 60)).toBe(p);
  });

  it('mute and solo decide what is heard', () => {
    let p = addClip(project(), 'voice', clip('v1'));
    p = setTrack(p, 'voice', { muted: true });
    const f1 = p.films[0]!;
    expect(trackAudible(f1, trackOf(f1, 'voice')!)).toBe(false);
    expect(trackAudible(f1, trackOf(f1, 'music')!)).toBe(true);
    p = setTrack(setTrack(p, 'voice', { muted: false }), 'music', { solo: true });
    const f2 = p.films[0]!;
    expect(trackAudible(f2, trackOf(f2, 'voice')!)).toBe(false);
    expect(trackAudible(f2, trackOf(f2, 'music')!)).toBe(true);
  });

  it('edits one song', () => {
    const p = updateSong(project(), 1, { fadeOut: 3, loop: { start: 2, end: 9 } });
    const songs = trackOf(p.films[0]!, 'music')!.songs;
    expect(songs[0]!.fadeOut).toBeUndefined();
    expect(songs[1]).toMatchObject({ fadeOut: 3, loop: { start: 2, end: 9 } });
  });
});

describe('ducking', () => {
  it('maps the three levels and reads them back', () => {
    for (const k of ['soft', 'normal', 'strong'] as const) {
      const p = setDucking(project(), { ratio: DUCK_LEVELS[k].ratio, threshold: DUCK_LEVELS[k].threshold });
      expect(duckLevel(p.films[0]!)).toBe(k);
    }
    expect(duckLevel(project().films[0]!)).toBe('normal');
    expect(setDucking(project(), { effects: true }).films[0]!.ducking).toEqual({ effects: true });
  });
});

describe('volume curve', () => {
  it('is a straight line between points and flat outside them', () => {
    const pts = [{ time: 0, gain: 1 }, { time: 2, gain: 0.2 }];
    expect(gainAt(pts, -1)).toBe(1);
    expect(gainAt(pts, 1)).toBeCloseTo(0.6);
    expect(gainAt(pts, 5)).toBe(0.2);
    expect(gainAt([], 3)).toBe(1);
  });

  it('adds points in order, replaces a near one and starts a line with two', () => {
    const first = addPoint(undefined, 1.5, 0.3, 4);
    expect(first.map((p) => p.time)).toEqual([0, 1.5, 4]);
    const more = addPoint(first, 1.55, 0.9, 4);
    expect(more.filter((p) => p.time > 1 && p.time < 2)).toEqual([{ time: 1.55, gain: 0.9 }]);
    expect(addPoint(first, 99, 9, 4).at(-1)).toEqual({ time: 4, gain: 2 });
  });
});

describe('subtitles', () => {
  it('adds, edits and removes cues in time order', () => {
    let p = addCue(project(), 5);
    p = addCue(p, 1);
    const cues = p.films[0]!.subtitles!.cues;
    expect(cues.map((c) => c.start)).toEqual([1, 5]);
    expect(new Set(cues.map((c) => c.id)).size).toBe(2);
    const id = cues[0]!.id;
    p = setSubtitles(p, (s) => ({ ...s, cues: s.cues.map((c) => (c.id === id ? { ...c, words: [{ text: 'x', start: 0, end: 1 }] } : c)) }));
    p = editCueText(p, id, 'Hola');
    expect(p.films[0]!.subtitles!.cues[0]).toMatchObject({ text: 'Hola', words: [] });
    p = removeCue(p, id);
    expect(p.films[0]!.subtitles!.cues).toHaveLength(1);
  });

  it('says the language: that of the window for a new track, the one it was heard in for the rest', () => {
    const language = (p: Project): string | undefined => p.films[0]!.subtitles!.language;
    expect(language(addCue(project(), 1))).toBe('es');
    setLocale('en');
    try {
      const by = addCue(project(), 1);
      expect(language(by)).toBe('en');
      setLocale('es');
      expect(language(addCue(by, 2))).toBe('en');
      const heard = heardSubtitles(addCue(project(), 1), 'en', by.films[0]!.subtitles!.cues);
      expect(heard.films[0]!.subtitles).toEqual({ enabled: true, language: 'en', cues: by.films[0]!.subtitles!.cues });
    } finally {
      setLocale('es');
    }
  });

  it('shows the cue of the moment unless subtitles are off', () => {
    const p = addCue(project(), 2);
    const f = p.films[0]!;
    expect(cueAt(f, 3)?.text).toBe('Escribe aquí');
    expect(cueAt(f, 6)).toBeNull();
    expect(cueAt(setSubtitles(p, (s) => ({ ...s, enabled: false })).films[0]!, 3)).toBeNull();
  });
});

describe('credits', () => {
  it('lists each credit once, songs first and sounds by time', () => {
    let p = project();
    p = updateSong(p, 0, { credit: 'A, CC BY' });
    p = updateSong(p, 1, { credit: 'A, CC BY' });
    p = addClip(p, 'effects', { ...clip('e1', 9), credit: 'C, CC BY' });
    p = addClip(p, 'effects', { ...clip('e2', 1), credit: 'B, CC BY' });
    expect(creditLines(p.films[0]!)).toEqual(['A, CC BY', 'B, CC BY', 'C, CC BY']);
  });
});

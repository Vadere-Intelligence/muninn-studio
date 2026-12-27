import { describe, expect, it } from 'vitest';
import { duplicateClips, nextSceneId, pasteClips, removeClips, splitClip } from '../src/lib/edit';
import {
  beatTimes,
  clampPhotoLength,
  clampPps,
  clampVideoTrim,
  firstVisible,
  fitPps,
  followScroll,
  inWindow,
  insertionBefore,
  itemKey,
  MAX_PPS,
  MIN_PPS,
  moveBlock,
  moveSong,
  neighbourCut,
  packRows,
  parseKey,
  ripple,
  rulerStep,
  sceneWindow,
  snap,
  snapBlock,
  songLayout,
  timeToX,
  xToTime,
  zoomAround,
} from '../src/lib/timeline';
import type { Clip, Project } from '../src/lib/types';

const photo = (id: string, duration: number): Clip => ({ id, kind: 'photo', source: `/p/${id}.jpg`, sourceWidth: 100, sourceHeight: 100, duration, fit: 'cover', transition: { name: 'fade', duration: 1 } });

const text = (id: string, anchor: 'clip' | 'time', start: number, clipId: string | null = null) => ({ id, text: id, anchor, clipId, start, duration: 2 }) as unknown as NonNullable<Project['films'][0]['textItems']>[number];

function project(): Project {
  return {
    version: 1,
    name: 'x',
    seed: 1,
    style: 'soft',
    output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
    films: [
      {
        id: 'f',
        name: 'x',
        tracks: {
          visual: [photo('c001', 6), { ...photo('c002', 8), kind: 'video', in: 10, source: '/v.mp4' }, photo('c003', 5)],
          audio: [
            { id: 'voice', kind: 'voice', volume: 1, songs: [], clips: [{ id: 'v1', file: 'a.wav', start: 3, duration: 2 }, { id: 'v2', file: 'b.wav', start: 20, duration: 2 }] },
          ],
        },
        chapters: [],
        timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
        excluded: [],
        textItems: [text('t1', 'time', 4), text('t2', 'time', 30), text('t3', 'clip', 5, 'c001'), text('t4', 'clip', 0.5, 'c001')],
      },
    ],
  };
}

describe('view maths', () => {
  it('converts between time and pixels with scroll', () => {
    const view = { pps: 20, scroll: 100 };
    expect(timeToX(10, view)).toBe(100);
    expect(xToTime(100, view)).toBe(10);
  });

  it('clamps the zoom', () => {
    expect(clampPps(0.001)).toBe(MIN_PPS);
    expect(clampPps(1e6)).toBe(MAX_PPS);
  });

  it('keeps the moment under the cursor in place when zooming', () => {
    const view = { pps: 10, scroll: 50 };
    const t = xToTime(200, view);
    const next = zoomAround(view, 2, 200);
    expect(next.pps).toBe(20);
    expect(xToTime(200, next)).toBeCloseTo(t, 6);
  });

  it('never scrolls before the start when zooming out', () => {
    expect(zoomAround({ pps: 10, scroll: 5 }, 0.1, 400).scroll).toBe(0);
  });

  it('fits the whole film', () => {
    expect(fitPps(100, 1000)).toBe(10);
    expect(fitPps(0, 1000)).toBe(clampPps(1000));
  });

  it('follows the playhead only when it nears the edges', () => {
    expect(followScroll(0, 800, 400)).toBe(0);
    expect(followScroll(0, 800, 790)).toBeGreaterThan(0);
    expect(followScroll(500, 800, 450)).toBeLessThan(500);
  });

  it('picks a ruler step of at least 90 px', () => {
    for (const pps of [2, 10, 40, 300]) {
      const { major, minor } = rulerStep(pps);
      expect(major * pps).toBeGreaterThanOrEqual(90);
      expect(minor).toBeCloseTo(major / 5);
    }
  });
});

describe('what is on screen', () => {
  const spans = Array.from({ length: 1000 }, (_, i) => ({ id: `s${i}`, start: i * 5, end: i * 5 + 5.5 }));

  it('finds the first visible scene by binary search', () => {
    expect(firstVisible(spans, 2500)).toBe(499);
    expect(firstVisible(spans, 0)).toBe(0);
    expect(firstVisible(spans, 99999)).toBe(1000);
  });

  it('windows scenes cheaply, with the one that overlaps the left edge', () => {
    const w = sceneWindow(spans, 100, 120);
    expect(w.map((s) => s.id)).toEqual(['s19', 's20', 's21', 's22', 's23', 's24']);
    expect(w.length).toBeLessThan(10);
  });

  it('windows sorted items that may overlap', () => {
    const items = [{ start: 0, end: 50 }, { start: 10, end: 12 }, { start: 100, end: 110 }];
    expect(inWindow(items, 20, 60)).toEqual([items[0]]);
  });

  it('packs overlapping items on different rows', () => {
    const rows = packRows([{ start: 0, end: 4 }, { start: 2, end: 6 }, { start: 5, end: 8 }]);
    expect(rows.map((r) => r.row)).toEqual([0, 1, 0]);
  });

  it('puts the overflow on the busiest last row instead of failing', () => {
    const many = Array.from({ length: 6 }, () => ({ start: 0, end: 10 }));
    expect(Math.max(...packRows(many, 3).map((r) => r.row))).toBe(2);
  });
});

describe('snapping', () => {
  const guides = [{ t: 10, kind: 'cut' as const }, { t: 10.1, kind: 'beat' as const }, { t: 30, kind: 'playhead' as const }];

  it('snaps within the threshold and reports the guide', () => {
    const r = snap(10.08, guides, 8, 100);
    expect(r.value).toBe(10.1);
    expect(r.guide?.kind).toBe('beat');
  });

  it('prefers a cut over a beat at the same distance', () => {
    const r = snap(10.05, guides, 8, 100);
    expect(r.guide?.kind).toBe('cut');
  });

  it('does not snap when far', () => {
    expect(snap(20, guides, 8, 100)).toEqual({ value: 20, guide: null });
  });

  it('threshold is in pixels: zooming out widens it in seconds', () => {
    expect(snap(29.5, guides, 8, 100).guide).toBeNull();
    expect(snap(29.5, guides, 8, 10).value).toBe(30);
  });

  it('snaps a block by its end too', () => {
    const r = snapBlock(26.02, 4, guides, 8, 100);
    expect(r.start).toBeCloseTo(26);
    expect(r.guide?.kind).toBe('playhead');
  });

  it('lists the beats of songs that follow with a crossfade', () => {
    const beats = beatTimes([{ duration: 4, bpm: 60 }, { duration: 4, bpm: 120 }], 1, 0, 8);
    expect(beats.slice(0, 5)).toEqual([0, 1, 2, 3, 4]);
    expect(beats).toContain(3.5);
    expect(beatTimes([{ duration: 4 }], 0, 0, 4)).toEqual([]);
  });
});

describe('trims', () => {
  it('keeps a photo at half a second or more', () => {
    expect(clampPhotoLength(0.1)).toBe(0.5);
    expect(clampPhotoLength(3.04)).toBe(3);
  });

  it('end of a video cannot pass the end of the source', () => {
    const r = clampVideoTrim('end', 50, { in: 10, visible: 8 }, 30);
    expect(r).toEqual({ in: 10, visible: 20 });
  });

  it('end of a video respects the speed', () => {
    const r = clampVideoTrim('end', 50, { in: 10, visible: 4 }, 30, 2);
    expect(r.visible).toBe(10);
  });

  it('start of a video moves in and shortens the picture', () => {
    expect(clampVideoTrim('start', 2, { in: 10, visible: 8 }, 30)).toEqual({ in: 12, visible: 6 });
  });

  it('start of a video cannot go before the beginning of the source nor leave less than half a second', () => {
    expect(clampVideoTrim('start', -50, { in: 3, visible: 8 }, 30)).toEqual({ in: 0, visible: 11 });
    expect(clampVideoTrim('start', 50, { in: 3, visible: 8 }, 30).visible).toBe(0.5);
  });
});

describe('reordering', () => {
  const order = ['a', 'b', 'c', 'd', 'e'];

  it('moves a group before a scene keeping its inner order', () => {
    expect(moveBlock(order, ['d', 'b'], 'a')).toEqual(['b', 'd', 'a', 'c', 'e']);
  });

  it('moves to the end', () => {
    expect(moveBlock(order, ['a'], null)).toEqual(['b', 'c', 'd', 'e', 'a']);
  });

  it('moving before itself changes nothing', () => {
    expect(moveBlock(order, ['c'], 'd')).toEqual(order);
  });

  it('chooses the insertion point from the pointer', () => {
    const spans = [{ id: 'a', start: 0, end: 4 }, { id: 'b', start: 4, end: 8 }, { id: 'c', start: 8, end: 12 }];
    expect(insertionBefore(spans, ['a'], 5)).toBe('b');
    expect(insertionBefore(spans, ['a'], 7)).toBe('c');
    expect(insertionBefore(spans, ['c'], 11.5)).toBeNull();
  });
});

describe('ripple', () => {
  it('pushes time-anchored items after the edit when a scene grows', () => {
    const next = ripple(project(), 6, 2).films[0]!;
    const t = Object.fromEntries((next.textItems ?? []).map((x) => [x.id, x.start]));
    expect(t.t1).toBe(4);
    expect(t.t2).toBe(32);
    expect(next.tracks.audio[0]!.clips!.map((c) => c.start)).toEqual([3, 22]);
  });

  it('leaves everything where it was once the songs were changed: the engine keeps it on its scene', () => {
    const p = project();
    p.films[0]!.timedTo = { songs: [], arranged: true };
    expect(ripple(p, 6, 2)).toBe(p);
  });

  it('leaves clip-anchored items alone', () => {
    const t = ripple(project(), 6, 2).films[0]!.textItems!;
    expect(t.find((x) => x.id === 't3')!.start).toBe(5);
  });

  it('pulls things back when a stretch is removed and collapses what was inside it', () => {
    const next = ripple(project(), 10, -6).films[0]!;
    const starts = Object.fromEntries(next.textItems!.map((x) => [x.id, x.start]));
    expect(starts.t1).toBe(4);
    expect(starts.t2).toBe(24);
    expect(next.tracks.audio[0]!.clips![0]!.start).toBe(3);
    const inside = ripple(project(), 5, -3).films[0]!.textItems!.find((x) => x.id === 't1')!;
    expect(inside.start).toBe(2);
  });

  it('does nothing for a zero change', () => {
    const p = project();
    expect(ripple(p, 5, 0)).toBe(p);
  });
});

describe('split, duplicate, paste', () => {
  it('splits a photo in two with a cut between them', () => {
    const r = splitClip(project(), 'c001', 2.5)!;
    const visual = r.project.films[0]!.tracks.visual;
    expect(visual.map((c) => c.id)).toEqual(['c001', 'c004', 'c002', 'c003']);
    expect(visual[0]!.duration).toBe(2.5);
    expect(visual[1]!.duration).toBe(3.5);
    expect(visual[0]!.transition?.duration).toBe(0);
    expect(visual[1]!.transition?.duration).toBe(1);
    expect(visual[1]!.source).toBe(visual[0]!.source);
  });

  it('moves the video start of the second half by the offset times the speed', () => {
    const p = project();
    const clip = p.films[0]!.tracks.visual[1]!;
    (clip as { speed?: number }).speed = 2;
    const r = splitClip(p, 'c002', 3)!;
    const second = r.project.films[0]!.tracks.visual[2]!;
    expect(second.in).toBe(16);
    expect(second.duration).toBe(5);
  });

  it('plain speed moves it by the offset', () => {
    const r = splitClip(project(), 'c002', 3)!;
    expect(r.project.films[0]!.tracks.visual[2]!.in).toBe(13);
  });

  it('keeps clip-anchored texts with the half they are on', () => {
    const r = splitClip(project(), 'c001', 2.5)!;
    const texts = r.project.films[0]!.textItems!;
    expect(texts.find((t) => t.id === 't3')).toMatchObject({ clipId: 'c004', start: 2.5 });
    expect(texts.find((t) => t.id === 't4')).toMatchObject({ clipId: 'c001', start: 0.5 });
  });

  it('refuses to leave a tiny piece, or to cut a map', () => {
    expect(splitClip(project(), 'c001', 0.1)).toBeNull();
    expect(splitClip(project(), 'c001', 5.9)).toBeNull();
    const p = project();
    p.films[0]!.tracks.visual[0] = { ...p.films[0]!.tracks.visual[0]!, kind: 'map' };
    expect(splitClip(p, 'c001', 3)).toBeNull();
  });

  it('hands out a scene id past the highest, as the server does', () => {
    expect(nextSceneId(['c001', 'c002', 'c004'])).toBe('c005');
    expect(nextSceneId(['v001', 'c999'])).toBe('c1000');
    expect(nextSceneId([])).toBe('c001');
  });

  it('never gives a new scene the id of one taken out, whose texts and layers stay in the film', () => {
    const start = project();
    const film = start.films[0]!;
    film.textItems = [...film.textItems!, { ...film.textItems![0]!, id: 't9', anchor: 'clip', clipId: 'c003' }];
    const without = removeClips(start, ['c003']);
    const orphan = without.films[0]!.textItems!.find((t) => t.id === 't9')!;
    expect(orphan.clipId).toBe('c003');
    const made = [splitClip(without, 'c001', 2.5)!.ids[1], ...pasteClips(without, [photo('x', 3)], null).ids, ...duplicateClips(without, ['c001']).ids];
    expect(made).toEqual(['c004', 'c004', 'c004']);
  });

  it('duplicates scenes right after the last one and pastes at the end', () => {
    const d = duplicateClips(project(), ['c001', 'c002']);
    expect(d.project.films[0]!.tracks.visual.map((c) => c.id)).toEqual(['c001', 'c002', 'c004', 'c005', 'c003']);
    expect(d.ids).toEqual(['c004', 'c005']);
    const p = pasteClips(project(), [photo('x', 3)], null);
    expect(p.project.films[0]!.tracks.visual.at(-1)!.id).toBe('c004');
  });
});

describe('item keys and cuts', () => {
  it('round-trips keys', () => {
    expect(parseKey(itemKey('audio', 'v:1'))).toEqual({ kind: 'audio', id: 'v:1' });
  });

  it('finds the neighbour cuts', () => {
    const cuts = [0, 5, 10];
    expect(neighbourCut(cuts, 5, 1)).toBe(10);
    expect(neighbourCut(cuts, 5, -1)).toBe(0);
    expect(neighbourCut(cuts, 10, 1)).toBeNull();
  });
});

describe('songs on the music lane', () => {
  // The case Pedro saw: 45, 30, 20 and 15 s with the 3.75 s crossfade a 15 s song allows.
  const songs = [{ duration: 45 }, { duration: 30 }, { duration: 20 }, { duration: 15 }];

  it('plays the songs one after the other, each overlapping the next by the crossfade', () => {
    const spans = songLayout(songs, 3.75);
    expect(spans.map((s) => s.start)).toEqual([0, 41.25, 67.5, 83.75]);
    expect(spans[3]!.end).toBe(98.75);
    expect(spans.map((s) => [s.fadeIn, s.fadeOut])).toEqual([
      [0, 3.75],
      [3.75, 3.75],
      [3.75, 3.75],
      [3.75, 0],
    ]);
  });

  it('draws the blocks side by side, meeting in the middle of each crossfade', () => {
    const spans = songLayout(songs, 3.75);
    for (let k = 1; k < spans.length; k++) {
      expect(spans[k]!.shownStart).toBeCloseTo(spans[k - 1]!.shownEnd, 9);
    }
    expect(spans[0]!.shownStart).toBe(0);
    expect(spans[1]!.shownStart).toBeCloseTo(41.25 + 1.875);
    expect(spans[3]!.shownEnd).toBe(98.75);
  });

  it('without a crossfade, or with one song, the songs just follow each other', () => {
    expect(songLayout(songs, 0).map((s) => [s.start, s.end])).toEqual([
      [0, 45],
      [45, 75],
      [75, 95],
      [95, 110],
    ]);
    expect(songLayout([{ duration: 20 }], 4)).toEqual([{ index: 0, start: 0, end: 20, shownStart: 0, shownEnd: 20, fadeIn: 0, fadeOut: 0 }]);
  });

  it('a song that has no length yet (just added) never gets a negative block', () => {
    const spans = songLayout([{ duration: 30 }, { duration: 0 }], 3);
    expect(spans[1]!.shownEnd).toBeGreaterThanOrEqual(spans[1]!.shownStart);
    expect(spans[0]!.fadeOut).toBe(0);
  });

  it('moves a song to another place in the list', () => {
    expect(moveSong(['a', 'b', 'c', 'd'], 0, 2)).toEqual(['b', 'c', 'a', 'd']);
    expect(moveSong(['a', 'b', 'c', 'd'], 3, 0)).toEqual(['d', 'a', 'b', 'c']);
    const same = ['a', 'b'];
    expect(moveSong(same, 1, 1)).toBe(same);
    expect(moveSong(same, 1, 5)).toBe(same);
  });
});

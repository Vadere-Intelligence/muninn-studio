// The rules of the video tools for an agent: speed, turning, cleaning, freezing, own sound, hidden faces, removals, chapters inside a video and what follows
// something that moves. Each calls the functions of the panels (`VideoTools`, `SoundSeparationSection`, `FaceBlurSection`, `VideoEraseEditor`,
// `ChaptersSection`, `TrackSection`); the moments of a scene are always seconds after it begins, as it is seen in the film.
import { addMark, canMarkAt, nextMarkTitle, offsetOf, removeMark, renameMark } from '@/lib/chapters';
import { freezeFrame, visibleSeconds, type StillPhoto } from '@/lib/edit';
import { allTracks, hidesFaces, isHidden, setFaceBlur, specOf, togglePerson, toggleRemoved, withoutManual, withScope } from '@/lib/faceBlur';
import { blurOnTrack, overlays, patchOverlay } from '@/lib/overlay';
import { canSeparate, SEPARATION_PRESETS, separationOf, setSeparation, withLevel, type SeparationPartId } from '@/lib/soundSeparation';
import { patchText, textItems } from '@/lib/text';
import { describeTrack, pinnedTo, sourceOffset, trackIsValid, withManualKeyframe, type Pinned, type TrackSpec } from '@/lib/track';
import type { Clip, FaceBlurSpec, Film, OverlayItem, Project, TextItem, VideoEdit, VideoEraseKey, VideoEraseOp } from '@/lib/types';
import { editOf, isFrozen, MAX_SPEED, MIN_SPEED, RAMP_PRESETS, rampChange, rampLabel, rampOf, rampPresetOf, setVideoEdit, soundDroppedFor, SPEED_STOPS, speedChange, speedOf, turned, type SpeedChange, type SpeedKey } from '@/lib/video';
import { activeErases, erasesOf, newRemoval, refitToClip, withKey } from '@/lib/videoErase';
import { compact, filmOf, itemAt, layerOf, sceneOfKind, short, teller, textOf } from './common';
import { RuleError, type Read, type Rule } from './rule';

const NONE = { kind: 'none' } as const;
const UPDATE = { kind: 'update' } as const;

/** The scene on screen, never outside it. */
function moment(clip: Clip, at: unknown): number {
  const seconds = Number(at);
  if (!(seconds >= 0 && seconds <= clip.duration + 0.001)) {
    throw new RuleError('outside-scene', { scene: clip.id, seconds: short(clip.duration, 2) });
  }
  return Math.min(clip.duration, seconds);
}

/** The ramp of a scene, also while a frozen picture hides it: it is there again as soon as the picture moves. */
const keptRamp = (clip: Clip): SpeedKey[] | null => rampOf({ video: { ...editOf(clip), freeze: false } });

const video = (project: Project | null, id: unknown): Clip => sceneOfKind(filmOf(project), id, 'video');

// ---- speed, turning, cleaning ----

interface SetVideo {
  scenes: string[];
  speed?: number;
  ramp?: 'none' | (typeof RAMP_PRESETS)[number]['id'];
  rampKeys?: SpeedKey[];
  reverse?: boolean;
  freeze?: boolean;
  slowQuality?: VideoEdit['slowQuality'];
  stabilize?: VideoEdit['stabilize'];
  denoise?: VideoEdit['denoise'];
  turn?: 'right' | 'half' | 'left';
  flipHorizontal?: boolean;
  flipVertical?: boolean;
  /** Length of the file of each scene, for not going past its end. */
  lengths: { scene: string; seconds: number }[];
}

const setVideo: Rule = (project, args) => {
  const a = args as unknown as SetVideo;
  if (a.ramp !== undefined && a.rampKeys !== undefined) {
    throw new RuleError('one-of', { fields: 'ramp, ramp_keys' });
  }
  let next = project;
  const durations: Record<string, number> = {};
  for (const id of new Set(a.scenes)) {
    const first = video(next, id);
    const { reverse, freeze, slowQuality, stabilize, denoise, flipHorizontal, flipVertical } = a;
    const rotate = a.turn === undefined ? undefined : a.turn === 'half' ? turned(turned(editOf(first).rotate, 1), 1) : turned(editOf(first).rotate, a.turn === 'right' ? 1 : -1);
    const patch = compact({ reverse, freeze, slowQuality, stabilize, denoise, flipHorizontal, flipVertical, rotate });
    const now = editOf(first);
    if (Object.entries(patch).some(([k, v]) => (now[k as keyof VideoEdit] ?? (typeof v === 'boolean' ? false : k === 'slowQuality' ? 'auto' : k === 'rotate' ? 0 : 'off')) !== v)) {
      next = setVideoEdit(next, first.id, patch);
    }
    const source = a.lengths.find((l) => l.scene === id)?.seconds ?? 0;
    const apply = (change: (clip: Clip, visible: number) => SpeedChange): void => {
      const film = filmOf(next);
      const index = film.tracks.visual.findIndex((c) => c.id === first.id);
      const result = change(film.tracks.visual[index]!, visibleSeconds(film, index));
      next = result.change(next);
      Object.assign(durations, result.durations);
    };
    const wanted = a.rampKeys ?? (a.ramp === undefined ? undefined : a.ramp === 'none' ? null : RAMP_PRESETS.find((r) => r.id === a.ramp)!.keys.map((k) => ({ ...k })));
    if (wanted !== undefined && (wanted !== null || keptRamp(video(next, id)))) {
      apply((clip, visible) => rampChange(clip, wanted, visible, source));
    }
    if (a.speed !== undefined) {
      if (rampOf(video(next, id))) {
        throw new RuleError('has-ramp', { scene: first.id });
      }
      if (Math.abs(a.speed - speedOf(video(next, id))) >= 1e-6) {
        apply((clip, visible) => speedChange(clip, a.speed!, visible, source));
      }
    }
  }
  return { project: next, step: Object.keys(durations).length > 0 ? { kind: 'update', options: { durations } } : UPDATE };
};

const freeze: Rule = (project, args) => {
  const clip = video(project, args.scene);
  const result = freezeFrame(project, clip.id, moment(clip, args.at), args.still as StillPhoto, args.seconds as number);
  return { project: result!.project, step: { kind: 'update', options: { durations: result!.durations } } };
};

const separate: Rule = (project, args) => {
  const clip = video(project, args.scene);
  if (!canSeparate(clip)) {
    throw new RuleError('no-own-sound', { scene: clip.id });
  }
  let levels = args.preset === undefined ? separationOf(clip) : { ...SEPARATION_PRESETS.find((p) => p.id === args.preset)!.levels };
  for (const part of ['voices', 'music', 'noise'] as SeparationPartId[]) {
    if (args[part] !== undefined) {
      levels = withLevel(levels, part, args[part] as number);
    }
  }
  const now = separationOf(clip);
  const same = levels.voices === now.voices && levels.music === now.music && levels.noise === now.noise;
  return { project: same ? project : setSeparation(project, clip.id, levels), step: NONE };
};

// ---- faces ----

interface HideFaces {
  scene: string;
  enabled?: boolean;
  style?: FaceBlurSpec['style'];
  strength?: number;
  margin?: number;
  scope?: FaceBlurSpec['scope'];
  people?: number[];
  /** What the engine has just found in the scene. */
  found?: FaceBlurSpec;
}

const hideFaces: Rule = (project, args) => {
  const a = args as unknown as HideFaces;
  const clip = sceneOfKind(filmOf(project), a.scene, 'photo', 'video');
  if (a.enabled === false) {
    return { project: hidesFaces(clip) ? setFaceBlur(project, clip.id, { ...specOf(clip), enabled: false }) : project, step: UPDATE };
  }
  let spec = a.found ?? { ...specOf(clip), enabled: true };
  if (a.scope !== undefined) {
    spec = withScope(spec, a.scope);
  }
  if (a.people !== undefined) {
    if (spec.scope === 'all') {
      throw new RuleError('needs-scope');
    }
    const persons = spec.analysis?.persons ?? [];
    const wanted = a.people.map((n) => {
      const person = persons[n - 1];
      if (!person) {
        throw new RuleError('no-person', { person: n, count: persons.length });
      }
      return person.id;
    });
    for (const id of [...spec.people.filter((p) => !wanted.includes(p)), ...wanted.filter((p) => !spec.people.includes(p))]) {
      spec = togglePerson(spec, id);
    }
  }
  spec = { ...spec, ...compact({ style: a.style, strength: a.strength, margin: a.margin }) };
  return { project: JSON.stringify(spec) === JSON.stringify(clip.faceBlur) ? project : setFaceBlur(project, clip.id, spec), step: UPDATE };
};

const changeFaces: Rule = (project, args) => {
  const clip = sceneOfKind(filmOf(project), args.scene, 'photo', 'video');
  const before = specOf(clip);
  let spec = before;
  for (const track of (args.items as number[]).map((n) => itemAt(allTracks(before), n, 'face'))) {
    if (args.change === 'remove') {
      if (!track.manual) {
        throw new RuleError('not-by-hand', { face: allTracks(before).indexOf(track) + 1 });
      }
      spec = withoutManual(spec, track.id);
    } else if (spec.removed.includes(track.id) !== (args.change === 'show')) {
      spec = toggleRemoved(spec, track.id);
    }
  }
  return { project: spec === before ? project : setFaceBlur(project, clip.id, spec), step: UPDATE };
};

// ---- removals ----

/** The removals a scene is about to have, for the engine to fill them before the film has them. */
const nextErases: Read = (project, args) => {
  const clip = video(project, args.scene);
  const ops = erasesOf(clip);
  let next: VideoEraseOp[];
  if (args.keys !== undefined) {
    const keys = (args.keys as VideoEraseKey[]).reduce<VideoEraseKey[]>((all, key) => withKey(all, key), []);
    next = [...ops, newRemoval(clip, keys, args.grow as number)];
  } else if (args.change === 'fill-again') {
    next = refitToClip(ops, clip);
  } else {
    const chosen = (args.items as number[]).map((n) => itemAt(ops, n, 'removal').id);
    next = args.change === 'remove' ? ops.filter((o) => !chosen.includes(o.id)) : ops.map((o) => (chosen.includes(o.id) ? { ...o, enabled: args.change === 'on' ? null : false } : o));
  }
  return { removals: next, active: activeErases(next).length };
};

const putErases: Rule = (project, args) => {
  const clip = video(project, args.scene);
  const next = args.removals as VideoEraseOp[];
  return { project: setVideoEdit(project, clip.id, { erase: next.length > 0 ? next : null }), step: UPDATE };
};

// ---- chapters ----

const addChapter: Rule = (project, args) => {
  const film = filmOf(project);
  const clip = video(project, args.scene);
  const at = moment(clip, args.at);
  if (!canMarkAt(clip, at)) {
    throw new RuleError(isFrozen(clip) ? 'frozen-scene' : 'chapter-too-near', { scene: clip.id });
  }
  return { project: addMark(project, clip.id, at, (args.title as string | undefined)?.trim() || nextMarkTitle(film)), step: NONE };
};

const changeChapter: Rule = (project, args) => {
  const clip = video(project, args.scene);
  const mark = itemAt(clip.chapterMarks, args.chapter, 'chapter');
  if ((args.title === undefined) === (args.remove !== true)) {
    throw new RuleError('one-of', { fields: 'title, remove' });
  }
  const next = args.remove === true ? removeMark(project, clip.id, mark.time) : mark.title === (args.title as string).trim() ? project : renameMark(project, clip.id, mark.time, args.title as string);
  return { project: next, step: NONE };
};

// ---- following something that moves ----

/** The text or the layer the agent names, and how its panel writes a change of it. */
function pinned(project: Project, args: Record<string, unknown>): { item: TextItem | OverlayItem; isText: boolean; put: (change: Pinned) => Project } {
  const film = filmOf(project);
  if ((args.text === undefined) === (args.layer === undefined)) {
    throw new RuleError('one-of', { fields: 'text, layer' });
  }
  if (args.text !== undefined) {
    const item = textOf(film, args.text);
    return { item, isText: true, put: (change) => patchText(project, item.id, change as Partial<TextItem>) };
  }
  const item = layerOf(film, args.layer);
  return { item, isText: false, put: (change) => patchOverlay(project, item.id, item.role === 'blur' ? blurOnTrack(item, change as Partial<OverlayItem>, film, project.output) : (change as Partial<OverlayItem>)) };
}

const follow: Rule = (project, args) => {
  const { item, isText, put } = pinned(project, args);
  return { project: put(pinnedTo(filmOf(project), item, args.track as TrackSpec, video(project, args.scene), isText)), step: NONE };
};

const changeFollow: Rule = (project, args) => {
  const film: Film = filmOf(project);
  const { item, put } = pinned(project, args);
  if (!trackIsValid(item.track, film.tracks.visual)) {
    throw new RuleError('follows-nothing', { item: item.id });
  }
  if (args.detach === true) {
    return { project: put({ track: null }), step: NONE };
  }
  let track: TrackSpec = item.track!;
  if (args.at !== undefined) {
    const clip = video(project, track.clipId);
    const point = args.point as { x: number; y: number } | undefined;
    if (!point) {
      throw new RuleError('needs-point');
    }
    track = withManualKeyframe(track, sourceOffset(clip, track, moment(clip, args.at)), point.x, point.y);
  }
  if (args.smoothing !== undefined) {
    track = { ...track, smoothing: args.smoothing as number };
  }
  return { project: JSON.stringify(track) === JSON.stringify(item.track) ? project : put({ track }), step: NONE };
};

export const VIDEO_RULES: Readonly<Record<string, Rule>> = {
  'video.set': setVideo,
  'video.freeze_frame': freeze,
  'video.separate_sound': separate,
  'video.hide_faces': hideFaces,
  'video.hide_region': (project, args) => ({ project: setFaceBlur(project, args.scene as string, args.spec as FaceBlurSpec), step: UPDATE }),
  'video.face_change': changeFaces,
  'video.erase': putErases,
  'video.chapter_add': addChapter,
  'video.chapter_change': changeChapter,
  'video.follow': follow,
  'video.follow_change': changeFollow,
};

// ---- reading ----

const options: Read = () => ({
  speeds: { stops: SPEED_STOPS, min: MIN_SPEED, max: MAX_SPEED },
  ramps: RAMP_PRESETS.map((r) => ({ id: r.id, name: rampLabel(r.id), keys: r.keys })),
  sound: SEPARATION_PRESETS.map((p) => ({ id: p.id, levels: p.levels })),
});

/** How a scene hides faces, counted for the other actions. Only where they are and when: nothing that says who they are. */
export function facesView(clip: Clip): Record<string, unknown> | null {
  if (!clip.faceBlur) {
    return null;
  }
  const spec = specOf(clip);
  const persons = spec.analysis?.persons ?? [];
  return compact({
    enabled: spec.enabled,
    style: spec.style,
    strength: spec.strength,
    margin: spec.margin,
    scope: spec.scope,
    searched: spec.analysis !== null && spec.analysis !== undefined,
    people: persons.map((p, i) => ({ person: i + 1, chosen: spec.people.includes(p.id), sightings: p.sightings })),
    faces: allTracks(spec).map((track, i) => {
      const [from, to] = [track.keys[0], track.keys[track.keys.length - 1]];
      const seconds = (t: number | undefined): number | null => (t === undefined || clip.kind !== 'video' ? null : (offsetOf(clip, t) ?? null));
      return compact({
        face: i + 1,
        person: track.manual ? null : persons.findIndex((p) => p.id === track.personId) + 1 || null,
        byHand: track.manual || null,
        hidden: isHidden(spec, track),
        from: seconds(from?.t) === null ? null : short(seconds(from?.t)!, 2),
        to: seconds(to?.t) === null ? null : short(seconds(to?.t)!, 2),
        box: from && { x: short(from.x - from.w / 2), y: short(from.y - from.h / 2), w: short(from.w), h: short(from.h) },
      });
    }),
  });
}

const view: Read = (project, args) => {
  const film = filmOf(project);
  const clip = sceneOfKind(film, args.scene, 'photo', 'video');
  if (clip.kind === 'photo') {
    return { scene: clip.id, kind: clip.kind, faces: facesView(clip) };
  }
  const edit = editOf(clip);
  const ramp = keptRamp(clip);
  const index = film.tracks.visual.indexOf(clip);
  const inFilm = (t: number): number | null => {
    const at = offsetOf(clip, t);
    return at === null ? null : short(at, 2);
  };
  return compact({
    scene: clip.id,
    kind: clip.kind,
    width: clip.sourceWidth,
    height: clip.sourceHeight,
    seconds: short(clip.duration, 2),
    visibleSeconds: short(visibleSeconds(film, index), 2),
    startsInFile: short(clip.in ?? 0, 2),
    speed: speedOf(clip),
    ramp: ramp && (rampPresetOf(ramp) ?? 'by-hand'),
    rampKeys: ramp,
    reverse: edit.reverse ?? false,
    freeze: isFrozen(clip),
    slowQuality: edit.slowQuality ?? 'auto',
    stabilize: edit.stabilize ?? 'off',
    denoise: edit.denoise ?? 'off',
    turnedDegrees: edit.rotate ?? 0,
    flipHorizontal: edit.flipHorizontal ?? false,
    flipVertical: edit.flipVertical ?? false,
    sound: { has: !!clip.hasAudio, heard: !!clip.hasAudio && (clip.volume ?? 1) > 0 && !soundDroppedFor(clip), levels: separationOf(clip) },
    faces: facesView(clip),
    chapters: (clip.chapterMarks ?? []).map((m, i) => ({ chapter: i + 1, title: m.title, at: inFilm(m.time) })),
    removals: erasesOf(clip).map((o, i) => compact({ removal: i + 1, enabled: o.enabled !== false, markedAt: o.keys.map((k) => inFilm(k.t)), grow: o.grow })),
    followedBy: [
      ...textItems(film).filter((x) => x.track?.clipId === clip.id).map((x) => ({ text: x.id, how: describeTrack(x.track!) })),
      ...overlays(film).filter((x) => x.track?.clipId === clip.id).map((x) => ({ layer: x.id, how: describeTrack(x.track!) })),
    ],
  });
};

export const VIDEO_READS: Readonly<Record<string, Read>> = {
  'video.options': options,
  'video.view': view,
  // the film the faces are looked for in, as the panel sends it: with the blur switched on
  'video.faces_wanted': (project, args) => ({ project: setFaceBlur(project!, args.scene as string, { ...specOf(sceneOfKind(filmOf(project), args.scene, 'photo', 'video')), enabled: true }) }),
  'video.next_erases': nextErases,
};

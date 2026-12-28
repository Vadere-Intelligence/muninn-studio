// The scenes of a section, for the agent: their order, their lengths, what the camera does and how one gives way to the next.
import { sceneMusicLevel, setSceneMusicLevel } from '@/lib/audio';
import { applyTransitionToAll, cutTransitions, randomizeTransitions, setTransitions, setTransitionSeconds, transitionIds, unlockTransitions } from '@/lib/bulk';
import { CAMERA_PRESETS, facesMove, pointsOf, presetOf, secondsForMove, speedIdOf, SPEEDS, windowAt, withPoints, type CameraPoint } from '@/lib/camera';
import { depth3dAmount, depth3dBlock, depth3dMotion, depth3dOn, setDepth3d } from '@/lib/depth3d';
import { friendlyWhy, holdLength, mapClip, MIN_PIECE, orderClips, setIntro, setKenBurns, setLength, splitScene, visibleSeconds, type TimedEdit } from '@/lib/edit';
import { addedVideos, AUTO_MIN_SOURCE_SECONDS, canTrimToRanges, highlightSettings, isUntouched, trimFound, trimToRanges } from '@/lib/highlights';
import { isMotionPhoto, minVisibleSeconds, motionModeOf, motionStillReason, setMotionMode, setMotionSound, setMotionStabilize } from '@/lib/motion';
import { canJoinNext, companionId } from '@/lib/pair';
import { isProjected, isWidePhoto, panoramaOf, setPanorama, type PanoramaMode } from '@/lib/panorama';
import { moveBlock, removeScenes, shownScenes, trimScene } from '@/lib/timeline';
import type { Clip, Depth3dSpec, Film, KenBurns, MotionMode, Project, Rect, Style, TransitionInfo } from '@/lib/types';
import { isFrozen, speedOf } from '@/lib/video';
import { compact, filmOf, sceneIds, sceneOf, sceneOfKind, short, startsOf, teller } from './common';
import { type Read, type Rule, RuleError, type RuleResult } from './rule';

const update = (project: Project): RuleResult => ({ project, step: { kind: 'update' } });
const timed = ({ project, durations }: TimedEdit): RuleResult => ({ project, step: { kind: 'update', options: { durations } } });

/** The scenes named, or every one when none is. */
const chosen = (film: Film, ids: unknown): string[] => (ids === undefined || ids === null ? film.tracks.visual.map((c) => c.id) : sceneIds(film, ids));

const indexOf = (film: Film, id: string): number => film.tracks.visual.findIndex((c) => c.id === id);

/** What the second half of the transition before a scene and the first half of the one after it add to what is seen of it. */
const overlapOf = (film: Film, clip: Clip): number => Math.max(0, clip.duration - visibleSeconds(film, indexOf(film, clip.id)));

// ---- order and length ----

const move: Rule = (project, args) => {
  const film = filmOf(project);
  const ids = sceneIds(film, args.scenes);
  const before = typeof args.before === 'string' ? sceneIds(film, [args.before])[0]! : null;
  const order = film.tracks.visual.map((c) => c.id);
  // in front of one of those that move, they stay together where it was
  const target = before !== null && ids.includes(before) ? (order.slice(order.indexOf(before)).find((id) => !ids.includes(id)) ?? null) : before;
  const next = moveBlock(order, ids, target);
  return update(next.every((id, i) => id === order[i]) ? project : orderClips(project, next));
};

const remove: Rule = (project, args) => {
  const film = filmOf(project);
  const ids = sceneIds(film, args.scenes);
  if (ids.length >= film.tracks.visual.length && !film.manual) {
    throw new RuleError('needs-a-scene');
  }
  const ends = startsOf({ starts: args.ends });
  return update(removeScenes(project, ids, args.keepTheRestInPlace === true ? [] : shownScenes(film, ids, ends)));
};

const split: Rule = (project, args) => {
  const clip = sceneOf(filmOf(project), args.scene);
  const done = splitScene(project, clip.id, Number(args.at));
  if (!done) {
    throw new RuleError('cannot-split', { scene: clip.id, min: MIN_PIECE, max: short(clip.duration - MIN_PIECE, 2) });
  }
  return timed(done);
};

const length: Rule = (project, args) => {
  const film = filmOf(project);
  const ids = chosen(film, args.scenes);
  const seconds = typeof args.seconds === 'number' ? args.seconds : null;
  if (seconds !== null) {
    // how long a video lasts is which part of it is shown
    const video = film.tracks.visual.find((c) => ids.includes(c.id) && c.kind === 'video');
    if (video && args.scenes) {
      throw new RuleError('trim-a-video', { scene: video.id });
    }
    return timed(setLength(project, ids.filter((id) => film.tracks.visual[indexOf(film, id)]!.kind !== 'video'), seconds));
  }
  return timed(setLength(project, ids, null));
};

const trim: Rule = (project, args) => {
  const film = filmOf(project);
  const clip = sceneOfKind(film, args.scene, 'video');
  const total = Number(args.sourceSeconds);
  const from = Number(args.from);
  const to = Number(args.to);
  if (isFrozen(clip)) {
    throw new RuleError('frozen', { scene: clip.id });
  }
  const now = visibleSeconds(film, indexOf(film, clip.id));
  const seconds = (Math.min(to, total) - from) / speedOf(clip);
  if (to > total + 0.05 || seconds < 0.5) {
    throw new RuleError('wrong-part', { min: short(0.5 * speedOf(clip), 2), max: short(total, 2) });
  }
  const [shown] = shownScenes(film, [clip.id], startsOf({ starts: args.ends }));
  return timed(trimScene(project, clip.id, seconds, from, args.keepTheRestInPlace === true || !shown ? undefined : { end: shown.end, change: seconds - now }));
};

// ---- camera ----

function cameraPoints(value: unknown): CameraPoint[] {
  return (value as { x: number; y: number; size: number; hold?: number; speed?: string }[]).map((p) => ({ rect: windowAt(p.x, p.y, p.size), hold: p.hold ?? 0, speed: SPEEDS.find((s) => s.id === p.speed)?.value ?? 1 }));
}

/** What the camera is to do on a scene, or undefined when it is not said here (the engine works the automatic move out). */
function moveFor(args: Record<string, unknown>, clip: Clip): KenBurns | null | undefined {
  if (Array.isArray(args.points)) {
    const whole: Rect = { x: 0, y: 0, w: 1, h: 1 };
    return withPoints({ from: whole, to: whole, easing: 'ease-in-out' }, cameraPoints(args.points));
  }
  if (args.move === 'faces') {
    const found = (args.faces as { scene: string; faces: Rect[] }[]).find((f) => f.scene === clip.id);
    return (found && facesMove(found.faces)) ?? undefined;
  }
  if (args.move === 'still') {
    return null;
  }
  return CAMERA_PRESETS.find((p) => p.id === args.move)?.move;
}

/** «Encuadre»: the camera of photos (and of videos, by hand), and after it their length if it is to follow the move. The move «auto» is made by the engine before. */
const camera: Rule = (project, args) => {
  const film = filmOf(project);
  let next = project;
  const durations: Record<string, number> = {};
  for (const id of args.scenes as string[]) {
    const clip = sceneOfKind(film, id, 'photo', 'video');
    const kenBurns = moveFor(args, clip);
    if (kenBurns && (clip.pair || id.endsWith(companionId('')))) {
      throw new RuleError('no-camera-in-pair', { scene: id });
    }
    if (kenBurns !== undefined) {
      next = setKenBurns(next, id, kenBurns);
    }
    const now = sceneOf(filmOf(next), id);
    if (args.fitLength === true && clip.kind === 'photo' && !clip.pair && now.kenBurns) {
      durations[id] = secondsForMove(now.kenBurns, overlapOf(film, clip));
      next = holdLength(next, id, durations[id]!);
    }
  }
  return Object.keys(durations).length > 0 ? timed({ project: next, durations }) : update(next);
};

const panorama: Rule = (project, args) => {
  const clip = sceneOfKind(filmOf(project), args.scene, 'photo');
  const mode = args.show as PanoramaMode;
  if ((mode === 'sweep' || isProjected(mode)) && !clip.pair && !clip.panorama && !isWidePhoto(clip.sourceWidth, clip.sourceHeight)) {
    // twice as wide as tall is not enough: what says that a photo goes all the way round is its file
    throw new RuleError('not-360', { scene: clip.id });
  }
  if (clip.pair || (!isWidePhoto(clip.sourceWidth, clip.sourceHeight) && !clip.panorama)) {
    throw new RuleError('not-wide', { scene: clip.id });
  }
  const ratio = clip.sourceWidth / Math.max(1, clip.sourceHeight);
  if ((mode === 'sweep' || isProjected(mode)) && !(ratio > 1.88 && ratio < 2.12)) {
    throw new RuleError('not-360', { scene: clip.id });
  }
  return update(setPanorama(project, clip.id, mode, args.rightToLeft === true));
};

const motion: Rule = (project, args) => {
  const film = filmOf(project);
  const ids = sceneIds(film, args.scenes);
  const without = ids.find((id) => !isMotionPhoto(sceneOf(film, id)));
  if (without) {
    throw new RuleError('no-motion', { scene: without });
  }
  let next = project;
  if (args.show !== undefined) {
    next = setMotionMode(next, ids, args.show === 'as-the-film' ? null : (args.show as MotionMode));
  }
  // as in its panel, which only offers the rest for the clips that are played, and says what keeps a photo still
  const shown = filmOf(next);
  for (const clip of ids.map((id) => sceneOf(shown, id))) {
    const why = motionStillReason(clip);
    if (why && args.show !== 'still') {
      throw new RuleError('clip-kept-still', { scene: clip.id, why });
    }
    if ((args.sound !== undefined || args.volume !== undefined || args.stabilize !== undefined) && motionModeOf(shown, clip) === 'still') {
      throw new RuleError('clip-not-played', { scene: clip.id });
    }
    if ((args.sound === true || args.volume !== undefined) && !clip.motion!.hasAudio) {
      throw new RuleError('no-sound', { scene: clip.id });
    }
  }
  if (args.sound !== undefined || args.volume !== undefined) {
    next = setMotionSound(next, ids, compact({ sound: args.sound as boolean | undefined, volume: args.volume as number | undefined }));
  }
  if (args.stabilize !== undefined) {
    next = setMotionStabilize(next, ids, args.stabilize === true);
  }
  return update(next);
};

const depth: Rule = (project, args) => {
  const film = filmOf(project);
  let next = project;
  for (const id of sceneIds(film, args.scenes)) {
    const block = depth3dBlock(sceneOf(film, id));
    if (args.on !== false && (block || sceneOf(film, id).kind !== 'photo')) {
      throw new RuleError('no-depth', { scene: id });
    }
    const change = compact({ enabled: true, amount: args.amount as number | undefined, motion: args.motion as Depth3dSpec['motion'] | undefined });
    next = setDepth3d(next, id, args.on === false ? null : change);
  }
  return update(next);
};

// ---- transitions and sound ----

const transition: Rule = (project, args) => {
  const film = filmOf(project);
  const ids = transitionIds(film, chosen(film, args.scenes));
  if (ids.length === 0) {
    throw new RuleError('no-transition');
  }
  let next = project;
  if (args.likeScene !== undefined && args.likeScene !== null) {
    const source = sceneOf(film, args.likeScene).transition;
    if (!source || args.scenes) {
      throw new RuleError('no-transition');
    }
    return update(applyTransitionToAll(project, source));
  }
  if (args.transition !== undefined) {
    next = setTransitions(next, ids, { name: String(args.transition) });
  }
  if (args.random === true) {
    next = randomizeTransitions(next, ids, args.list as TransitionInfo[], styleOf(project), Math.random, { favourite: (args.prefer as string[] | undefined) ?? [], banned: (args.never as string[] | undefined) ?? [] });
  }
  if (args.seconds !== undefined) {
    next = args.seconds === 0 ? cutTransitions(next, ids) : setTransitionSeconds(next, ids, Number(args.seconds));
  }
  if (args.automatic === true) {
    next = unlockTransitions(next, ids);
  }
  return update(next);
};

const styleOf = (project: Project): Style => (['soft', 'travel', 'energetic'].includes(project.style) ? project.style : 'soft') as Style;

const vary: Rule = (project, args) => ({ project, step: { kind: 'update', options: { shuffleTransitions: Number(args.seed ?? Math.floor(Math.random() * 1_000_000_000)) } } });

const sound: Rule = (project, args) => {
  const film = filmOf(project);
  let next = project;
  for (const id of sceneIds(film, args.scenes)) {
    const clip = sceneOfKind(film, id, 'video');
    if (args.volume !== undefined) {
      if (!clip.hasAudio) {
        throw new RuleError('no-sound', { scene: id });
      }
      next = mapClip(next, id, (c) => ({ ...c, volume: Number(args.volume) }));
    }
    if (args.music !== undefined) {
      next = setSceneMusicLevel(next, id, Number(args.music));
    } else if (args.musicAsTheFilm === true) {
      next = setSceneMusicLevel(next, id, null);
    }
  }
  return update(next);
};

/** «Portada»: the slide the film opens with. */
const opening: Rule = (project, args) => {
  const film = filmOf(project);
  let next = project;
  const change = compact({ enabled: args.show as boolean | undefined, place: args.title as string | undefined, date: args.subtitle as string | undefined });
  if (Object.keys(change).length > 0) {
    next = setIntro(next, change);
  }
  if (args.transition !== undefined || args.transitionSeconds !== undefined) {
    const opened = filmOf(next);
    if (!opened.intro || opened.intro.enabled === false) {
      throw new RuleError('no-opening');
    }
    // one that was switched on by hand cuts to the first scene: the engine gives it no transition
    const seconds = opened.timing?.transitionSeconds;
    const now = opened.intro.transition ?? { name: 'fade', duration: typeof seconds === 'number' ? seconds : 1 };
    next = setIntro(next, { transition: { ...now, ...compact({ name: args.transition as string | undefined, duration: args.transitionSeconds as number | undefined }), locked: true } });
  }
  return film === filmOf(next) ? { project, step: { kind: 'none' } } : update(next);
};

// ---- the best moments of the long videos ----

type Found = { id: string; ranges: { start: number; end: number }[] };

/** Keeps the parts of a video that the agent chose among those the engine found (`video.highlights`). */
const bestMoments: Rule = (project, args) => {
  const clip = sceneOfKind(filmOf(project), args.scene, 'video');
  if (!canTrimToRanges(clip) || isFrozen(clip)) {
    throw new RuleError('cannot-pick-moments', { scene: clip.id });
  }
  const done = trimToRanges(project, clip.id, args.parts as Found['ranges']);
  return done ? timed(done) : update(project);
};

/** What was just added: the long videos stay with what the engine found in them. */
const trimAdded: Rule = (project, args) => {
  const done = trimFound(project, args.found as Found[]);
  return done.ids.length > 0 ? timed(done) : { project, step: { kind: 'none' } };
};

export const SCENE_RULES: Readonly<Record<string, Rule>> = {
  'scene.move': move,
  'scene.remove': remove,
  'scene.split': split,
  'scene.length': length,
  'scene.trim': trim,
  'scene.camera': camera,
  'scene.panorama': panorama,
  'scene.motion': motion,
  'scene.depth': depth,
  'scene.transition': transition,
  'scene.vary_transitions': vary,
  'scene.sound': sound,
  'scene.opening': opening,
  'scene.keep_moments': bestMoments,
  'scene.trim_added': trimAdded,
};

// ---- what the agent reads ----

/** One line per scene. `ends` of the arguments says when each one leaves the screen, as `starts` says when it comes in. */
const list: Read = (project, args) => {
  const film = filmOf(project);
  const starts = startsOf(args);
  const ends = startsOf({ starts: args.ends });
  const from = Number(args.fromSeconds ?? 0);
  const to = Number(args.toSeconds ?? Infinity);
  const wanted = args.scenes === undefined || args.scenes === null ? null : new Set(sceneIds(film, args.scenes));
  const rows = film.tracks.visual.flatMap((c, i) => {
    const start = starts.get(c.id) ?? 0;
    const inside = start < to && (ends.get(c.id) ?? start) > from && i + 1 >= Number(args.fromPosition ?? 1) && (!wanted || wanted.has(c.id));
    return inside ? [{ clip: c, start, i }] : [];
  });
  const most = Number(args.most);
  return {
    count: rows.length,
    next: rows.length > most ? rows[most]!.i + 1 : null,
    scenes: rows.slice(0, most).map(({ clip, start, i }) =>
      compact({
        position: i + 1,
        id: clip.id,
        start: short(start, 2),
        seconds: short(visibleSeconds(film, i), 2),
        fixed: clip.durationLocked ? true : undefined,
        transition: i < film.tracks.visual.length - 1 ? clip.transition?.name : undefined,
        transitionSeconds: i < film.tracks.visual.length - 1 && clip.transition ? short(clip.transition.duration, 2) : undefined,
      }),
    ),
  };
};

function cameraView(kenBurns: KenBurns | null | undefined): unknown {
  if (!kenBurns) {
    return { move: 'still' };
  }
  const preset = presetOf(kenBurns);
  return {
    move: preset ? preset.id : 'by-points',
    points: pointsOf(kenBurns).map((p) => compact({ x: short(p.rect.x + p.rect.w / 2), y: short(p.rect.y + p.rect.h / 2), size: short(p.rect.w), hold: p.hold || undefined, speed: p.speed === 1 ? undefined : speedIdOf(p.speed) })),
  };
}

const view: Read = (project, args) => {
  const film = filmOf(project);
  const clip = sceneOf(film, args.scene);
  const i = indexOf(film, clip.id);
  const isPhoto = clip.kind === 'photo';
  const wide = isPhoto && !clip.pair && (isWidePhoto(clip.sourceWidth, clip.sourceHeight) || !!clip.panorama);
  return compact({
    camera: isPhoto || clip.kind === 'video' ? cameraView(clip.kenBurns) : undefined,
    fixedLength: clip.durationLocked === true,
    shortest: isPhoto ? short(minVisibleSeconds(film, clip), 2) || undefined : undefined,
    panorama: wide ? panoramaOf(clip) : undefined,
    motion: isMotionPhoto(clip)
      ? compact({
          show: motionModeOf(film, clip),
          asTheFilm: clip.motion?.mode == null,
          keptStillBy: motionStillReason(clip) ?? undefined,
          clipSeconds: short(clip.motion!.seconds, 1),
          hasSound: clip.motion!.hasAudio,
          sound: clip.motion!.sound,
          volume: clip.motion!.volume,
          stabilize: clip.motion!.stabilize,
        })
      : undefined,
    depth: isPhoto && !depth3dBlock(clip) ? compact({ on: depth3dOn(clip), amount: depth3dOn(clip) ? depth3dAmount(clip) : undefined, motion: depth3dOn(clip) ? depth3dMotion(clip) : undefined, automatic: clip.depth3d?.auto ? true : undefined }) : undefined,
    transition: i >= 0 && i < film.tracks.visual.length - 1 && clip.transition ? { name: clip.transition.name, seconds: short(clip.transition.duration, 2), fixed: clip.transition.locked === true } : undefined,
    video:
      clip.kind === 'video'
        ? compact({ from: short(clip.in ?? 0, 2), to: isFrozen(clip) ? undefined : short((clip.in ?? 0) + visibleSeconds(film, i) * speedOf(clip), 2), speed: speedOf(clip), hasSound: clip.hasAudio === true, volume: clip.hasAudio ? (clip.volume ?? 1) : undefined, music: sceneMusicLevel(film, clip), musicAsTheFilm: clip.musicUnderVideo == null })
        : undefined,
    texts: (film.textItems ?? []).filter((x) => x.anchor === 'clip' && x.clipId === clip.id).map((x) => x.id),
    layers: (film.overlays ?? []).filter((x) => x.anchor === 'clip' && x.clipId === clip.id).map((x) => x.id),
    why: teller(film, null)(friendlyWhy(clip.why ?? [], clip.kind === 'video' ? 'video' : 'photo').join('\n')),
  });
};

/** The ready-made camera moves, with the names the person sees. */
const moves: Read = () => CAMERA_PRESETS.map((p) => ({ id: p.id, name: p.label, does: p.hint }));

/** The videos among what was just added that the film wants cut to their best moments, and how. */
const toTrim: Read = (project, args) => {
  const film = filmOf(project);
  const known = new Set(args.before as string[]);
  const settings = highlightSettings(film);
  const before = { ...project!, films: [{ ...film, tracks: { ...film.tracks, visual: film.tracks.visual.filter((c) => known.has(c.id)) } }] };
  return { ...settings, longerThan: AUTO_MIN_SOURCE_SECONDS, videos: addedVideos(before, project!).filter(isUntouched).map((c) => c.id) };
};

const canJoin: Read = (project, args) => canJoinNext(project!, indexOf(filmOf(project), sceneOf(filmOf(project), args.scene).id));

export const SCENE_READS: Readonly<Record<string, Read>> = {
  'scene.list': list,
  'scene.view': view,
  'scene.moves': moves,
  'scene.to_trim': toTrim,
  'scene.can_join': canJoin,
};

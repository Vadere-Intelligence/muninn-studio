import labelsEs from 'muninn-renderer/transition-labels';
import { dataLabel } from './dataLabels';
import { f, t } from './i18n';
import { companionClip, hostIdOf, isCompanionId, withCompanion } from './pair';
import { editOf, rampIntegral, rampOf, sliceRamp, sourceRate } from './clipSpeed';
import type { Clip, Film, KenBurns, OverlayItem, Project, Rect, Song, TextItem, Transition } from './types';

const LABELS = labelsEs as Record<string, { label: string; family: string }>;

/** Seconds of picture a clip carries on its own: its duration minus the halves of the transitions that overlap it. */
export function visibleSeconds(film: Film, index: number): number {
  const clips = film.tracks.visual;
  const clip = clips[index];
  if (!clip) {
    return 0;
  }
  const before = index > 0 ? (clips[index - 1]?.transition?.duration ?? 0) : film.intro?.enabled !== false && hasIntroText(film) ? (film.intro?.transition?.duration ?? 0) : 0;
  const after = index < clips.length - 1 ? (clip.transition?.duration ?? 0) : 0;
  return Math.max(0.05, clip.duration - before / 2 - after / 2);
}

export function hasIntroText(film: Film): boolean {
  const intro = film.intro;
  return !!intro && intro.enabled !== false && (!!intro.place?.trim() || !!intro.date?.trim());
}

/** The default film name in every language: a film still carrying one of them has an automatic name. */
const DEFAULT_NAMES = ['Mi película', 'My film'];

/** Names the engine gives a film or project that nobody named (`Project.Name`, `DirectorOptions.FilmName`): never a title. */
const ENGINE_DEFAULT_NAMES = ['Untitled', 'Film'];

/**
 * What the cover's big line shows when its title is empty: the film's name, as the engine draws it (`IntroText.BigLine`); null for an
 * automatic or blank name, which is not drawn.
 */
export function coverFallbackTitle(film: Film): string | null {
  const name = film.name?.trim() ?? '';
  return name && !DEFAULT_NAMES.includes(name) && !ENGINE_DEFAULT_NAMES.includes(name) ? name : null;
}

export const REMOVED_BY_USER = 'removed by you';

function withFilm(project: Project, change: (film: Film) => Film): Project {
  const film = project.films[0];
  if (!film) {
    return project;
  }
  return { ...project, films: [change(film), ...project.films.slice(1)] };
}

function withClips(project: Project, change: (clips: Clip[]) => Clip[]): Project {
  return withFilm(project, (film) => ({ ...film, tracks: { ...film.tracks, visual: change(film.tracks.visual) } }));
}

export function mapClip(project: Project, id: string, change: (clip: Clip) => Clip): Project {
  if (isCompanionId(id)) {
    // The right photo of a diptych is edited as a scene of its own: the change is made on it and written back into the pair.
    const hostId = hostIdOf(id);
    return withClips(project, (clips) =>
      clips.map((c) => {
        const second = c.id === hostId ? companionClip(c) : null;
        return second ? withCompanion(c, change(second)) : c;
      }),
    );
  }
  return withClips(project, (clips) => clips.map((c) => (c.id === id ? change(c) : c)));
}

/** Takes scenes out of the film; they go to the "left out" list so they can be brought back. */
export function removeClips(project: Project, ids: string[]): Project {
  const gone = new Set(ids);
  const film = project.films[0];
  // an automatic film keeps at least one scene; a film made by hand («Empezar desde cero») may be emptied again
  if (!film || (film.tracks.visual.length - gone.size < 1 && !film.manual)) {
    return project;
  }
  const removed = film.tracks.visual.filter((c) => gone.has(c.id));
  return withFilm(project, (f) => ({
    ...f,
    tracks: { ...f.tracks, visual: f.tracks.visual.filter((c) => !gone.has(c.id)) },
    excluded: [
      ...f.excluded.filter((e) => !removed.some((c) => c.source === e.source || c.pair?.source === e.source)),
      ...removed.filter((c) => c.kind !== 'collage').map((c) => ({ source: c.source, kind: c.kind, reasons: [REMOVED_BY_USER] })),
      // the second photo of a removed diptych is left out with it, so it can be brought back too
      ...removed.flatMap((c) => (c.pair ? [{ source: c.pair.source, kind: 'photo' as const, reasons: [REMOVED_BY_USER] }] : [])),
    ],
  }));
}

/** New clip order from a list of ids (clips that are not in the list keep their relative place at the end). */
export function orderClips(project: Project, ids: string[]): Project {
  return withClips(project, (clips) => {
    const byId = new Map(clips.map((c) => [c.id, c]));
    const ordered = ids.map((id) => byId.get(id)).filter((c): c is Clip => !!c);
    const listed = new Set(ids);
    const rest = clips.filter((c) => !listed.has(c.id));
    return [...ordered, ...rest];
  });
}

export function setTransition(project: Project, clipId: string, change: Partial<Transition>): Project {
  return mapClip(project, clipId, (c) => (c.transition ? { ...c, transition: { ...c.transition, ...change } } : c));
}

export function setKenBurns(project: Project, clipId: string, kenBurns: KenBurns | null): Project {
  return mapClip(project, clipId, (c) => ({ ...c, kenBurns, locked: true }));
}

type IntroLike = { enabled?: boolean; place?: string | null; date?: string | null } | null | undefined;

/** Default film name from the opening slide: its place ("Maracaibo"), or its date when there is no place. Same rule as `IntroText.Title` in Muninn.Core: one source for the header and the slide. */
export function introTitle(intro: IntroLike): string | null {
  if (!intro || intro.enabled === false) {
    return null;
  }
  const parts = [intro.place, intro.date].map((p) => p?.trim()).filter((p): p is string => !!p);
  return parts[0] ?? null;
}

/** Edits the opening slide. While the film still carries its automatic name, the name follows the slide text; a name the user wrote is kept. */
export function setIntro(project: Project, change: Partial<NonNullable<Film['intro']>>): Project {
  const film = project.films[0];
  const before = introTitle(film?.intro);
  const next = withFilm(project, (f) => ({ ...f, intro: { ...(f.intro ?? { enabled: true }), ...change, locked: true } }));
  const after = introTitle(next.films[0]?.intro);
  const automatic = project.name === before || DEFAULT_NAMES.includes(project.name) || !project.name;
  return automatic && after && after !== project.name ? setName(next, after) : next;
}

/**
 * Renames the film and, while the cover still shows Muninn's own words (or the old name, or no title line at all), puts the new name on the
 * cover too: one title for the film, not one in the header and another one on screen. `cover` says whether the cover changed.
 */
export function renameWithCover(project: Project, name: string): { project: Project; cover: boolean } {
  const intro = project.films[0]?.intro;
  const next = setName(project, name);
  const line = intro?.place?.trim() ?? '';
  const follows = !!intro && intro.enabled !== false && (!intro.locked || !line || line === project.name.trim());
  if (!follows || line === next.name) {
    return { project: next, cover: false };
  }
  return { project: withFilm(next, (f) => ({ ...f, intro: { ...(f.intro ?? { enabled: true }), place: next.name, locked: true } })), cover: true };
}

export function setName(project: Project, name: string): Project {
  const clean = name.trim() || t('misc.app.defaultFilmName');
  return { ...withFilm(project, (film) => ({ ...film, name: clean })), name: clean };
}

export function setSongs(project: Project, songs: Song[]): Project {
  return withFilm(project, (film) => ({
    ...film,
    tracks: { ...film.tracks, audio: film.tracks.audio.map((t) => (t.kind === 'music' ? { ...t, songs } : t)) },
  }));
}

export function musicSongs(film: Film): Song[] {
  return film.tracks.audio.find((t) => t.kind === 'music')?.songs ?? [];
}

/** The songs of the person's list: without the repeats the engine adds to fill a fixed photo time. The same array when there are none. */
export function withoutRepeats(songs: Song[]): Song[] {
  return songs.some((s) => s.repeat) ? songs.filter((s) => !s.repeat) : songs;
}

/** Total length of the music playlist (each song except the last overlaps the next by the crossfade). */
export function musicLength(film: Film): number {
  const music = film.tracks.audio.find((t) => t.kind === 'music');
  if (!music || music.songs.length === 0) {
    return 0;
  }
  const crossfade = music.crossfade ?? 0;
  return music.songs.reduce((sum, s) => sum + s.duration, 0) - crossfade * (music.songs.length - 1);
}

// ---- undo / redo ----

export interface History<T> {
  past: T[];
  present: T;
  future: T[];
}

const LIMIT = 100;

export function startHistory<T>(present: T): History<T> {
  return { past: [], present, future: [] };
}

export function pushHistory<T>(h: History<T>, next: T): History<T> {
  return { past: [...h.past, h.present].slice(-LIMIT), present: next, future: [] };
}

/** Replaces the present without a new undo step (the server's normalised version of an edit). */
export function replacePresent<T>(h: History<T>, next: T): History<T> {
  return { ...h, present: next };
}

export function undoHistory<T>(h: History<T>): History<T> {
  const previous = h.past[h.past.length - 1];
  if (previous === undefined) {
    return h;
  }
  return { past: h.past.slice(0, -1), present: previous, future: [h.present, ...h.future] };
}

export function redoHistory<T>(h: History<T>): History<T> {
  const next = h.future[0];
  if (next === undefined) {
    return h;
  }
  return { past: [...h.past, h.present], present: next, future: h.future.slice(1) };
}

// ---- plain wording ----

/** The director writes its reasons in English; this turns them into short sentences for people, in the active language. */
export function friendlyWhy(why: string[], kind: 'photo' | 'video'): string[] {
  const out: string[] = [];
  const push = (text: string): void => {
    if (!out.includes(text)) {
      out.push(text);
    }
  };
  for (const raw of why) {
    const w = raw.toLowerCase();
    let m: RegExpMatchArray | null;
    if (w.startsWith('ken burns') && w.includes('faces fill the frame')) {
      push(t('editor.why.facesFill'));
    } else if (w.startsWith('ken burns') && w.includes('faces')) {
      push(w.includes('zooms out') ? t('editor.why.facesOut') : w.includes('zooms in') ? t('editor.why.facesIn') : t('editor.why.facesPan'));
    } else if (w.startsWith('ken burns') && w.includes('subject')) {
      push(w.includes('zooms out') ? t('editor.why.subjectOut') : w.includes('zooms in') ? t('editor.why.subjectIn') : t('editor.why.subjectPan'));
    } else if (w.startsWith('ken burns')) {
      push(t('editor.why.motion'));
    } else if ((m = w.match(/best of (\d+) similar/))) {
      push(t('editor.why.bestOf', { count: Number(m[1]) }));
    } else if ((m = w.match(/best segment ([\d.]+)-([\d.]+) s/))) {
      push(t('editor.why.bestSegment', { from: m[1] ?? '', to: m[2] ?? '' }));
      if (w.includes('faces')) {
        push(t('editor.why.people'));
      }
      if (w.includes('sharp')) {
        push(t('editor.why.sharp'));
      }
    } else if (w.includes('widened to whole spoken')) {
      push(t('editor.why.widened'));
    } else if (w.includes('original sound kept')) {
      push(t('editor.why.soundKept'));
    } else if (w.includes('original sound muted')) {
      push(t('editor.why.soundMuted'));
    } else if (w.startsWith('shown beside')) {
      push(w.includes('previous') ? t('editor.why.pairedSecond') : t('editor.why.paired'));
    } else if (w.startsWith('joined with')) {
      push(t('editor.why.joined'));
    } else if (w.includes('added by')) {
      push(t('editor.why.addedByYou'));
    } else if (w.includes('person')) {
      push(t('editor.why.importantPeople'));
    } else {
      push(raw.charAt(0).toUpperCase() + raw.slice(1) + (raw.endsWith('.') ? '' : '.'));
    }
  }
  if (out.length === 0) {
    out.push(kind === 'photo' ? t('editor.why.chosenPhoto') : t('editor.why.chosenVideo'));
  }
  return out;
}

/** Display name of a transition in the active language ("FilmBurn" -> "Quemado de película"); unknown names fall back to a tidied version. */
export function transitionLabel(name: string): string {
  const label = LABELS[name]?.label;
  return label ? dataLabel('transition', name, label) : (USER_LABELS.get(name) ?? humanize(name.replace(/^user:/, '')));
}

/** The family ids are Spanish words stored in the preferences; show them with `transitionFamilyLabel`. */
export const TRANSITION_FAMILIES = ['3D', 'Fundidos', 'Deslizamientos', 'Zoom', 'Formas', 'Distorsión', 'Cortinillas', 'Efectos', 'Mis efectos'] as const;

/** The name of a transition family in the active language. */
export function transitionFamilyLabel(family: string): string {
  return dataLabel('transitionFamily', family, family);
}

export function transitionFamily(name: string): string {
  return name.startsWith('user:') ? 'Mis efectos' : (LABELS[name]?.family ?? 'Efectos');
}

const USER_LABELS = new Map<string, string>();

/** Names of the imported transitions ("Mis efectos"), so the picker and the storyboard can show them. */
export function registerUserLabels(items: { id: string; label: string }[]): void {
  for (const i of items) {
    USER_LABELS.set(i.id, i.label);
  }
}

/** "ZoomLeftWipe" -> "Zoom left wipe" (fallback only). */
export function humanize(name: string): string {
  const spaced = name
    .replace(/[_-]+/g, ' ')
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/\s+/g, ' ')
    .trim()
    .toLowerCase();
  return spaced.charAt(0).toUpperCase() + spaced.slice(1);
}

/** One decimal always ("5,0" / "5.0"), with the separator of the active language. */
export function seconds1(n: number): string {
  const text = f.number(n, 1);
  return /\D/.test(text.replace(/^-/, '')) ? text : `${text}${f.number(1.5, 1).charAt(1)}0`;
}

export function fileSize(bytes: number): string {
  return f.bytes(bytes);
}

export function setTiming(project: Project, timing: Film['timing']): Project {
  return withFilm(project, (film) => ({ ...film, timing }));
}

export function sameKenBurns(a: KenBurns | null | undefined, b: KenBurns | null | undefined): boolean {
  if (!a || !b) {
    return !a && !b;
  }
  const close = (p: { x: number; y: number; w: number; h: number }, q: { x: number; y: number; w: number; h: number }): boolean => Math.abs(p.x - q.x) + Math.abs(p.y - q.y) + Math.abs(p.w - q.w) + Math.abs(p.h - q.h) < 0.002;
  const av = a.via ?? [];
  const bv = b.via ?? [];
  const timed = (k: KenBurns): boolean => (k.timing ?? []).some((t) => (t.hold ?? 0) > 0 || (t.speed ?? 1) !== 1);
  return close(a.from, b.from) && close(a.to, b.to) && av.length === bv.length && av.every((v, i) => close(v, bv[i] as Rect)) && timed(a) === timed(b);
}

// ---- split, duplicate, paste (timeline, lot 6d) ----

/**
 * Next scene id in the `c001` style the server uses: one past the highest in use, as the server gives them (`ProjectEditor.NextClipId`), so the id of a scene
 * that was taken out is not given to a new one, which would pick up the texts and layers still hung on the old one.
 */
export function nextSceneId(used: Iterable<string>): string {
  let highest = 0;
  for (const id of used) {
    const number = /^c(\d+)$/.exec(id);
    highest = number ? Math.max(highest, Number(number[1])) : highest;
  }
  return `c${String(highest + 1).padStart(3, '0')}`;
}

/** Every scene id the film uses or still names: its scenes and the ones its texts and layers hang on. */
export function sceneIdsInUse(film: Film): string[] {
  const items = [...(film.textItems ?? []), ...(film.overlays ?? [])];
  return [...film.tracks.visual.map((c) => c.id), ...items.flatMap((x) => (x.clipId ? [x.clipId] : []))];
}

/** Scenes that can be cut in two: a photo or a video (maps and collages are made of other things). */
export function canSplit(clip: Clip | undefined): boolean {
  return !!clip && (clip.kind === 'photo' || clip.kind === 'video');
}

/** Shortest piece a split may leave on either side, in seconds. */
export const MIN_PIECE = 0.4;

/**
 * Cuts a scene in two at `offset` seconds after the scene begins (as it plays on the timeline). The second half starts where the first stops: for a
 * video its `in` moves on by `offset` times the speed. The cut gets a 0 s transition; the old transition goes with the second half. Texts and
 * overlays hung on the scene stay with the half they are on. Returns null when a piece would be too short.
 */
export function splitClip(project: Project, clipId: string, offset: number): { project: Project; ids: [string, string] } | null {
  const film = project.films[0];
  const index = film?.tracks.visual.findIndex((c) => c.id === clipId) ?? -1;
  const clip = film?.tracks.visual[index];
  if (!film || !clip || !canSplit(clip) || offset < MIN_PIECE || clip.duration - offset < MIN_PIECE) {
    return null;
  }
  const secondId = nextSceneId(sceneIdsInUse(film));
  const rate = clip.kind === 'video' ? sourceRate(clip) : 0;
  // A reversed video plays the end of its window first, so the first half starts further on in the file.
  const reversed = clip.kind === 'video' && !!editOf(clip).reverse && rate > 0;
  const ramp = clip.kind === 'video' ? rampOf(clip) : null;
  const u = offset / clip.duration;
  // With a speed ramp each half keeps its own piece of the curve. The ramp is forward in the file: a reversed scene plays its last piece first.
  const withRamp = (keys: ReturnType<typeof sliceRamp>): Partial<Clip> => ({ speed: undefined, stabilize: undefined, freeze: undefined, video: { ...editOf(clip), ramp: keys } });
  const firstKeys = ramp ? sliceRamp(ramp, reversed ? 1 - u : 0, reversed ? 1 : u) : null;
  const secondKeys = ramp ? sliceRamp(ramp, reversed ? 0 : u, reversed ? 1 - u : 1) : null;
  const firstIn = reversed ? (clip.in ?? 0) + (ramp ? clip.duration * rampIntegral(ramp, 1 - u) : (clip.duration - offset) * rate) : (clip.in ?? 0);
  const secondIn = reversed ? (clip.in ?? 0) : (clip.in ?? 0) + (ramp ? clip.duration * rampIntegral(ramp, u) : offset * rate);
  const first: Clip = {
    ...clip,
    duration: offset,
    durationLocked: true,
    transition: { name: clip.transition?.name ?? 'fade', duration: 0, locked: true },
    ...(clip.kind === 'video' ? { in: firstIn } : {}),
    ...(firstKeys ? withRamp(firstKeys) : {}),
  };
  const second: Clip = {
    ...clip,
    id: secondId,
    duration: clip.duration - offset,
    durationLocked: true,
    ...(clip.kind === 'video' ? { in: secondIn } : {}),
    ...(secondKeys ? withRamp(secondKeys) : {}),
  };
  const visual = [...film.tracks.visual.slice(0, index), first, second, ...film.tracks.visual.slice(index + 1)];
  // An item that follows an object keeps following it in the half it moves to (the keyframes are in source time, so they still fit).
  const rehome = <T extends { anchor: string; clipId?: string | null; start: number; track?: { clipId: string } | null }>(item: T): T =>
    item.anchor === 'clip' && item.clipId === clipId && item.start >= offset - 0.0001
      ? { ...item, clipId: secondId, start: Math.round((item.start - offset) * 100) / 100, ...(item.track?.clipId === clipId ? { track: { ...item.track, clipId: secondId } } : {}) }
      : item;
  const next: Project = {
    ...project,
    films: [
      {
        ...film,
        tracks: { ...film.tracks, visual },
        textItems: film.textItems?.map(rehome),
        overlays: film.overlays?.map(rehome),
      },
      ...project.films.slice(1),
    ],
  };
  return { project: next, ids: [clipId, secondId] };
}

/** A scene that keeps the length the person gave it, or (null) one whose length Muninn chooses. The engine puts the length itself: `durations` of `project.update`. */
export function holdLength(project: Project, clipId: string, seconds: number | null): Project {
  return mapClip(project, clipId, (c) => ({ ...c, durationLocked: seconds !== null }));
}

/** An edit after which the engine has to give some scenes a length: seconds on screen by scene (`durations` of `project.update`; null = it chooses again). */
export interface TimedEdit {
  project: Project;
  durations: Record<string, number | null>;
}

/** The same length for several scenes, or (null) the one Muninn chooses. */
export function setLength(project: Project, ids: readonly string[], seconds: number | null): TimedEdit {
  return { project: ids.reduce((acc, id) => holdLength(acc, id, seconds), project), durations: Object.fromEntries(ids.map((id) => [id, seconds])) };
}

/** Cuts a scene in two (see `splitClip`); both halves keep the length they are left with. */
export function splitScene(project: Project, clipId: string, offset: number): (TimedEdit & { ids: [string, string] }) | null {
  const done = splitClip(project, clipId, offset);
  if (!done) {
    return null;
  }
  const film = done.project.films[0]!;
  return { ...done, durations: Object.fromEntries(done.ids.map((id) => [id, visibleSeconds(film, film.tracks.visual.findIndex((c) => c.id === id))])) };
}

/** A still photo taken from a video (see the `video.still` method). */
export interface StillPhoto {
  path: string;
  width: number;
  height: number;
}

/**
 * Freezes the frame `offset` seconds after the scene begins: the scene is cut there (see `splitClip`) and the still photo of that frame is put between the
 * two halves for `seconds`. Near the start of the scene the still goes before it, near the end after it (and takes over the scene's transition).
 * Returns null for anything but a video.
 */
export function freezeFrame(project: Project, clipId: string, offset: number, still: StillPhoto, seconds: number): { project: Project; ids: string[]; durations: Record<string, number> } | null {
  const film = project.films[0];
  const clip = film?.tracks.visual.find((c) => c.id === clipId);
  if (!film || !clip || clip.kind !== 'video') {
    return null;
  }
  const ids: string[] = [];
  let working = project;
  const atStart = offset < MIN_PIECE;
  if (!atStart && clip.duration - offset >= MIN_PIECE) {
    const cut = splitClip(project, clipId, offset);
    if (!cut) {
      return null;
    }
    working = cut.project;
    ids.push(cut.ids[1]);
  }
  const visual = working.films[0]!.tracks.visual;
  const at = visual.findIndex((c) => c.id === clipId);
  const stillId = nextSceneId(sceneIdsInUse(working.films[0]!));
  let transition: Transition = { name: clip.transition?.name ?? 'fade', duration: 0, locked: true };
  let next = visual;
  const carried = visual[at]!.transition;
  if (!atStart && carried && carried.duration > 0) {
    // Frozen at the end: the still takes over the transition into the next scene and the video cuts straight to it.
    transition = carried;
    next = visual.map((c, i) => (i === at ? { ...c, transition: { ...carried, duration: 0, locked: true } } : c));
  }
  const length = Math.round(seconds * 100) / 100;
  const photo: Clip = {
    id: stillId,
    kind: 'photo',
    source: still.path,
    sourceWidth: still.width,
    sourceHeight: still.height,
    duration: length,
    durationLocked: true,
    fit: clip.fit,
    locked: true,
    volume: 0,
    why: [t('editor.why.frozenByYou')],
    takenAt: clip.takenAt,
    place: clip.place,
    transition,
  };
  const insertAt = atStart ? at : at + 1;
  const withStill = [...next.slice(0, insertAt), photo, ...next.slice(insertAt)];
  ids.push(stillId);
  return {
    project: { ...working, films: [{ ...working.films[0]!, tracks: { ...working.films[0]!.tracks, visual: withStill } }, ...working.films.slice(1)] },
    ids,
    durations: { [stillId]: length },
  };
}

/** The texts and overlays hung on scenes (they travel with a copy of the scene). Automatic texts (chapter captions, subtitles) are made again by themselves. */
export interface SceneItems {
  texts: TextItem[];
  overlays: OverlayItem[];
}

/** What is anchored to the given scenes, as it is now. */
export function sceneItems(film: Film, ids: readonly string[]): SceneItems {
  const chosen = new Set(ids);
  const hung = <T extends { anchor: string; clipId?: string | null }>(item: T): boolean => item.anchor === 'clip' && !!item.clipId && chosen.has(item.clipId);
  return { texts: (film.textItems ?? []).filter((t) => hung(t) && !t.auto), overlays: (film.overlays ?? []).filter(hung) };
}

function nextFreeId(prefix: string, used: Iterable<string>): string {
  const taken = new Set(used);
  for (let n = 1; ; n++) {
    const id = `${prefix}${String(n).padStart(3, '0')}`;
    if (!taken.has(id)) {
      return id;
    }
  }
}

/**
 * Copies of scenes (new ids) placed right after the scene `afterId` (or at the end). With `items`, the texts and overlays that hang on the originals
 * are copied too, hung on the new scenes (a copy that follows an object of its scene follows it in the copy).
 */
export function pasteClips(project: Project, copies: Clip[], afterId: string | null, items?: SceneItems): { project: Project; ids: string[] } {
  const film = project.films[0];
  if (!film || copies.length === 0) {
    return { project, ids: [] };
  }
  const used = new Set(sceneIdsInUse(film));
  const renamed = new Map<string, string>();
  const made = copies.map((c) => {
    const id = nextSceneId(used);
    used.add(id);
    renamed.set(c.id, id);
    return { ...c, id, transition: c.transition ?? { name: 'fade', duration: 0.8 } };
  });
  const at = afterId ? film.tracks.visual.findIndex((c) => c.id === afterId) : -1;
  const index = at < 0 ? film.tracks.visual.length : at + 1;
  const visual = [...film.tracks.visual.slice(0, index), ...made, ...film.tracks.visual.slice(index)];
  const move = <T extends { clipId?: string | null; track?: { clipId: string } | null }>(item: T): T => ({
    ...item,
    clipId: item.clipId ? (renamed.get(item.clipId) ?? item.clipId) : item.clipId,
    ...(item.track ? { track: { ...item.track, clipId: renamed.get(item.track.clipId) ?? item.track.clipId } } : {}),
  });
  let textItems = film.textItems;
  let overlays = film.overlays;
  if (items && (items.texts.length > 0 || items.overlays.length > 0)) {
    const textIds = new Set((film.textItems ?? []).map((t) => t.id));
    textItems = [
      ...(film.textItems ?? []),
      ...items.texts
        .filter((t) => !!t.clipId && renamed.has(t.clipId))
        .map((t) => {
          const id = nextFreeId('t', textIds);
          textIds.add(id);
          return { ...move(t), id, path: null };
        }),
    ];
    const overlayIds = new Set((film.overlays ?? []).map((o) => o.id));
    overlays = [
      ...(film.overlays ?? []),
      ...items.overlays
        .filter((o) => !!o.clipId && renamed.has(o.clipId))
        .map((o) => {
          const id = nextFreeId('o', overlayIds);
          overlayIds.add(id);
          return { ...move(o), id, path: null };
        }),
    ];
  }
  return {
    project: { ...project, films: [{ ...film, tracks: { ...film.tracks, visual }, ...(textItems ? { textItems } : {}), ...(overlays ? { overlays } : {}) }, ...project.films.slice(1)] },
    ids: made.map((c) => c.id),
  };
}

/** Duplicates the given scenes (in film order) right after the last of them. */
export function duplicateClips(project: Project, ids: string[]): { project: Project; ids: string[] } {
  const film = project.films[0];
  if (!film) {
    return { project, ids: [] };
  }
  const picked = new Set(ids);
  const chosen = film.tracks.visual.filter((c) => picked.has(c.id));
  return pasteClips(project, chosen, chosen[chosen.length - 1]?.id ?? null, sceneItems(film, ids));
}

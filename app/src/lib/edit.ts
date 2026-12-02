import labelsEs from 'muninn-renderer/transition-labels';
import type { Clip, Film, KenBurns, OverlayItem, Project, Song, TextItem, Transition } from './types';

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
  return withClips(project, (clips) => clips.map((c) => (c.id === id ? change(c) : c)));
}

/** Takes scenes out of the film; they go to the "left out" list so they can be brought back. */
export function removeClips(project: Project, ids: string[]): Project {
  const gone = new Set(ids);
  const film = project.films[0];
  if (!film || film.tracks.visual.length - gone.size < 1) {
    return project;
  }
  const removed = film.tracks.visual.filter((c) => gone.has(c.id));
  return withFilm(project, (f) => ({
    ...f,
    tracks: { ...f.tracks, visual: f.tracks.visual.filter((c) => !gone.has(c.id)) },
    excluded: [...f.excluded.filter((e) => !removed.some((c) => c.source === e.source)), ...removed.filter((c) => c.kind !== 'collage').map((c) => ({ source: c.source, kind: c.kind, reasons: [REMOVED_BY_USER] }))],
  }));
}

/** New clip order from a list of ids (clips that are not in the list keep their relative place at the end). */
export function orderClips(project: Project, ids: string[]): Project {
  return withClips(project, (clips) => {
    const byId = new Map(clips.map((c) => [c.id, c]));
    const ordered = ids.map((id) => byId.get(id)).filter((c): c is Clip => !!c);
    const rest = clips.filter((c) => !ids.includes(c.id));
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
  const automatic = project.name === before || project.name === 'Mi película' || !project.name;
  return automatic && after && after !== project.name ? setName(next, after) : next;
}

export function setName(project: Project, name: string): Project {
  const clean = name.trim() || 'Mi película';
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

// ---- plain-Spanish wording ----

/** The director writes its reasons in English; this turns them into short Spanish sentences for people. */
export function friendlyWhy(why: string[], kind: 'photo' | 'video'): string[] {
  const out: string[] = [];
  const push = (t: string): void => {
    if (!out.includes(t)) {
      out.push(t);
    }
  };
  for (const raw of why) {
    const w = raw.toLowerCase();
    let m: RegExpMatchArray | null;
    if (w.startsWith('ken burns') && w.includes('faces fill the frame')) {
      push('Las caras llenan el plano, así que se queda quieta.');
    } else if (w.startsWith('ken burns') && w.includes('faces')) {
      push(w.includes('zooms out') ? 'Se aleja desde las caras para que no se corte a nadie.' : w.includes('zooms in') ? 'Se acerca despacio a las caras.' : 'Se mueve hacia las caras sin cortar a nadie.');
    } else if (w.startsWith('ken burns') && w.includes('subject')) {
      push(w.includes('zooms out') ? 'Se aleja desde lo más importante de la foto.' : w.includes('zooms in') ? 'Se acerca a lo más importante de la foto.' : 'Se mueve hacia lo más importante de la foto.');
    } else if (w.startsWith('ken burns')) {
      push('Lleva un pequeño movimiento para darle vida.');
    } else if ((m = w.match(/best of (\d+) similar/))) {
      push(`Era la mejor de ${m[1]} fotos muy parecidas.`);
    } else if ((m = w.match(/best segment ([\d.]+)-([\d.]+) s/))) {
      push(`Es el mejor momento del vídeo (de ${m[1]} a ${m[2]} s).`);
      if (w.includes('faces')) {
        push('Se ve gente en la imagen.');
      }
      if (w.includes('sharp')) {
        push('Se ve nítido y estable.');
      }
    } else if (w.includes('widened to whole spoken')) {
      push('Se ha ampliado para no cortar a nadie a media frase.');
    } else if (w.includes('original sound kept')) {
      push('Mantiene su sonido original porque hay voces; la música baja mientras habla.');
    } else if (w.includes('original sound muted')) {
      push('Sin sonido original, porque no hay nadie hablando.');
    } else if (w.includes('added by')) {
      push('La añadiste tú.');
    } else if (w.includes('person')) {
      push('Sale gente importante de tu película.');
    } else {
      push(raw.charAt(0).toUpperCase() + raw.slice(1) + (raw.endsWith('.') ? '' : '.'));
    }
  }
  if (out.length === 0) {
    out.push(kind === 'photo' ? 'Muninn la ha elegido por su calidad y por cómo encaja en la historia.' : 'Muninn ha elegido este vídeo por cómo encaja en la historia.');
  }
  return out;
}

/** Spanish display name of a transition ("FilmBurn" -> "Quemado de película"); unknown names fall back to a tidied version. */
export function transitionLabel(name: string): string {
  return LABELS[name]?.label ?? USER_LABELS.get(name) ?? humanize(name.replace(/^user:/, ''));
}

export const TRANSITION_FAMILIES = ['3D', 'Fundidos', 'Deslizamientos', 'Zoom', 'Formas', 'Distorsión', 'Efectos', 'Mis efectos'] as const;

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

export function seconds1(n: number): string {
  return n.toFixed(1).replace('.', ',');
}

export function fileSize(bytes: number): string {
  if (bytes >= 1e9) {
    return `${(bytes / 1e9).toFixed(1).replace('.', ',')} GB`;
  }
  return `${Math.max(1, Math.round(bytes / 1e6))} MB`;
}

export function setTiming(project: Project, timing: Film['timing']): Project {
  return withFilm(project, (film) => ({ ...film, timing }));
}

export function sameKenBurns(a: KenBurns | null | undefined, b: KenBurns | null | undefined): boolean {
  if (!a || !b) {
    return !a && !b;
  }
  const close = (p: { x: number; y: number; w: number; h: number }, q: { x: number; y: number; w: number; h: number }): boolean => Math.abs(p.x - q.x) + Math.abs(p.y - q.y) + Math.abs(p.w - q.w) + Math.abs(p.h - q.h) < 0.002;
  return close(a.from, b.from) && close(a.to, b.to);
}

// ---- split, duplicate, paste (timeline, lot 6d) ----

/** Next free scene id in the `c001` style the server uses. */
export function nextSceneId(used: Iterable<string>): string {
  const taken = new Set(used);
  for (let n = 1; ; n++) {
    const id = `c${String(n).padStart(3, '0')}`;
    if (!taken.has(id)) {
      return id;
    }
  }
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
  const secondId = nextSceneId(film.tracks.visual.map((c) => c.id));
  const speed = clip.speed ?? 1;
  const first: Clip = { ...clip, duration: offset, durationLocked: true, transition: { name: clip.transition?.name ?? 'fade', duration: 0, locked: true } };
  const second: Clip = {
    ...clip,
    id: secondId,
    duration: clip.duration - offset,
    durationLocked: true,
    ...(clip.kind === 'video' ? { in: (clip.in ?? 0) + offset * speed } : {}),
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

/** The texts and overlays hung on scenes (they travel with a copy of the scene). Automatic texts (chapter captions, subtitles) are made again by themselves. */
export interface SceneItems {
  texts: TextItem[];
  overlays: OverlayItem[];
}

/** What is anchored to the given scenes, as it is now. */
export function sceneItems(film: Film, ids: readonly string[]): SceneItems {
  const hung = <T extends { anchor: string; clipId?: string | null }>(item: T): boolean => item.anchor === 'clip' && !!item.clipId && ids.includes(item.clipId);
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
  const used = new Set(film.tracks.visual.map((c) => c.id));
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
  const chosen = film.tracks.visual.filter((c) => ids.includes(c.id));
  return pasteClips(project, chosen, chosen[chosen.length - 1]?.id ?? null, sceneItems(film, ids));
}

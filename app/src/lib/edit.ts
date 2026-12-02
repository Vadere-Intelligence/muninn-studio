import labelsEs from 'muninn-renderer/transition-labels';
import type { Clip, Film, KenBurns, Project, Song, Transition } from './types';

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

/** Default film name from the opening slide ("Maracaibo · 2006–2026"). Same rule as `IntroText.Title` in Muninn.Core: one source for the header and the slide. */
export function introTitle(intro: IntroLike): string | null {
  if (!intro || intro.enabled === false) {
    return null;
  }
  const parts = [intro.place, intro.date].map((p) => p?.trim()).filter((p): p is string => !!p);
  return parts.length > 0 ? parts.join(' · ') : null;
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
  return LABELS[name]?.label ?? humanize(name);
}

export const TRANSITION_FAMILIES = ['Fundidos', 'Deslizamientos', 'Zoom', 'Formas', 'Distorsión', 'Efectos'] as const;

export function transitionFamily(name: string): string {
  return LABELS[name]?.family ?? 'Efectos';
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

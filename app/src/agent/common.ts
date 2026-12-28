// What the rules of several areas share: finding the scenes the agent names. The types and the ranges of the arguments are checked by the engine's agent
// server before they get here (the schema of each action); here, what depends on the film.
import { hostIdOf, sceneClips } from '@/lib/pair';
import { placeWords } from '@/lib/places';
import type { Clip, Film, OverlayItem, Project, TextItem } from '@/lib/types';
import { RuleError } from './rule';

export function filmOf(project: Project | null): Film {
  const film = project?.films[0];
  if (!film) {
    throw new RuleError('no-section');
  }
  return film;
}

/** A scene by its id; the right photo of a diptych is `<id>#pair`, a scene of its own as in the editor. */
export function sceneOf(film: Film, id: unknown): Clip {
  const clip = sceneClips(film).find((c) => c.id === id);
  if (!clip) {
    throw new RuleError('no-scene', { scene: String(id) });
  }
  return clip;
}

/** The scene that a text, a layer or a small map goes on: that of a diptych, not one of its photos. */
export const hostOf = (film: Film, id: unknown): string => hostIdOf(sceneOf(film, id).id);

/** What hangs from a scene that was taken out stays in the project, and nobody sees it until the scene comes back. */
export function isInFilm(film: Film, item: { anchor?: string; clipId?: string | null }): boolean {
  return item.anchor !== 'clip' || !item.clipId || film.tracks.visual.some((c) => c.id === item.clipId);
}

export const withoutScene = (film: Film, items: { id: string; anchor?: string; clipId?: string | null }[]): string[] | undefined => {
  const ids = items.filter((x) => !isInFilm(film, x)).map((x) => x.id);
  return ids.length > 0 ? ids : undefined;
};

/** The scenes named, once each and in the order of the film. */
export function sceneIds(film: Film, ids: unknown): string[] {
  const asked = Array.isArray(ids) ? (ids as unknown[]) : [];
  const known = new Set(film.tracks.visual.map((c) => c.id));
  const missing = asked.find((id) => !known.has(String(id)));
  if (missing !== undefined || asked.length === 0) {
    throw new RuleError('no-scene', { scene: String(missing ?? '') });
  }
  const wanted = new Set(asked);
  return film.tracks.visual.filter((c) => wanted.has(c.id)).map((c) => c.id);
}

/** The scene, when it is a photo or a video as asked. */
export function sceneOfKind(film: Film, id: unknown, ...kinds: Clip['kind'][]): Clip {
  const clip = sceneOf(film, id);
  if (!kinds.includes(clip.kind)) {
    throw new RuleError(kinds.length === 1 && kinds[0] === 'photo' ? 'photo-only' : kinds.length === 1 && kinds[0] === 'video' ? 'video-only' : 'photo-or-video-only', { scene: clip.id });
  }
  return clip;
}

export function textOf(film: Film, id: unknown): TextItem {
  const item = film.textItems?.find((x) => x.id === id);
  if (!item) {
    throw new RuleError('no-text', { text: String(id) });
  }
  return item;
}

export function layerOf(film: Film, id: unknown): OverlayItem {
  const item = film.overlays?.find((x) => x.id === id);
  if (!item) {
    throw new RuleError('no-layer', { layer: String(id) });
  }
  return item;
}

/** The item at a position counted from 1, as the lists of the agent count. */
export function itemAt<T>(list: readonly T[] | null | undefined, position: unknown, what: 'mask' | 'stroke' | 'removal' | 'face' | 'chapter' | 'stop' | 'place'): T {
  const item = list?.[Number(position) - 1];
  if (item === undefined) {
    throw new RuleError('no-item', { what, position: Number(position), count: list?.length ?? 0 });
  }
  return item;
}

/** A number as an answer shows it. */
export const short = (value: number, digits = 3): number => Number(value.toFixed(digits));

/** Without the fields that say nothing, for a shorter answer. */
export function compact<T extends object>(value: T): Partial<T> {
  return Object.fromEntries(Object.entries(value).filter(([, v]) => v !== null && v !== undefined)) as Partial<T>;
}

/** When each scene begins, in seconds of the film, as the engine has worked out (`starts` of the arguments). */
export function startsOf(args: Record<string, unknown>): Map<string, number> {
  return new Map(((args.starts as { scene: string; seconds: number }[] | undefined) ?? []).map((s) => [s.scene, s.seconds]));
}

/**
 * A text or a layer that has been given another time has to be somewhere the film gets to, and on the scene of what it follows: anywhere else it would be
 * written in the film and never seen where it should be.
 */
export function requireSeen(before: TextItem | OverlayItem | null, item: TextItem | OverlayItem, starts: Map<string, number>, filmSeconds: number): void {
  if (before && before.anchor === item.anchor && before.clipId === item.clipId && before.start === item.start) {
    return;
  }
  if (item.track?.keyframes.length && (item.anchor !== 'clip' || item.clipId !== item.track.clipId)) {
    throw new RuleError('follows-something', { item: item.id });
  }
  const at = item.anchor === 'clip' && item.clipId ? (starts.get(item.clipId) ?? 0) + item.start : item.start;
  if (item.anchor !== 'end' && at >= filmSeconds) {
    throw new RuleError('outside-film', { seconds: short(filmSeconds, 2), at: short(at, 2) });
  }
}

/** The places the film knows by name: those of its scenes, its chapters and its maps, with their regions and countries. */
function namesOfPlaces(film: Film): string[] {
  const names = [
    ...film.tracks.visual.flatMap((c) => [c.place, c.pair?.place].flatMap((p) => [p?.name, p?.region, p?.country]).concat((c.map?.stops ?? []).map((s) => s.label))),
    ...film.chapters.map((c) => c.title),
    film.intro?.place,
  ];
  return [...new Set(names.filter((n): n is string => !!n?.trim()).flatMap(placeWords).map((n) => n.toLocaleLowerCase()))];
}

/** Words of the film, line by line; those that name one of its places (or are one, `isPlace`) apart, for the engine gives them only if the person allows it. */
export interface Told {
  lines?: string[];
  namingAPlace?: string[];
  namesAPlace?: true;
}

/**
 * @param typed What the agent has written in the film, by where (`TypedTexts` of the server). That is told whether it names a place or not: told apart, a guess
 * that was written and looked at would say which places the film has.
 */
export function teller(film: Film, typed: unknown): (words: string, where?: string | null, isPlace?: boolean) => Told {
  const places = namesOfPlaces(film);
  const own = (typed ?? {}) as Record<string, string[] | undefined>;
  return (words, where = null, isPlace = false) => {
    const lines = words.split('\n');
    if (where && own[`${film.id}/${where}`]?.includes(words.trim())) {
      return { lines };
    }
    return isPlace || places.some((p) => words.toLocaleLowerCase().includes(p)) ? { namingAPlace: lines, namesAPlace: true } : { lines };
  };
}

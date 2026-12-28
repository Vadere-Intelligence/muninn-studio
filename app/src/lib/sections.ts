// «Secciones»: each film of the project is a section, with its own photos, music and style. The document is the whole project; the editor and the engine work
// on one section at a time, seen as a project of a single film. With one film the document and its view are the same object, and nothing here changes it.
import { pasteClips, sceneItems } from './edit';
import { t } from './i18n';
import { deepEqual } from './merge';
import type { Film, Project } from './types';

/** Version of a project of one film, and of one with sections (an older Muninn asks to be updated instead of opening only the first). */
export const FILM_VERSION = 1;
export const SECTIONS_VERSION = 2;

/** The last view made of each film: while neither the film nor what belongs to the whole project changes, it goes on being that object. */
const views = new WeakMap<Film, Project>();
const plain = new WeakMap<Film, Film>();

function withoutStyle(film: Film): Film {
  if (film.style === undefined) {
    return film;
  }
  let own = plain.get(film);
  if (!own) {
    const { style: _style, ...rest } = film;
    own = rest;
    plain.set(film, own);
  }
  return own;
}

/** The document with the version it needs, and a style of its own only in the films that share it with others. */
function settled(doc: Project): Project {
  if (doc.films.length === 1) {
    const only = doc.films[0]!;
    return { ...doc, version: FILM_VERSION, style: only.style ?? doc.style, films: [withoutStyle(only)] };
  }
  return { ...doc, version: SECTIONS_VERSION };
}

export function hasSection(doc: Project, id: string): boolean {
  return doc.films.some((f) => f.id === id);
}

/**
 * One section as a project of its own: its film alone, its style and its name as the project's. It is the same object until something of it changes (the
 * editor compares projects by identity), also when another section does.
 */
export function viewOf(doc: Project, id: string): Project {
  if (doc.films.length <= 1) {
    return doc;
  }
  const film = doc.films.find((f) => f.id === id) ?? doc.films[0]!;
  const view: Project = { ...doc, version: FILM_VERSION, name: film.name, style: film.style ?? doc.style, films: [withoutStyle(film)] };
  const last = views.get(film);
  if (last && sameFields(last, view)) {
    return last;
  }
  views.set(film, view);
  return view;
}

/** The same fields with the very same values; the only film is compared, not the list it is in. */
function sameFields(a: Project, b: Project): boolean {
  const keys = Object.keys(a) as (keyof Project)[];
  return keys.length === Object.keys(b).length && keys.every((k) => (k === 'films' ? a.films[0] === b.films[0] : a[k] === b[k]));
}

/** The sections that have something to show, as projects of their own: what an export of the whole film is made of. */
export function filledViews(doc: Project): Project[] {
  return doc.films.filter((f) => f.tracks.visual.length > 0).map((f) => viewOf(doc, f.id));
}

/** Two views of a section with nothing different in it: what changed in the document meanwhile was another section. */
export function sameView(a: Project, b: Project): boolean {
  return a === b || (a.films[0] === b.films[0] && deepEqual({ ...a, films: [] }, { ...b, films: [] }));
}

/**
 * The document with a section as `view` has it. The other sections are not touched; what belongs to the whole project (its shape, the clocks of the
 * cameras) is taken from the view, and its name stays. A section that is no longer in the document changes nothing.
 */
export function putBack(doc: Project, id: string, view: Project): Project {
  const film = view.films[0];
  if (!film || !hasSection(doc, id) || view === viewOf(doc, id)) {
    return doc;
  }
  if (doc.films.length === 1) {
    return view;
  }
  const old = doc.films.find((f) => f.id === id)!;
  const { version: _version, name: _name, style, films: _films, ...shared } = view;
  const next: Film = old.style == null && style === doc.style ? { ...film, id } : { ...film, id, style };
  return { ...shared, version: SECTIONS_VERSION, name: doc.name, style: doc.style, films: doc.films.map((f) => (f.id === id ? next : f)) };
}

/** An id that was never used: that of a section taken out must not come back, or a late answer for the old one would land in the new one. */
export function newSectionId(): string {
  return `film-${crypto.randomUUID().slice(0, 8)}`;
}

type WithDevices = Project & { devices?: { key: string }[]; deviceFiles?: { path: string }[] };

function joinBy<T>(a: T[] | undefined, b: T[] | undefined, key: (x: T) => string): T[] | undefined {
  if (!a || !b) {
    return a ?? b;
  }
  const known = new Set(a.map(key));
  return [...a, ...b.filter((x) => !known.has(key(x)))];
}

/**
 * The document with the film of another project (just made, or a saved one) as its last section, called `name`. Its style goes with it, and so do the clocks
 * of its cameras; the clock the document already has for a camera stays.
 */
export function addSection(doc: Project, added: Project, name: string): { doc: Project; id: string } {
  const film = added.films[0]!;
  const id = newSectionId();
  // every section says its style from now on, so changing the one of another never reaches it
  const films = doc.films.map((f) => (f.style == null ? { ...f, style: doc.style } : f));
  const own: Film = { ...film, id, name, style: film.style ?? added.style };
  const mine = doc as WithDevices;
  const theirs = added as WithDevices;
  const devices = joinBy(mine.devices, theirs.devices, (d) => d.key);
  const deviceFiles = joinBy(mine.deviceFiles, theirs.deviceFiles, (d) => d.path);
  return { doc: settled({ ...doc, ...(devices ? { devices } : {}), ...(deviceFiles ? { deviceFiles } : {}), films: [...films, own] }), id };
}

/**
 * The name of a new section: the first of `names` that says something and that no other section has, or its number. `generic` is what a film without a name of its
 * own is called: two sections with it could not be told apart.
 */
export function newSectionName(doc: Project, names: readonly (string | null | undefined)[], generic: string, fallback: (number: number) => string): string {
  const same = (a: string, b: string): boolean => a.localeCompare(b, undefined, { sensitivity: 'base' }) === 0;
  const taken = (name: string): boolean => same(name, generic) || doc.films.some((f) => same(f.name?.trim() ?? '', name));
  const said = names.map((n) => n?.trim() ?? '').find((n) => n !== '' && !taken(n));
  if (said) {
    return said;
  }
  let number = doc.films.length + 1;
  while (taken(fallback(number))) {
    number++;
  }
  return fallback(number);
}

/**
 * The document with every film of another project (just made, or a saved one) as its last sections, each with a name that tells it apart: its own, that of the
 * `folder` it was made of or its number. `section` is the first of them.
 */
export function addFilms(doc: Project, made: Project, folder: string | null = null): { doc: Project; section: string } {
  let next = doc;
  let section = '';
  for (const film of made.films) {
    const view = viewOf(made, film.id);
    const name = newSectionName(next, [view.name, folder], t('misc.app.defaultFilmName'), (number) => t('sections.defaultName', { number }));
    const added = addSection(next, view, name);
    next = added.doc;
    section ||= added.id;
  }
  return { doc: next, section };
}

/** What the sections of a film are called when they are told apart: its name, or its place when it has none. */
export function sectionName(doc: Project, id: string, fallback: (number: number) => string): string {
  const at = doc.films.findIndex((f) => f.id === id);
  return doc.films[at]?.name?.trim() || fallback(at + 1);
}

/**
 * The files that are missing in the whole document, when only those of one section (`view`) are known again: the ones of the other sections stay. A list with
 * the same files is the very same object.
 */
export function mergeMissing(old: string[], now: readonly string[], view: Project): string[] {
  const here = new Set<string>();
  const look = (value: unknown): void => {
    if (typeof value === 'string') {
      here.add(value);
    } else if (value && typeof value === 'object') {
      Object.values(value).forEach(look);
    }
  };
  look(view.films);
  const next = [...new Set([...old.filter((f) => !here.has(f)), ...now])];
  return next.length === old.length && next.every((f, i) => f === old[i]) ? old : next;
}

/** The document without a section; the last one is never taken out. */
export function removeSection(doc: Project, id: string): Project {
  return doc.films.length <= 1 || !hasSection(doc, id) ? doc : settled({ ...doc, films: doc.films.filter((f) => f.id !== id) });
}

export function renameSection(doc: Project, id: string, name: string): Project {
  const clean = name.trim();
  const film = doc.films.find((f) => f.id === id);
  return !clean || !film || film.name === clean ? doc : { ...doc, films: doc.films.map((f) => (f.id === id ? { ...f, name: clean } : f)) };
}

/** The document with a section `by` places further on (negative: earlier). */
export function moveSection(doc: Project, id: string, by: number): Project {
  const from = doc.films.findIndex((f) => f.id === id);
  const to = Math.max(0, Math.min(doc.films.length - 1, from + by));
  if (from < 0 || to === from) {
    return doc;
  }
  const films = doc.films.filter((f) => f.id !== id);
  films.splice(to, 0, doc.films[from]!);
  return { ...doc, films };
}

/** The section to show when `id` is gone from `after`: the one that took its place, or the last one. */
export function neighbour(before: Project, after: Project, id: string): string {
  const at = before.films.findIndex((f) => f.id === id);
  return after.films[Math.max(0, Math.min(at, after.films.length - 1))]!.id;
}

/**
 * The section that an undo or a redo changed, so the editor can show it: one that was not there before, the one on screen when it is among them, otherwise the
 * first one that is different. When only the order or the project changed, or a section went away, the one on screen stays (or its neighbour).
 */
export function changedSection(before: Project, after: Project, shown: string): string {
  const differs = (id: string): boolean => {
    const now = after.films.find((f) => f.id === id);
    return !!now && !deepEqual(before.films.find((f) => f.id === id), now);
  };
  const back = after.films.find((f) => !hasSection(before, f.id));
  if (back) {
    return back.id;
  }
  if (!hasSection(after, shown)) {
    return after.films.find((f) => differs(f.id))?.id ?? neighbour(before, after, shown);
  }
  return differs(shown) ? shown : (after.films.find((f) => differs(f.id))?.id ?? shown);
}

/**
 * Moves scenes to the end of another section, with the texts and layers that hang on them. Null when it cannot be done: no such scenes, or they are all the
 * scenes of the section (taking the section out is asked for on its own). Both sections have to be fitted again afterwards.
 */
export function moveScenes(doc: Project, from: string, ids: readonly string[], to: string): Project | null {
  const source = doc.films.find((f) => f.id === from);
  const wanted = new Set(ids);
  const clips = source?.tracks.visual.filter((c) => wanted.has(c.id)) ?? [];
  if (!source || from === to || !hasSection(doc, to) || clips.length === 0 || clips.length === source.tracks.visual.length) {
    return null;
  }
  const moving = clips.map((c) => c.id);
  const items = sceneItems(source, moving);
  const gone = new Set<object>([...items.texts, ...items.overlays]);
  const left: Film = {
    ...source,
    tracks: { ...source.tracks, visual: source.tracks.visual.filter((c) => !wanted.has(c.id)) },
    ...(source.textItems ? { textItems: source.textItems.filter((x) => !gone.has(x)) } : {}),
    ...(source.overlays ? { overlays: source.overlays.filter((x) => !gone.has(x)) } : {}),
  };
  const target = pasteClips(viewOf(doc, to), clips, null, items).project;
  return putBack({ ...doc, films: doc.films.map((f) => (f.id === from ? left : f)) }, to, target);
}

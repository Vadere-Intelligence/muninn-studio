import { TEXT_TEMPLATES, type TextItem } from 'muninn-renderer';
import { f, getLocale, t } from './i18n';
import type { Clip, Film, Project } from './types';

export interface TextTemplate {
  id: string;
  name: string;
  group: string;
  kind: string;
  text: string;
  duration: number;
  item: Partial<TextItem>;
}

export const TEMPLATES = (TEXT_TEMPLATES as unknown as { templates: TextTemplate[] }).templates;
export const TEMPLATE_GROUPS = [...new Set(TEMPLATES.map((t) => t.group))];

export function templateById(id: string | null | undefined): TextTemplate | undefined {
  return TEMPLATES.find((t) => t.id === id);
}

/** Defaults of every field, as `TextItem` has them in Muninn.Core (the template only lists what differs). */
export const BASE_ITEM: Omit<TextItem, 'id' | 'text'> = {
  anchor: 'clip',
  clipId: null,
  start: 0,
  duration: 4,
  font: 'Plus Jakarta Sans',
  weight: 700,
  italic: false,
  size: 0.07,
  color: '#ffffff',
  opacity: 1,
  uppercase: false,
  tracking: 0,
  lineHeight: 1.15,
  align: 'center',
  outline: 0,
  outlineColor: '#000000',
  shadow: 0.6,
  boxColor: null,
  boxOpacity: 0.55,
  boxPadding: 0.5,
  boxRadius: 0.25,
  barColor: null,
  scrim: 0,
  secondary: null,
  x: 0.5,
  y: 0.5,
  maxWidth: 0.9,
  animation: { in: 'fade', inSeconds: 0.7, out: 'fade', outSeconds: 0.5, emphasis: 'none', easing: 'ease-out' },
  template: null,
  auto: null,
  locked: false,
};

/** An item with the look of a template (same rule as `TextTemplates.Create` in Muninn.Core). */
export function itemFromTemplate(templateId: string, id: string, anchor: Pick<TextItem, 'anchor' | 'clipId' | 'start'>, text?: string): TextItem {
  const t = templateById(templateId) ?? TEMPLATES[0]!;
  return {
    ...BASE_ITEM,
    ...t.item,
    animation: { ...BASE_ITEM.animation, ...(t.item.animation ?? {}) },
    id,
    text: text ?? t.text,
    duration: t.duration,
    template: t.id,
    anchor: anchor.anchor,
    clipId: anchor.clipId ?? null,
    start: anchor.start,
  } as TextItem;
}

/** What Muninn knows about a scene that a title can say: its place and when it was taken. */
interface SceneFacts {
  place: string | null;
  /** «12 de agosto de 2025». */
  day: string | null;
  /** «agosto de 2025». */
  month: string | null;
  year: string | null;
}

function factsOf(clip: Clip | null | undefined): SceneFacts {
  const place = clip?.place?.name?.trim() || null;
  const when = clip?.takenAt ? new Date(clip.takenAt) : null;
  const known = when !== null && !Number.isNaN(when.getTime());
  return {
    place,
    day: known ? f.date(when, 'long') : null,
    month: known ? new Intl.DateTimeFormat(getLocale() === 'en' ? 'en-GB' : 'es-ES', { month: 'long', year: 'numeric' }).format(when) : null,
    year: known ? String(when.getFullYear()) : null,
  };
}

const upperFirst = (s: string): string => (s ? s.charAt(0).toUpperCase() + s.slice(1) : s);

/** Templates whose example names a place, a person or a date: a new text of them says what Muninn knows about the scene instead (empty when it knows nothing). */
const FROM_SCENE: Record<string, (x: SceneFacts) => string> = {
  'lower-third-classic': (x) => [x.place, x.day].filter(Boolean).join('\n'),
  postcard: (x) => (x.place ? t('text.sample.greetings', { place: x.place }) : ''),
  'route-tag': (x) => x.place ?? '',
  destination: (x) => [x.place, x.year].filter(Boolean).join('\n'),
  'name-date': (x) => x.day ?? '',
  'big-day': (x) => x.day ?? '',
  'minimal-line': (x) => [x.place, x.month].filter(Boolean).join(', '),
  corner: (x) => upperFirst(x.month ?? ''),
  'cinema-title': (x) => x.year ?? '',
  typewriter: (x) => [x.place, x.day].filter(Boolean).join(', '),
};

/**
 * The words a new text starts with: for a template whose example is a place or a date («Gijón · 12 de agosto de 2025»), the scene's own place
 * and date, so nothing made up ends up in the film; for the others («¡Felicidades!», «Fin») the template's words.
 */
export function startingText(templateId: string, clip: Clip | null | undefined): string {
  const rule = FROM_SCENE[templateId];
  return rule ? rule(factsOf(clip)) : (templateById(templateId)?.text ?? '');
}

/** The same look with another template, keeping text and timing. */
export function restyle(item: TextItem, templateId: string): TextItem {
  const fresh = itemFromTemplate(templateId, item.id, item, item.text);
  return { ...fresh, duration: item.duration, auto: item.auto ?? null, locked: item.locked };
}

export function nextTextId(items: TextItem[]): string {
  const taken = new Set(items.map((t) => t.id));
  for (let n = 1; ; n++) {
    const id = `t${String(n).padStart(3, '0')}`;
    if (!taken.has(id)) {
      return id;
    }
  }
}

function withFilm(project: Project, change: (film: Film) => Film): Project {
  const film = project.films[0];
  return film ? { ...project, films: [change(film), ...project.films.slice(1)] } : project;
}

export function textItems(film: Film): TextItem[] {
  return film.textItems ?? [];
}

export function addText(project: Project, item: TextItem): Project {
  return withFilm(project, (f) => ({ ...f, textItems: [...textItems(f), item] }));
}

/** Changes an item. An automatic item the user edits is marked as theirs (locked), so refreshing the automatic text keeps it. */
export function patchText(project: Project, id: string, change: Partial<TextItem>): Project {
  return withFilm(project, (f) => ({
    ...f,
    textItems: textItems(f).map((t) => (t.id === id ? { ...t, ...change, locked: t.auto ? true : t.locked } : t)),
  }));
}

export function removeText(project: Project, id: string): Project {
  return withFilm(project, (f) => ({ ...f, textItems: textItems(f).filter((t) => t.id !== id) }));
}

/** Where a new text goes: on the clip under the playhead, a little after it starts. */
export function anchorAt(film: Film, clipStarts: Map<string, number>, time: number): Pick<TextItem, 'anchor' | 'clipId' | 'start'> {
  let best: Clip | null = null;
  for (const c of film.tracks.visual) {
    const s = clipStarts.get(c.id);
    if (s !== undefined && s <= time + 0.001) {
      best = c;
    }
  }
  if (!best) {
    return { anchor: 'time', clipId: null, start: Math.max(0, time) };
  }
  return { anchor: 'clip', clipId: best.id, start: Math.max(0, Math.round((time - (clipStarts.get(best.id) ?? 0)) * 10) / 10) };
}

/** How long after the scene begins a text put on it comes in. */
export const NEW_TEXT_START = 0.5;

/** A text for the film with the look and the words of a template. */
export function newText(film: Film, templateId: string, where: Pick<TextItem, 'anchor' | 'clipId' | 'start'>): TextItem {
  const clip = where.clipId ? film.tracks.visual.find((c) => c.id === where.clipId) : null;
  return itemFromTemplate(templateId, nextTextId(textItems(film)), where, startingText(templateId, clip));
}

/** Another font keeps the weight when it has it. */
export function withFont(item: Pick<TextItem, 'weight'>, font: { family: string; weights: readonly number[] }): Pick<TextItem, 'font' | 'weight'> {
  return { font: font.family, weight: font.weights.includes(item.weight) ? item.weight : font.weights.includes(700) ? 700 : (font.weights[font.weights.length - 1] as number) };
}

/** Another template for a text of the film. An automatic one is the person's from then on, as in `patchText`. */
export function restyleText(project: Project, id: string, templateId: string): Project {
  return withFilm(project, (f) => ({ ...f, textItems: textItems(f).map((t) => (t.id === id ? { ...restyle(t, templateId), locked: t.auto ? true : t.locked } : t)) }));
}

/** The templates of the automatic texts: those for a chapter and those for the credits. */
export const CAPTION_TEMPLATES = TEMPLATES.filter((t) => t.kind === 'lower-third' || t.kind === 'caption');
export const CREDIT_TEMPLATES = TEMPLATES.filter((t) => t.kind === 'credits');

export function autoTextOf(film: Film): NonNullable<Film['autoText']> {
  return film.autoText ?? { chapterCaptions: false, captionTemplate: 'lower-third-classic', credits: { enabled: false, template: 'credits-end', closing: t('text.auto.closingDefault'), showMusic: true, lines: [], duration: 0 } };
}

export function setAutoText(project: Project, change: Partial<NonNullable<Film['autoText']>>): Project {
  return withFilm(project, (f) => ({
    ...f,
    autoText: { chapterCaptions: false, captionTemplate: 'lower-third-classic', credits: { enabled: false, template: 'credits-end', closing: t('text.auto.closingDefault'), showMusic: true, lines: [], duration: 0 }, ...f.autoText, ...change },
  }));
}

export function setMapSettings(project: Project, change: Partial<NonNullable<Film['map']>>): Project {
  return withFilm(project, (f) => ({ ...f, map: { mode: 'off', style: 'classic', transport: 'car', onlineTiles: false, ...f.map, ...change } }));
}

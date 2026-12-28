// Disc menus: the shapes the server sends (disc.themes, disc.menuPreview) and the remote-control simulation the app runs on them.
// The simulation is pure (no React): it follows the same arrow-key links the disc itself carries.
import { t } from './i18n';
import type { Project } from './types';

export interface MenuTheme {
  id: string;
  name: string;
  description: string;
  layout: 'left' | 'center' | 'right' | 'cards';
  font: 'sans' | 'serif';
  backdrop: string;
  decor: string;
  thumbs: string;
  shape: 'line' | 'triangle';
  light: boolean;
  colors: { text: string; muted: string; accent: string; highlight: string; top: string; bottom: string };
}

export interface MenuCustomization {
  template: string;
  title?: string | null;
  subtitle?: string | null;
  labels?: Record<string, string>;
  backgroundImage?: string | null;
  animated?: boolean;
  backgroundClip?: string | null;
  musicFile?: string | null;
  chapterImages?: Record<string, string>;
}

export interface MenuButton {
  id: string;
  label: string;
  role: 'navigate' | 'chapter' | 'audio';
  x: number;
  y: number;
  w: number;
  h: number;
  target: string | null;
  filmId: string | null;
  contentRef: string | null;
  up: string;
  down: string;
  left: string;
  right: string;
}

export interface MenuPage {
  id: string;
  name: string;
  png: string;
  shape: 'line' | 'triangle';
  animated: boolean;
  defaultButton: string | null;
  buttons: MenuButton[];
}

export interface MenuPreviewReply {
  theme: MenuTheme;
  pages: MenuPage[];
  problems: string[];
  /** The line the menu shows under its title by default, e.g. «1 película · 2:10». */
  summary?: string;
}

export const MENU_WIDTH = 1920;
export const MENU_HEIGHT = 1080;
export const MAIN_MENU = 'menu_main';

export type SimKey = 'up' | 'down' | 'left' | 'right' | 'ok' | 'back';

export interface SimState {
  page: string;
  focus: string;
}

export type SimAction =
  | { kind: 'none' }
  | { kind: 'page'; page: string }
  | { kind: 'play'; target: string; chapter?: string; label: string }
  | { kind: 'audio'; label: string };

export function pageById(pages: MenuPage[], id: string): MenuPage | undefined {
  return pages.find((p) => p.id === id);
}

export function startSim(pages: MenuPage[]): SimState {
  const main = pageById(pages, MAIN_MENU) ?? pages[0];
  return { page: main?.id ?? MAIN_MENU, focus: main?.defaultButton ?? main?.buttons[0]?.id ?? '' };
}

/** One press of the remote. `back` returns to the main menu (the "Menu" key). */
export function press(pages: MenuPage[], state: SimState, key: SimKey): { state: SimState; action: SimAction } {
  const page = pageById(pages, state.page);
  const button = page?.buttons.find((b) => b.id === state.focus);
  if (!page || !button) {
    return { state: startSim(pages), action: { kind: 'none' } };
  }
  if (key === 'back') {
    const main = pageById(pages, MAIN_MENU);
    return main && main.id !== page.id ? { state: { page: main.id, focus: main.defaultButton ?? '' }, action: { kind: 'page', page: main.id } } : { state, action: { kind: 'none' } };
  }
  if (key !== 'ok') {
    return { state: { ...state, focus: button[key] ?? state.focus }, action: { kind: 'none' } };
  }
  if (button.role === 'chapter') {
    return { state, action: { kind: 'play', target: button.filmId ?? '', chapter: button.contentRef ?? undefined, label: button.label } };
  }
  if (button.role === 'audio') {
    const main = pageById(pages, MAIN_MENU);
    return { state: main ? { page: main.id, focus: main.defaultButton ?? '' } : state, action: { kind: 'audio', label: button.label } };
  }
  const target = button.target ?? '';
  const next = pageById(pages, target);
  if (next) {
    return { state: { page: next.id, focus: next.defaultButton ?? next.buttons[0]?.id ?? '' }, action: { kind: 'page', page: next.id } };
  }
  return { state, action: { kind: 'play', target, label: button.label } };
}

/** Plain sentence for what a press did, shown under the simulated screen. */
export function describeAction(action: SimAction, filmNames: string[]): string {
  switch (action.kind) {
    case 'page':
      return '';
    case 'audio':
      return t('export.menu.sim.audio', { label: action.label });
    case 'play': {
      if (action.chapter) {
        return t('export.menu.sim.playChapter', { label: action.label });
      }
      if (action.target.endsWith('_all')) {
        return t('export.menu.sim.playAll');
      }
      const n = Number(action.target.replace('film', '')) - 1;
      return t('export.menu.sim.playFilm', { name: filmNames[n] ?? action.label });
    }
    default:
      return '';
  }
}

/** The key a keyboard event stands for, or null. */
export function keyOf(event: { key: string }): SimKey | null {
  switch (event.key) {
    case 'ArrowUp':
      return 'up';
    case 'ArrowDown':
      return 'down';
    case 'ArrowLeft':
      return 'left';
    case 'ArrowRight':
      return 'right';
    case 'Enter':
    case ' ':
      return 'ok';
    case 'Escape':
    case 'Backspace':
      return 'back';
    default:
      return null;
  }
}

/** A button rectangle as percentages of the 1920x1080 menu, for overlaying it on the scaled picture. */
export function percentRect(b: { x: number; y: number; w: number; h: number }): { left: string; top: string; width: string; height: string } {
  return { left: `${(b.x / MENU_WIDTH) * 100}%`, top: `${(b.y / MENU_HEIGHT) * 100}%`, width: `${(b.w / MENU_WIDTH) * 100}%`, height: `${(b.h / MENU_HEIGHT) * 100}%` };
}

/** Every button of every page is reachable from the main menu with the remote (the same check the server runs). */
export function unreachable(pages: MenuPage[]): string[] {
  const missing: string[] = [];
  const seen = new Set<string>();
  const queue = [MAIN_MENU];
  while (queue.length > 0) {
    const id = queue.shift() as string;
    if (seen.has(id)) {
      continue;
    }
    seen.add(id);
    const page = pageById(pages, id);
    if (!page || page.buttons.length === 0) {
      continue;
    }
    const reached = new Set<string>([page.defaultButton ?? page.buttons[0]!.id]);
    const todo = [...reached];
    while (todo.length > 0) {
      const at = todo.pop();
      const b = page.buttons.find((x) => x.id === at);
      for (const next of [b?.up, b?.down, b?.left, b?.right]) {
        if (next && !reached.has(next)) {
          reached.add(next);
          todo.push(next);
        }
      }
    }
    for (const b of page.buttons) {
      if (!reached.has(b.id)) {
        missing.push(`${page.id}:${b.id}`);
      }
      if (b.role === 'navigate' && b.target && pageById(pages, b.target)) {
        queue.push(b.target);
      }
    }
  }
  for (const p of pages) {
    if (!seen.has(p.id)) {
      missing.push(p.id);
    }
  }
  return missing;
}

let themeCache: Promise<MenuTheme[]> | null = null;

/** Template names an export dialog can offer; the same for every film. */
export function loadThemes(fetcher: () => Promise<{ themes: MenuTheme[] }>): Promise<MenuTheme[]> {
  if (!themeCache) {
    themeCache = fetcher().then((r) => r.themes);
    themeCache.catch(() => {
      themeCache = null;
    });
  }
  return themeCache;
}

export const DEFAULT_MENU: MenuCustomization = { template: 'cine', animated: false };

/** The songs of a film, each file once, in the order they sound. */
export function songsOf(project: Project): string[] {
  return [...new Set(project.films.flatMap((f) => f.tracks.audio.flatMap((t) => t.songs.map((s) => s.file))))];
}

/**
 * The menu a disc starts with. That of a Blu-ray moves and plays the film's first song, as the film itself would; the theme of the film picks the template.
 */
export function startingMenu(project: Project, bluray: boolean, template?: string): MenuCustomization {
  return { ...DEFAULT_MENU, template: template ?? DEFAULT_MENU.template, animated: bluray, musicFile: bluray ? (songsOf(project)[0] ?? null) : null };
}

/** Only what differs from the defaults, so a project that never touched the menu sends almost nothing. */
export function cleanMenu(menu: MenuCustomization): MenuCustomization {
  const out: MenuCustomization = { template: menu.template };
  if (menu.title?.trim()) {
    out.title = menu.title.trim();
  }
  if (menu.subtitle?.trim()) {
    out.subtitle = menu.subtitle.trim();
  }
  const labels = Object.fromEntries(Object.entries(menu.labels ?? {}).filter(([, v]) => v.trim().length > 0));
  if (Object.keys(labels).length > 0) {
    out.labels = labels;
  }
  if (menu.backgroundImage) {
    out.backgroundImage = menu.backgroundImage;
  }
  if (menu.animated) {
    out.animated = true;
  }
  if (menu.backgroundClip) {
    out.backgroundClip = menu.backgroundClip;
  }
  if (menu.musicFile) {
    out.musicFile = menu.musicFile;
  }
  if (menu.chapterImages && Object.keys(menu.chapterImages).length > 0) {
    out.chapterImages = menu.chapterImages;
  }
  return out;
}

export function fileName(path: string): string {
  return path.split(/[\\/]/).pop() ?? path;
}

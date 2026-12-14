// «Carátulas» / «Covers»: the types of the `covers.*` calls (docs/APP_API.md) and the small pure helpers the screen uses.
import type { TKey } from '@/locales';

export interface NRect {
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface CoverCrop {
  x: number;
  y: number;
  zoom: number;
}

export interface CoverImage {
  path: string;
  width: number;
  height: number;
  faces: NRect[];
  subject?: NRect | null;
  subjectMask?: string[] | null;
  aesthetic: number;
  sharpness: number;
  crop: CoverCrop;
  caption?: string | null;
  lat?: number | null;
  lon?: number | null;
  videoAt?: number | null;
  /** The video this still comes from, so the server can draw it again when its cache file is gone. */
  videoSource?: string | null;
}

export interface CoverPalette {
  bg: string;
  ink: string;
  accent: string;
  paper: string;
  paperInk: string;
}

export interface CoverChapter {
  title: string;
  time: string;
}

export interface CoverDesign {
  version: number;
  style: string;
  font: string;
  title: string;
  subtitle: string;
  synopsis: string;
  tech: string;
  techDvd: string;
  duration: string;
  lang: string;
  hero: CoverImage | null;
  thumbHero?: CoverImage | null;
  images: CoverImage[];
  palette: CoverPalette;
  chapters: CoverChapter[];
  credits: string[];
  backMode: 'chapters' | 'grid' | 'none';
  route: { lat: number; lon: number; name?: string | null }[];
  seed: number;
}

export interface CoverBasics {
  title: string;
  subtitle: string;
  synopsis: string;
  duration: string;
  tech: string;
  techDvd: string;
  lang: string;
  chapters: CoverChapter[];
  credits: string[];
}

export interface CoverProposal {
  id: string;
  design: CoverDesign;
}

export interface CoverFormatInfo {
  id: CoverFormatId;
  name: string;
  trimW: number;
  trimH: number;
  bleed: number;
  screen: boolean;
  folds: number[];
  outerDiameter: number;
  innerDiameter: number;
}

export interface CoverStyleInfo {
  id: string;
  name: string;
  defaultFont: string;
  needsRoute: boolean;
  mapAvailable: boolean;
}

export const COVER_FORMAT_IDS = ['bluray-case', 'dvd-case', 'cd-front', 'cd-back', 'disc-print', 'disc-label', 'youtube'] as const;
export type CoverFormatId = (typeof COVER_FORMAT_IDS)[number];

export const COVER_STYLE_IDS = ['poster', 'editorial', 'minimal', 'mosaic', 'polaroid', 'map'] as const;

/** The name of a format in the catalogue. */
export function formatKey(id: CoverFormatId): TKey {
  return `covers.format.${id}` as TKey;
}

export function styleKey(id: string): TKey {
  return `covers.style.${id}` as TKey;
}

/** A style needs more than the hero: the mosaic and the polaroids take other pictures, the map a route. */
export function styleAvailable(id: string, design: CoverDesign, mapAvailable: boolean): boolean {
  switch (id) {
    case 'mosaic':
    case 'polaroid':
      return design.images.length >= 2;
    case 'map':
      return mapAvailable && design.route.length >= 2;
    default:
      return true;
  }
}

/** Swaps the hero for another picture of the film; the old hero goes to the pictures list so the mosaic and the back keep their number of pictures. */
export function withHero(design: CoverDesign, hero: CoverImage): CoverDesign {
  const others = [design.hero, ...design.images].filter((i): i is CoverImage => i !== null && i.path !== hero.path);
  const seen = new Set<string>();
  const images = others.filter((i) => (seen.has(i.path) ? false : (seen.add(i.path), true))).slice(0, 8);
  return { ...design, hero, images };
}

export function withCrop(design: CoverDesign, patch: Partial<CoverCrop>): CoverDesign {
  if (!design.hero) {
    return design;
  }
  const crop = { ...design.hero.crop, ...patch };
  crop.zoom = Math.min(3, Math.max(1, crop.zoom));
  crop.x = Math.min(1, Math.max(0, crop.x));
  crop.y = Math.min(1, Math.max(0, crop.y));
  return { ...design, hero: { ...design.hero, crop } };
}

/** Where the design is saved: next to the project file (`Trip.muninn` and `Trip.muninn.json` give `Trip.cover.json`; the server keeps a copy inside a `.muninn`), or null when the project has no file yet. */
export function sidecarPath(projectPath: string | null | undefined): string | null {
  if (!projectPath) {
    return null;
  }
  return projectPath.replace(/(\.muninn)?\.json$|\.[^./\\]+$/i, '') + '.cover.json';
}

/** Two palettes are the same when all their colours match, ignoring case. */
export function samePalette(a: CoverPalette, b: CoverPalette): boolean {
  return a.bg.toLowerCase() === b.bg.toLowerCase() && a.accent.toLowerCase() === b.accent.toLowerCase() && a.paper.toLowerCase() === b.paper.toLowerCase();
}

/** The palettes without repeats, in order. */
export function uniquePalettes(list: CoverPalette[]): CoverPalette[] {
  const out: CoverPalette[] = [];
  for (const p of list) {
    if (!out.some((q) => samePalette(p, q))) {
      out.push(p);
    }
  }
  return out;
}

/** What `covers.load` answers: the saved design with the pictures it could not find (the server already took away the extra ones). */
export interface CoverLoadReply {
  design: CoverDesign | null;
  missing?: string[];
  heroMissing?: boolean;
}

export type SavedNotice = 'heroMissing' | 'picturesMissing' | null;

/** The saved design the gallery may offer, and what to tell the person: without its main picture the design is not offered and the proposals are shown. */
export function resolveSaved(reply: CoverLoadReply): { design: CoverDesign | null; notice: SavedNotice } {
  if (!reply.design) {
    return { design: null, notice: null };
  }
  if (reply.heroMissing || !reply.design.hero) {
    return { design: null, notice: 'heroMissing' };
  }
  return { design: reply.design, notice: (reply.missing?.length ?? 0) > 0 ? 'picturesMissing' : null };
}

/** Whether a design differs from the one last written to the sidecar. */
export function isDirty(design: CoverDesign, lastSaved: CoverDesign | null): boolean {
  return lastSaved === null || JSON.stringify(design) !== JSON.stringify(lastSaved);
}

/** What to do when the person asks to close the dialog: never while exporting, ask when the design is not safely saved. */
export function closeDecision(state: { busy: boolean; unsaved: boolean }): 'block' | 'ask' | 'close' {
  if (state.busy) {
    return 'block';
  }
  return state.unsaved ? 'ask' : 'close';
}

/** What an export with these switches would write: nothing (blocked), only the YouTube thumbnail, or everything ticked. */
export function exportPlan(selected: ReadonlySet<CoverFormatId>, pdf: boolean, png: boolean): 'noFormat' | 'noOutput' | 'thumbnailOnly' | 'ok' {
  if (selected.size === 0) {
    return 'noFormat';
  }
  const others = Array.from(selected).some((id) => id !== 'youtube');
  if (!others) {
    return 'ok';
  }
  if (!pdf && !png) {
    return selected.has('youtube') ? 'thumbnailOnly' : 'noOutput';
  }
  return 'ok';
}

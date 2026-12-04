/** Types and pure helpers of the library and import screens (the server side is `library.*`, `import.*` and `scan.*`, see docs/APP_API.md). */

export interface LibRow {
  id: number;
  path: string;
  kind: 'photo' | 'video';
  /** Unix seconds (capture date, or the file date when the photo has none). */
  takenAt: number | null;
  width: number;
  height: number;
  duration: number;
  rating: number;
  hasPlace: boolean;
  score?: number | null;
}

export type LibSort = 'date-desc' | 'date-asc' | 'rating' | 'name';

export interface LibFilter {
  text?: string;
  from?: string;
  to?: string;
  years?: number[];
  months?: number[];
  place?: string;
  people?: number[];
  tags?: string[];
  minRating?: number;
  kind?: 'photo' | 'video' | null;
  albumId?: number | null;
  folderId?: number | null;
  sort?: LibSort;
}

export interface LibFolder {
  id: number;
  path: string;
  items: number;
  exists: boolean;
  scannedAt: number | null;
}

export interface LibCounts {
  items: number;
  photos: number;
  videos: number;
  people: number;
  named: number;
  tags: number;
  albums: number;
  pending: number;
  pendingAi: number;
  /** Dates and places taken from the Google Takeout sidecars of the library. */
  takeoutDates?: number;
  takeoutPlaces?: number;
}

export interface LibStatus {
  path: string;
  exists: boolean;
  folders: LibFolder[];
  counts: LibCounts;
  scan: { running: boolean; stage: string; done: number; total: number };
  aiAvailable: boolean;
  textModel: boolean;
  importDestination: string;
}

export interface LibPerson {
  id: number;
  name: string | null;
  items: number;
  sampleItem: number | null;
  samplePath: string | null;
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface LibAlbum {
  id: number;
  name: string;
  kind: 'manual' | 'smart';
  filter: LibFilter | null;
  items: number;
  coverItem: number | null;
  coverPath: string | null;
}

export interface LibCount {
  name: string;
  count: number;
}

export interface LibFacets {
  places: LibCount[];
  tags: LibCount[];
  years: LibCount[];
  people: LibPerson[];
  albums: LibAlbum[];
}

export interface LibFace {
  faceId: number;
  personId: number | null;
  personName: string | null;
  x: number;
  y: number;
  w: number;
  h: number;
}

export interface LibDetail {
  id: number;
  path: string;
  kind: 'photo' | 'video';
  size: number;
  takenAt: number | null;
  takenSource: string | null;
  width: number;
  height: number;
  duration: number;
  lat: number | null;
  lon: number | null;
  place: string | null;
  country: string | null;
  rating: number;
  tags: string[];
  faces: LibFace[];
  analysed: boolean;
}

export interface LibQueryReply {
  items: LibRow[];
  total: number;
  english: string | null;
  contentSearch: boolean;
  textModel: boolean;
  unindexed: number;
  understood: string[];
}

export interface ImportDevice {
  id: string;
  name: string;
  kind: 'camera' | 'phone' | 'card';
  path: string;
  total: number;
  new: number;
  newBytes: number;
  sample: string[];
}

export interface ImportDevicesReply {
  devices: ImportDevice[];
  destination: string;
  gphoto2: boolean;
}

export interface ScannersReply {
  supported: boolean;
  devices: { id: string; name: string }[];
}

export interface ImportResult {
  destination: string;
  root: string;
  copied: number;
  skipped: number;
  duplicates: number;
  failed: number;
  bytes: number;
  files: string[];
}

// ---------- filters ----------

const MONTHS = ['enero', 'febrero', 'marzo', 'abril', 'mayo', 'junio', 'julio', 'agosto', 'septiembre', 'octubre', 'noviembre', 'diciembre'];

/** How many things narrow the grid (the sort and the album do not count: they are where you are, not a filter). */
export function activeFilterCount(f: LibFilter): number {
  let n = 0;
  if (f.text?.trim()) {
    n++;
  }
  if (f.from || f.to) {
    n++;
  }
  if (f.years?.length) {
    n++;
  }
  if (f.months?.length) {
    n++;
  }
  if (f.place) {
    n++;
  }
  n += f.people?.length ?? 0;
  n += f.tags?.length ?? 0;
  if ((f.minRating ?? 0) > 0) {
    n++;
  }
  if (f.kind) {
    n++;
  }
  return n;
}

/** Same filter without the part that is «where you are» (album, folder), for saving it as a smart album. */
export function asSmartFilter(f: LibFilter): LibFilter {
  const { albumId: _a, folderId: _f, sort: _s, ...rest } = f;
  void _a;
  void _f;
  void _s;
  return rest;
}

/** Removes empty fields so the request and the saved smart album stay small. */
export function cleanFilter(f: LibFilter): LibFilter {
  const out: LibFilter = {};
  if (f.text?.trim()) {
    out.text = f.text.trim();
  }
  if (f.from) {
    out.from = f.from;
  }
  if (f.to) {
    out.to = f.to;
  }
  if (f.years?.length) {
    out.years = f.years;
  }
  if (f.months?.length) {
    out.months = f.months;
  }
  if (f.place) {
    out.place = f.place;
  }
  if (f.people?.length) {
    out.people = f.people;
  }
  if (f.tags?.length) {
    out.tags = f.tags;
  }
  if ((f.minRating ?? 0) > 0) {
    out.minRating = f.minRating;
  }
  if (f.kind) {
    out.kind = f.kind;
  }
  if (f.albumId != null) {
    out.albumId = f.albumId;
  }
  if (f.folderId != null) {
    out.folderId = f.folderId;
  }
  out.sort = f.sort ?? 'date-desc';
  return out;
}

/** The place name the way it reads in a filter: «Lisboa, Portugal» for «Lisboa, Lisboa, Portugal». */
export function shortPlace(place: string): string {
  const parts = place.split(',').map((p) => p.trim()).filter(Boolean);
  if (parts.length <= 2) {
    return parts.join(', ');
  }
  return `${parts[0]}, ${parts[parts.length - 1]}`;
}

/** «3 de agosto de 2024» (or «agosto de 2024» when only the month is wanted). */
export function formatDay(seconds: number | null, withDay = true): string {
  if (seconds == null) {
    return 'Sin fecha';
  }
  const d = new Date(seconds * 1000);
  const month = MONTHS[d.getUTCMonth()] ?? '';
  return withDay ? `${d.getUTCDate()} de ${month} de ${d.getUTCFullYear()}` : `${month} de ${d.getUTCFullYear()}`;
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  const units = ['KB', 'MB', 'GB', 'TB'];
  let v = bytes / 1024;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return `${v.toFixed(v >= 100 ? 0 : 1).replace('.', ',')} ${units[i]}`;
}

// ---------- grid ----------

export interface GridLayout {
  columns: number;
  cell: number;
  gap: number;
  rowHeight: number;
}

/** Square cells that fill the width exactly: as many columns as fit with at least `minCell` pixels each. */
export function gridLayout(width: number, minCell = 150, gap = 6): GridLayout {
  const columns = Math.max(2, Math.floor((Math.max(0, width) + gap) / (minCell + gap)));
  const cell = Math.max(1, Math.floor((width - gap * (columns - 1)) / columns));
  return { columns, cell, gap, rowHeight: cell + gap };
}

export interface RowRange {
  /** First mounted row. */
  start: number;
  /** One past the last mounted row. */
  end: number;
  rows: number;
}

/** The rows that must be mounted for a vertical viewport (the grid of thousands keeps a few dozen cells in the DOM). */
export function visibleRows(scrollTop: number, viewport: number, rowHeight: number, count: number, columns: number, overscan = 3): RowRange {
  const rows = columns > 0 ? Math.ceil(count / columns) : 0;
  if (rows === 0 || rowHeight <= 0) {
    return { start: 0, end: 0, rows };
  }
  const first = Math.floor(Math.max(0, scrollTop) / rowHeight);
  const last = Math.ceil((Math.max(0, scrollTop) + Math.max(0, viewport)) / rowHeight);
  return { start: Math.max(0, first - overscan), end: Math.min(rows, last + overscan), rows };
}

/** Scroll position that brings row `row` fully into view (null when it already is). */
export function scrollToRow(row: number, scrollTop: number, viewport: number, rowHeight: number): number | null {
  const top = row * rowHeight;
  const bottom = top + rowHeight;
  if (top < scrollTop) {
    return top;
  }
  if (bottom > scrollTop + viewport) {
    return bottom - viewport;
  }
  return null;
}

// ---------- selection ----------

export interface SelectionState {
  ids: number[];
  /** The last item clicked: where a shift-click range starts. */
  anchor: number | null;
}

export const EMPTY_SELECTION: SelectionState = { ids: [], anchor: null };

/** A click on item `id` (its position among `order`): plain = just this one, Ctrl/Cmd = toggle, Shift = range from the anchor. */
export function clickSelect(state: SelectionState, order: number[], id: number, mods: { shift?: boolean; toggle?: boolean }): SelectionState {
  if (mods.shift && state.anchor != null) {
    const a = order.indexOf(state.anchor);
    const b = order.indexOf(id);
    if (a >= 0 && b >= 0) {
      const [lo, hi] = a < b ? [a, b] : [b, a];
      const range = order.slice(lo, hi + 1);
      return { ids: mods.toggle ? [...new Set([...state.ids, ...range])] : range, anchor: state.anchor };
    }
  }
  if (mods.toggle) {
    const has = state.ids.includes(id);
    return { ids: has ? state.ids.filter((x) => x !== id) : [...state.ids, id], anchor: id };
  }
  return state.ids.length === 1 && state.ids[0] === id ? { ids: [], anchor: null } : { ids: [id], anchor: id };
}

/** Keeps only the selected ids that are still in the grid (a filter change must not leave invisible selections behind). */
export function pruneSelection(state: SelectionState, order: number[]): SelectionState {
  const present = new Set(order);
  const ids = state.ids.filter((id) => present.has(id));
  return ids.length === state.ids.length ? state : { ids, anchor: state.anchor != null && present.has(state.anchor) ? state.anchor : null };
}

// ---------- faces ----------

export interface FaceCrop {
  /** Pixel width and height of the image inside a square of `size` pixels. */
  width: number;
  height: number;
  left: number;
  top: number;
}

/** Where to put a picture inside a square window so the face (fractions of the picture) is centred with some room around it. */
export function faceCrop(face: { x: number; y: number; w: number; h: number }, imageWidth: number, imageHeight: number, size: number, margin = 1.7): FaceCrop {
  const W = imageWidth > 0 ? imageWidth : 4;
  const H = imageHeight > 0 ? imageHeight : 3;
  const side = Math.max(face.w * W, face.h * H, 1e-6) * margin;
  const scale = size / side;
  const cx = (face.x + face.w / 2) * W;
  const cy = (face.y + face.h / 2) * H;
  return { width: W * scale, height: H * scale, left: size / 2 - cx * scale, top: size / 2 - cy * scale };
}

/** What to call a person in the lists. */
export function personLabel(p: { name: string | null }, index: number): string {
  return p.name ?? `Persona ${index + 1}`;
}

/** Splits «a, b  c» into tags: commas and line breaks separate, blanks go. */
export function parseTags(text: string): string[] {
  return [...new Set(text.split(/[,\n]/).map((t) => t.trim().replace(/^#/, '')).filter(Boolean))];
}

/** One line for the status bar while the library works. */
export function scanLabel(scan: { running: boolean; stage: string; done: number; total: number }): string | null {
  if (!scan.running) {
    return null;
  }
  const progress = scan.total > 0 ? ` ${scan.done} de ${scan.total}` : '';
  switch (scan.stage) {
    case 'scanning':
      return `Mirando tus carpetas…${progress}`;
    case 'metadata':
      return `Leyendo fechas y lugares…${progress}`;
    case 'analysis':
      return `Aprendiendo qué hay en cada foto…${progress}`;
    case 'people':
      return 'Agrupando personas…';
    default:
      return 'Poniendo la biblioteca al día…';
  }
}

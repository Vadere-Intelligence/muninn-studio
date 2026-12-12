import type { TextItem } from './plan.js';

/** Family used for the opening slide and the chapter cards (the same file is bundled with the app and with the headless exporter). */
export const TEXT_FONT = 'Plus Jakarta Sans';

export interface FontInfo {
  family: string;
  /** Spanish name for the picker. */
  label: string;
  category: 'moderna' | 'serif' | 'caligrafía' | 'condensada' | 'cine' | 'máquina';
  weights: number[];
  italic: boolean;
}

/** The fonts bundled in renderer/fonts (SIL OFL 1.1, except Special Elite: Apache-2.0; see renderer/fonts/LICENSES.md). */
export const FONT_CATALOG: FontInfo[] = [
  { family: 'Plus Jakarta Sans', label: 'Moderna', category: 'moderna', weights: [300, 400, 500, 600, 700, 800], italic: false },
  { family: 'Playfair Display', label: 'Elegante', category: 'serif', weights: [400, 500, 600, 700, 800], italic: true },
  { family: 'Cormorant Garamond', label: 'Clásica fina', category: 'serif', weights: [300, 400, 500, 600, 700], italic: true },
  { family: 'Cinzel', label: 'Cine', category: 'cine', weights: [400, 700], italic: false },
  { family: 'Oswald', label: 'Condensada', category: 'condensada', weights: [300, 400, 500, 600, 700], italic: false },
  { family: 'Bebas Neue', label: 'Titular', category: 'condensada', weights: [400], italic: false },
  { family: 'Dancing Script', label: 'Caligrafía', category: 'caligrafía', weights: [400, 500, 600, 700], italic: false },
  { family: 'Caveat', label: 'A mano', category: 'caligrafía', weights: [400, 500, 600, 700], italic: false },
  { family: 'Special Elite', label: 'A máquina', category: 'máquina', weights: [400], italic: false },
];

const loaded = new Set<string>();
let baseLoading: Promise<void> | null = null;

async function load(spec: string, sample: string): Promise<void> {
  if (loaded.has(spec) || typeof document === 'undefined' || !document.fonts) {
    return;
  }
  try {
    await document.fonts.load(spec, sample);
  } catch {
    // fall back to the font stack
  }
  loaded.add(spec);
}

// One letter of every subset a family can have (Latin, Latin Extended, Vietnamese): `document.fonts.load` only fetches the files whose unicode-range the sample touches,
// and a file that is still loading when a texture is drawn leaves that letter in a fallback font for as long as the texture is cached.
const SAMPLE = 'Áéíóúñ¿¡ 0123456789 –· ŁČİșő ạ';

/** Waits until these exact faces (CSS font shorthands such as `italic 600 40px "Playfair Display"`) are ready. Never fails. */
export async function ensureFontFaces(specs: string[]): Promise<void> {
  await ensureTextFonts();
  await Promise.all(specs.map((spec) => load(spec, SAMPLE)));
}

/** Waits until the text fonts are ready, so the first title is not drawn in a fallback font. Never fails: without a font the fallbacks of the font stack are used. */
export function ensureTextFonts(families: string[] = [TEXT_FONT]): Promise<void> {
  if (!baseLoading) {
    baseLoading = Promise.all([400, 600, 700].map((w) => load(`${w} 40px "${TEXT_FONT}"`, SAMPLE))).then(() => undefined);
  }
  return baseLoading.then(async () => {
    await Promise.all(families.flatMap((f) => [400, 700].map((w) => load(`${w} 40px "${f}"`, SAMPLE))));
  });
}

/** Loads exactly the faces the given text items use. */
export async function ensureFontsFor(items: TextItem[]): Promise<void> {
  const wanted = new Set<string>();
  for (const item of items) {
    wanted.add(`${item.italic ? 'italic ' : ''}${item.weight} 40px "${item.font}"`);
    if (item.secondary) {
      const sec = item.secondary;
      wanted.add(`${(sec.italic ?? item.italic) ? 'italic ' : ''}${sec.weight} 40px "${sec.font ?? item.font}"`);
      wanted.add(`700 40px "${sec.font ?? item.font}"`);
    }
  }
  await ensureTextFonts();
  await Promise.all([...wanted].map((spec) => load(spec, SAMPLE)));
}

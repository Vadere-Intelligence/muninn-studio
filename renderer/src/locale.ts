// The language of the few texts the renderer produces itself (shader check messages). The renderer is a separate package, so it keeps its own tiny
// Spanish/English pair; the app calls `setRendererLocale` whenever its language changes. Spanish is the default.

export type RendererLocale = 'en' | 'es';

const MESSAGES = {
  tooBig: { es: 'El archivo es demasiado grande.', en: 'The file is too large.' },
  notAllowed: { es: 'No se admite «{token}».', en: '‘{token}’ is not allowed.' },
  forLimit: { es: 'Los bucles «for» necesitan un límite fijo.', en: '‘for’ loops need a fixed limit.' },
  noCompile: { es: 'No compila.', en: 'It does not compile.' },
} as const;

export type RendererMessage = keyof typeof MESSAGES;

let current: RendererLocale = 'es';

export function setRendererLocale(locale: RendererLocale): void {
  current = locale === 'en' ? 'en' : 'es';
}

export function rendererLocale(): RendererLocale {
  return current;
}

/** A renderer message in the active language; `{name}` placeholders are filled from `params`. */
export function rtext(key: RendererMessage, params?: Record<string, string>): string {
  return MESSAGES[key][current].replace(/\{(\w+)\}/g, (_m, name: string) => params?.[name] ?? '');
}

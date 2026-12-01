/** Family used for the opening slide and the chapter cards (the same file is bundled with the app and with the headless exporter). */
export const TEXT_FONT = 'Plus Jakarta Sans';

let loading: Promise<void> | null = null;

/** Waits until the text font is ready, so the first title is not drawn in a fallback font. Never fails: without the font the fallbacks of the font stack are used. */
export function ensureTextFonts(): Promise<void> {
  if (!loading) {
    loading = (async () => {
      try {
        if (typeof document === 'undefined' || !document.fonts) {
          return;
        }
        await Promise.all([400, 600, 700].map((w) => document.fonts.load(`${w} 40px "${TEXT_FONT}"`, 'Áéíóúñ 0123456789 –')));
      } catch {
        // fall back to the font stack
      }
    })();
  }
  return loading;
}

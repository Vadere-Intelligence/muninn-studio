// Extras Muninn cannot download by itself yet (voices, subtitles, place names, removing objects from videos): the app says so and links to the
// page that explains how to install them by hand (docs/EXTRAS.md). See there why each has no button yet.

const DOCS = 'https://github.com/Vadere-Intelligence/muninn-studio/blob/main/docs';

/** The page with the instructions, in the language of the app. */
export function extrasDocUrl(language: string): string {
  return language === 'es' ? `${DOCS}/EXTRAS.es.md` : `${DOCS}/EXTRAS.md`;
}

/** Items of «Comprobar el equipo» that are installed by hand: they show «Cómo instalarlo» when missing. */
export const MANUAL_EXTRAS: readonly string[] = ['piper', 'whisper', 'places', 'video-erase'];

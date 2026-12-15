// Extras Muninn cannot download by itself yet (voices, subtitles, place names, removing objects from videos): the app says so and links to the
// page that explains how to install them by hand (docs/EXTRAS.md). See there why each has no button yet.

const DOCS = 'https://github.com/Vadere-Intelligence/muninn-studio/blob/main/docs';

/** The page with the instructions, in the language of the app. */
export function extrasDocUrl(language: string): string {
  return language === 'es' ? `${DOCS}/EXTRAS.es.md` : `${DOCS}/EXTRAS.md`;
}

/** Items of «Comprobar el equipo» that are installed by hand: they show «Cómo instalarlo» when missing. */
export const MANUAL_EXTRAS: readonly string[] = ['piper', 'whisper', 'places', 'video-erase'];

export type ExtrasSystem = 'linux' | 'mac' | 'windows';

/** Extras whose instructions work only on Linux for now: `tools/setup-audio.sh` builds whisper.cpp and fetches the Linux Piper (R2-13). */
const LINUX_ONLY: ReadonlySet<string> = new Set(['piper', 'whisper']);

/** The system the app runs on, from the browser's user agent (`navigator.userAgent`). */
export function extrasSystem(userAgent: string): ExtrasSystem {
  return /Windows/i.test(userAgent) ? 'windows' : /Mac(intosh| OS)/i.test(userAgent) ? 'mac' : 'linux';
}

/** Whether the page of instructions has a way to install this extra on this system; elsewhere the app says it is not available there yet. */
export function canInstallByHand(extra: string, system: ExtrasSystem): boolean {
  return MANUAL_EXTRAS.includes(extra) && (system === 'linux' || !LINUX_ONLY.has(extra));
}

/** `canInstallByHand` on the system this page runs on. */
export function canInstallHere(extra: string): boolean {
  return canInstallByHand(extra, extrasSystem(typeof navigator === 'undefined' ? '' : (navigator.userAgent ?? '')));
}

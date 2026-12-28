import type { Page } from '@playwright/test';

declare global {
  interface Window {
    __players?: Set<HTMLMediaElement>;
  }
}

/** Remembers every sound the page plays from now on: the player of the song lists is not in the document. */
export async function watchPlayers(page: Page): Promise<void> {
  await page.evaluate(() => {
    if (window.__players) {
      return;
    }
    const players = (window.__players = new Set<HTMLMediaElement>());
    const play = HTMLMediaElement.prototype.play;
    HTMLMediaElement.prototype.play = function (this: HTMLMediaElement) {
      players.add(this);
      return play.call(this);
    };
  });
}

/** The song of a list that is sounding now (null = none): really playing, not only its button. Fails when two sound at once. */
export async function heardSong(page: Page): Promise<{ src: string; time: number } | null> {
  const on = await page.evaluate(() => [...(window.__players ?? [])].filter((p) => p.src.includes('library-preview') && !p.paused && !p.ended).map((p) => ({ src: p.src, time: p.currentTime })));
  if (on.length > 1) {
    throw new Error(`${on.length} songs sound at once`);
  }
  return on[0] ?? null;
}

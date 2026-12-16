/**
 * Two requests that wait for the same question (leaving the editor, which saves first): only the last one goes on. The second may have nothing left to save and be
 * answered before the first; without this the first one came later and took its place.
 */
export function lastWins(ask: () => Promise<boolean>): () => Promise<boolean> {
  let asked = 0;
  return async () => {
    const mine = ++asked;
    return (await ask()) && mine === asked;
  };
}

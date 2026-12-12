// Songs of Muninn's music library are shown with their original title in every language: people do not expect song names translated,
// a word-for-word translation reads as machine-made, and the original is the one a CC BY credit needs. The server still answers some
// calls (`music.suggest`, `library.use`) with the Spanish title, so the original is looked up here by the song's library id.
import { useEffect, useState } from 'react';
import { rpc } from '@/lib/rpc';

interface TitledItem {
  id: string;
  title: string;
}

let cache: Promise<Map<string, string>> | null = null;

/** Original titles of the library's music by id, asked of the server once (an empty map when the library is not there). */
export function originalTitles(): Promise<Map<string, string>> {
  if (!cache) {
    cache = rpc<{ items: TitledItem[] }>('library.list', { kind: 'music' })
      .promise.then((r) => new Map(r.items.filter((i) => i.title.trim()).map((i) => [i.id, i.title])))
      .catch(() => {
        // asked again next time: a busy machine can make the first call fail
        cache = null;
        return new Map<string, string>();
      });
  }
  return cache;
}

/** The original titles once they are known (an empty map until then). */
export function useOriginalTitles(): ReadonlyMap<string, string> {
  const [titles, setTitles] = useState<ReadonlyMap<string, string>>(new Map());
  useEffect(() => {
    let alive = true;
    void originalTitles().then((m) => alive && setTitles(m));
    return () => {
      alive = false;
    };
  }, []);
  return titles;
}

/** The title to show for a song that may come from the library: its original title when its id is known, otherwise the one it has. */
export function shownTitle(titles: ReadonlyMap<string, string>, libraryId: string | null | undefined, title: string): string {
  return (libraryId ? titles.get(libraryId) : undefined) ?? title;
}

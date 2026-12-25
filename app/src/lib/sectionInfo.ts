// What the tabs and the export say about each section: how long it is and a picture of it. The server is only asked for the films that have changed.
import { useEffect, useState } from 'react';
import { thumbnail } from './media';
import { fileUrl, rpc } from './rpc';
import type { Film, Project } from './types';

const lengths = new WeakMap<Film, number>();

/** Asks for the length of the sections it does not know yet; the answer is in seconds, by id. */
export async function sectionLengths(project: Project): Promise<Map<string, number>> {
  const unknown = project.films.filter((f) => !lengths.has(f));
  if (unknown.length > 0) {
    const reply = await rpc<{ sections: { id: string; seconds: number }[] }>('project.sections', { project: { ...project, films: unknown } }).promise;
    const byId = new Map(reply.sections.map((s) => [s.id, s.seconds]));
    unknown.forEach((f) => lengths.set(f, byId.get(f.id) ?? 0));
  }
  return new Map(project.films.map((f) => [f.id, lengths.get(f) ?? 0]));
}

/** The length of every section, by id; what was known stays while a change is being measured. */
export function useSectionLengths(project: Project): ReadonlyMap<string, number> {
  const [known, setKnown] = useState<ReadonlyMap<string, number>>(() => new Map());
  const { films } = project;
  useEffect(() => {
    if (films.length < 2) {
      return;
    }
    let alive = true;
    // an edit is often followed by another one
    const timer = window.setTimeout(() => {
      sectionLengths(project)
        .then((next) => alive && setKnown(next))
        .catch(() => undefined);
    }, 300);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [films]);
  return known;
}

/** A picture for a section: its first photo or video. */
export function useSectionPicture(film: Film): string | null {
  const clip = film.tracks.visual.find((c) => c.kind === 'photo' || c.kind === 'video');
  const source = clip?.source ?? null;
  const at = clip?.kind === 'video' ? (clip.in ?? 0) : 0;
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    let alive = true;
    setUrl(null);
    if (source) {
      thumbnail(source, 240, at)
        .then((p) => alive && setUrl(fileUrl(p)))
        .catch(() => undefined);
    }
    return () => {
      alive = false;
    };
  }, [source, at]);
  return url;
}

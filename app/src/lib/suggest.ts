import { rpc } from './rpc';
import type { Film, Project } from './types';

export interface SuggestOption {
  text: string;
  template: string;
}

export interface ChapterSuggestion {
  index: number;
  time: number;
  title: string;
  clipIds: string[];
  options: SuggestOption[];
}

export interface SuggestReply {
  kind: 'film' | 'chapter' | 'photo';
  options?: SuggestOption[];
  chapters?: ChapterSuggestion[];
  photos?: { clipId: string; options: SuggestOption[] }[];
  /** The photo-description model was used. */
  described: boolean;
  /** The optional photo-description model is not installed (the suggestions then rest on place, date and tags). */
  modelMissing: boolean;
}

export interface SuggestRequest {
  kind: 'film' | 'chapter' | 'photo';
  clipIds?: string[];
  /** 0 = the best options; 1, 2... other ones. */
  seed?: number;
  /** Texts already shown, never offered again. */
  exclude?: string[];
}

/** Asks the server for titles or captions. Nothing is applied: the caller shows the options and the person picks. */
export function suggest(project: Project, request: SuggestRequest): Promise<SuggestReply> {
  return rpc<SuggestReply>('text.suggest', { project, ...request, count: 3 }).promise;
}

/** The options of the chapter that holds the clip, from a reply for the whole film. */
export function chapterOfClip(reply: SuggestReply, clipId: string): ChapterSuggestion | undefined {
  return reply.chapters?.find((c) => c.clipIds.includes(clipId));
}

/** Names a chapter. A chapter number outside the film changes nothing. */
export function setChapterTitle(project: Project, index: number, title: string): Project {
  const film = project.films[0];
  const clean = title.trim();
  if (!film || !clean || !film.chapters[index]) {
    return project;
  }
  const next: Film = { ...film, chapters: film.chapters.map((c, i) => (i === index ? { ...c, title: clean } : c)) };
  return { ...project, films: [next, ...project.films.slice(1)] };
}

/** Names a chapter and, with it, the title Muninn wrote over its first scene, which is the person's from then on. */
export function nameChapter(project: Project, index: number, title: string, firstClip: string | null): Project {
  const named = setChapterTitle(project, index, title);
  const film = named.films[0];
  if (!film || !firstClip || named === project) {
    return named;
  }
  const textItems = (film.textItems ?? []).map((t) => (t.auto === 'chapter-caption' && t.clipId === firstClip ? { ...t, text: title, locked: true } : t));
  return { ...named, films: [{ ...film, textItems }, ...named.films.slice(1)] };
}

/** The texts to avoid on the next ask: everything shown so far, without repeats. */
export function shownSoFar(previous: string[], options: SuggestOption[]): string[] {
  return [...new Set([...previous, ...options.map((o) => o.text)])];
}

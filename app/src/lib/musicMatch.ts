import { useEffect, useState } from 'react';
import { rpc } from '@/lib/rpc';
import { f, t, tDynamic } from '@/lib/i18n';
import type { Project, Style } from '@/lib/types';
import type { LibrarySong } from '@/lib/startMusic';

/** A song as `music.suggest` describes it (a library song, or one of the person's own files). */
export interface MatchSong {
  id: string;
  source: 'library' | 'own';
  title: string;
  file?: string | null;
  category?: string | null;
  categoryEs?: string | null;
  author?: string | null;
  duration: number;
  bpm: number;
  moods: string[];
}

export interface MusicSuggestion {
  song: MatchSong;
  score: number;
  moodMatch: number;
  /** One Spanish line: «Nostálgica, como tus fotos de 1998». */
  reason: string;
}

export interface PlaylistStep {
  song: MatchSong;
  /** Seconds from the start of the film. */
  start: number;
  duration: number;
  reason: string;
}

export interface MoodSummary {
  top: { id: string; labelEs: string; weight: number }[];
  energy: number;
  year: number | null;
  phrase: string | null;
  photos: number;
}

export interface MusicSuggestReply {
  available: boolean;
  reason?: string;
  filmSeconds: number;
  mood: MoodSummary | null;
  chapters: { start: number; duration: number; mood: MoodSummary }[];
  suggestions: MusicSuggestion[];
  playlist: PlaylistStep[];
}

export type MatchState = { status: 'idle' } | { status: 'loading' } | { status: 'ready'; reply: MusicSuggestReply } | { status: 'unavailable' };

/** What `music.suggest` is asked about: the folder of a film to be, or the film being edited. */
export interface MatchSource {
  folder?: string | null;
  project?: Project | null;
}

/** Library songs of a playlist, in playing order, taken from the library list (a song the list does not know is left out). */
export function playlistLibrarySongs(reply: MusicSuggestReply, library: LibrarySong[]): LibrarySong[] {
  const byId = new Map(library.map((s) => [s.id, s]));
  const seen = new Set<string>();
  const result: LibrarySong[] = [];
  for (const step of reply.playlist) {
    const item = step.song.source === 'library' ? byId.get(step.song.id) : undefined;
    if (item && !seen.has(item.id)) {
      seen.add(item.id);
      result.push(item);
    }
  }
  return result;
}

/** The suggestions that are library songs and not yet in the film. */
export function freshSuggestions(reply: MusicSuggestReply, taken: ReadonlySet<string>): MusicSuggestion[] {
  return reply.suggestions.filter((s) => s.song.source !== 'library' || !taken.has(s.song.id));
}

/** «Tus fotos piden música tranquila y nostálgica.» from the heaviest moods; null when nothing stands out. */
export function moodLine(mood: MoodSummary | null): string | null {
  if (!mood || mood.photos === 0) {
    return null;
  }
  const strong = mood.top.filter((m) => m.weight >= 0.15).slice(0, 2);
  if (strong.length === 0) {
    return null;
  }
  return t('music.mood.line', { moods: f.list(strong.map((m) => tDynamic(`music.mood.adjective.${m.id}`, m.labelEs))) });
}

/** The beat as people say it: «lenta», «tranquila de ritmo», «animada»... or null when the tempo is unknown. */
export function pace(bpm: number): string | null {
  if (!(bpm > 0)) {
    return null;
  }
  return bpm < 80 ? t('music.mood.paceSlow') : bpm < 115 ? t('music.mood.paceMedium') : t('music.mood.paceFast');
}

/**
 * Asks the server which songs fit the photos. Nothing is asked while `enabled` is false; a new folder or style asks again.
 * The answer never changes the film by itself: callers offer it.
 */
export function useMusicSuggest(source: MatchSource, style: Style, enabled: boolean, exclude: string[] = [], projectKey?: string): MatchState {
  const [state, setState] = useState<MatchState>({ status: 'idle' });
  const folder = source.folder ?? null;
  const project = source.project ?? null;
  const excludeKey = exclude.join('|');
  useEffect(() => {
    if (!enabled || (!folder && !project)) {
      setState({ status: 'idle' });
      return;
    }
    let alive = true;
    setState({ status: 'loading' });
    const call = rpc<MusicSuggestReply>('music.suggest', {
      folder: folder ?? undefined,
      project: project ?? undefined,
      style,
      count: 5,
      exclude: excludeKey ? excludeKey.split('|') : undefined,
    });
    call.promise.then((reply) => alive && setState(reply.available ? { status: 'ready', reply } : { status: 'unavailable' })).catch(() => alive && setState({ status: 'unavailable' }));
    return () => {
      alive = false;
      call.cancel();
    };
    // `project` is a big object: callers pass `projectKey` (it changes when the photos do), not the object, to decide when to ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled, folder, projectKey, style, excludeKey]);
  return state;
}

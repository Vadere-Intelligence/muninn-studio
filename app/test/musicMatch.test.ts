import { describe, expect, it } from 'vitest';
import { freshSuggestions, moodLine, pace, playlistLibrarySongs, type MatchSong, type MusicSuggestReply } from '../src/lib/musicMatch';
import type { LibrarySong } from '../src/lib/startMusic';

const song = (id: string, source: 'library' | 'own' = 'library'): MatchSong => ({ id, source, title: id, duration: 180, bpm: 90, moods: ['calm', 'nostalgic'] });
const lib = (id: string): LibrarySong => ({ id, title: id, titleEs: id, category: 'music-calm', categoryEs: 'Música tranquila', duration: 180, author: 'X' });

const reply = (ids: string[], playlistIds: string[] = ids): MusicSuggestReply => ({
  available: true,
  filmSeconds: 200,
  mood: { top: [{ id: 'calm', labelEs: 'tranquila', weight: 0.5 }, { id: 'nostalgic', labelEs: 'nostálgica', weight: 0.3 }, { id: 'joyful', labelEs: 'alegre', weight: 0.1 }], energy: 0.3, year: 1998, phrase: 'antiguas', photos: 8 },
  chapters: [],
  suggestions: ids.map((id) => ({ song: song(id), score: 0.9, moodMatch: 0.9, reason: 'Tranquila, como tus fotos' })),
  playlist: playlistIds.map((id, i) => ({ song: song(id), start: i * 180, duration: 180, reason: 'x' })),
});

describe('music match helpers', () => {
  it('turns a playlist into library songs in playing order, without repeats or unknown songs', () => {
    const r = reply(['a', 'b'], ['b', 'a', 'b', 'ghost']);
    expect(playlistLibrarySongs(r, [lib('a'), lib('b')]).map((s) => s.id)).toEqual(['b', 'a']);
  });

  it('ignores own songs when building library picks', () => {
    const r = reply(['a']);
    r.playlist.push({ song: song('/home/me/x.mp3', 'own'), start: 180, duration: 100, reason: 'x' });
    expect(playlistLibrarySongs(r, [lib('a')]).map((s) => s.id)).toEqual(['a']);
  });

  it('keeps own songs and library songs not yet in the film as fresh suggestions', () => {
    const r = reply(['a', 'b']);
    r.suggestions.push({ song: song('/home/me/x.mp3', 'own'), score: 0.5, moodMatch: 0.5, reason: 'x' });
    expect(freshSuggestions(r, new Set(['a'])).map((s) => s.song.id)).toEqual(['b', '/home/me/x.mp3']);
  });

  it('describes the mood in Spanish from the two heaviest moods only', () => {
    expect(moodLine(reply(['a']).mood)).toBe('Tus fotos piden música tranquila y nostálgica.');
  });

  it('says nothing when there is no mood to describe', () => {
    expect(moodLine(null)).toBeNull();
    expect(moodLine({ top: [{ id: 'calm', labelEs: 'tranquila', weight: 0.05 }], energy: 0.3, year: null, phrase: null, photos: 4 })).toBeNull();
    expect(moodLine({ top: [{ id: 'calm', labelEs: 'tranquila', weight: 0.9 }], energy: 0.3, year: null, phrase: null, photos: 0 })).toBeNull();
  });

  it('names the pace of the beat, and nothing when the tempo is unknown', () => {
    expect(pace(0)).toBeNull();
    expect(pace(70)).toBe('ritmo lento');
    expect(pace(100)).toBe('ritmo medio');
    expect(pace(140)).toBe('ritmo vivo');
  });
});

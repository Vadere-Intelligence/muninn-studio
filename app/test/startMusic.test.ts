import { describe, expect, it } from 'vitest';
import { approximateLength, estimateFilmSeconds, moodForTheme, proposeSongs, type LibrarySong } from '../src/lib/startMusic';

const song = (id: string, category: string, duration: number): LibrarySong => ({ id, title: id, titleEs: id, category, categoryEs: category, duration, author: 'x' });

describe('music for the start screen', () => {
  it('suggests a mood for each style and none for the automatic one', () => {
    expect(moodForTheme('navidad')).toBe('music-happy');
    expect(moodForTheme('boda')).toBe('music-calm');
    expect(moodForTheme('viaje')).toBe('music-cinematic');
    expect(moodForTheme('familia')).toBe('music-nostalgic');
    expect(moodForTheme(null)).toBeNull();
    expect(moodForTheme('desconocido')).toBeNull();
  });

  it('proposes the two songs of the mood closest to three minutes, always the same', () => {
    const items = [song('a', 'music-happy', 60), song('b', 'music-happy', 170), song('c', 'music-happy', 200), song('d', 'music-calm', 180), song('e', 'music-happy', 400)];
    expect(proposeSongs(items, 'music-happy').map((s) => s.id)).toEqual(['b', 'c']);
    expect(proposeSongs([...items].reverse(), 'music-happy').map((s) => s.id)).toEqual(['b', 'c']);
    expect(proposeSongs(items, 'music-nostalgic')).toEqual([]);
  });

  it('estimates the length from the pictures, or from the music when it is shorter', () => {
    const base = { photos: 24, videos: 0, style: 'soft' as const, photoSeconds: null, musicSeconds: 0, intro: true };
    expect(estimateFilmSeconds(base)).toBe(136.5);
    expect(estimateFilmSeconds({ ...base, musicSeconds: 90 })).toBe(90);
    expect(estimateFilmSeconds({ ...base, musicSeconds: 600 })).toBe(136.5);
    expect(estimateFilmSeconds({ ...base, photoSeconds: 2, musicSeconds: 600, intro: false })).toBe(48);
  });

  it('says the length the way a person would', () => {
    expect(approximateLength(30)).toBe('menos de un minuto');
    expect(approximateLength(70)).toBe('un minuto');
    expect(approximateLength(136)).toBe('unos 2 minutos');
  });
});

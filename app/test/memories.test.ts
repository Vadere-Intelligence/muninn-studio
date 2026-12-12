import { describe, expect, it } from 'vitest';
import { formatRange, formatSpan, kindKey, labelKey, themeFor, visibleMemories, without, type Memory } from '../src/lib/memories';
import { en, es } from '../src/locales';

function memory(over: Partial<Memory> = {}): Memory {
  return {
    key: 'trip:2025-05-10..2025-05-14',
    kind: 'trip',
    title: 'Viaje a Lisboa · mayo 2025',
    reason: 'x',
    from: '2025-05-10',
    to: '2025-05-14',
    photos: 30,
    videos: 0,
    theme: 'viaje',
    score: 0.5,
    cover: { id: 1, path: '/a.jpg' },
    thumbs: [],
    ...over,
  };
}

describe('the dates of a suggestion', () => {
  it('writes a short range in Spanish, day first', () => {
    expect(formatRange('2025-05-10', '2025-05-14', 'es')).toBe('10–14 may 2025');
    expect(formatRange('2025-04-28', '2025-05-03', 'es')).toBe('28 abr – 3 may 2025');
    expect(formatRange('2024-12-28', '2025-01-03', 'es')).toBe('28 dic 2024 – 3 ene 2025');
    expect(formatRange('2025-06-14', '2025-06-14', 'es')).toBe('14 jun 2025');
  });

  it('follows the language for the month names', () => {
    expect(formatRange('2025-05-10', '2025-05-14', 'en')).toBe('10–14 May 2025');
    expect(formatRange('2025-09-01', '2025-09-02', 'en')).toBe('1–2 Sept 2025');
    expect(formatRange('2025-09-01', '2025-09-02', 'es')).toBe('1–2 sept 2025');
    expect(formatRange('2024-12-28', '2025-01-03', 'en')).toBe('28 Dec 2024 – 3 Jan 2025');
  });

  it('survives a date it cannot read', () => {
    expect(formatRange('soon', '2025-05-14', 'es')).toBe('');
  });

  it('says a year or a season by its months', () => {
    expect(formatSpan(memory({ kind: 'person', from: '2025-01-01', to: '2025-12-31' }), 'es')).toBe('2025');
    expect(formatSpan(memory({ kind: 'season', from: '2025-06-01', to: '2025-08-31' }), 'es')).toBe('jun – ago 2025');
    expect(formatSpan(memory({ kind: 'season', from: '2024-12-01', to: '2025-02-28' }), 'en')).toBe('Dec – Feb 2024–25');
    expect(formatSpan(memory({ kind: 'trip' }), 'es')).toBe('10–14 may 2025');
  });
});

describe('themes and the row', () => {
  it('preselects the suggested theme only when the app knows it', () => {
    const themes = [{ id: 'viaje' }, { id: 'boda' }];
    expect(themeFor(memory({ theme: 'boda' }), themes)).toBe('boda');
    expect(themeFor(memory({ theme: 'extraterrestre' }), themes)).toBeNull();
    expect(themeFor(memory(), [])).toBeNull();
  });

  it('shows the best eight, best first', () => {
    const many = Array.from({ length: 12 }, (_, i) => memory({ key: `k${i}`, score: i / 20 }));
    const shown = visibleMemories(many);
    expect(shown).toHaveLength(8);
    expect(shown[0]?.key).toBe('k11');
    expect(shown.at(-1)?.key).toBe('k4');
    expect(visibleMemories(many, 3)).toHaveLength(3);
  });

  it('drops a hidden suggestion at once', () => {
    const list = [memory({ key: 'a' }), memory({ key: 'b' })];
    expect(without(list, 'a').map((m) => m.key)).toEqual(['b']);
    expect(without(list, 'zzz')).toHaveLength(2);
  });

  it('every kind has a label in both languages', () => {
    for (const kind of ['trip', 'ago', 'day', 'person', 'season'] as const) {
      const key = kindKey(kind);
      expect(es[key]).toBeTruthy();
      expect(en[key]).toBeTruthy();
    }
  });

  it('a season card is labelled with the season, not «Estación»', () => {
    expect(labelKey({ kind: 'season', season: 'summer' })).toBe('memories.season.summer');
    expect(es[labelKey({ kind: 'season', season: 'autumn' })]).toBe('Otoño');
    expect(en[labelKey({ kind: 'season', season: 'autumn' })]).toBe('Autumn');
    expect(es[labelKey({ kind: 'season', season: 'winter' })]).toBe('Invierno');
    expect(labelKey({ kind: 'season', season: null })).toBe('memories.kind.season');
    expect(labelKey({ kind: 'trip', season: null })).toBe('memories.kind.trip');
  });

  it('the texts of the section read naturally in both languages', () => {
    expect(es['memories.create']).toBe('Crear película');
    expect(es['memories.dismiss']).toBe('No me interesa');
    expect(en['memories.dismiss']).toBe('Not interested');
    expect(en['memories.title']).toBe('Memories');
    expect(es['memories.title']).toBe('Recuerdos');
  });
});

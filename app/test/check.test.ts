import { describe, expect, it } from 'vitest';
import { missingSentence, plainLabel, readyLine, shouldShow, sortItems, summary, type CheckItem, type CheckReply } from '../src/lib/check';

const item = (id: string, required: boolean, ok: boolean): CheckItem => ({ id, label: id, required, ok, detail: null, hint: null });

describe('first-run check', () => {
  it('puts what is required and missing first', () => {
    const sorted = sortItems([item('a', false, true), item('b', true, true), item('c', false, false), item('d', true, false)]);
    expect(sorted.map((i) => i.id)).toEqual(['d', 'b', 'c', 'a']);
  });

  it('says in one line how it went', () => {
    expect(summary({ ok: true, items: [item('a', true, true)] })).toBe('Todo está listo.');
    expect(summary({ ok: true, items: [item('a', true, true), item('b', false, false)] })).toContain('opcional');
    expect(summary({ ok: false, items: [item('a', true, false)] })).toBe('Falta una cosa para poder empezar.');
    expect(summary({ ok: false, items: [item('a', true, false), item('b', true, false)] })).toBe('Faltan 2 cosas para poder empezar.');
  });

  it('names things in plain words and says what can be made', () => {
    expect(plainLabel({ ...item('ffmpeg', true, true), label: 'Vídeo y sonido (ffmpeg)' })).toBe('Vídeo y sonido');
    expect(plainLabel({ ...item('unknown', false, true), label: 'Cosa rara (LibRaw)' })).toBe('Cosa rara');
    expect(missingSentence(item('models', true, false))).toBe('Faltan los modelos de IA. Sin ellos Muninn no puede elegir las mejores fotos.');
    expect(readyLine({ ok: true, items: [item('disc-tools', false, true), item('dvd-tools', false, true)] })).toBe('Muninn puede crear películas, discos Blu-ray y DVD.');
    expect(readyLine({ ok: true, items: [item('disc-tools', false, false)] })).toBe('Muninn puede crear películas.');
  });

  it('shows itself the first time and whenever something required is missing', () => {
    const ok: CheckReply = { ok: true, items: [] };
    expect(shouldShow(ok, false, false)).toBe(true);
    expect(shouldShow(ok, true, false)).toBe(false);
    expect(shouldShow(ok, true, true)).toBe(true);
    expect(shouldShow({ ok: false, items: [] }, true, false)).toBe(true);
  });
});

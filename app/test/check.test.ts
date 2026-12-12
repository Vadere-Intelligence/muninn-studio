import { describe, expect, it } from 'vitest';
import { missingSentence, packOf, plainDetail, plainLabel, readyLine, shouldShow, sortItems, summary, technicalReport, type CheckItem, type CheckReply } from '../src/lib/check';

const item = (id: string, required: boolean, ok: boolean): CheckItem => ({ id, label: id, required, ok, detail: null, hint: null });

describe('first-run check', () => {
  it('shows one plain line per row and keeps commands and files for the technical report', () => {
    const photos: CheckItem = { id: 'models-photos', label: 'Elegir las mejores fotos (CLIP)', required: false, ok: false, detail: 'Sin él se usan todas las fotos.', hint: 'Opcional. Copia los archivos (clip_vit_l14_image.onnx) a /models' };
    expect(packOf('models-photos')).toBe('photos');
    expect(packOf('motion-rife')).toBe('slow-motion');
    expect(packOf('ffmpeg')).toBeNull();
    expect(plainDetail(photos)).toBe('Sin él se usan todas las fotos.');
    expect(plainDetail({ ...item('ffmpeg', true, true), detail: 'Listo' }), 'a ready row says nothing more').toBeNull();
    expect(plainDetail({ ...item('gpu-encode', false, true), detail: 'NVIDIA (NVENC)' })).toBe('Se usará para guardar más rápido.');
    const report = technicalReport({ ok: true, items: [photos] });
    expect(report).toContain('clip_vit_l14_image.onnx');
    expect(report).toContain('Elegir las mejores fotos (CLIP)');
  });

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
    expect(missingSentence(item('ffmpeg', true, false))).toBe('Falta el programa que lee y escribe vídeo y sonido.');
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

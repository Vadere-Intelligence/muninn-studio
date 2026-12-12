// Text layer: letters as the reader sees them, the karaoke cache key and blocks that must fit the safe area.
import { describe, expect, it } from 'vitest';
import type { ActiveText, TextItem } from '../src/plan.js';
import { graphemes, layoutText, safeRect, textLayerKey, type Ctx2D } from '../src/text.js';

const item = (over: Partial<TextItem> = {}): TextItem => ({
  id: 't', text: 'Hola', anchor: 'time', clipId: null, start: 0, duration: 4, font: 'Plus Jakarta Sans', weight: 600, italic: false, size: 0.06,
  color: '#fff', opacity: 1, uppercase: false, tracking: 0, lineHeight: 1.2, align: 'center', outline: 0, outlineColor: '#000', shadow: 0,
  boxColor: null, boxOpacity: 0.5, boxPadding: 0.5, boxRadius: 0.2, barColor: null, scrim: 0, secondary: null, x: 0.5, y: 0.5, maxWidth: 1,
  animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none', easing: 'ease-out' }, ...over,
});

const active = (it: TextItem, t: number): ActiveText => ({ text: { id: it.id, startFrame: 0, frames: 100, item: it }, t, duration: 4 });

/** A 2D context whose letters are all 0.55 of the font size wide. */
function fakeCtx(): Ctx2D {
  const ctx = {
    font: '12px x',
    letterSpacing: '0px',
    measureText(text: string) {
      const px = Number(/(\d+(?:\.\d+)?)px/.exec(ctx.font)?.[1] ?? 12);
      return { width: Array.from(text).length * px * 0.55 };
    },
  };
  return ctx as unknown as Ctx2D;
}

describe('graphemes', () => {
  it('keeps an emoji, a flag and a letter with a combining accent whole', () => {
    expect(graphemes('Fiesta 🎉')).toEqual(['F', 'i', 'e', 's', 't', 'a', ' ', '🎉']);
    expect(graphemes('🏖️🇪🇸')).toEqual(['🏖️', '🇪🇸']);
    expect(graphemes('Café')).toEqual(['C', 'a', 'f', 'é']);
  });

  it('counts the characters of the typewriter in letters', () => {
    const layout = layoutText(fakeCtx(), item({ text: 'Sí 🎉\nCafé' }), 1920, 1080);
    expect(layout.characters).toBe(4 + 4);
    expect(layout.lines[1]?.first).toBe(4);
  });
});

describe('karaoke cache key', () => {
  const karaoke = item({ highlight: { color: '#f4b24b', words: [{ start: 0, end: 1 }, { start: 1, end: 2 }, { start: 2, end: 4 }] } });

  it('stays the same while the same word is lit, so the layer is not drawn again every frame', () => {
    expect(textLayerKey(1920, 1080, [active(karaoke, 1.1)])).toBe(textLayerKey(1920, 1080, [active(karaoke, 1.9)]));
    expect(textLayerKey(1920, 1080, [active(karaoke, 2.2)])).toBe(textLayerKey(1920, 1080, [active(karaoke, 3.5)]));
  });

  it('changes when the lit word changes', () => {
    expect(textLayerKey(1920, 1080, [active(karaoke, 0.5)])).not.toBe(textLayerKey(1920, 1080, [active(karaoke, 1.5)]));
  });

  it('follows the time while the item is still coming in', () => {
    const fading = { ...karaoke, animation: { ...karaoke.animation, in: 'fade', inSeconds: 1 } };
    expect(textLayerKey(1920, 1080, [active(fading, 0.2)])).not.toBe(textLayerKey(1920, 1080, [active(fading, 0.3)]));
  });
});

describe('blocks that do not fit', () => {
  const safe = safeRect(1920, 1080);

  it('makes a block taller than the safe area smaller until it fits', () => {
    const tall = item({ size: 0.12, text: Array.from({ length: 14 }, (_, i) => `Línea ${i + 1}`).join('\n') });
    const layout = layoutText(fakeCtx(), tall, 1920, 1080);
    expect(layout.rect.h).toBeLessThanOrEqual(safe.h + 0.5);
    expect(layout.rect.y).toBeGreaterThanOrEqual(safe.y - 0.5);
    expect(layout.rect.y + layout.rect.h).toBeLessThanOrEqual(safe.y + safe.h + 0.5);
  });

  it('makes a very long word as small as it has to be to fit the width', () => {
    const word = item({ size: 0.1, text: 'x'.repeat(120) });
    const layout = layoutText(fakeCtx(), word, 1920, 1080);
    expect(layout.rect.w).toBeLessThanOrEqual(safe.w + 0.5);
  });

  it('leaves a credits roll as tall as it is', () => {
    const roll = item({ size: 0.05, text: Array.from({ length: 60 }, (_, i) => `Persona ${i + 1}`).join('\n'), animation: { in: 'roll', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none', easing: 'linear' } });
    const layout = layoutText(fakeCtx(), roll, 1920, 1080);
    expect(layout.rect.h).toBeGreaterThan(1080 * 3);
  });

  it('does not touch a block that fits', () => {
    const small = layoutText(fakeCtx(), item({ size: 0.06 }), 1920, 1080);
    expect(small.fontPx).toBeCloseTo(0.06 * 1080, 5);
  });
});

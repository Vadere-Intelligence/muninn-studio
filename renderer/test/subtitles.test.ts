import { describe, expect, it } from 'vitest';
import type { ActiveText, TextItem } from '../src/plan.js';
import { textLayerKey } from '../src/text.js';

const item = (over: Partial<TextItem> = {}): TextItem => ({
  id: 'sub-s1', text: 'Hola buenas tardes', anchor: 'time', clipId: null, start: 0, duration: 4, font: 'Plus Jakarta Sans', weight: 800, italic: false, size: 0.052,
  color: '#fff', opacity: 1, uppercase: false, tracking: 0, lineHeight: 1.18, align: 'center', outline: 0.07, outlineColor: '#000', shadow: 0.5,
  boxColor: null, boxOpacity: 0.5, boxPadding: 0.5, boxRadius: 0.2, barColor: null, scrim: 0, secondary: null, x: 0.5, y: 0.99, maxWidth: 0.82,
  animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none', easing: 'ease-out' }, ...over,
});

const active = (it: TextItem, t: number): ActiveText => ({ text: { id: it.id, startFrame: 0, frames: 100, item: it }, t, duration: 4 });

describe('subtitles through the text layer', () => {
  it('a plain subtitle at rest is drawn once', () => {
    const plain = item();
    expect(textLayerKey(1920, 1080, [active(plain, 1)])).toBe(textLayerKey(1920, 1080, [active(plain, 2)]));
  });

  it('a karaoke subtitle is redrawn as the words go by', () => {
    const karaoke = item({ highlight: { color: '#f4b24b', words: [{ start: 0, end: 1 }, { start: 1, end: 2 }, { start: 2, end: 4 }] } });
    expect(textLayerKey(1920, 1080, [active(karaoke, 0.5)])).not.toBe(textLayerKey(1920, 1080, [active(karaoke, 1.5)]));
  });
});

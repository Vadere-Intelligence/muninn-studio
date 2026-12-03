import { describe, expect, it } from 'vitest';
import labels from '../src/transition-labels.es.json';
import { TRANSITION_LIBRARY } from '../src/transitions.generated.js';
import { encoderArgs } from '../src/host/encoder.js';
import { textLayout, type RenderPlan } from '../src/plan.js';

const plan = (width: number, height: number): RenderPlan => ({
  version: 1, filmId: 'f', width, height, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4,
  fadeInFrames: 5, fadeOutFrames: 5, clips: [], transitions: [], titles: [],
});

describe('Spanish transition names', () => {
  const families = ['Fundidos', 'Deslizamientos', 'Zoom', 'Formas', 'Distorsión', 'Efectos', '3D', 'Cortinillas'];

  it('every transition of the library has a label and a family', () => {
    for (const t of TRANSITION_LIBRARY) {
      expect(t.labelEs, t.name).toBeTruthy();
      expect(families, t.name).toContain(t.family);
      expect((labels as Record<string, { label: string }>)[t.name]?.label).toBe(t.labelEs);
    }
  });

  it('labels are unique and none is the raw shader name', () => {
    const seen = TRANSITION_LIBRARY.map((t) => t.labelEs);
    expect(new Set(seen).size).toBe(seen.length);
    for (const t of TRANSITION_LIBRARY) {
      expect(t.labelEs).not.toBe(t.name);
    }
  });

  it('has no label for a transition that does not exist', () => {
    const names = new Set(TRANSITION_LIBRARY.map((t) => t.name));
    for (const key of Object.keys(labels)) {
      expect(names.has(key), key).toBe(true);
    }
  });
});

describe('export encoder', () => {
  it('encodes HEVC in software, NVENC and VAAPI with the hvc1 tag', () => {
    const soft = encoderArgs(plan(1920, 1080), 'o.mp4', undefined, 18, 'hevc');
    expect(soft).toContain('libx265');
    expect(soft[soft.indexOf('-crf') + 1]).toBe('22');
    expect(soft).toContain('hvc1');
    const nv = encoderArgs(plan(1920, 1080), 'o.mp4', 'nvenc', 18, 'hevc');
    expect(nv).toContain('hevc_nvenc');
    expect(nv).toContain('hvc1');
    const va = encoderArgs(plan(1920, 1080), 'o.mp4', 'vaapi', 18, 'hevc');
    expect(va).toContain('hevc_vaapi');
  });

  it('keeps H.264 as it was and rejects unknown codecs', () => {
    expect(encoderArgs(plan(1920, 1080), 'o.mp4', 'nvenc', 18)).toContain('h264_nvenc');
    expect(encoderArgs(plan(1920, 1080), 'o.mp4', undefined, 18)).not.toContain('hvc1');
    expect(() => encoderArgs(plan(1920, 1080), 'o.mp4', undefined, 18, 'av1')).toThrow(/codec/);
  });

  it('writes a vertical frame size', () => {
    expect(encoderArgs(plan(1080, 1920), 'o.mp4', undefined, 18)).toContain('1080x1920');
  });
});

describe('text layout', () => {
  it('is unchanged for 16:9', () => {
    const l = textLayout(1920, 1080);
    expect(l.ref).toBe(1080);
    expect(l.portrait).toBe(false);
    expect(l.titleBaseline).toBe(0.88);
  });

  it('keeps portrait text proportionate and clear of the phone controls', () => {
    const l = textLayout(1080, 1920);
    expect(l.portrait).toBe(true);
    expect(l.ref).toBe(810);
    expect(l.titleBaseline).toBeLessThanOrEqual(0.78);
    expect(l.maxTextWidth).toBeLessThanOrEqual(0.85);
  });
});

import { describe, expect, it } from 'vitest';
import {
  boxAspect,
  collageDraws,
  collageSlots,
  collageTemplate,
  COLLAGE_TEMPLATES,
  drawBounds,
  OVERLAY_FS,
  overlayBox,
  overlayDraw,
  overlayPose,
  parseColor,
  STICKER_CATALOG,
} from '../src/overlay.js';
import { describeFrame, type OverlayItem, type PlanCollage, type PlanOverlay, type RenderPlan } from '../src/plan.js';
import { safeRect } from '../src/text.js';

function item(extra: Partial<OverlayItem> = {}): OverlayItem {
  return {
    id: 'o1', kind: 'photo', source: '/x.jpg', sourceWidth: 1600, sourceHeight: 900, in: 0, hdr: false, anchor: 'time', start: 0, duration: 4,
    x: 0.5, y: 0.5, width: 0.3, aspect: 0, rotation: 0, opacity: 1, fit: 'cover', focusX: 0.5, focusY: 0.5, zoom: 1, radius: 0,
    mask: { shape: 'none', feather: 0 }, border: 0, borderColor: '#ffffff', shadow: 0,
    key: { mode: 'none', color: '#00ff00', tolerance: 0.35, softness: 0.15, spill: 0.5, invert: false }, blend: 'normal',
    animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis: 'none' }, ...extra,
  };
}

const po = (it: OverlayItem, startFrame = 0, frames = 100): PlanOverlay => ({ id: it.id, startFrame, frames, asset: '/x.jpg', assetWidth: 1600, assetHeight: 900, item: it });

describe('overlay layout', () => {
  it('sizes the box from the width and the source aspect', () => {
    const box = overlayBox(item({ width: 0.3 }), 1600, 900, 1920, 1080);
    expect(box.w).toBeCloseTo(576);
    expect(box.h).toBeCloseTo(324);
    expect(box.cx).toBeCloseTo(960);
    expect(box.cy).toBeCloseTo(540);
  });

  it('an explicit aspect wins over the source', () => {
    expect(boxAspect(item({ aspect: 1 }), 1600, 900)).toBe(1);
    expect(boxAspect(item({ aspect: 0 }), 1600, 900)).toBeCloseTo(16 / 9);
    expect(boxAspect(item({ aspect: 0 }), 0, 0)).toBe(1);
  });

  it('keeps a picture in picture and a logo inside the safe area, also in 9:16', () => {
    for (const [W, H] of [[1920, 1080], [1080, 1920]] as const) {
      const safe = safeRect(W, H);
      for (const role of ['pip', 'logo']) {
        const p = overlayPose(item({ role, x: 0.99, y: 0.99, width: 0.2 }), 1600, 900, 1, 4, W, H);
        expect(p.cx + p.w / 2).toBeLessThanOrEqual(safe.x + safe.w + 0.5);
        expect(p.cy + p.h / 2).toBeLessThanOrEqual(safe.y + safe.h + 0.5);
        const q = overlayPose(item({ role, x: 0, y: 0, width: 0.2 }), 1600, 900, 1, 4, W, H);
        expect(q.cx - q.w / 2).toBeGreaterThanOrEqual(safe.x - 0.5);
        expect(q.cy - q.h / 2).toBeGreaterThanOrEqual(safe.y - 0.5);
      }
    }
  });

  it('other overlays may go anywhere', () => {
    const p = overlayPose(item({ role: 'sticker', x: 0.99, y: 0.99, width: 0.2 }), 512, 512, 1, 4, 1920, 1080);
    expect(p.cx).toBeCloseTo(0.99 * 1920);
  });

  it('is the same at every resolution', () => {
    const a = overlayPose(item({ rotation: 10, animation: { in: 'pop', inSeconds: 0.5, out: 'fade', outSeconds: 0.4, emphasis: 'float' } }), 1600, 900, 0.3, 4, 960, 540);
    const b = overlayPose(item({ rotation: 10, animation: { in: 'pop', inSeconds: 0.5, out: 'fade', outSeconds: 0.4, emphasis: 'float' } }), 1600, 900, 0.3, 4, 1920, 1080);
    expect(b.cx / a.cx).toBeCloseTo(2, 5);
    expect(b.w / a.w).toBeCloseTo(2, 5);
    expect(b.rot).toBeCloseTo(a.rot, 9);
    expect(b.alpha).toBeCloseTo(a.alpha, 9);
  });
});

describe('overlay motion and animation', () => {
  it('glides from its own placement to the end of the motion', () => {
    const it = item({ x: 0.2, y: 0.8, width: 0.2, rotation: 0, motion: { x: 0.8, y: 0.2, width: 0.4, rotation: 20, opacity: 0.5, easing: 'linear' } });
    const start = overlayPose(it, 1600, 900, 0, 4, 1000, 500);
    const mid = overlayPose(it, 1600, 900, 2, 4, 1000, 500);
    const end = overlayPose(it, 1600, 900, 4, 4, 1000, 500);
    expect(start.cx).toBeCloseTo(200);
    expect(mid.cx).toBeCloseTo(500);
    expect(end.cx).toBeCloseTo(800);
    expect(end.cy).toBeCloseTo(100);
    expect(end.w).toBeCloseTo(400);
    expect(end.rot).toBeCloseTo((20 * Math.PI) / 180);
    expect(end.alpha).toBeCloseTo(0.5);
  });

  it('fades in and out', () => {
    const it = item({ animation: { in: 'fade', inSeconds: 1, out: 'fade', outSeconds: 1, emphasis: 'none' } });
    expect(overlayPose(it, 16, 9, 0, 6, 100, 100).alpha).toBeCloseTo(0);
    expect(overlayPose(it, 16, 9, 3, 6, 100, 100).alpha).toBeCloseTo(1);
    expect(overlayPose(it, 16, 9, 6, 6, 100, 100).alpha).toBeCloseTo(0);
  });

  it('pops with an overshoot and settles', () => {
    const it = item({ animation: { in: 'pop', inSeconds: 0.5, out: 'none', outSeconds: 0, emphasis: 'none' } });
    const sizes = [0, 0.1, 0.2, 0.3, 0.4, 0.5].map((t) => overlayPose(it, 16, 9, t, 4, 1000, 1000).w);
    expect(sizes[0]).toBeLessThan(sizes[5] as number);
    expect(Math.max(...sizes)).toBeGreaterThan(sizes[5] as number);
    expect(sizes[5]).toBeCloseTo(300);
  });

  it('has a motion preset for every idle animation and each is a function of the time only', () => {
    for (const emphasis of ['bounce', 'float', 'spin', 'pulse', 'sway']) {
      const it = item({ animation: { in: 'none', inSeconds: 0, out: 'none', outSeconds: 0, emphasis } });
      const a = overlayPose(it, 16, 9, 1.37, 4, 1000, 500);
      const b = overlayPose(it, 16, 9, 1.37, 4, 1000, 500);
      const c = overlayPose(it, 16, 9, 2.1, 4, 1000, 500);
      expect(a).toEqual(b);
      expect(JSON.stringify(a)).not.toBe(JSON.stringify(c));
    }
  });

  it('slides in from the named side', () => {
    const left = overlayPose(item({ animation: { in: 'slide-right', inSeconds: 1, out: 'none', outSeconds: 0, emphasis: 'none' } }), 16, 9, 0, 4, 1000, 500);
    expect(left.cx).toBeLessThan(500);
    const up = overlayPose(item({ animation: { in: 'slide-up', inSeconds: 1, out: 'none', outSeconds: 0, emphasis: 'none' } }), 16, 9, 0, 4, 1000, 500);
    expect(up.cy).toBeGreaterThan(250);
  });
});

describe('overlay draw parameters', () => {
  it('maps the mask, the key and the blend mode', () => {
    const d = overlayDraw(po(item({ mask: { shape: 'heart', feather: 0.2, gradient: { angle: 90, from: 0.4, to: 0.9 } }, key: { mode: 'chroma', color: '#00ff00', tolerance: 0.3, softness: 0.1, spill: 0.4, invert: false }, blend: 'screen', border: 0.01, borderColor: '#ff0000' })), 1600, 900, 1, 4, 1920, 1080);
    expect(d.shape).toBe(3);
    expect(d.keyMode).toBe(1);
    expect(d.blend).toBe(2);
    expect(d.gradient?.[1]).toBeCloseTo(1);
    expect(d.border).toBeCloseTo(0.01 * 1080);
    expect(d.borderColor).toEqual([1, 0, 0]);
    expect(d.keyColor).toEqual([0, 1, 0]);
  });

  it('a soft shape is always feathered', () => {
    const d = overlayDraw(po(item({ mask: { shape: 'soft', feather: 0 } })), 1, 1, 1, 4, 1000, 1000);
    expect(d.feather).toBeGreaterThan(5);
  });

  it('the bounds contain the rotated box and the shadow and stay in the frame', () => {
    const d = overlayDraw(po(item({ rotation: 45, shadow: 0.6, x: 0.95 })), 1600, 900, 1, 4, 1000, 500);
    const b = drawBounds(d, 1000, 500);
    expect(b.x + b.w).toBeLessThanOrEqual(1000);
    expect(b.y).toBeGreaterThanOrEqual(0);
    expect(b.w).toBeGreaterThan(0);
    expect(b.x).toBeLessThanOrEqual(d.cx - d.w / 2);
  });

  it('parses colours', () => {
    expect(parseColor('#ff8000')).toEqual([1, 128 / 255, 0]);
    expect(parseColor('nope', [0, 0, 1])).toEqual([0, 0, 1]);
  });

  it('the shader uses no reserved GLSL word', () => {
    expect(OVERLAY_FS).not.toMatch(/\bhalf\b|\bsample\b|\binput\b|\boutput\b/);
  });
});

describe('frames', () => {
  it('lists the overlays that are on screen, bottom first', () => {
    const plan = {
      version: 1, filmId: 'f', width: 100, height: 100, fps: { num: 10, den: 1 }, totalFrames: 100, duration: 10, fadeInFrames: 0, fadeOutFrames: 0,
      clips: [{ id: 'a', kind: 'photo', asset: 'a', assetWidth: 1, assetHeight: 1, startFrame: 0, frames: 100, fit: 'cover' }], transitions: [], titles: [],
      overlays: [po(item({ id: 'x' }), 10, 20), po(item({ id: 'y' }), 20, 20)],
    } as unknown as RenderPlan;
    expect(describeFrame(plan, 5).overlays ?? []).toHaveLength(0);
    expect((describeFrame(plan, 15).overlays ?? []).map((o) => o.overlay.id)).toEqual(['x']);
    const both = describeFrame(plan, 25).overlays ?? [];
    expect(both.map((o) => o.overlay.id)).toEqual(['x', 'y']);
    expect(both[0]?.t).toBeCloseTo(1.5);
    expect(both[1]?.localFrame).toBe(5);
  });

  it('a plan without overlays still works', () => {
    const plan = { version: 1, filmId: 'f', width: 100, height: 100, fps: { num: 10, den: 1 }, totalFrames: 10, duration: 1, fadeInFrames: 0, fadeOutFrames: 0, clips: [{ id: 'a', kind: 'photo', asset: 'a', assetWidth: 1, assetHeight: 1, startFrame: 0, frames: 10, fit: 'cover' }], transitions: [], titles: [] } as unknown as RenderPlan;
    expect(describeFrame(plan, 3).overlays).toEqual([]);
  });
});

describe('collage templates', () => {
  it('are well formed: ids are unique, every layout has its photos and stays in the frame', () => {
    expect(new Set(COLLAGE_TEMPLATES.map((t) => t.id)).size).toBe(COLLAGE_TEMPLATES.length);
    expect(new Set(COLLAGE_TEMPLATES.map((t) => t.count))).toEqual(new Set([2, 3, 4, 6]));
    for (const t of COLLAGE_TEMPLATES) {
      expect(t.landscape).toHaveLength(t.count);
      expect(t.portrait).toHaveLength(t.count);
      for (const s of [...t.landscape, ...t.portrait]) {
        if (s.polaroid) {
          expect(s.x).toBeGreaterThan(-0.02);
          expect(s.x + s.w).toBeLessThan(1.02);
          expect(s.y).toBeGreaterThan(-0.02);
          expect(s.y + s.h).toBeLessThan(1.02);
        } else if (!s.cut) {
          expect(s.x).toBeGreaterThanOrEqual(0);
          expect(s.x + s.w).toBeLessThanOrEqual(1.0001);
          expect(s.y + s.h).toBeLessThanOrEqual(1.0001);
        }
      }
    }
  });

  it('grid cells tile the frame without overlapping', () => {
    for (const id of ['grid-2', 'grid-4', 'grid-6', 'strip-3']) {
      const t = collageTemplate(id);
      for (const layout of [t.landscape, t.portrait]) {
        const area = layout.reduce((sum, s) => sum + s.w * s.h, 0);
        expect(area).toBeCloseTo(1, 6);
      }
    }
  });

  it('applies the gap between photos and uses the portrait layout for 9:16', () => {
    const land = collageSlots('grid-2', 2, 1920, 1080, 0.02);
    const gap = 0.02 * 1080;
    expect(land[1]!.px.x - (land[0]!.px.x + land[0]!.px.w)).toBeCloseTo(gap);
    const port = collageSlots('grid-2', 2, 1080, 1920, 0.02);
    expect(port[1]!.px.y).toBeGreaterThan(port[0]!.px.y + port[0]!.px.h - 1);
    expect(port[1]!.px.x).toBeCloseTo(port[0]!.px.x);
  });

  it('every photo is its own spot and the polaroids are turned', () => {
    const slots = collageSlots('polaroid-4', 4, 1920, 1080, 0.01);
    expect(slots.every((s) => s.polaroid && s.rot !== 0)).toBe(true);
  });
});

describe('collage entrance', () => {
  const collage = (entrance: string): PlanCollage => ({
    spec: { template: 'grid-4', cells: [0, 1, 2, 3].map(() => ({ source: 'p', sourceWidth: 4, sourceHeight: 3, focusX: 0.5, focusY: 0.5 })), gap: 0.01, radius: 0.02, background: 'blur', entrance, stagger: 0.5, motion: 1 },
    cells: [0, 1, 2, 3].map(() => ({ asset: 'p', assetWidth: 400, assetHeight: 300 })),
  });

  it('brings the photos in one after the other', () => {
    expect(collageDraws(collage('pop'), 3, 100, 25, 1920, 1080)).toHaveLength(1);
    expect(collageDraws(collage('pop'), 13, 100, 25, 1920, 1080)).toHaveLength(2);
    expect(collageDraws(collage('pop'), 80, 100, 25, 1920, 1080)).toHaveLength(4);
  });

  it('none shows everything at once', () => {
    expect(collageDraws(collage('none'), 0, 100, 25, 1920, 1080)).toHaveLength(4);
  });

  it('every photo slowly zooms and the zoom never leaves the picture', () => {
    const first = collageDraws(collage('none'), 0, 100, 25, 1920, 1080)[0]!.draw.win;
    const last = collageDraws(collage('none'), 99, 100, 25, 1920, 1080)[0]!.draw.win;
    expect(first[2]).toBeCloseTo(1);
    expect(last[2]).toBeLessThan(first[2]);
    for (const w of [first, last]) {
      expect(w[0]).toBeGreaterThanOrEqual(0);
      expect(w[0] + w[2]).toBeLessThanOrEqual(1.0001);
      expect(w[1] + w[3]).toBeLessThanOrEqual(1.0001);
    }
  });

  it('is deterministic', () => {
    expect(collageDraws(collage('slide'), 7, 100, 25, 1920, 1080)).toEqual(collageDraws(collage('slide'), 7, 100, 25, 1920, 1080));
  });
});

describe('stickers', () => {
  it('has about forty unique, well formed stickers with Spanish names and a group', () => {
    expect(STICKER_CATALOG.length).toBeGreaterThanOrEqual(40);
    expect(new Set(STICKER_CATALOG.map((s) => s.id)).size).toBe(STICKER_CATALOG.length);
    for (const s of STICKER_CATALOG) {
      expect(s.svg.startsWith('<svg ')).toBe(true);
      expect(s.svg.endsWith('</svg>')).toBe(true);
      expect(s.svg).toContain('viewBox="0 0 512 512"');
      expect(s.name.length).toBeGreaterThan(2);
      expect(s.group.length).toBeGreaterThan(2);
      expect(s.svg).not.toMatch(/<script|href=|xlink|<image/i);
    }
  });
});

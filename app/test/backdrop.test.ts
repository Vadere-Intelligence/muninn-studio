import { describe, expect, it } from 'vitest';
import { backdropPatch, backdropValues, DEFAULT_AMOUNT, DEFAULT_BLOOM, DEFAULT_SOFTNESS, enableBackdrop, subjectRasterFrom, tidyBackdrop } from '../src/lib/backdrop';
import { patchLook, tidyLook } from '../src/lib/look';

const raster = { width: 4, height: 2, data: 'AP8A/wD/AP8A/w==' };

describe('background blur settings', () => {
  it('is kept only when it is on and has a subject', () => {
    expect(tidyBackdrop(null)).toBeNull();
    expect(tidyBackdrop({ enabled: false, raster })).toBeNull();
    expect(tidyBackdrop({ enabled: true })).toBeNull();
    expect(tidyBackdrop({ enabled: true, raster: { width: 0, height: 0, data: '' } })).toBeNull();
    expect(tidyBackdrop({ enabled: true, raster })).toEqual({ enabled: true, raster });
  });

  it('leaves the default numbers out and clamps the others', () => {
    expect(tidyBackdrop({ enabled: true, raster, amount: DEFAULT_AMOUNT, softness: DEFAULT_SOFTNESS, bloom: DEFAULT_BLOOM })).toEqual({ enabled: true, raster });
    expect(tidyBackdrop({ enabled: true, raster, amount: 7, softness: -2, bloom: 0.456 })).toEqual({ enabled: true, raster, amount: 1, softness: 0, bloom: 0.46 });
  });

  it('shows the defaults and patches one slider at a time', () => {
    expect(backdropValues(null)).toEqual({ amount: 0.5, softness: 0.4, bloom: 0 });
    const on = enableBackdrop(null, raster);
    expect(on).toEqual({ enabled: true, raster });
    const more = backdropPatch(on, { amount: 0.8 });
    expect(more).toEqual({ enabled: true, raster, amount: 0.8 });
    expect(backdropValues(more).amount).toBe(0.8);
    expect(backdropPatch(more, { softness: 0.1 })).toEqual({ enabled: true, raster, amount: 0.8, softness: 0.1 });
    expect(backdropPatch(more, { enabled: false })).toBeNull();
  });

  it('keeps the sliders the person had when it is switched on again', () => {
    expect(enableBackdrop({ enabled: false, amount: 0.9 }, raster)).toEqual({ enabled: true, raster, amount: 0.9 });
  });
});

describe('where the subject comes from', () => {
  it('reuses the selection of a Sujeto or Fondo mask', () => {
    expect(subjectRasterFrom(null)).toBeNull();
    expect(subjectRasterFrom([{ id: 'a', kind: 'linear' }])).toBeNull();
    expect(subjectRasterFrom([{ id: 'a', kind: 'sky', raster }])).toBeNull();
    expect(subjectRasterFrom([{ id: 'a', kind: 'subject', raster }])).toBe(raster);
    expect(subjectRasterFrom([{ id: 'a', kind: 'linear' }, { id: 'b', kind: 'background', raster }])).toBe(raster);
    expect(subjectRasterFrom([{ id: 'a', kind: 'subject' }])).toBeNull();
  });
});

describe('the look keeps the blur only when it does something', () => {
  it('drops a switched-off blur and keeps an active one', () => {
    expect(tidyLook({ exposure: 0.1, backgroundBlur: { enabled: false, raster } })).toEqual({ exposure: 0.1 });
    expect(tidyLook({ backgroundBlur: { enabled: true, raster, amount: 0.5 } })).toEqual({ backgroundBlur: { enabled: true, raster } });
    expect(patchLook({ exposure: 0.1 }, { backgroundBlur: enableBackdrop(null, raster) })).toEqual({ exposure: 0.1, backgroundBlur: { enabled: true, raster } });
  });
});

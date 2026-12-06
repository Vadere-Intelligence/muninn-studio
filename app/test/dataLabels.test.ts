import { describe, expect, it } from 'vitest';
import {
  COLLAGE_TEMPLATES,
  CURVE_PRESETS,
  FONT_CATALOG,
  FRAMES,
  FX_FAMILIES,
  FX_LIST,
  LEAKS,
  PARTICLE_STYLES,
  PRESETS,
  STICKER_CATALOG,
  STICKER_GROUPS,
  TEXT_TEMPLATES,
  VEHICLES,
  VEHICLE_COLORS,
  checkShaderSource,
  listTransitions,
  rendererLocale,
  setRendererLocale,
} from 'muninn-renderer';
import labels from '../../renderer/src/transition-labels.es.json';
import { en, es } from '../src/locales';
import { setLocale } from '../src/lib/i18n';
import { dataLabel } from '../src/lib/dataLabels';

type Row = [kind: string, id: string, label: string];

const textTemplates = (TEXT_TEMPLATES as unknown as { templates: { id: string; name: string; group: string }[] }).templates;
const transitionLabels = labels as Record<string, { label: string; family: string }>;

const rows: Row[] = [
  ...FX_FAMILIES.map((f): Row => ['effectFamily', f, f]),
  ...FX_LIST.map((e): Row => ['effect', e.id, e.label]),
  ...PRESETS.flatMap((p): Row[] => [['preset', p.id, p.label], ['look', p.id, p.label]]),
  ...LEAKS.map((l): Row => ['flare', l.id, l.label]),
  ...FRAMES.map((l): Row => ['frame', l.id, l.label]),
  ...CURVE_PRESETS.map((l): Row => ['curvePreset', l.id, l.label]),
  ...PARTICLE_STYLES.map((p): Row => ['particle', p.id, p.label]),
  ...VEHICLES.map((v): Row => ['vehicle', v.id, v.label]),
  ...VEHICLE_COLORS.map((c): Row => ['vehicleColor', c.id, c.label]),
  ...FONT_CATALOG.map((f): Row => ['font', f.family, f.label]),
  ...[...new Set(FONT_CATALOG.map((f) => f.category))].map((c): Row => ['fontCategory', c, '']),
  ...[...new Set(Object.values(transitionLabels).map((t) => t.family)), 'Mis efectos'].map((f): Row => ['transitionFamily', f, f]),
  ...listTransitions().map((t): Row => ['transition', t.name, transitionLabels[t.name]?.label ?? t.name]),
  ...textTemplates.map((t): Row => ['textTemplate', t.id, t.name]),
  ...[...new Set(textTemplates.map((t) => t.group))].map((g): Row => ['textTemplateGroup', g, g]),
  ...textTemplates.map((t): Row => ['textTemplateText', t.id, '']),
  ...STICKER_CATALOG.map((s): Row => ['sticker', s.id, s.name]),
  ...STICKER_GROUPS.map((g): Row => ['stickerGroup', g, g]),
  ...COLLAGE_TEMPLATES.map((c): Row => ['collage', c.id, c.name]),
  ...[...new Set(COLLAGE_TEMPLATES.map((c) => c.group))].map((g): Row => ['collageGroup', g, g]),
];

const THEMES = ['viaje', 'familia', 'boda', 'cumpleanos', 'navidad', 'aventura', 'elegante', 'retro'];
for (const id of THEMES) {
  rows.push(['theme', id, ''], ['themeBlurb', id, '']);
}

describe('names of things defined by id', () => {
  it('covers every id the renderer exports, in both languages', () => {
    const missing: string[] = [];
    for (const [kind, id] of rows) {
      const key = `data.${kind}.${id}`;
      for (const [lang, catalog] of [['es', es], ['en', en]] as const) {
        if (!((catalog as Record<string, string>)[key])) {
          missing.push(`${lang}:${key}`);
        }
      }
    }
    expect(missing).toEqual([]);
  });

  it('keeps the Spanish label the renderer ships', () => {
    for (const [kind, id, label] of rows) {
      if (label) {
        expect((es as Record<string, string>)[`data.${kind}.${id}`], `${kind}.${id}`).toBe(label);
      }
    }
  });

  it('has no data key without a renderer id behind it', () => {
    const known = new Set(rows.map(([kind, id]) => `data.${kind}.${id}`));
    const extra = Object.keys(es).filter((k) => k.startsWith('data.') && !known.has(k));
    expect(extra).toEqual([]);
  });

  it('follows the active language and falls back to the given label', () => {
    setLocale('en');
    expect(dataLabel('effect', 'neon', 'Neón')).toBe('Neon');
    expect(dataLabel('effect', 'no-such-effect', 'Fallback')).toBe('Fallback');
    setLocale('es');
    expect(dataLabel('effect', 'oil', 'Óleo')).toBe('Óleo');
  });

  it('translates every collage group heading (review #16)', () => {
    setLocale('en');
    for (const group of new Set(COLLAGE_TEMPLATES.map((t) => t.group))) {
      expect(Object.keys(en)).toContain(`data.collageGroup.${group}`);
    }
    expect(dataLabel('collageGroup', 'Dos fotos', 'Dos fotos')).toBe('Two photos');
    setLocale('es');
  });

  it('hands the language to the renderer', () => {
    setLocale('en');
    expect(rendererLocale()).toBe('en');
    expect(checkShaderSource('void main() { for (int i = 0; i < n; i++) {} }').problems).toEqual(['‘for’ loops need a fixed limit.']);
    setLocale('es');
    expect(rendererLocale()).toBe('es');
    expect(checkShaderSource('void main() { for (int i = 0; i < n; i++) {} }').problems).toEqual(['Los bucles «for» necesitan un límite fijo.']);
    setRendererLocale('es');
  });
});

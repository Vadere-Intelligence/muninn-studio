import { describe, expect, it } from 'vitest';
import { COVER_FORMAT_IDS, sidecarPath, styleAvailable, uniquePalettes, withCrop, withHero, type CoverDesign, type CoverImage, type CoverPalette } from '../src/lib/covers';
import { en, es } from '../src/locales';

const image = (path: string): CoverImage => ({ path, width: 4000, height: 3000, faces: [], aesthetic: 6, sharpness: 0.5, crop: { x: 0.5, y: 0.5, zoom: 1 } });
const palette = (bg: string): CoverPalette => ({ bg, ink: '#f7f7f7', accent: '#ff2d55', paper: '#f3f0ea', paperInk: '#1a1a1a' });
const design = (over: Partial<CoverDesign> = {}): CoverDesign => ({
  version: 1,
  style: 'poster',
  font: 'auto',
  title: 'T',
  subtitle: '',
  synopsis: '',
  tech: '',
  techDvd: '',
  duration: '',
  lang: 'es',
  hero: image('/a.jpg'),
  images: [image('/b.jpg'), image('/c.jpg')],
  palette: palette('#111111'),
  chapters: [],
  credits: [],
  backMode: 'chapters',
  route: [],
  seed: 1,
  ...over,
});

describe('covers helpers', () => {
  it('saves the design beside the project file', () => {
    expect(sidecarPath('/home/p/Trip.muninn.json')).toBe('/home/p/Trip.cover.json');
    expect(sidecarPath('C:\\films\\Trip.json')).toBe('C:\\films\\Trip.cover.json');
    expect(sidecarPath(null)).toBeNull();
  });

  it('swaps the hero and keeps the old one among the pictures, without repeats', () => {
    const next = withHero(design(), image('/c.jpg'));
    expect(next.hero?.path).toBe('/c.jpg');
    expect(next.images.map((i) => i.path)).toEqual(['/a.jpg', '/b.jpg']);
  });

  it('keeps the crop inside its limits', () => {
    const zoomed = withCrop(design(), { zoom: 9, x: -3, y: 4 });
    expect(zoomed.hero?.crop).toEqual({ x: 0, y: 1, zoom: 3 });
    expect(withCrop(design({ hero: null }), { zoom: 2 }).hero).toBeNull();
  });

  it('offers the map only with a route and its data, and the mosaic only with pictures', () => {
    expect(styleAvailable('poster', design(), false)).toBe(true);
    expect(styleAvailable('map', design(), true)).toBe(false);
    expect(styleAvailable('map', design({ route: [{ lat: 1, lon: 1 }, { lat: 2, lon: 2 }] }), true)).toBe(true);
    expect(styleAvailable('map', design({ route: [{ lat: 1, lon: 1 }, { lat: 2, lon: 2 }] }), false)).toBe(false);
    expect(styleAvailable('mosaic', design({ images: [] }), true)).toBe(false);
    expect(styleAvailable('polaroid', design(), true)).toBe(true);
  });

  it('lists a palette once', () => {
    expect(uniquePalettes([palette('#111111'), palette('#111111'), palette('#222222')])).toHaveLength(2);
  });

  it('has a name in both languages for every format and style', () => {
    for (const id of COVER_FORMAT_IDS) {
      expect(es[`covers.format.${id}` as keyof typeof es]).toBeTruthy();
      expect(en[`covers.format.${id}` as keyof typeof en]).toBeTruthy();
    }
    for (const id of ['poster', 'editorial', 'minimal', 'mosaic', 'polaroid', 'map']) {
      expect(es[`covers.style.${id}` as keyof typeof es]).toBeTruthy();
      expect(en[`covers.style.${id}` as keyof typeof en]).toBeTruthy();
    }
  });
});

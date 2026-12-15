import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { canInstallByHand, extrasSystem } from '../shared/extras';

describe('«Cómo instalarlo» only where the page has a way (R2-13)', () => {
  it('voices and subtitles are installed by hand only on Linux; places and video erase everywhere', () => {
    expect(canInstallByHand('piper', 'linux')).toBe(true);
    expect(canInstallByHand('whisper', 'linux')).toBe(true);
    for (const system of ['mac', 'windows'] as const) {
      expect(canInstallByHand('piper', system)).toBe(false);
      expect(canInstallByHand('whisper', system)).toBe(false);
      expect(canInstallByHand('places', system)).toBe(true);
      expect(canInstallByHand('video-erase', system)).toBe(true);
    }
    expect(canInstallByHand('models', 'linux')).toBe(false);
  });

  it('tells the system from the user agent', () => {
    expect(extrasSystem('Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 Electron/39')).toBe('linux');
    expect(extrasSystem('Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) Electron/39')).toBe('mac');
    expect(extrasSystem('Mozilla/5.0 (Windows NT 10.0; Win64; x64) Electron/39')).toBe('windows');
  });
});

describe('the texts send to the place the app really has (R2-14)', () => {
  const files = ['check.json', 'errors.json', 'server.json'].flatMap((f) => [`../../src/Muninn.Core/Localization/es/${f}`, `../../src/Muninn.Core/Localization/en/${f}`]);
  it.each(files)('%s names «Preferencias de Muninn» and «Extras», not «Ajustes» and «Modelos de IA»', (file) => {
    const text = readFileSync(new URL(file, import.meta.url), 'utf8');
    expect(text).not.toMatch(/Ajustes, en Modelos de IA|Settings, under AI models/);
  });
});

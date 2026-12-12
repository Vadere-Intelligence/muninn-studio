// Fonts of the opening slide (the pixels are checked in textFonts.pixels.test.ts).
import { describe, expect, it } from 'vitest';
import { INTRO_STYLES, introDateFont, introPlaceFont, type IntroStyle } from '../src/renderer.js';
import { FALLBACK_FONTS } from '../src/text.js';

describe('fonts of the opening slide', () => {
  it('measures and draws the place with the place font and the date with the date font', () => {
    for (const [id, s] of Object.entries(INTRO_STYLES)) {
      expect(introPlaceFont(s, 50), id).toBe(`${s.italic ? 'italic ' : ''}${s.placeWeight} 50px "${s.place}", ${FALLBACK_FONTS}`);
      expect(introDateFont(s, 20), id).toBe(`${s.dateWeight} 20px "${s.date}", ${FALLBACK_FONTS}`);
    }
    expect(introPlaceFont(INTRO_STYLES.script as IntroStyle, 10)).toContain('"Dancing Script"');
    expect(introPlaceFont(INTRO_STYLES.serif as IntroStyle, 10)).toMatch(/^italic 600 10px "Playfair Display"/);
  });
});

import { describe, expect, it } from 'vitest';
import { pickWhisperModel } from '../src/lib/prefs';

describe('subtitle model choice', () => {
  it('uses the wanted model when it is installed', () => {
    expect(pickWhisperModel('medium', ['small', 'medium'])).toBe('medium');
  });

  it('falls back to small, then to whatever there is', () => {
    expect(pickWhisperModel('medium', ['small'])).toBe('small');
    expect(pickWhisperModel('medium', ['base'])).toBe('base');
    expect(pickWhisperModel('medium', [])).toBe('small');
  });
});

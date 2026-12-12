import { afterEach, describe, expect, it } from 'vitest';
import raw from '../src/text-templates.json';
import { TEXT_TEMPLATES, templateText } from '../src/textTemplates';
import { setRendererLocale } from '../src/locale';

// The examples of the text templates follow the language of the app (review 05: an English interface showed «Gijón · 12 de agosto de 2025»).
describe('text template examples', () => {
  afterEach(() => setRendererLocale('es'));

  const templates = (TEXT_TEMPLATES as unknown as { templates: { id: string; text: string }[] }).templates;
  const byId = (id: string) => templates.find((t) => t.id === id)!;

  it('every template has an English example that is not the Spanish one', () => {
    for (const t of (raw as unknown as { templates: { id: string; text: string; textEn?: string }[] }).templates) {
      expect(t.textEn, t.id).toBeTruthy();
      expect(t.textEn, t.id).not.toBe(t.text);
    }
  });

  it('the example is read in the language the renderer is set to, also after a switch', () => {
    setRendererLocale('es');
    expect(byId('congrats').text).toBe('¡Felicidades!');
    expect(byId('lower-third-classic').text).toBe('Gijón\n12 de agosto de 2025');
    setRendererLocale('en');
    expect(byId('congrats').text).toBe('Congratulations!');
    expect(byId('lower-third-classic').text).toBe('Brighton\n12 August 2025');
    expect(byId('trailer').text).toBe('This time\nit’s for real');
    // a copy of the template (what the app spreads into a new text) carries the example of that moment
    expect({ ...byId('credits-end') }.text).toBe('The end');
    expect(templateText({ text: 'Fin', textEn: 'The end' })).toBe('The end');
    setRendererLocale('es');
    expect({ ...byId('credits-end') }.text).toBe('Fin');
  });

  it('keeps the rest of every template as it is in the file', () => {
    const file = (raw as unknown as { templates: Record<string, unknown>[] }).templates;
    expect(templates.map((t) => t.id)).toEqual(file.map((t) => t.id));
    for (const [i, t] of templates.entries()) {
      const { text: _a, ...rest } = t as unknown as Record<string, unknown>;
      const { text: _b, ...fileRest } = file[i]!;
      expect(rest).toEqual(fileRest);
    }
  });
});

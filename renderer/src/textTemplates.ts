// The ready-made text looks (text-templates.json) as the app reads them. Each template's `text` is an example in the language the renderer was set
// to with `setRendererLocale` (Spanish by default, `textEn` in the file for English): it is read when asked for, so a template chosen after the
// language changed starts with an example in the new language. The JSON file itself stays shared with Muninn.Core (TextTemplates).
import raw from './text-templates.json';
import { rendererLocale } from './locale.js';

interface RawTemplate {
  id: string;
  text: string;
  textEn?: string;
  [key: string]: unknown;
}

/** The example of a template in the active language. */
export function templateText(template: { text: string; textEn?: string }): string {
  return rendererLocale() === 'en' && template.textEn ? template.textEn : template.text;
}

const templates = (raw as unknown as { templates: RawTemplate[] }).templates.map((template) => {
  const { text: _spanish, ...rest } = template;
  return Object.defineProperty({ ...rest }, 'text', {
    enumerable: true,
    get: () => templateText(template),
  }) as RawTemplate;
});

export const TEXT_TEMPLATES = { ...(raw as object), templates } as unknown as typeof raw;

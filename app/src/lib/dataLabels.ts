// Names of things that the renderer or the engine defines by id (effects, looks, transitions, vehicles, fonts...).
// The renderer keeps its Spanish label as the fallback; the `data` catalogue has both languages, keyed `data.<kind>.<id>`.
import { tDynamic } from './i18n';

export type DataKind =
  | 'effect'
  | 'effectFamily'
  | 'look'
  | 'flare'
  | 'particle'
  | 'vehicle'
  | 'font'
  | 'fontCategory'
  | 'transition'
  | 'transitionFamily'
  | 'textTemplate'
  | 'textTemplateGroup'
  | 'sticker'
  | 'stickerGroup'
  | 'collage'
  | 'collageGroup'
  | 'frame'
  | 'curvePreset'
  | 'vehicleColor'
  | 'textTemplateText'
  | 'themeBlurb'
  | 'theme'
  | 'preset';

/** The name of a thing in the active language; `fallback` (the label the renderer or engine ships, in Spanish) when the catalogue has none. */
export function dataLabel(kind: DataKind, id: string, fallback: string): string {
  return tDynamic(`data.${kind}.${id}`, fallback);
}

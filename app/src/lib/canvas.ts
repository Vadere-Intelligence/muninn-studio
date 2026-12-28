import type { ReframeMode } from './types';

export const CANVASES: { id: string; w: number; h: number }[] = [
  { id: '16:9', w: 16, h: 9 },
  { id: '9:16', w: 9, h: 16 },
  { id: '1:1', w: 1, h: 1 },
  { id: '4:5', w: 4, h: 5 },
  { id: '4:3', w: 4, h: 3 },
  { id: '21:9', w: 21, h: 9 },
];

/** The shape of the whole film. The picture, the camera moves, the safe area of the texts and the export all follow it. */
export function canvasOf(output: { width: number; height: number }): string {
  const ratio = output.width / Math.max(1, output.height);
  const found = CANVASES.find((c) => Math.abs(ratio / (c.w / c.h) - 1) < 0.01);
  return found?.id ?? 'custom';
}

/** How what does not fit is cut when a film gets another shape: as the film says, or following the subject in an upright one. */
export function reframeFor(aspect: string, own: ReframeMode | null | undefined): ReframeMode | undefined {
  const shape = CANVASES.find((c) => c.id === aspect);
  return own ?? ((shape?.h ?? 0) > (shape?.w ?? 0) ? 'smart' : undefined);
}

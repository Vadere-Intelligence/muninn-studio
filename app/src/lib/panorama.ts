// Panoramic photos: very wide pictures are panned across instead of letterboxed. Mirrors `Panoramas` in Muninn.Core (same maths, same layout space:
// the output frame normalised to 0..1), so a change made here frames the photo exactly like the director does.
import { mapClip } from './edit';
import type { Clip, KenBurns, Project } from './types';

export type PanoramaMode = 'pan' | 'sweep' | 'off' | 'planet' | 'unfold';

/** The 360 degree projections: the renderer draws them, there is no camera move to plan. */
export function isProjected(mode: PanoramaMode): boolean {
  return mode === 'planet' || mode === 'unfold';
}

/** Width over height from which a photo counts as a panorama. */
export const PANORAMA_MIN_ASPECT = 2.2;

export function isWidePhoto(width: number, height: number): boolean {
  return height > 0 && width / height >= PANORAMA_MIN_ASPECT;
}

/** Where the picture sits in layout space when it fills the frame (can go past 0..1: the overflow is what the pan reveals). */
export function coverRect(imageW: number, imageH: number, outW: number, outH: number): { x: number; y: number; w: number; h: number } {
  const image = imageW / Math.max(1, imageH);
  const out = outW / Math.max(1, outH);
  const wide = image > out;
  const w = wide ? image / out : 1;
  const h = wide ? 1 : out / image;
  return { x: (1 - w) / 2, y: (1 - h) / 2, w, h };
}

const round4 = (n: number): number => Math.round(n * 10000) / 10000;

/** The move over a panorama: windows as big as the frame (a tighter one for a 360 degree sweep) from one end of the picture to the other. Null when there is nothing to pan. */
export function panoramaMove(mode: PanoramaMode, imageW: number, imageH: number, outW: number, outH: number, rightToLeft = false): KenBurns | null {
  if (mode === 'off' || isProjected(mode)) {
    return null;
  }
  const image = coverRect(imageW, imageH, outW, outH);
  const size = mode === 'sweep' ? 0.5 : 1;
  const left = image.x;
  const right = image.x + image.w - size;
  if (right - left < 0.02) {
    return null;
  }
  const top = mode === 'sweep' ? image.y + (image.h - size) * 0.45 : 0;
  const a = { x: round4(left), y: round4(top), w: size, h: size };
  const b = { x: round4(right), y: round4(top), w: size, h: size };
  return rightToLeft ? { from: b, to: a, easing: 'ease-in-out' } : { from: a, to: b, easing: 'ease-in-out' };
}

/** What the clip does now: its own choice, else a pan when the photo is wide. */
export function panoramaOf(clip: Pick<Clip, 'panorama' | 'sourceWidth' | 'sourceHeight' | 'kind'>): PanoramaMode {
  if (clip.kind !== 'photo') {
    return 'off';
  }
  return clip.panorama ?? (isWidePhoto(clip.sourceWidth, clip.sourceHeight) ? 'pan' : 'off');
}

/** Shows a photo as a panorama (`pan`, `sweep`) or whole (`off`: letterboxed over its own blur). */
export function setPanorama(project: Project, clipId: string, mode: PanoramaMode, reverse = false): Project {
  const { width, height } = project.output;
  return mapClip(project, clipId, (c) => {
    if (mode === 'off') {
      return { ...c, panorama: 'off', fit: 'contain-blur', kenBurns: null };
    }
    if (isProjected(mode)) {
      return { ...c, panorama: mode, fit: 'cover', kenBurns: null };
    }
    const move = panoramaMove(mode, c.sourceWidth, c.sourceHeight, width, height, reverse);
    return { ...c, panorama: mode, fit: 'cover', kenBurns: move };
  });
}

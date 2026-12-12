// «Foto en 3D»: a still photo drawn as a 2.5D scene. The camera moves a little and what is near moves against what is far (parallax).
//
// The scene is two layers. The foreground is the photo itself, with an opacity map (where the near part is). The background is the photo again, with the colours behind the
// foreground baked into the band the camera can uncover (an inpainting of the band, so there is something to show there instead of a smear). Every output pixel looks for the
// surface that covers it: the foreground by marching along the viewing ray over the depth map (parallax occlusion), the background by a few fixed-point steps (its depth is
// smooth). The result is a picture of the same proportions and size as the photo, so the scene's Ken Burns, looks, faces and everything after it work on it unchanged and the
// preview, the MP4, `export.frame` and the disc menus draw exactly the same pixels.
//
// Depth image: R = depth of the foreground layer (near is 1; carried on beyond its silhouette), G = depth of the background layer (carried on under the foreground), B = foreground opacity. Background image: RGBA, alpha = where it replaces the photo.
import type { PlanClip, PlanDepth3d } from './plan.js';
import { ease } from './plan.js';

/** Suffixes of the ids of the layers of a 3D scene (drawn like scenes of their own: textures are cached and freed by these ids). */
export const DEPTH3D_BACKGROUND_SUFFIX = '#bg3d';
export const DEPTH3D_DEPTH_SUFFIX = '#depth3d';

/** Peak parallax between the nearest and the farthest thing, as a fraction of the frame's width, at amount 1 (mirrors `Depth3dPolicy.MaxShift`). */
export const DEPTH3D_MAX_SHIFT = 0.06;

/** The depth that does not move at all: the camera pivots around a plane near the background, so the foreground travels the most and the far side a little the other way. */
export const DEPTH3D_REFERENCE = 0.3;

/** Longest side of the picture the 3D pass makes, whatever the GPU allows (a bigger photo is drawn at this size; the scene's own crop and zoom come after). */
export const DEPTH3D_MAX_SIDE = 8192;

/**
 * Size of the picture the 3D pass draws a photo into: 1.6 times the longest side of the output (the same margin the photo itself is decoded with, so the scene's
 * crop and zoom do not magnify it more than they would a flat photo), never bigger than the photo, nor than `maxTextureSize` and `DEPTH3D_MAX_SIDE`.
 */
export function depth3dTargetSize(outWidth: number, outHeight: number, photoWidth: number, photoHeight: number, maxTextureSize: number): { width: number; height: number } {
  const side = Math.min(DEPTH3D_MAX_SIDE, maxTextureSize, Math.max(1024, Math.round(Math.max(outWidth, outHeight) * 1.6)));
  const scale = Math.min(1, side / Math.max(photoWidth, photoHeight));
  return { width: Math.max(2, Math.round(photoWidth * scale)), height: Math.max(2, Math.round(photoHeight * scale)) };
}

export type Depth3dMotion = 'orbit' | 'slide' | 'dolly';

export interface Depth3dCamera {
  /** Shift (fractions of the picture) of a surface one depth unit nearer than the reference. */
  shift: [number, number];
  /** Radial scale about the middle for a surface one depth unit nearer than the reference. */
  zoom: number;
  /** Margin (fractions of the picture, each side) that is cut away so the camera never runs out of picture. */
  pad: [number, number];
}

export function depth3dMotion(value: string | null | undefined): Depth3dMotion {
  return value === 'slide' || value === 'dolly' ? value : 'orbit';
}

/** The clip of the background layer of a 3D scene, drawn like a photo of its own. */
export function depth3dBackgroundClip(clip: PlanClip): PlanClip {
  const d = clip.depth3d as PlanDepth3d;
  return { id: clip.id + DEPTH3D_BACKGROUND_SUFFIX, kind: 'photo', asset: d.background, assetWidth: d.backgroundWidth, assetHeight: d.backgroundHeight, startFrame: clip.startFrame, frames: clip.frames, fit: 'cover' };
}

/** The clip of the depth layer of a 3D scene. */
export function depth3dDepthClip(clip: PlanClip): PlanClip {
  const d = clip.depth3d as PlanDepth3d;
  return { id: clip.id + DEPTH3D_DEPTH_SUFFIX, kind: 'photo', asset: d.depth, assetWidth: d.depthWidth, assetHeight: d.depthHeight, startFrame: clip.startFrame, frames: clip.frames, fit: 'cover' };
}

/** The two layer clips of a 3D scene (none for a flat one), for prefetching and freeing them with the scene. */
export function depth3dClips(clip: PlanClip): PlanClip[] {
  return clip.depth3d ? [depth3dBackgroundClip(clip), depth3dDepthClip(clip)] : [];
}

/**
 * Where the camera is at `t` (0..1 over the scene, eased in and out). `aspect` is width over height of the picture, so a vertical shift is the same distance in pixels as a
 * horizontal one. The camera starts and ends at the extremes of its move, so the first and the last frame differ the most and the middle is the photo as it was shot.
 */
export function depth3dCamera(motion: Depth3dMotion, amount: number, t: number, aspect: number): Depth3dCamera {
  const s = DEPTH3D_MAX_SHIFT * Math.min(1, Math.max(0, amount));
  const e = ease('ease-in-out', Math.min(1, Math.max(0, t)));
  const run = 2 * e - 1;
  let cx = 0;
  let cy = 0;
  let z = 0;
  switch (motion) {
    case 'slide':
      cx = run;
      break;
    case 'dolly':
      z = run;
      break;
    default:
      cx = run;
      cy = 0.5 * Math.sin(Math.PI * e);
  }
  const reach = Math.max(DEPTH3D_REFERENCE, 1 - DEPTH3D_REFERENCE);
  const maxCx = motion === 'dolly' ? 0 : 1;
  const maxCy = motion === 'orbit' ? 0.5 : 0;
  const maxZ = motion === 'dolly' ? 1 : 0;
  // The largest move of any surface, in each axis (the zoom term moves the edges of the picture the most, by half the zoom).
  const padX = reach * (s * maxCx + s * maxZ) + 0.002;
  const padY = reach * (s * maxCy * aspect + s * maxZ) + 0.002;
  return { shift: [s * cx, s * cy * aspect], zoom: 2 * s * z, pad: [padX, padY] };
}

export const DEPTH3D_FS = `#version 300 es
precision highp float;
uniform sampler2D uPhoto;
uniform sampler2D uBg;
uniform sampler2D uDepth;
uniform vec2 uShift;
uniform float uZoom;
uniform vec2 uPad;
uniform float uRef;
uniform float uLod;
in vec2 _uv;
out vec4 o;

// Where in the photo the point that is seen at q lies when it is k nearer than the reference depth.
vec2 srcAt(vec2 q, float k) {
  return q - k * (uShift + (q - 0.5) * uZoom);
}
vec3 depthAt(vec2 s) {
  return textureLod(uDepth, s, 0.0).rgb;
}
void main() {
  vec2 q = 0.5 + (_uv - 0.5) * (1.0 - 2.0 * uPad);

  // The background layer: its depth is smooth, so a few steps of "where would this pixel come from" settle on it.
  vec2 sb = q;
  for (int i = 0; i < 6; i++) {
    sb = srcAt(q, depthAt(sb).g - uRef);
  }
  vec4 back = textureLod(uBg, sb, 0.0);
  vec3 under = mix(textureLod(uPhoto, sb, uLod).rgb, back.rgb, back.a);

  // The foreground layer: the same, on its own depth (carried on beyond its silhouette in the depth image, so the steps settle at the edge too). Its opacity says where it is.
  vec2 sf = q;
  for (int i = 0; i < 8; i++) {
    sf = srcAt(q, depthAt(sf).r - uRef);
  }
  vec3 color = under;
  float cover = smoothstep(0.15, 0.6, depthAt(sf).b);
  if (cover > 0.0) {
    color = mix(under, textureLod(uPhoto, sf, uLod).rgb, cover);
  }
  o = vec4(color, 1.0);
}
`;

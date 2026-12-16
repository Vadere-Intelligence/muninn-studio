// How the photo shaders read the photo. Everything that samples it goes through `srcTex(tc)` and `srcLod(tc, lod)`, with `tc` in the whole photo
// (bottom-up, like the texture) and `lod` counted in pixels of `uTexSize`, the size of the photo the picture is computed for.
//
// Normally there is one texture, the photo itself, and both are the plain GLSL functions: the shader is the one it always was.
//
// A scene that enlarges a small part of a very big photo has two: `uSrc`, the whole photo reduced (the blurred backdrop, clarity, glow and mirrors look far
// from the pixel they paint, so it is always there), and `uDetail`, the part that is seen, with the pixels the frame needs. `uRegion` says where that part
// sits (x, y, w, h in 0..1 of the whole photo, from the top-left corner). The sharp part answers while the whole photo does not have the pixels asked for.

import type { PhotoDetail, PlanClip } from './plan.js';

/** Suffix of the id of the sharp part of a scene's photo (a texture of its own, cached and freed with the scene). */
export const DETAIL_SUFFIX = '#detail';

/** The plain way: the photo is one texture. */
const ONE_TEXTURE = `
vec4 srcTex(vec2 tc) { return texture(uSrc, tc); }
vec4 srcLod(vec2 tc, float lod) { return textureLod(uSrc, tc, lod); }
`;

const WITH_DETAIL = `
uniform sampler2D uDetail;
uniform vec4 uRegion;
vec4 srcLod(vec2 tc, float lod) {
  // How many halvings the whole photo is below the size the lod is counted in.
  float down = max(0.0, log2(uTexSize.x / float(textureSize(uSrc, 0).x)));
  vec4 whole = textureLod(uSrc, tc, lod - down);
  vec2 size = vec2(textureSize(uDetail, 0));
  vec2 r = (vec2(tc.x, 1.0 - tc.y) - uRegion.xy) / uRegion.zw;
  // Pixels to the nearest side of the part; a side that is the photo's own border is no seam.
  vec2 lo = r * size + vec2(uRegion.x <= 0.0 ? 1e6 : 0.0, uRegion.y <= 0.0 ? 1e6 : 0.0);
  vec2 hi = (1.0 - r) * size + vec2(uRegion.x + uRegion.z >= 1.0 ? 1e6 : 0.0, uRegion.y + uRegion.w >= 1.0 ? 1e6 : 0.0);
  float inside = clamp(min(min(lo.x, lo.y), min(hi.x, hi.y)) / 8.0, 0.0, 1.0);
  float weight = inside * (1.0 - smoothstep(down, down + 1.0, lod));
  if (weight <= 0.0) {
    return whole;
  }
  float partDown = log2(uTexSize.x * uRegion.z / size.x);
  return mix(whole, textureLod(uDetail, vec2(r.x, 1.0 - r.y), lod - partDown), weight);
}
vec4 srcTex(vec2 tc) {
  vec2 dx = dFdx(tc) * uTexSize;
  vec2 dy = dFdy(tc) * uTexSize;
  float lod = 0.5 * log2(max(max(dot(dx, dx), dot(dy, dy)), 1e-12));
  // A part has a little more than a pixel for each of the frame's while the camera has not closed in yet. Blending in its half-size copy there would take away
  // a good part of the fine detail, so the copy only starts to count from about 1.3 pixels, and from 2 on it is the plain rule.
  float own = lod - log2(uTexSize.x * uRegion.z / float(textureSize(uDetail, 0).x));
  return srcLod(tc, lod + (own > 0.0 && own < 1.0 ? max(0.0, own - 0.4) / 0.6 - own : 0.0));
}
`;

/** GLSL of the two functions; needs `uSrc` and `uTexSize`. */
export function photoSourceGlsl(detail = false): string {
  return detail ? WITH_DETAIL : ONE_TEXTURE;
}

/** The size of the whole photo a scene is computed for: the one its sharp part says, or the texture's own. */
export function photoSize(clip: PlanClip, texture: { width: number; height: number }): { width: number; height: number } {
  return clip.detail ? { width: clip.detail.photoWidth, height: clip.detail.photoHeight } : { width: texture.width, height: texture.height };
}

/** The sharp parts of a scene, in the order they are shown. */
export function detailParts(clip: PlanClip): PhotoDetail[] {
  const parts: PhotoDetail[] = [];
  for (let d = clip.detail; d; d = d.next) {
    parts.push(d);
  }
  return parts;
}

/** Which of its sharp parts a scene shows at a frame of its own; -1 while the whole photo is enough. */
export function detailIndexAt(clip: PlanClip, localFrame: number): number {
  const parts = detailParts(clip);
  const index = parts.findLastIndex((d) => (d.fromFrame ?? 0) <= localFrame);
  return parts[index]?.asset ? index : -1;
}

/** A sharp part of a scene's photo as a clip of its own (textures are loaded, cached and freed by clip). */
export function detailClip(clip: PlanClip, index = 0): PlanClip {
  const d = detailParts(clip)[index] as PhotoDetail;
  return { id: clip.id + DETAIL_SUFFIX + (index > 0 ? String(index) : ''), kind: 'photo', asset: d.asset, assetWidth: d.width, assetHeight: d.height, startFrame: clip.startFrame, frames: clip.frames, fit: 'cover' };
}

/** All of them (none when the photo of the scene has all the pixels it needs), for freeing them with the scene. */
export function detailClips(clip: PlanClip): PlanClip[] {
  return detailParts(clip).flatMap((d, i) => (d.asset ? [detailClip(clip, i)] : []));
}

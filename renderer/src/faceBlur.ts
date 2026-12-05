// Hidden faces and the smart crop window. The server bakes both into the render plan (`PlanClip.faceBlur`, `PlanClip.reframe`); this reads them:
// the faces as ellipses at a moment of the scene for the picture shader, the crop centre for the cover fit. The preview and the export run this
// same code, so they agree. Mirrors src/Muninn.Core/Faces/FaceMaskBaker.cs.

/** One face to hide: `[t, cx, cy, rx, ry]` per key; `t` in seconds from the first frame of the scene, the rest fractions of the asset's picture (y down). */
export interface PlanFaceMask {
  keys: number[][];
}

export interface PlanFaceBlur {
  style: 'blur' | 'pixelate' | 'block';
  /** 0.1 (light) .. 1 (unrecognisable). */
  strength: number;
  masks: PlanFaceMask[];
}

/** `[t, cx, cy]` per key: where the centre of the crop window sits in the asset's picture. */
export interface PlanReframe {
  keys: number[][];
}

/** The most faces the shader hides in one frame. */
export const MAX_FACES = 16;

/** How long (seconds) past its first and last key a mask is still there: a frame or two, so the last frame of a scene (and the frames a transition keeps drawing it) still hides the face. */
const SLACK = 0.05;

/** Linear interpolation of the rows of a key list (columns after the first) at `t`, held at both ends. Null when the list is empty. */
export function sampleKeys(keys: readonly number[][], t: number): number[] | null {
  if (keys.length === 0) {
    return null;
  }
  const first = keys[0] as number[];
  const last = keys[keys.length - 1] as number[];
  if (t <= (first[0] as number)) {
    return first.slice(1);
  }
  if (t >= (last[0] as number)) {
    return last.slice(1);
  }
  let lo = 0;
  let hi = keys.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if (((keys[mid] as number[])[0] as number) <= t) {
      lo = mid;
    } else {
      hi = mid;
    }
  }
  const a = keys[lo] as number[];
  const b = keys[hi] as number[];
  const span = (b[0] as number) - (a[0] as number);
  const k = span <= 1e-9 ? 0 : (t - (a[0] as number)) / span;
  const out: number[] = [];
  for (let i = 1; i < a.length; i++) {
    out.push((a[i] as number) + ((b[i] as number) - (a[i] as number)) * k);
  }
  return out;
}

/**
 * The faces to hide `t` seconds into the scene: flat `[cx, cy, rx, ry, ...]`, the biggest first, at most {@link MAX_FACES}. A mask exists only between its
 * first and last key.
 */
export function facesAt(blur: PlanFaceBlur | null | undefined, t: number): number[] {
  if (!blur) {
    return [];
  }
  const found: number[][] = [];
  for (const mask of blur.masks) {
    const keys = mask.keys;
    if (keys.length === 0) {
      continue;
    }
    if (t < ((keys[0] as number[])[0] as number) - SLACK || t > ((keys[keys.length - 1] as number[])[0] as number) + SLACK) {
      continue;
    }
    const v = sampleKeys(keys, t);
    if (v) {
      found.push(v);
    }
  }
  found.sort((a, b) => (b[2] as number) * (b[3] as number) - (a[2] as number) * (a[3] as number));
  return found.slice(0, MAX_FACES).flat();
}

/** Style number of the shader. */
export function styleCode(style: string | undefined): number {
  return style === 'pixelate' ? 1 : style === 'block' ? 2 : 0;
}

/**
 * Centre of the cover crop in the source picture `t` seconds into the scene, kept inside the picture: the crop is `outAspect / srcAspect` of the width
 * (or `srcAspect / outAspect` of the height) and must not leave it. `[0.5, 0.5]` without a path.
 */
export function reframeCenterAt(reframe: PlanReframe | null | undefined, t: number, srcAspect: number, outAspect: number): [number, number] {
  const v = reframe ? sampleKeys(reframe.keys, t) : null;
  if (!v) {
    return [0.5, 0.5];
  }
  if (srcAspect > outAspect) {
    const half = outAspect / srcAspect / 2;
    return [Math.min(1 - half, Math.max(half, v[0] as number)), 0.5];
  }
  const half = srcAspect / outAspect / 2;
  return [0.5, Math.min(1 - half, Math.max(half, v[1] as number))];
}

/** GLSL of the hiding, spliced into the layer shader after `uSrc` and `uTexSize` exist. `faceHide(colour, suv)` returns the colour with the faces hidden. */
export const FACE_GLSL = `
uniform int uFaceCount;
uniform vec4 uFace[${MAX_FACES}];
uniform vec2 uFaceFx;
vec3 faceColour(vec2 suv, vec4 f) {
  float st = uFaceFx.y;
  float aspect = uTexSize.x / uTexSize.y;
  float rpx = max(f.z * uTexSize.x, 2.0);
  vec2 c = vec2(suv.x, 1.0 - suv.y);
  if (uFaceFx.x < 0.5) {
    float reach = 0.3 + 0.7 * st;
    float lod = clamp(log2(rpx * reach * 0.5), 0.0, 10.0);
    vec2 r = f.zw * 0.62 * reach;
    vec3 acc = textureLod(uSrc, c, lod).rgb * 0.2;
    acc += textureLod(uSrc, c + vec2(r.x, 0.0), lod).rgb * 0.1;
    acc += textureLod(uSrc, c - vec2(r.x, 0.0), lod).rgb * 0.1;
    acc += textureLod(uSrc, c + vec2(0.0, r.y), lod).rgb * 0.1;
    acc += textureLod(uSrc, c - vec2(0.0, r.y), lod).rgb * 0.1;
    acc += textureLod(uSrc, c + r * 0.7071, lod).rgb * 0.1;
    acc += textureLod(uSrc, c - r * 0.7071, lod).rgb * 0.1;
    acc += textureLod(uSrc, c + vec2(r.x, -r.y) * 0.7071, lod).rgb * 0.1;
    acc += textureLod(uSrc, c + vec2(-r.x, r.y) * 0.7071, lod).rgb * 0.1;
    return acc;
  }
  if (uFaceFx.x < 1.5) {
    float cells = mix(11.0, 3.0, st);
    vec2 cell = vec2(2.0 * f.z / cells, 2.0 * f.z * aspect / cells);
    vec2 g = f.xy + floor((suv - f.xy) / cell + 0.5) * cell;
    float lod = clamp(log2(cell.x * uTexSize.x), 0.0, 10.0);
    return textureLod(uSrc, vec2(g.x, 1.0 - g.y), lod).rgb;
  }
  float lod = clamp(log2(rpx * 1.4), 0.0, 10.0);
  vec2 cc = vec2(f.x, 1.0 - f.y);
  vec3 mean = textureLod(uSrc, cc, lod).rgb * 0.4;
  mean += textureLod(uSrc, cc + vec2(f.z * 0.5, 0.0), lod).rgb * 0.15;
  mean += textureLod(uSrc, cc - vec2(f.z * 0.5, 0.0), lod).rgb * 0.15;
  mean += textureLod(uSrc, cc + vec2(0.0, f.w * 0.5), lod).rgb * 0.15;
  mean += textureLod(uSrc, cc - vec2(0.0, f.w * 0.5), lod).rgb * 0.15;
  return mean;
}
float faceWeight(vec2 suv, vec4 f) {
  float r = length((suv - f.xy) / max(f.zw, vec2(1e-5)));
  return 1.0 - smoothstep(0.8, 1.0, r);
}
`;

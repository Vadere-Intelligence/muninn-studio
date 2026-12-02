// "Tiny planet" for 360° equirectangular photos: a stereographic view looking straight down that can open up into a normal wide view.
// The maths live here (a pure function of the clip's progress) and the shader reads the four numbers, so the preview and the export agree.

export type PlanetMode = 'planet' | 'unfold';

export interface PlanetView {
  /** Elevation of the camera in radians: -PI/2 looks straight down, 0 at the horizon. */
  elevation: number;
  /** Projection: 1 = stereographic (a planet), 0 = rectilinear (a normal photo). In between bends smoothly from one to the other. */
  d: number;
  /** Scale of the image plane: pixels from the centre (in units of half the frame height) are multiplied by this before the projection. */
  scale: number;
  /** Turn around the vertical axis, radians. */
  yaw: number;
}

const clamp01 = (v: number): number => Math.min(1, Math.max(0, v));

/** Smoothest of the easings (zero speed and zero acceleration at both ends): the unfolding starts and ends without a jolt. */
function smoother(t: number): number {
  const x = clamp01(t);
  return x * x * x * (x * (x * 6 - 15) + 10);
}

/** Where the camera is `progress` (0..1) of the way through the clip. */
export function planetView(mode: PlanetMode, progress: number): PlanetView {
  const p = clamp01(progress);
  if (mode === 'planet') {
    // The planet turns slowly and the camera drifts away a little.
    return { elevation: -Math.PI / 2, d: 1, scale: 3.7 - 0.6 * smoother(p), yaw: -0.9 + 1.8 * p };
  }
  // Holds the planet for a moment, opens it into the horizon and rests on the normal view.
  const t = smoother((p - 0.18) / 0.64);
  return {
    elevation: -Math.PI / 2 + t * (Math.PI / 2 - 0.12),
    d: 1 - 0.95 * t,
    scale: 3.7 + (0.72 - 3.7) * t,
    yaw: -0.9 + 1.8 * p,
  };
}

/** The same projection in plain JavaScript (the shader does this per pixel): the (u, v) of the equirectangular picture seen at a point of the frame. */
export function planetSample(view: PlanetView, x: number, y: number, aspect: number): { u: number; v: number } {
  // Point of the image plane, x to the right, y up, half the frame height = 1.
  const px = (x - 0.5) * 2 * aspect;
  const py = (0.5 - y) * 2;
  const rho = Math.hypot(px, py) * view.scale;
  const d = view.d;
  const t = (rho * (d + 1)) / (d + 1 + Math.sqrt((d + 1) * (d + 1) - rho * rho * (d * d - 1)));
  const alpha = 2 * Math.atan(t);
  const beta = Math.atan2(py, px);
  const e = view.elevation;
  const psi = view.yaw;
  const f = [Math.cos(e) * Math.sin(psi), Math.sin(e), Math.cos(e) * Math.cos(psi)];
  const r = [Math.cos(psi), 0, -Math.sin(psi)];
  const up = [f[1]! * r[2]! - f[2]! * r[1]!, f[2]! * r[0]! - f[0]! * r[2]!, f[0]! * r[1]! - f[1]! * r[0]!];
  const sa = Math.sin(alpha);
  const ca = Math.cos(alpha);
  const dir = [0, 1, 2].map((i) => r[i]! * sa * Math.cos(beta) + up[i]! * sa * Math.sin(beta) + f[i]! * ca);
  const lon = Math.atan2(dir[0]!, dir[2]!);
  const lat = Math.asin(Math.min(1, Math.max(-1, dir[1]!)));
  return { u: lon / (2 * Math.PI) + 0.5, v: 0.5 - lat / Math.PI };
}

/** GLSL: the same projection. `planetPixel` returns the equirectangular colour at a frame position (y down), using `uSrc` and `uPlanet` (elevation, d, scale, yaw). */
export const PLANET_GLSL = `
uniform vec4 uPlanet;
vec3 planetPixel(vec2 pt) {
  vec2 p = vec2((pt.x - 0.5) * 2.0 * uOutAspect, (0.5 - pt.y) * 2.0);
  float rho = length(p) * uPlanet.z;
  float d = uPlanet.y;
  float t = rho * (d + 1.0) / (d + 1.0 + sqrt(max(0.0, (d + 1.0) * (d + 1.0) - rho * rho * (d * d - 1.0))));
  float alpha = 2.0 * atan(t);
  float beta = atan(p.y, p.x);
  float e = uPlanet.x;
  float psi = uPlanet.w;
  vec3 f = vec3(cos(e) * sin(psi), sin(e), cos(e) * cos(psi));
  vec3 r = vec3(cos(psi), 0.0, -sin(psi));
  vec3 up = cross(f, r);
  vec3 dir = r * (sin(alpha) * cos(beta)) + up * (sin(alpha) * sin(beta)) + f * cos(alpha);
  float PI = 3.14159265;
  float lat = asin(clamp(dir.y, -1.0, 1.0));
  // Two ways to write the longitude, with the seam in different places: the one that is smooth here gives the texture its derivatives.
  float ua = atan(dir.x, dir.z) / (2.0 * PI) + 0.5;
  float ub = atan(-dir.x, -dir.z) / (2.0 * PI) + 1.0;
  float v = 0.5 - lat / PI;
  vec2 gxa = dFdx(vec2(ua, v));
  vec2 gya = dFdy(vec2(ua, v));
  vec2 gxb = dFdx(vec2(ub, v));
  vec2 gyb = dFdy(vec2(ub, v));
  vec2 gx = abs(gxa.x) > 0.5 ? gxb : gxa;
  vec2 gy = abs(gya.x) > 0.5 ? gyb : gya;
  vec2 tc = vec2(fract(ua), 1.0 - v);
  vec3 c = textureGrad(uSrc, tc, vec2(gx.x, -gx.y), vec2(gy.x, -gy.y)).rgb;
  return uLookOn != 0 ? tone(c) : c;
}
`;

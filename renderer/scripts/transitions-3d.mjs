// Muninn's own 3D transitions (GLSL, gl-transitions style: `vec4 transition(vec2 uv)`, uv with the origin bottom-left). Each one casts a ray
// per pixel against flat panels placed in 3D, so the perspective, the hidden faces and the shading are real, not a 2D trick.
// They are merged into the library by vendor-transitions.mjs (family "3D", tag "3d") and are released under the MIT licence like the project's own code.

const PREAMBLE = `
const float Z0 = 2.4;
// Ray against a panel: centre c, unit axes r (right) and u (up), half sizes hr, hu. Returns the picture coordinate and whether it faces the camera.
bool panelHit(vec3 O, vec3 D, vec3 c, vec3 r, vec3 u, float hr, float hu, bool twoSided, out vec2 q, out float t, out bool back) {
  vec3 n = cross(r, u);
  float dn = dot(D, n);
  back = dn > 0.0;
  if (!twoSided && back) {
    return false;
  }
  if (abs(dn) < 1e-6) {
    return false;
  }
  t = dot(c - O, n) / dn;
  if (t <= 0.0) {
    return false;
  }
  vec3 rel = O + t * D - c;
  q = vec2(dot(rel, r) / hr, dot(rel, u) / hu) * 0.5 + 0.5;
  return q.x >= 0.0 && q.x <= 1.0 && q.y >= 0.0 && q.y <= 1.0;
}
vec3 rayDir(vec2 uv) {
  vec2 p = (uv - 0.5) * 2.0;
  return vec3(p.x * ratio, p.y, Z0);
}
vec3 rotY(vec3 v, float a) {
  float c = cos(a);
  float s = sin(a);
  return vec3(v.x * c + v.z * s, v.y, -v.x * s + v.z * c);
}
vec3 backdrop(vec2 uv) {
  vec2 d = uv - 0.5;
  return vec3(0.03, 0.035, 0.05) * (1.0 - 0.6 * dot(d, d) * 4.0);
}
float easeIO(float x) {
  return x * x * (3.0 - 2.0 * x);
}
`;

const def = (name, labelEs, tags, body) => ({
  name,
  license: 'MIT',
  author: 'Muninn',
  labelEs,
  family: '3D',
  tags: ['3d', ...tags],
  params: {},
  glsl: PREAMBLE + body,
});

export const TRANSITIONS_3D = [
  def('M3dCube', 'Cubo 3D', ['cube', 'rotate'], `
vec4 transition(vec2 uv) {
  float p = easeIO(progress);
  float th = p * 1.5707963;
  float hw = ratio;
  vec3 C = vec3(0.0, 0.0, hw + sin(progress * 3.14159) * 1.1);
  vec3 O = vec3(0.0, 0.0, -Z0);
  vec3 D = rayDir(uv);
  vec3 ra = rotY(vec3(-1.0, 0.0, 0.0), th);
  vec3 rb = rotY(vec3(0.0, 0.0, -1.0), th);
  vec3 cA = C + rotY(vec3(0.0, 0.0, -hw), th);
  vec3 cB = C + rotY(vec3(hw, 0.0, 0.0), th);
  vec3 up = vec3(0.0, 1.0, 0.0);
  vec2 q;
  float t;
  bool back;
  float best = 1e9;
  vec3 col = backdrop(uv);
  if (panelHit(O, D, cA, ra, up, hw, 1.0, false, q, t, back) && t < best) {
    best = t;
    col = getFromColor(vec2(1.0 - q.x, q.y)).rgb * (0.55 + 0.45 * cos(th));
  }
  if (panelHit(O, D, cB, rb, up, hw, 1.0, false, q, t, back) && t < best) {
    best = t;
    col = getToColor(vec2(1.0 - q.x, q.y)).rgb * (0.55 + 0.45 * sin(th));
  }
  return vec4(col, 1.0);
}`),
  def('M3dFlip', 'Giro 3D', ['flip', 'rotate'], `
vec4 transition(vec2 uv) {
  float p = easeIO(progress);
  float th = p * 3.14159265;
  vec3 O = vec3(0.0, 0.0, -Z0);
  vec3 D = rayDir(uv);
  vec3 C = vec3(0.0, 0.0, sin(progress * 3.14159) * 0.9);
  vec3 ra = rotY(vec3(-1.0, 0.0, 0.0), th);
  vec3 up = vec3(0.0, 1.0, 0.0);
  vec2 q;
  float t;
  bool back;
  vec3 col = backdrop(uv);
  if (panelHit(O, D, C, ra, up, ratio, 1.0, true, q, t, back)) {
    float shade = 0.5 + 0.5 * abs(cos(th));
    col = (back ? getToColor(vec2(q.x, q.y)).rgb : getFromColor(vec2(1.0 - q.x, q.y)).rgb) * (0.6 + 0.4 * shade);
  }
  return vec4(col, 1.0);
}`),
  def('M3dPageCurl', 'Rizo de página', ['page', 'curl'], `
vec4 transition(vec2 uv) {
  const float R = 0.09;
  const float PI = 3.14159265;
  float c = mix(1.0 + R, -2.0 * R, easeIO(progress));
  float x = uv.x;
  vec4 to = getToColor(uv);
  vec3 col;
  if (x > c + R) {
    float sh = smoothstep(0.0, 0.16, x - (c + R));
    col = to.rgb * (0.55 + 0.45 * sh);
  } else if (x > c) {
    float s = clamp((x - c) / R, 0.0, 1.0);
    float u = c + R * (PI - asin(s));
    vec3 pg = u <= 1.0 ? getFromColor(vec2(u, uv.y)).rgb : to.rgb;
    float lit = 0.62 + 0.38 * s;
    col = u <= 1.0 ? mix(pg, vec3(0.93, 0.92, 0.9), 0.55) * lit : to.rgb;
  } else {
    float u2 = 2.0 * c + PI * R - x;
    if (u2 <= 1.0) {
      vec3 pg = getFromColor(vec2(u2, uv.y)).rgb;
      col = mix(pg, vec3(0.93, 0.92, 0.9), 0.55) * 0.9;
    } else {
      float sh = 1.0 - 0.45 * smoothstep(0.12, 0.0, c - x);
      col = getFromColor(uv).rgb * sh;
    }
  }
  return vec4(col, 1.0);
}`),
  def('M3dDoor', 'Puerta 3D', ['door', 'rotate'], `
vec4 transition(vec2 uv) {
  float p = easeIO(progress);
  float th = p * 1.45;
  vec3 O = vec3(0.0, 0.0, -Z0);
  vec3 D = rayDir(uv);
  vec3 hinge = vec3(-ratio, 0.0, 0.0);
  vec3 rp = rotY(vec3(1.0, 0.0, 0.0), -th);
  vec3 r = -rp;
  vec3 C = hinge + rp * ratio;
  vec3 up = vec3(0.0, 1.0, 0.0);
  vec2 q;
  float t;
  bool back;
  vec3 col = getToColor(uv).rgb * (0.5 + 0.5 * smoothstep(0.0, 0.6, p));
  if (panelHit(O, D, C, r, up, ratio, 1.0, false, q, t, back)) {
    col = getFromColor(vec2(1.0 - q.x, q.y)).rgb * (1.0 - 0.55 * sin(th));
  }
  return vec4(col, 1.0);
}`),
  def('M3dGlobe', 'Globo', ['sphere', 'rotate'], `
vec4 transition(vec2 uv) {
  float t0 = easeIO(clamp(progress / 0.78, 0.0, 1.0));
  float R0 = ratio * 5.0;
  float r = mix(R0, 0.78, t0) * (1.0 - smoothstep(0.78, 1.0, progress));
  vec2 p = (uv - 0.5) * 2.0 * vec2(ratio, 1.0);
  vec3 col = getToColor(uv).rgb * (0.5 + 0.5 * smoothstep(0.0, 0.7, progress));
  if (r > 0.001 && length(p) < r) {
    float z = sqrt(max(r * r - dot(p, p), 0.0));
    float lon = asin(clamp(p.x / r, -1.0, 1.0)) + t0 * 6.2831853;
    float lat = asin(clamp(p.y / r, -1.0, 1.0));
    float W = max(2.0 * ratio / r, 0.0001);
    float u = 0.5 + lon / W;
    float v = 0.5 + lat / (2.0 / r);
    float spin = 0.5 + lon / 6.2831853;
    float ang = mix(u, fract(spin), step(3.0, W));
    vec3 pic = getFromColor(vec2(fract(ang), clamp(v, 0.0, 1.0))).rgb;
    float shade = 0.4 + 0.6 * clamp(z / r, 0.0, 1.0);
    col = mix(pic, pic * shade, smoothstep(0.0, 0.8, t0));
  }
  return vec4(col, 1.0);
}`),
  def('M3dBlinds', 'Persiana 3D', ['blinds', 'flip'], `
vec4 transition(vec2 uv) {
  const int N = 6;
  float wN = ratio / float(N);
  vec3 O = vec3(0.0, 0.0, -Z0);
  vec3 D = rayDir(uv);
  vec3 up = vec3(0.0, 1.0, 0.0);
  vec3 col = getToColor(uv).rgb;
  float best = 1e9;
  for (int i = 0; i < N; i++) {
    float fi = float(i);
    float local = clamp((progress * (1.0 + 0.5) - fi * 0.5 / float(N)) / 1.0, 0.0, 1.0);
    float th = easeIO(local) * 3.14159265;
    float cx = -ratio + wN * (2.0 * fi + 1.0);
    vec3 r = rotY(vec3(-1.0, 0.0, 0.0), th);
    vec3 C = vec3(cx, 0.0, 0.0);
    vec2 q;
    float t;
    bool back;
    if (panelHit(O, D, C, r, up, wN, 1.0, true, q, t, back) && t < best) {
      best = t;
      float gx = (fi + (back ? q.x : 1.0 - q.x)) / float(N);
      vec3 pic = back ? getToColor(vec2(gx, q.y)).rgb : getFromColor(vec2((fi + 1.0 - q.x) / float(N), q.y)).rgb;
      col = pic * (0.55 + 0.45 * abs(cos(th)));
    }
  }
  return vec4(col, 1.0);
}`),
  def('M3dCarousel', 'Carrusel', ['carousel', 'rotate'], `
vec4 transition(vec2 uv) {
  float p = easeIO(progress);
  float rho = ratio * 1.7;
  float alpha = 2.0 * ratio / rho * 1.08;
  float phiA = -alpha * p;
  float phiB = alpha * (1.0 - p);
  float dz = sin(progress * 3.14159) * 1.3;
  vec3 O = vec3(0.0, 0.0, -Z0);
  vec3 D = rayDir(uv);
  vec3 up = vec3(0.0, 1.0, 0.0);
  vec3 cA = vec3(rho * sin(phiA), 0.0, rho - rho * cos(phiA) + dz);
  vec3 cB = vec3(rho * sin(phiB), 0.0, rho - rho * cos(phiB) + dz);
  vec3 rA = vec3(-cos(phiA), 0.0, -sin(phiA));
  vec3 rB = vec3(-cos(phiB), 0.0, -sin(phiB));
  vec2 q;
  float t;
  bool back;
  float best = 1e9;
  vec3 col = backdrop(uv);
  if (panelHit(O, D, cA, rA, up, ratio, 1.0, false, q, t, back) && t < best) {
    best = t;
    col = getFromColor(vec2(1.0 - q.x, q.y)).rgb * (0.6 + 0.4 * cos(phiA));
  }
  if (panelHit(O, D, cB, rB, up, ratio, 1.0, false, q, t, back) && t < best) {
    best = t;
    col = getToColor(vec2(1.0 - q.x, q.y)).rgb * (0.6 + 0.4 * cos(phiB));
  }
  return vec4(col, 1.0);
}`),
  def('M3dZoomThrough', 'Atravesar la foto', ['zoom'], `
vec3 streak(bool useFrom, vec2 uv, float amt) {
  vec3 s = vec3(0.0);
  for (int i = 0; i < 8; i++) {
    float k = float(i) / 7.0;
    vec2 q = 0.5 + (uv - 0.5) * (1.0 - amt * k);
    s += useFrom ? getFromColor(q).rgb : getToColor(q).rgb;
  }
  return s / 8.0;
}
vec4 transition(vec2 uv) {
  float p = easeIO(progress);
  float sf = 1.0 + 7.0 * p * p;
  vec2 qf = 0.5 + (uv - 0.5) / sf;
  float st = 0.35 + 0.65 * p;
  vec2 qt = 0.5 + (uv - 0.5) / st;
  float blur = sin(progress * 3.14159) * 0.22;
  vec3 a = streak(true, qf, blur);
  vec3 b = streak(false, qt, blur * 0.7);
  float k = smoothstep(0.3, 0.7, progress);
  vec3 col = mix(a, b, k);
  col *= 1.0 + 0.25 * sin(progress * 3.14159);
  return vec4(col, 1.0);
}`),
  def('M3dLid', 'Tapa', ['flip', 'rotate'], `
vec4 transition(vec2 uv) {
  float p = easeIO(progress);
  float th = p * 1.5;
  vec3 O = vec3(0.0, 0.0, -Z0);
  vec3 D = rayDir(uv);
  vec3 hinge = vec3(0.0, 1.0, 0.0);
  vec3 up = vec3(0.0, -cos(th), sin(th));
  vec3 r = vec3(-1.0, 0.0, 0.0);
  vec3 C = hinge + up;
  vec2 q;
  float t;
  bool back;
  vec3 col = getToColor(uv).rgb * (0.45 + 0.55 * smoothstep(0.0, 0.6, p));
  if (panelHit(O, D, C, r, -up, ratio, 1.0, false, q, t, back)) {
    col = getFromColor(vec2(1.0 - q.x, q.y)).rgb * (1.0 - 0.5 * sin(th));
  }
  return vec4(col, 1.0);
}`),
];

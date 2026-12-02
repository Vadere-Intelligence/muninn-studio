// Vehicle pictograms of the travel map: clean vector shapes (SVG path data) in one consistent style, plus the maths of how they face the way they go.
// The same parts feed the map renderer (Path2D) and the app's picker tiles (inline SVG), so what the owner picks is what the film draws.
// Coordinates: x in -1..1 (right = forward), y in -0.7..0.7 (down), ground line at y = 0.5 for the side views.
import type { MapTransport } from '../plan.js';

/** Role of a part: `body` takes the vehicle colour, `dark` the tyres and details, `glass` the windows, `light` highlights (lights, hubs, stripes), `tint` a lighter or darker shade of the body that shows on the white badge (sails, decks). */
export type PartRole = 'body' | 'dark' | 'glass' | 'light' | 'tint';

export interface VehiclePart {
  /** SVG path data. */
  d: string;
  role: PartRole;
  /** When set the path is stroked with this width (round caps) instead of filled. */
  stroke?: number;
}

export interface VehicleDef {
  id: MapTransport;
  /** Spanish name of the vehicle for the picker. */
  label: string;
  /** `top`: seen from above, it turns to follow the route. `side`: seen from the side, it flips to face left or right. */
  view: 'top' | 'side';
  parts: VehiclePart[];
}

const f = (n: number): string => String(Math.round(n * 1000) / 1000);

/** Path of a circle. */
export function circle(cx: number, cy: number, r: number): string {
  return `M${f(cx - r)} ${f(cy)}a${f(r)} ${f(r)} 0 1 0 ${f(2 * r)} 0a${f(r)} ${f(r)} 0 1 0 ${f(-2 * r)} 0Z`;
}

/** Path of a rounded rectangle. */
export function rrect(x: number, y: number, w: number, h: number, r: number): string {
  const k = Math.min(r, w / 2, h / 2);
  return `M${f(x + k)} ${f(y)}H${f(x + w - k)}Q${f(x + w)} ${f(y)} ${f(x + w)} ${f(y + k)}V${f(y + h - k)}Q${f(x + w)} ${f(y + h)} ${f(x + w - k)} ${f(y + h)}H${f(x + k)}Q${f(x)} ${f(y + h)} ${f(x)} ${f(y + h - k)}V${f(y + k)}Q${f(x)} ${f(y)} ${f(x + k)} ${f(y)}Z`;
}

const wheel = (cx: number, cy: number, r = 0.2): VehiclePart[] => [
  { d: circle(cx, cy, r), role: 'dark' },
  { d: circle(cx, cy, r * 0.42), role: 'light' },
];

const parts = (...groups: (VehiclePart | VehiclePart[])[]): VehiclePart[] => groups.flat();

export const VEHICLES: VehicleDef[] = [
  {
    id: 'car',
    label: 'Coche',
    view: 'side',
    parts: parts(
      { d: 'M-0.96 0.34V0.06Q-0.96-0.04-0.82-0.07L-0.5-0.13L-0.3-0.4Q-0.25-0.47-0.15-0.47H0.34Q0.44-0.47 0.5-0.4L0.7-0.12L0.88-0.07Q0.97-0.04 0.97 0.08V0.34Q0.97 0.4 0.9 0.4H-0.9Q-0.96 0.4-0.96 0.34Z', role: 'body' },
      { d: 'M-0.2-0.37H0.32L0.5-0.14H-0.4Z', role: 'glass' },
      { d: 'M0.9 0.06H0.97V0.16H0.9Z', role: 'light' },
      wheel(-0.55, 0.4, 0.21),
      wheel(0.55, 0.4, 0.21),
    ),
  },
  {
    id: 'classic',
    label: 'Coche clásico',
    view: 'side',
    parts: parts(
      { d: 'M-0.98 0.34Q-1.0 0.04-0.84 0.0L-0.55-0.02Q-0.46-0.45-0.12-0.47Q0.2-0.47 0.34-0.08L0.78-0.02Q0.98 0.0 0.98 0.2V0.36Q0.98 0.4 0.92 0.4H-0.92Q-0.98 0.4-0.98 0.34Z', role: 'body' },
      { d: 'M-0.38-0.06Q-0.34-0.37-0.12-0.38Q0.1-0.38 0.22-0.06Z', role: 'glass' },
      { d: circle(0.84, 0.1, 0.07), role: 'light' },
      { d: 'M-0.98 0.24H0.98', role: 'light', stroke: 0.035 },
      wheel(-0.56, 0.4, 0.22),
      wheel(0.56, 0.4, 0.22),
    ),
  },
  {
    id: 'suv',
    label: '4x4',
    view: 'side',
    parts: parts(
      { d: 'M-0.96 0.3V-0.1Q-0.96-0.18-0.88-0.18H-0.6L-0.5-0.5Q-0.46-0.56-0.38-0.56H0.4Q0.5-0.56 0.55-0.5L0.7-0.18L0.9-0.14Q0.97-0.12 0.97-0.04V0.3Q0.97 0.36 0.9 0.36H-0.9Q-0.96 0.36-0.96 0.3Z', role: 'body' },
      { d: 'M-0.38-0.47H0.38L0.54-0.2H-0.46Z', role: 'glass' },
      { d: 'M-0.5-0.62H0.4', role: 'dark', stroke: 0.06 },
      { d: 'M0.9-0.02H0.97V0.1H0.9Z', role: 'light' },
      wheel(-0.56, 0.38, 0.27),
      wheel(0.56, 0.38, 0.27),
    ),
  },
  {
    id: 'van',
    label: 'Furgoneta',
    view: 'side',
    parts: parts(
      { d: 'M-0.97 0.34V-0.46Q-0.97-0.56-0.87-0.56H0.34Q0.44-0.56 0.5-0.48L0.72-0.12L0.92-0.06Q0.98-0.04 0.98 0.04V0.34Q0.98 0.4 0.92 0.4H-0.91Q-0.97 0.4-0.97 0.34Z', role: 'body' },
      { d: 'M0.36-0.46L0.6-0.14H0.3V-0.46Z', role: 'glass' },
      { d: 'M-0.97 0.1H0.28', role: 'light', stroke: 0.06 },
      { d: 'M0.92 0H0.98V0.12H0.92Z', role: 'light' },
      wheel(-0.56, 0.4, 0.21),
      wheel(0.58, 0.4, 0.21),
    ),
  },
  {
    id: 'motorhome',
    label: 'Caravana',
    view: 'side',
    parts: parts(
      { d: 'M-0.98 0.36V-0.5Q-0.98-0.62-0.86-0.62H0.28Q0.4-0.62 0.4-0.5V-0.4H0.6Q0.7-0.4 0.75-0.32L0.9-0.1Q0.98-0.06 0.98 0.04V0.36Q0.98 0.42 0.92 0.42H-0.92Q-0.98 0.42-0.98 0.36Z', role: 'body' },
      { d: rrect(-0.84, -0.46, 0.5, 0.3, 0.05), role: 'glass' },
      { d: rrect(-0.24, -0.46, 0.38, 0.3, 0.05), role: 'glass' },
      { d: 'M0.46-0.3H0.64L0.8-0.1H0.46Z', role: 'glass' },
      { d: 'M-0.97 0.12H0.4', role: 'light', stroke: 0.05 },
      wheel(-0.58, 0.42, 0.2),
      wheel(0.6, 0.42, 0.2),
    ),
  },
  {
    id: 'bus',
    label: 'Autobús',
    view: 'side',
    parts: parts(
      { d: 'M-0.98 0.36V-0.46Q-0.98-0.58-0.86-0.58H0.86Q0.98-0.58 0.98-0.46V0.36Q0.98 0.42 0.92 0.42H-0.92Q-0.98 0.42-0.98 0.36Z', role: 'body' },
      { d: rrect(-0.86, -0.44, 0.28, 0.32, 0.05), role: 'glass' },
      { d: rrect(-0.5, -0.44, 0.28, 0.32, 0.05), role: 'glass' },
      { d: rrect(-0.14, -0.44, 0.28, 0.32, 0.05), role: 'glass' },
      { d: rrect(0.22, -0.44, 0.28, 0.32, 0.05), role: 'glass' },
      { d: rrect(0.6, -0.44, 0.3, 0.6, 0.05), role: 'glass' },
      { d: 'M-0.98 0.22H0.98', role: 'light', stroke: 0.05 },
      wheel(-0.58, 0.42, 0.2),
      wheel(0.58, 0.42, 0.2),
    ),
  },
  {
    id: 'motorbike',
    label: 'Moto',
    view: 'side',
    parts: parts(
      { d: 'M-0.55 0.0Q-0.55-0.2-0.35-0.2H0.1Q0.22-0.2 0.28-0.1L0.42 0.14L0.0 0.22H-0.35Q-0.55 0.22-0.55 0.0Z', role: 'body' },
      { d: 'M0.3-0.02L0.6 0.36', role: 'dark', stroke: 0.07 },
      { d: 'M-0.42 0.1L-0.62 0.36', role: 'dark', stroke: 0.07 },
      { d: 'M0.26-0.2L0.46-0.3', role: 'dark', stroke: 0.06 },
      { d: 'M-0.4-0.22L-0.05-0.22', role: 'dark', stroke: 0.1 },
      { d: 'M-0.12-0.26L-0.18-0.52L-0.02-0.58L0.2-0.34L0.34-0.3', role: 'dark', stroke: 0.1 },
      { d: circle(-0.04, -0.7, 0.13), role: 'dark' },
      { d: circle(0.58, 0.0, 0.07), role: 'light' },
      wheel(-0.62, 0.3, 0.27),
      wheel(0.62, 0.3, 0.27),
    ),
  },
  {
    id: 'bike',
    label: 'Bicicleta',
    view: 'side',
    parts: parts(
      { d: circle(-0.58, 0.28, 0.32), role: 'dark', stroke: 0.06 },
      { d: circle(0.58, 0.28, 0.32), role: 'dark', stroke: 0.06 },
      { d: 'M-0.58 0.28L-0.14-0.12H0.4L0.58 0.28M-0.14-0.12L0.04 0.28H-0.58M0.4-0.12L0.34-0.3', role: 'body', stroke: 0.075 },
      { d: 'M-0.22-0.2H-0.04M0.26-0.32H0.46', role: 'dark', stroke: 0.08 },
      { d: 'M-0.1-0.2L-0.02-0.56L0.24-0.66M-0.02-0.56L0.3-0.4', role: 'dark', stroke: 0.09 },
      { d: circle(0.3, -0.72, 0.12), role: 'dark' },
    ),
  },
  {
    id: 'train',
    label: 'Tren',
    view: 'side',
    parts: parts(
      { d: 'M-0.99 0.4V-0.36Q-0.99-0.46-0.89-0.46H0.46Q0.84-0.46 1.0 0.1V0.4Q1.0 0.46 0.94 0.46H-0.93Q-0.99 0.46-0.99 0.4Z', role: 'body' },
      { d: rrect(-0.84, -0.32, 0.26, 0.3, 0.05), role: 'glass' },
      { d: rrect(-0.48, -0.32, 0.26, 0.3, 0.05), role: 'glass' },
      { d: rrect(-0.12, -0.32, 0.26, 0.3, 0.05), role: 'glass' },
      { d: 'M0.26-0.32H0.5Q0.64-0.32 0.74-0.04H0.26Z', role: 'glass' },
      { d: 'M-0.99 0.2H0.99', role: 'light', stroke: 0.06 },
      wheel(-0.62, 0.5, 0.13),
      wheel(-0.2, 0.5, 0.13),
      wheel(0.4, 0.5, 0.13),
      wheel(0.76, 0.5, 0.13),
    ),
  },
  {
    id: 'walk',
    label: 'A pie',
    view: 'side',
    parts: parts(
      { d: circle(0.08, -0.6, 0.16), role: 'body' },
      { d: 'M0.04-0.38L-0.06 0.12', role: 'body', stroke: 0.2 },
      { d: 'M-0.06 0.12L0.22 0.5M-0.06 0.12L-0.34 0.5', role: 'body', stroke: 0.14 },
      { d: 'M0.02-0.28L0.34-0.06M0.0-0.28L-0.3-0.06', role: 'body', stroke: 0.11 },
      { d: rrect(-0.34, -0.38, 0.2, 0.42, 0.08), role: 'dark' },
    ),
  },
  {
    id: 'boat',
    label: 'Velero',
    view: 'side',
    parts: parts(
      { d: 'M-0.05-0.72V0.1M-0.05-0.72L0.56 0.04H-0.05Z', role: 'tint' },
      { d: 'M-0.1-0.6L-0.7 0.04H-0.1Z', role: 'tint' },
      { d: 'M-0.05-0.74V0.12', role: 'dark', stroke: 0.045 },
      { d: 'M-0.98 0.14H0.98Q0.84 0.5 0.5 0.54H-0.5Q-0.84 0.5-0.98 0.14Z', role: 'body' },
      { d: 'M-0.9 0.64Q-0.7 0.54-0.5 0.64T-0.1 0.64T0.3 0.64T0.7 0.64', role: 'tint', stroke: 0.05 },
    ),
  },
  {
    id: 'cruise',
    label: 'Crucero',
    view: 'side',
    parts: parts(
      { d: 'M-1.0 0.06H1.0Q0.9 0.5 0.6 0.54H-0.7Q-0.96 0.5-1.0 0.06Z', role: 'body' },
      { d: rrect(-0.74, -0.14, 1.34, 0.2, 0.04), role: 'tint' },
      { d: rrect(-0.58, -0.34, 1.0, 0.2, 0.04), role: 'tint' },
      { d: rrect(-0.32, -0.54, 0.6, 0.2, 0.04), role: 'tint' },
      { d: 'M0.0-0.7H0.2V-0.54H0.0Z', role: 'body' },
      { d: 'M-0.64-0.06H0.54M-0.5-0.26H0.34', role: 'glass', stroke: 0.06 },
      { d: 'M-0.9 0.68Q-0.7 0.6-0.5 0.68T-0.1 0.68T0.3 0.68T0.7 0.68', role: 'tint', stroke: 0.05 },
    ),
  },
  {
    id: 'plane',
    label: 'Avión',
    view: 'top',
    parts: parts({
      d: 'M1 0C0.8-0.16 0.2-0.14-0.2-0.12L-0.5-0.55H-0.72L-0.5-0.1L-0.82-0.08L-1-0.32H-1.1L-1 0L-1.1 0.32H-1L-0.82 0.08L-0.5 0.1L-0.72 0.55H-0.5L-0.2 0.12C0.2 0.14 0.8 0.16 1 0Z',
      role: 'body',
    }),
  },
  {
    id: 'helicopter',
    label: 'Helicóptero',
    view: 'top',
    parts: parts(
      { d: 'M-1.0-0.05H-0.3V0.05H-1.0Z', role: 'body' },
      { d: 'M-1.02-0.28L-0.86-0.1L-0.98 0.0L-0.86 0.1L-1.02 0.28', role: 'dark', stroke: 0.06 },
      { d: 'M0.58 0Q0.58-0.3 0.2-0.3H-0.2Q-0.5-0.3-0.5 0Q-0.5 0.3-0.2 0.3H0.2Q0.58 0.3 0.58 0Z', role: 'body' },
      { d: 'M0.52-0.18Q0.52 0 0.52 0.18Q0.3 0.2 0.28 0Q0.3-0.2 0.52-0.18Z', role: 'glass' },
      { d: 'M-0.52-0.82L0.6 0.82M0.6-0.82L-0.52 0.82', role: 'dark', stroke: 0.08 },
      { d: circle(0.04, 0, 0.1), role: 'light' },
    ),
  },
  {
    id: 'dot',
    label: 'Sin vehículo',
    view: 'side',
    parts: parts({ d: circle(0, 0, 0.45), role: 'body' }),
  },
];

export const VEHICLE_BY_ID: ReadonlyMap<string, VehicleDef> = new Map(VEHICLES.map((v) => [v.id, v]));

/** Vehicle for an id; an unknown id (a project from a newer version) falls back to the car. */
export function vehicleFor(id: string | null | undefined): VehicleDef {
  return VEHICLE_BY_ID.get(id ?? '') ?? (VEHICLE_BY_ID.get('car') as VehicleDef);
}

/** How a vehicle is turned to follow a heading (radians, screen space: x right, y down): top views rotate, side views face left or right. */
export function vehicleOrientation(view: 'top' | 'side', heading: number): { rotate: number; flip: boolean } {
  if (view === 'top') {
    return { rotate: heading, flip: false };
  }
  return { rotate: 0, flip: Math.cos(heading) < -1e-9 };
}

/** The colours the parts are painted with. */
export interface VehicleColors {
  body: string;
  dark: string;
  glass: string;
  light: string;
  tint: string;
}

/** Default and given colour of the vehicle, and the matching detail colours. */
export function vehicleColors(color: string | null | undefined, fallbackBody: string, badge: string): VehicleColors {
  const body = isHexColor(color) ? (color as string) : fallbackBody;
  return { body, dark: shade(body, -0.62), glass: mixHex(badge, body, 0.78), light: badge, tint: luminance(body) > 0.72 ? shade(body, -0.28) : shade(body, 0.5) };
}

function luminance(hex: string): number {
  const [r, g, b] = rgb(hex);
  return (0.299 * r + 0.587 * g + 0.114 * b) / 255;
}

export function isHexColor(value: string | null | undefined): boolean {
  return typeof value === 'string' && /^#[0-9a-fA-F]{6}$/.test(value);
}

function rgb(hex: string): [number, number, number] {
  return [parseInt(hex.slice(1, 3), 16), parseInt(hex.slice(3, 5), 16), parseInt(hex.slice(5, 7), 16)];
}

function toHex(c: [number, number, number]): string {
  return `#${c.map((v) => Math.max(0, Math.min(255, Math.round(v))).toString(16).padStart(2, '0')).join('')}`;
}

/** Lightens (amount > 0) or darkens (amount < 0) a colour. */
export function shade(hex: string, amount: number): string {
  const c = rgb(hex);
  const target = amount < 0 ? 0 : 255;
  const k = Math.abs(amount);
  return toHex([c[0] + (target - c[0]) * k, c[1] + (target - c[1]) * k, c[2] + (target - c[2]) * k]);
}

/** `a` over `b` by `k` (0 = all b, 1 = all a). */
export function mixHex(a: string, b: string, k: number): string {
  const x = rgb(a);
  const y = rgb(b);
  return toHex([y[0] + (x[0] - y[0]) * k, y[1] + (x[1] - y[1]) * k, y[2] + (x[2] - y[2]) * k]);
}

/** Palette offered to pick the vehicle colour. */
export const VEHICLE_COLORS: { id: string; label: string; hex: string }[] = [
  { id: 'red', label: 'Rojo', hex: '#e2452d' },
  { id: 'orange', label: 'Naranja', hex: '#f08a24' },
  { id: 'yellow', label: 'Amarillo', hex: '#f4c430' },
  { id: 'green', label: 'Verde', hex: '#2f9e5b' },
  { id: 'teal', label: 'Turquesa', hex: '#1f9fae' },
  { id: 'blue', label: 'Azul', hex: '#2b6fd6' },
  { id: 'purple', label: 'Morado', hex: '#7c4ddb' },
  { id: 'pink', label: 'Rosa', hex: '#e0559a' },
  { id: 'white', label: 'Blanco', hex: '#f4f4f0' },
  { id: 'black', label: 'Negro', hex: '#23272e' },
];

/** The vehicle as a standalone SVG string (for the picker tiles and for tests). */
export function vehicleSvg(id: string, colors: VehicleColors, size = 48): string {
  const def = vehicleFor(id);
  const body = def.parts
    .map((p) => {
      const c = colors[p.role];
      return p.stroke ? `<path d="${p.d}" fill="none" stroke="${c}" stroke-width="${p.stroke}" stroke-linecap="round" stroke-linejoin="round"/>` : `<path d="${p.d}" fill="${c}"/>`;
    })
    .join('');
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="-1.15 -0.95 2.3 1.9" width="${size}" height="${Math.round((size * 1.9) / 2.3)}">${body}</svg>`;
}

/** Everything the map needs to draw one vehicle: where it is, how big, where it looks. */
export function drawVehicle(ctx: CanvasRenderingContext2D | OffscreenCanvasRenderingContext2D, id: string, size: number, heading: number, colors: VehicleColors): void {
  const def = vehicleFor(id);
  const { rotate, flip } = vehicleOrientation(def.view, heading);
  ctx.save();
  ctx.scale(size, size);
  ctx.rotate(rotate);
  if (flip) {
    ctx.scale(-1, 1);
  }
  ctx.lineCap = 'round';
  ctx.lineJoin = 'round';
  for (const p of def.parts) {
    const path = new Path2D(p.d);
    const c = colors[p.role];
    if (p.stroke) {
      ctx.strokeStyle = c;
      ctx.lineWidth = p.stroke;
      ctx.stroke(path);
    } else {
      ctx.fillStyle = c;
      ctx.fill(path);
    }
  }
  ctx.restore();
}

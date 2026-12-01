// Writes the bundled sticker catalogue (src/stickers.json + stickers/*.svg for review) and the collage templates (src/collage-templates.json).
// Every sticker is drawn here from basic shapes: own work, released under CC0 1.0 (see stickers/LICENSES.md). Run: node scripts/build-overlay-assets.mjs
import { mkdirSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const INK = '#2b2d42';
const RED = '#ef476f';
const ORANGE = '#ff9f1c';
const YELLOW = '#ffd166';
const GREEN = '#06d6a0';
const BLUE = '#118ab2';
const SKY = '#8ecae6';
const PINK = '#ff8fab';
const CREAM = '#fff8e7';
const WHITE = '#ffffff';

const svg = (body) => `<svg xmlns="http://www.w3.org/2000/svg" width="512" height="512" viewBox="0 0 512 512">${body}</svg>`;
const stroke = (w = 18) => `stroke="${INK}" stroke-width="${w}" stroke-linecap="round" stroke-linejoin="round"`;
const star = (cx, cy, ro, ri, n = 5, rot = -90) => {
  const pts = [];
  for (let i = 0; i < n * 2; i++) {
    const r = i % 2 === 0 ? ro : ri;
    const a = ((rot + (i * 180) / n) * Math.PI) / 180;
    pts.push(`${(cx + r * Math.cos(a)).toFixed(1)},${(cy + r * Math.sin(a)).toFixed(1)}`);
  }
  return pts.join(' ');
};
const heartPath = (cx, cy, s) => `M${cx} ${cy + s * 0.9} C${cx - s * 1.6} ${cy - s * 0.1} ${cx - s * 0.9} ${cy - s * 1.2} ${cx} ${cy - s * 0.35} C${cx + s * 0.9} ${cy - s * 1.2} ${cx + s * 1.6} ${cy - s * 0.1} ${cx} ${cy + s * 0.9}Z`;

const S = [];
const add = (id, name, group, body) => S.push({ id, name, group, svg: svg(body) });

// ---- Flechas ----
add('arrow-curved', 'Flecha curva', 'Flechas', `<path d="M90 380 C 90 190 250 120 390 150" fill="none" ${stroke(26)}/><path d="M330 80 L420 150 L340 225" fill="none" ${stroke(26)}/>`);
add('arrow-straight', 'Flecha recta', 'Flechas', `<path d="M70 256 H410" fill="none" ${stroke(30)}/><path d="M300 140 L430 256 L300 372" fill="none" ${stroke(30)}/>`);
add('arrow-bold', 'Flecha gruesa', 'Flechas', `<path d="M60 190 H290 V110 L460 256 L290 402 V322 H60Z" fill="${ORANGE}" ${stroke(16)}/>`);
add('arrow-loop', 'Flecha con bucle', 'Flechas', `<path d="M70 400 C 150 330 230 400 230 320 C 230 240 130 250 150 330 C 170 400 330 330 400 190" fill="none" ${stroke(22)}/><path d="M320 170 L410 170 L410 262" fill="none" ${stroke(22)}/>`);
add('arrow-down', 'Flecha abajo', 'Flechas', `<path d="M256 60 V380" fill="none" ${stroke(30)}/><path d="M140 290 L256 420 L372 290" fill="none" ${stroke(30)}/>`);

// ---- Corazones y estrellas ----
add('heart', 'Corazón', 'Corazones y estrellas', `<path d="${heartPath(256, 235, 120)}" fill="${RED}" ${stroke(18)}/><path d="M150 195 C 160 150 200 135 225 160" fill="none" stroke="${WHITE}" stroke-width="16" stroke-linecap="round" opacity="0.7"/>`);
add('heart-outline', 'Corazón de línea', 'Corazones y estrellas', `<path d="${heartPath(256, 235, 120)}" fill="none" stroke="${RED}" stroke-width="30" stroke-linejoin="round"/>`);
add('hearts', 'Corazones', 'Corazones y estrellas', `<path d="${heartPath(190, 290, 80)}" fill="${RED}" ${stroke(14)}/><path d="${heartPath(335, 190, 58)}" fill="${PINK}" ${stroke(14)}/><path d="${heartPath(380, 340, 36)}" fill="${YELLOW}" ${stroke(12)}/>`);
add('star', 'Estrella', 'Corazones y estrellas', `<polygon points="${star(256, 270, 210, 96)}" fill="${YELLOW}" ${stroke(18)}/>`);
add('star-outline', 'Estrella de línea', 'Corazones y estrellas', `<polygon points="${star(256, 270, 200, 90)}" fill="none" stroke="${YELLOW}" stroke-width="28" stroke-linejoin="round"/>`);
add('sparkles', 'Destellos', 'Corazones y estrellas', `<path d="M200 70 Q215 195 340 210 Q215 225 200 350 Q185 225 60 210 Q185 195 200 70Z" fill="${YELLOW}" ${stroke(12)}/><path d="M375 260 Q383 325 450 335 Q383 345 375 410 Q367 345 300 335 Q367 325 375 260Z" fill="${WHITE}" ${stroke(10)}/>`);
add('burst', 'Explosión', 'Corazones y estrellas', `<polygon points="${star(256, 256, 230, 150, 14)}" fill="${ORANGE}" ${stroke(16)}/><polygon points="${star(256, 256, 140, 90, 14)}" fill="${YELLOW}"/>`);
add('smile', 'Sonrisa', 'Corazones y estrellas', `<circle cx="256" cy="256" r="210" fill="${YELLOW}" ${stroke(18)}/><circle cx="185" cy="205" r="26" fill="${INK}"/><circle cx="327" cy="205" r="26" fill="${INK}"/><path d="M150 300 C 190 400 322 400 362 300" fill="none" ${stroke(22)}/>`);

// ---- Bocadillos ----
add('bubble-round', 'Bocadillo redondo', 'Bocadillos', `<path d="M256 70 C 380 70 460 140 460 230 C 460 320 380 390 256 390 C 230 390 205 386 182 380 L 95 440 L 125 355 C 80 323 52 280 52 230 C 52 140 132 70 256 70Z" fill="${WHITE}" ${stroke(18)}/>`);
add('bubble-square', 'Bocadillo cuadrado', 'Bocadillos', `<path d="M80 80 H432 Q460 80 460 108 V300 Q460 328 432 328 H250 L150 430 V328 H80 Q52 328 52 300 V108 Q52 80 80 80Z" fill="${CREAM}" ${stroke(18)}/>`);
add('bubble-thought', 'Pensamiento', 'Bocadillos', `<ellipse cx="256" cy="195" rx="205" ry="130" fill="${WHITE}" ${stroke(18)}/><circle cx="130" cy="372" r="30" fill="${WHITE}" ${stroke(14)}/><circle cx="82" cy="434" r="18" fill="${WHITE}" ${stroke(12)}/>`);
add('bubble-shout', '¡Grito!', 'Bocadillos', `<polygon points="${star(256, 235, 225, 150, 12)}" fill="${YELLOW}" ${stroke(16)}/><path d="M256 450 L 215 345 L 300 345Z" fill="${YELLOW}" ${stroke(14)}/>`);
add('bubble-oval', 'Bocadillo ovalado', 'Bocadillos', `<ellipse cx="256" cy="220" rx="215" ry="150" fill="${SKY}" ${stroke(18)}/><path d="M330 340 L 400 450 L 250 365Z" fill="${SKY}" ${stroke(16)}/>`);

// ---- Viaje ----
add('plane', 'Avión', 'Viaje', `<path d="M60 300 L180 262 L110 90 L160 80 L290 235 L400 205 C 440 195 462 215 450 238 C 440 258 410 270 380 280 L 300 300 L 250 430 L 200 430 L 220 320 L 100 350Z" fill="${WHITE}" ${stroke(16)} transform="rotate(-10 256 256)"/>`);
add('camera', 'Cámara', 'Viaje', `<rect x="50" y="140" width="412" height="270" rx="44" fill="${INK}"/><path d="M170 140 L196 95 H316 L342 140Z" fill="${INK}"/><circle cx="256" cy="275" r="92" fill="${SKY}" stroke="${WHITE}" stroke-width="18"/><circle cx="256" cy="275" r="44" fill="${BLUE}"/><circle cx="405" cy="190" r="16" fill="${ORANGE}"/>`);
add('map-pin', 'Chincheta de mapa', 'Viaje', `<path d="M256 470 C 256 470 110 310 110 205 C 110 125 175 60 256 60 C 337 60 402 125 402 205 C 402 310 256 470 256 470Z" fill="${RED}" ${stroke(18)}/><circle cx="256" cy="205" r="64" fill="${WHITE}" ${stroke(14)}/>`);
add('compass', 'Brújula', 'Viaje', `<circle cx="256" cy="256" r="205" fill="${CREAM}" ${stroke(20)}/><polygon points="256,95 305,256 256,417 207,256" fill="${RED}" ${stroke(10)} transform="rotate(40 256 256)"/><polygon points="256,95 305,256 207,256" fill="${INK}" transform="rotate(40 256 256)"/><circle cx="256" cy="256" r="22" fill="${YELLOW}" ${stroke(8)}/>`);
add('suitcase', 'Maleta', 'Viaje', `<rect x="62" y="150" width="388" height="270" rx="36" fill="${ORANGE}" ${stroke(18)}/><path d="M190 150 V105 Q190 85 210 85 H302 Q322 85 322 105 V150" fill="none" ${stroke(18)}/><path d="M62 270 H450 M170 150 V420 M342 150 V420" fill="none" stroke="${INK}" stroke-width="14"/>`);
add('sun', 'Sol', 'Viaje', `<g stroke="${ORANGE}" stroke-width="26" stroke-linecap="round">${Array.from({ length: 12 }, (_, i) => { const a = (i * Math.PI) / 6; return `<path d="M${(256 + 150 * Math.cos(a)).toFixed(0)} ${(256 + 150 * Math.sin(a)).toFixed(0)} L${(256 + 215 * Math.cos(a)).toFixed(0)} ${(256 + 215 * Math.sin(a)).toFixed(0)}"/>`; }).join('')}</g><circle cx="256" cy="256" r="118" fill="${YELLOW}" ${stroke(16)}/>`);
add('palm', 'Palmera', 'Viaje', `<path d="M250 480 C 250 380 270 300 290 230" fill="none" stroke="#8d5524" stroke-width="30" stroke-linecap="round"/><g fill="${GREEN}" ${stroke(10)}><path d="M290 230 C 220 150 140 160 90 215 C 170 190 230 205 290 230Z"/><path d="M290 230 C 300 140 360 90 430 105 C 370 135 330 175 290 230Z"/><path d="M290 230 C 370 205 430 240 450 300 C 400 262 350 245 290 230Z"/><path d="M290 230 C 220 245 170 300 175 360 C 215 300 250 265 290 230Z"/></g>`);
add('wave', 'Ola', 'Viaje', `<path d="M40 300 C 90 220 150 220 200 300 C 250 380 310 380 360 300 C 400 240 440 230 475 270 V 440 H40Z" fill="${BLUE}" ${stroke(16)}/><path d="M60 360 C 110 320 160 330 200 370" fill="none" stroke="${SKY}" stroke-width="14" stroke-linecap="round"/>`);
add('mountain', 'Montaña', 'Viaje', `<path d="M30 420 L200 130 L290 280 L350 200 L482 420Z" fill="${BLUE}" ${stroke(18)}/><path d="M200 130 L150 215 L185 200 L205 230 L240 205Z" fill="${WHITE}" ${stroke(8)}/>`);
add('tent', 'Tienda de campaña', 'Viaje', `<path d="M256 90 L460 420 H52Z" fill="${ORANGE}" ${stroke(18)}/><path d="M256 90 L350 420 H162Z" fill="${YELLOW}" ${stroke(14)}/>`);
add('anchor', 'Ancla', 'Viaje', `<circle cx="256" cy="110" r="42" fill="none" ${stroke(26)}/><path d="M256 152 V430 M170 215 H342 M70 320 C 90 410 180 440 256 430 C 332 440 422 410 442 320" fill="none" ${stroke(26)}/>`);
add('globe', 'Mundo', 'Viaje', `<circle cx="256" cy="256" r="205" fill="${SKY}" ${stroke(18)}/><path d="M120 190 C 160 140 230 150 235 200 C 240 250 170 250 175 305 C 140 300 110 250 120 190Z M300 120 C 360 110 420 160 400 215 C 380 255 330 240 320 300 C 340 360 300 400 270 400 C 300 330 260 300 270 250 C 280 190 250 150 300 120Z" fill="${GREEN}"/>`);
add('ticket', 'Billete', 'Viaje', `<path d="M50 130 H462 V215 A41 41 0 0 0 462 297 V382 H50 V297 A41 41 0 0 0 50 215Z" fill="${YELLOW}" ${stroke(16)}/><path d="M340 140 V372" stroke="${INK}" stroke-width="10" stroke-dasharray="22 16" fill="none"/><path d="M110 230 H280 M110 290 H230" stroke="${INK}" stroke-width="20" stroke-linecap="round"/>`);

// ---- Marcos y detalles ----
add('frame-polaroid', 'Marco polaroid', 'Marcos y detalles', `<path fill-rule="evenodd" d="M70 40 H442 V472 H70Z M105 75 V370 H407 V75Z" fill="${WHITE}" ${stroke(8)}/>`);
add('frame-ornate', 'Marco dorado', 'Marcos y detalles', `<path fill-rule="evenodd" d="M30 30 H482 V482 H30Z M90 90 V422 H422 V90Z" fill="${ORANGE}" ${stroke(10)}/><path d="M90 90 H422 V422 H90Z" fill="none" stroke="${YELLOW}" stroke-width="14"/>`);
add('frame-round', 'Marco redondo', 'Marcos y detalles', `<path fill-rule="evenodd" d="M256 30 A226 226 0 1 1 255.9 30Z M256 82 A174 174 0 1 0 256.1 82Z" fill="${PINK}" ${stroke(10)}/>`);
add('tape', 'Cinta adhesiva', 'Marcos y detalles', `<path d="M60 190 L90 170 L110 200 L90 225 L120 255 L100 285 L60 320 H400 L430 290 L410 260 L440 230 L420 200 L440 170 L410 140 L80 150Z" transform="translate(0 -20) rotate(-4 256 256)" fill="${YELLOW}" opacity="0.9" ${stroke(6)}/>`);
add('banner', 'Cinta con pliegues', 'Marcos y detalles', `<path d="M20 170 H110 V330 H20 L55 250Z" fill="${RED}" ${stroke(12)}/><path d="M492 170 H402 V330 H492 L457 250Z" fill="${RED}" ${stroke(12)}/><rect x="90" y="140" width="332" height="190" fill="${PINK}" ${stroke(14)}/><path d="M110 330 L110 380 L180 330Z M402 330 L402 380 L332 330Z" fill="${INK}"/>`);
add('stamp', 'Sello', 'Marcos y detalles', `<circle cx="256" cy="256" r="200" fill="none" stroke="${RED}" stroke-width="22" stroke-dasharray="4 0"/><circle cx="256" cy="256" r="158" fill="none" stroke="${RED}" stroke-width="10"/><polygon points="${star(256, 256, 84, 36)}" fill="${RED}"/>`);
add('ribbon', 'Lazo', 'Marcos y detalles', `<path d="M256 240 C 120 120 60 150 90 240 C 110 300 200 270 256 240 C 312 270 402 300 422 240 C 452 150 392 120 256 240Z" fill="${RED}" ${stroke(14)}/><path d="M240 250 L170 440 L230 400 L256 450 L282 400 L342 440 L272 250Z" fill="${RED}" ${stroke(14)}/><circle cx="256" cy="245" r="32" fill="${PINK}" ${stroke(12)}/>`);

// ---- Celebración ----
add('balloon', 'Globo', 'Celebración', `<path d="M256 60 C 370 60 420 150 400 235 C 385 300 320 345 256 360 C 192 345 127 300 112 235 C 92 150 142 60 256 60Z" fill="${RED}" ${stroke(16)}/><path d="M236 370 L256 392 L276 370Z" fill="${RED}" ${stroke(10)}/><path d="M256 395 C 230 430 290 450 256 490" fill="none" ${stroke(10)}/><path d="M165 130 C 180 100 215 90 235 100" fill="none" stroke="${WHITE}" stroke-width="16" stroke-linecap="round" opacity="0.7"/>`);
add('confetti', 'Confeti', 'Celebración', `${[[90, 110, RED, 20], [230, 70, YELLOW, -30], [380, 120, GREEN, 40], [140, 250, BLUE, -15], [300, 230, PINK, 25], [430, 280, ORANGE, -40], [90, 390, YELLOW, 35], [240, 400, RED, -20], [380, 410, SKY, 15]].map(([x, y, c, r]) => `<rect x="${x - 26}" y="${y - 10}" width="52" height="20" rx="6" fill="${c}" transform="rotate(${r} ${x} ${y})"/>`).join('')}`);
add('gift', 'Regalo', 'Celebración', `<rect x="70" y="200" width="372" height="250" rx="16" fill="${BLUE}" ${stroke(16)}/><rect x="50" y="140" width="412" height="85" rx="16" fill="${SKY}" ${stroke(16)}/><path d="M256 140 V450" stroke="${YELLOW}" stroke-width="44"/><path d="M256 140 C 200 60 120 90 170 135 Z M256 140 C 312 60 392 90 342 135Z" fill="${YELLOW}" ${stroke(12)}/>`);
add('cake', 'Tarta', 'Celebración', `<rect x="90" y="270" width="332" height="170" rx="20" fill="${PINK}" ${stroke(16)}/><path d="M90 310 C 130 350 170 270 210 330 C 250 390 290 270 330 330 C 360 370 400 290 422 320 V 290 H90Z" fill="${WHITE}" ${stroke(10)}/><path d="M256 270 V190" ${stroke(14)}/><path d="M256 100 C 285 140 285 175 256 185 C 227 175 227 140 256 100Z" fill="${ORANGE}" ${stroke(8)}/>`);
add('crown', 'Corona', 'Celebración', `<path d="M60 400 L40 150 L160 260 L256 100 L352 260 L472 150 L452 400Z" fill="${YELLOW}" ${stroke(18)}/><circle cx="256" cy="330" r="28" fill="${RED}" ${stroke(10)}/><circle cx="130" cy="340" r="18" fill="${BLUE}" ${stroke(8)}/><circle cx="382" cy="340" r="18" fill="${GREEN}" ${stroke(8)}/>`);
add('party-hat', 'Gorro de fiesta', 'Celebración', `<path d="M256 60 L420 430 H92Z" fill="${PINK}" ${stroke(18)}/><path d="M205 190 L335 190 M165 285 L355 285" ${stroke(14)}/><circle cx="256" cy="60" r="32" fill="${YELLOW}" ${stroke(12)}/><path d="M92 430 H420" ${stroke(22)}/>`);
add('fireworks', 'Fuegos artificiales', 'Celebración', `<g stroke-linecap="round" stroke-width="16">${Array.from({ length: 12 }, (_, i) => { const a = (i * Math.PI) / 6; return `<path stroke="${i % 2 ? ORANGE : RED}" d="M${(256 + 60 * Math.cos(a)).toFixed(0)} ${(256 + 60 * Math.sin(a)).toFixed(0)} L${(256 + 190 * Math.cos(a)).toFixed(0)} ${(256 + 190 * Math.sin(a)).toFixed(0)}"/>`; }).join('')}</g><circle cx="256" cy="256" r="28" fill="${YELLOW}"/>`);

// ---- Collage templates ----
const cell = (x, y, w, h, extra = {}) => ({ x, y, w, h, ...extra });
const grid = (cols, rows) => Array.from({ length: cols * rows }, (_, i) => cell((i % cols) / cols, Math.floor(i / cols) / rows, 1 / cols, 1 / rows));
const polaroids = (spots, ar) => spots.map(([cx, cy, w, rot]) => cell(cx - w / 2, cy - (w * 1.18 * ar) / 2, w, w * 1.18 * ar, { rot, polaroid: true }));
const LAND = 16 / 9;
const PORT = 9 / 16;
const templates = [
  { id: 'grid-2', name: 'Dos fotos, lado a lado', group: 'Dos fotos', count: 2, landscape: grid(2, 1), portrait: grid(1, 2) },
  { id: 'diagonal-2', name: 'Dos fotos en diagonal', group: 'Dos fotos', count: 2, landscape: [cell(0, 0, 1, 1, { cut: [0.92, 0.38] }), cell(0, 0, 1, 1, { cut: [-0.92, -0.38] })], portrait: [cell(0, 0, 1, 1, { cut: [0.38, 0.92] }), cell(0, 0, 1, 1, { cut: [-0.38, -0.92] })] },
  { id: 'hero-2', name: 'Una grande y una pequeña', group: 'Dos fotos', count: 2, landscape: [cell(0, 0, 0.64, 1), cell(0.64, 0.2, 0.36, 0.6)], portrait: [cell(0, 0, 1, 0.64), cell(0.2, 0.64, 0.6, 0.36)] },
  { id: 'hero-3', name: 'Una grande y dos pequeñas', group: 'Tres fotos', count: 3, landscape: [cell(0, 0, 0.62, 1), cell(0.62, 0, 0.38, 0.5), cell(0.62, 0.5, 0.38, 0.5)], portrait: [cell(0, 0, 1, 0.56), cell(0, 0.56, 0.5, 0.44), cell(0.5, 0.56, 0.5, 0.44)] },
  { id: 'strip-3', name: 'Tres columnas', group: 'Tres fotos', count: 3, landscape: grid(3, 1), portrait: grid(1, 3) },
  { id: 'polaroid-3', name: 'Tres polaroids', group: 'Tres fotos', count: 3, polaroid: true, landscape: polaroids([[0.22, 0.52, 0.22, -7], [0.5, 0.46, 0.24, 3], [0.78, 0.53, 0.22, 8]], LAND), portrait: polaroids([[0.5, 0.2, 0.5, -4], [0.5, 0.5, 0.5, 5], [0.5, 0.8, 0.5, -3]], PORT) },
  { id: 'grid-4', name: 'Cuadrícula de cuatro', group: 'Cuatro fotos', count: 4, landscape: grid(2, 2), portrait: grid(2, 2) },
  { id: 'mosaic-4', name: 'Mosaico de cuatro', group: 'Cuatro fotos', count: 4, landscape: [cell(0, 0, 1, 0.58), cell(0, 0.58, 1 / 3, 0.42), cell(1 / 3, 0.58, 1 / 3, 0.42), cell(2 / 3, 0.58, 1 / 3, 0.42)], portrait: [cell(0, 0, 1, 0.52), cell(0, 0.52, 0.5, 0.24), cell(0.5, 0.52, 0.5, 0.24), cell(0, 0.76, 1, 0.24)] },
  { id: 'polaroid-4', name: 'Cuatro polaroids', group: 'Cuatro fotos', count: 4, polaroid: true, landscape: polaroids([[0.2, 0.36, 0.2, -6], [0.4, 0.64, 0.2, 5], [0.6, 0.36, 0.2, -3], [0.8, 0.64, 0.2, 7]], LAND), portrait: polaroids([[0.32, 0.2, 0.4, -6], [0.68, 0.38, 0.4, 5], [0.32, 0.58, 0.4, -3], [0.68, 0.78, 0.4, 6]], PORT) },
  { id: 'grid-6', name: 'Cuadrícula de seis', group: 'Seis fotos', count: 6, landscape: grid(3, 2), portrait: grid(2, 3) },
  { id: 'mosaic-6', name: 'Mosaico de seis', group: 'Seis fotos', count: 6, landscape: [cell(0, 0, 0.5, 0.6), cell(0.5, 0, 0.25, 0.3), cell(0.75, 0, 0.25, 0.3), cell(0.5, 0.3, 0.5, 0.3), cell(0, 0.6, 0.5, 0.4), cell(0.5, 0.6, 0.5, 0.4)], portrait: [cell(0, 0, 1, 0.36), cell(0, 0.36, 0.5, 0.32), cell(0.5, 0.36, 0.5, 0.16), cell(0.5, 0.52, 0.5, 0.16), cell(0, 0.68, 0.5, 0.32), cell(0.5, 0.68, 0.5, 0.32)] },
  { id: 'polaroid-6', name: 'Seis polaroids', group: 'Seis fotos', count: 6, polaroid: true, landscape: polaroids([[0.17, 0.3, 0.17, -6], [0.5, 0.27, 0.17, 3], [0.83, 0.31, 0.17, 7], [0.17, 0.72, 0.17, 5], [0.5, 0.74, 0.17, -4], [0.83, 0.7, 0.17, -7]], LAND), portrait: polaroids([[0.28, 0.17, 0.36, -6], [0.72, 0.2, 0.36, 5], [0.28, 0.5, 0.36, 4], [0.72, 0.5, 0.36, -5], [0.28, 0.82, 0.36, -4], [0.72, 0.8, 0.36, 6]], PORT) },
];

mkdirSync(path.join(root, 'stickers'), { recursive: true });
for (const s of S) {
  writeFileSync(path.join(root, 'stickers', `${s.id}.svg`), s.svg + '\n');
}
writeFileSync(path.join(root, 'src', 'stickers.json'), JSON.stringify({ stickers: S }, null, 1) + '\n');
writeFileSync(path.join(root, 'src', 'collage-templates.json'), JSON.stringify({ templates }, null, 1) + '\n');
writeFileSync(
  path.join(root, 'stickers', 'LICENSES.md'),
  `# Stickers

All ${S.length} stickers in this folder (and in src/stickers.json) were drawn for Muninn from basic shapes by the project itself, in
renderer/scripts/build-overlay-assets.mjs. No third-party artwork is included.

Licence: CC0 1.0 Universal (public domain dedication). Use them for anything, no credit needed.

${S.map((s) => `- ${s.id}: ${s.name} (${s.group})`).join('\n')}
`,
);
console.log(`${S.length} stickers, ${templates.length} collage templates`);

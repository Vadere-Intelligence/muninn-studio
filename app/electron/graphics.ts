// How Muninn is drawing: by the graphics card or by software, which card, and through which window system. Free of Electron imports (unit tests);
// main.ts passes what Electron says.
import type { GraphicsInfo, WindowSystem } from '../shared/api';

const VENDORS: Record<number, string> = { 0x10de: 'NVIDIA', 0x1002: 'AMD', 0x8086: 'Intel', 0x106b: 'Apple', 0x5143: 'Qualcomm' };

/**
 * Runs in the page: the renderer WebGL really uses (the same the preview gets), or '' when it cannot be had. `getGPUInfo` of Electron 41 leaves it
 * empty on Linux. It asks from a worker: the answer waits for the card, and while it compiles the shaders of a film just opened that stopped the window
 * for seconds (9 s once, drawing by software). The worker is `public/gpuProbe.js`, next to the page both in a package (file://) and with Vite: the
 * Content Security Policy lets the page run its own files only, not a `blob:`.
 */
export const WEBGL_RENDERER_SCRIPT = `new Promise((resolve) => {
  const worker = new Worker(new URL('gpuProbe.js', document.baseURI));
  const end = (name) => {
    worker.terminate();
    resolve(name);
  };
  worker.onmessage = (e) => end(e.data);
  worker.onerror = () => end('');
})`;

/** Splits at the commas that are not inside brackets: Mesa names carry their own («AMD Radeon RX 6600 (radeonsi, navi23, LLVM 17)»). */
function topLevelParts(text: string): string[] {
  const parts = [''];
  let depth = 0;
  for (const c of text) {
    depth += c === '(' ? 1 : c === ')' ? -1 : 0;
    if (c === ',' && depth === 0) {
      parts.push('');
    } else {
      parts[parts.length - 1] += c;
    }
  }
  return parts.map((p) => p.trim());
}

/** «ANGLE (NVIDIA Corporation, NVIDIA GeForce RTX 3080/PCIe/SSE2, OpenGL 4.5.0)» → «NVIDIA GeForce RTX 3080». Null when there is nothing. */
export function cardName(renderer: string): string | null {
  const inside = /^ANGLE \((.*)\)$/.exec(renderer.trim())?.[1];
  const name = inside === undefined ? renderer : (topLevelParts(inside)[1] ?? inside);
  return name.replace(/^ANGLE Metal Renderer:\s*/, '').replace(/\/PCIe.*$|\/SSE2.*$/, '').replace(/\s+Direct3D.*$/, '').replace(/\s*\(.*$/, '').trim() || null;
}

/** Programs that draw with the processor and call themselves a card. */
export function isSoftwareRenderer(renderer: string): boolean {
  return /llvmpipe|softpipe|swrast|swiftshader|microsoft basic render/i.test(renderer);
}

export function windowSystem(platform: NodeJS.Platform, ozone: string, env: Record<string, string | undefined>): WindowSystem | null {
  if (platform !== 'linux') {
    return null;
  }
  if (ozone === 'wayland') {
    return 'wayland';
  }
  return env.WAYLAND_DISPLAY || env.XDG_SESSION_TYPE === 'wayland' ? 'xwayland' : 'x11';
}

export interface GraphicsFacts {
  /** `app.getGPUFeatureStatus()` */
  features: { gpu_compositing?: string; webgl?: string };
  /** `app.getGPUInfo('complete')`, or null when it could not be had. */
  info: unknown;
  /** What WEBGL_RENDERER_SCRIPT answered. */
  renderer: string;
  windowing: WindowSystem | null;
}

/** The card the system has, from its PCI ids, when WebGL does not name a real one: it tells «there is a card, but it is not used» from «no card». */
function pciCard(info: unknown): string | null {
  const devices = (info as { gpuDevice?: { vendorId?: number; active?: boolean; deviceString?: string }[] } | null)?.gpuDevice;
  if (!Array.isArray(devices)) {
    return null;
  }
  const known = devices.filter((d) => d.deviceString || VENDORS[d.vendorId ?? 0]);
  const card = known.find((d) => d.active) ?? known[0];
  return card ? card.deviceString || VENDORS[card.vendorId!]! : null;
}

export function readGraphics({ features, info, renderer, windowing }: GraphicsFacts): GraphicsInfo {
  const name = renderer || ((info as { auxAttributes?: { glRenderer?: string } } | null)?.auxAttributes?.glRenderer ?? '');
  const on = (state: string | undefined): boolean => (state ?? '').startsWith('enabled');
  // the window and the preview must both be drawn by a real card
  const drawn = on(features.gpu_compositing) && on(features.webgl) && !isSoftwareRenderer(name);
  return {
    // Electron says «enabled» also for a program that pretends to be a card: without the name there is no telling
    accelerated: drawn && !name ? null : drawn,
    card: !name || isSoftwareRenderer(name) ? pciCard(info) : cardName(name),
    windowing,
  };
}

/** The line of the log, always in English (it is for whoever reads a report). */
export function graphicsLogLine(g: GraphicsInfo, features: GraphicsFacts['features'], renderer: string): string {
  const where = g.windowing ? `, window system ${g.windowing}` : '';
  return `[graphics] ${g.accelerated === null ? 'UNKNOWN' : g.accelerated ? 'GPU' : 'SOFTWARE'} drawing, card ${g.card ?? 'unknown'}${where} (compositing ${features.gpu_compositing ?? '?'}, webgl ${features.webgl ?? '?'}, renderer ${renderer || 'none'})`;
}

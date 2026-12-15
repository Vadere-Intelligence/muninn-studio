// @vitest-environment happy-dom
import { existsSync } from 'node:fs';
import path from 'node:path';
import * as React from 'react';
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { cardName, graphicsLogLine, isSoftwareRenderer, readGraphics, WEBGL_RENDERER_SCRIPT, windowSystem } from '../electron/graphics';
import type { GraphicsInfo } from '../shared/api';
import { en, es } from '../src/locales';
import { fakeBridge } from './fakeBridge';

const NVIDIA = 'ANGLE (NVIDIA Corporation, NVIDIA GeForce RTX 3080/PCIe/SSE2, OpenGL ES 3.2 NVIDIA 580.95)';
const LLVMPIPE = 'ANGLE (Mesa, llvmpipe (LLVM 19.1.7 128 bits), OpenGL ES 3.2)';
const on = { gpu_compositing: 'enabled', webgl: 'enabled' };

describe('what draws Muninn', () => {
  it('takes the name of the card out of the renderer', () => {
    expect(cardName(NVIDIA)).toBe('NVIDIA GeForce RTX 3080');
    expect(cardName('ANGLE (AMD, AMD Radeon RX 6600 (radeonsi, navi23, LLVM 17.0.6, DRM 3.54), OpenGL 4.6)')).toBe('AMD Radeon RX 6600');
    expect(cardName('ANGLE (NVIDIA, NVIDIA GeForce RTX 4060 (0x000028E0) Direct3D11 vs_5_0 ps_5_0, D3D11)')).toBe('NVIDIA GeForce RTX 4060');
    expect(cardName('ANGLE (Apple, ANGLE Metal Renderer: Apple M1 Pro, Unspecified Version)')).toBe('Apple M1 Pro');
    expect(cardName('')).toBeNull();
  });

  it('is accelerated only when a real card draws both the window and the preview', () => {
    expect(readGraphics({ features: on, info: null, renderer: NVIDIA, windowing: 'wayland' })).toEqual({ accelerated: true, card: 'NVIDIA GeForce RTX 3080', windowing: 'wayland' });
    // Chromium says «enabled» for a program that pretends to be a card
    expect(isSoftwareRenderer(LLVMPIPE)).toBe(true);
    expect(readGraphics({ features: on, info: null, renderer: LLVMPIPE, windowing: 'x11' })).toEqual({ accelerated: false, card: null, windowing: 'x11' });
    // WebGL on the card but the window composed by software
    expect(readGraphics({ features: { gpu_compositing: 'disabled_software', webgl: 'enabled_readback' }, info: null, renderer: NVIDIA, windowing: 'wayland' })).toMatchObject({ accelerated: false, card: 'NVIDIA GeForce RTX 3080' });
  });

  it('does not call software what it could not find out: no name, but Electron says the card does everything', () => {
    const info = { gpuDevice: [{ vendorId: 0x10de, deviceId: 0x2206 }] };
    const unknown = readGraphics({ features: on, info, renderer: '', windowing: 'wayland' });
    expect(unknown).toEqual({ accelerated: null, card: 'NVIDIA', windowing: 'wayland' });
    expect(graphicsLogLine(unknown, on, '')).toMatch(/^\[graphics\] UNKNOWN drawing, card NVIDIA, .*renderer none\)$/);
    expect(readGraphics({ features: { ...on, webgl: 'disabled_off' }, info, renderer: '', windowing: 'wayland' }).accelerated).toBe(false);
  });

  it('names the card the computer has when it is not being used', () => {
    const info = { gpuDevice: [{ vendorId: 0, deviceId: 0 }, { vendorId: 0x10de, deviceId: 0x2206 }] };
    expect(readGraphics({ features: {}, info, renderer: '', windowing: null })).toEqual({ accelerated: false, card: 'NVIDIA', windowing: null });
  });

  it('tells XWayland from an X11 session', () => {
    expect(windowSystem('linux', 'wayland', {})).toBe('wayland');
    expect(windowSystem('linux', 'x11', { WAYLAND_DISPLAY: 'wayland-1' })).toBe('xwayland');
    expect(windowSystem('linux', 'x11', { XDG_SESSION_TYPE: 'x11' })).toBe('x11');
    expect(windowSystem('win32', '', {})).toBeNull();
  });

  it('asks from a file of the app, the only kind of worker the Content Security Policy of the page lets in', () => {
    const app = path.join(__dirname, '..');
    const file = /new Worker\(new URL\('([^']+)', document\.baseURI\)\)/.exec(WEBGL_RENDERER_SCRIPT)?.[1];
    expect(file).toBeDefined();
    expect(existsSync(path.join(app, 'public', file!))).toBe(true);
    expect(WEBGL_RENDERER_SCRIPT).not.toMatch(/blob/i);
  });

  it('writes one line for the log', () => {
    const g: GraphicsInfo = { accelerated: true, card: 'NVIDIA GeForce RTX 3080', windowing: 'wayland' };
    expect(graphicsLogLine(g, on, NVIDIA)).toBe(`[graphics] GPU drawing, card NVIDIA GeForce RTX 3080, window system wayland (compositing enabled, webgl enabled, renderer ${NVIDIA})`);
  });

  async function shown(info: GraphicsInfo): Promise<string> {
    fakeBridge({ graphics: async () => info });
    const { GraphicsField } = await import('../src/components/AppSettings');
    const host = document.createElement('div');
    const root = createRoot(host);
    await act(async () => root.render(<GraphicsField />));
    const text = host.textContent ?? '';
    act(() => root.unmount());
    vi.unstubAllGlobals();
    return text;
  }

  it('is said in Settings, with advice only when it goes by software', async () => {
    const fast = await shown({ accelerated: true, card: 'NVIDIA GeForce RTX 3080', windowing: 'wayland' });
    expect(fast).toContain('NVIDIA GeForce RTX 3080 · Wayland');
    expect(fast).not.toContain('MUNINN_OZONE');
    expect(await shown({ accelerated: false, card: null, windowing: 'xwayland' })).toMatch(/ · XWayland.*MUNINN_OZONE=x11/);
    const unknown = await shown({ accelerated: null, card: 'NVIDIA', windowing: 'wayland' });
    expect([en, es].some((l) => unknown.includes(`${l['settings.app.graphicsUnknown']} · Wayland`))).toBe(true);
    expect(unknown).not.toContain('MUNINN_OZONE');
    const mac = await shown({ accelerated: false, card: null, windowing: null });
    expect([en, es].some((l) => mac.includes(l['settings.app.graphicsAdvice']))).toBe(true);
    expect(mac).not.toContain('MUNINN_OZONE');
  });
});

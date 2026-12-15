// @vitest-environment happy-dom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

/** A graphics card without a card: everything works at once, except the shaders and the work given to it, which end when the test says. */
function fakeCard() {
  const state = { name: 'a card', compiled: true, idle: true, vertexArrays: 0, presents: 0 };
  const known: Record<string, unknown> = {
    LINK_STATUS: 'link',
    FRAMEBUFFER_COMPLETE: 'complete',
    TIMEOUT_EXPIRED: 'waiting',
    isContextLost: () => false,
    getExtension: (name: string) => (name === 'KHR_parallel_shader_compile' ? { COMPLETION_STATUS_KHR: 'compiled' } : null),
    getProgramParameter: (_p: unknown, what: unknown) => (what === 'compiled' ? state.compiled : true),
    getParameter: () => state.name,
    checkFramebufferStatus: () => 'complete',
    clientWaitSync: () => (state.idle ? 'done' : 'waiting'),
    createVertexArray: () => {
      state.vertexArrays++;
      return {};
    },
    deleteVertexArray: () => void state.vertexArrays--,
    blitFramebuffer: () => void state.presents++,
  };
  const gl = new Proxy(known, {
    get: (target, key) => (typeof key !== 'string' || key in target ? target[key as string] : /^[A-Z0-9_]+$/.test(key) ? 1 : () => (/^create|^fence|^get/.test(key) ? {} : undefined)),
  }) as unknown as WebGL2RenderingContext;
  return { gl, state };
}

let card: ReturnType<typeof fakeCard>;
let tiles: typeof import('../src/lib/lookPreview');
const settle = (ms = 40): Promise<void> => new Promise((r) => setTimeout(r, ms));

beforeEach(async () => {
  vi.resetModules();
  card = fakeCard();
  const flat = { drawImage: () => undefined };
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockImplementation(function (this: HTMLCanvasElement, kind: string) {
    if (kind !== 'webgl2') {
      return flat as never;
    }
    (card.gl as unknown as { canvas: HTMLCanvasElement }).canvas = this;
    return card.gl as never;
  });
  vi.stubGlobal('Image', class {
    decode = (): Promise<void> => Promise.resolve();
  });
  vi.stubGlobal('createImageBitmap', async () => ({ width: 240, height: 160, close: () => undefined }));
  tiles = await import('../src/lib/lookPreview');
});
afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

function target(): CanvasRenderingContext2D {
  const canvas = document.body.appendChild(document.createElement('canvas'));
  return { canvas, drawImage: () => undefined } as unknown as CanvasRenderingContext2D;
}

describe('a small picture whose scene is left while it is being drawn', () => {
  it('is kept when nothing happens', async () => {
    const previewer = new tiles.LookPreviewer('/a.jpg');
    expect(await previewer.draw({ fx: 'none' }, target())).toBe(true);
    expect(previewer.paintKept({ fx: 'none' }, target())).toBe(true);
    expect(card.state).toMatchObject({ vertexArrays: 1, presents: 1 });
  });

  it('is not kept black: the renderer went away while the canvas waited to change its size', async () => {
    // the canvas has the size of the tiles: these are others
    const previewer = new tiles.LookPreviewer('/b.jpg', null, 160, 90);
    card.state.idle = false;
    const drawn = previewer.draw({ fx: 'none' }, target());
    await settle();
    expect(card.state).toMatchObject({ vertexArrays: 1, presents: 0 });
    previewer.dispose();
    card.state.idle = true;
    expect(await drawn).toBe(false);
    expect(previewer.paintKept({ fx: 'none' }, target())).toBe(false);
    // it can be used again, also at once: a drawing asked for as another ends is not left waiting for the next one
    expect(await previewer.draw({ fx: 'none' }, target())).toBe(true);
  });

  it('leaves nothing on the card when it went away while the shaders compiled', async () => {
    const previewer = new tiles.LookPreviewer('/c.jpg');
    card.state.compiled = false;
    const drawn = previewer.draw({ fx: 'none' }, target());
    await settle();
    previewer.dispose();
    card.state.compiled = true;
    expect(await drawn).toBe(false);
    expect(card.state.vertexArrays).toBe(0);
  });

  it('the transitions leave nothing either', async () => {
    const { TransitionPreviewer } = await import('../src/lib/transitionPreview');
    const previewer = new TransitionPreviewer('/a.jpg', '/b.jpg');
    card.state.compiled = false;
    const drawn = previewer.draw('fade', 0.5, target());
    await settle();
    previewer.dispose();
    card.state.compiled = true;
    await drawn;
    expect(card.state.vertexArrays).toBe(0);
    expect(previewer.paintKept('fade', target())).toBe(false);
  });
});

describe('a panel of small pictures', () => {
  const looks = (n: number): { fx: string; fxAmount: number }[] => Array.from({ length: n }, (_, i) => ({ fx: 'none', fxAmount: i / 100 }));

  it('is drawn several at a time, not waiting for the card after each one', async () => {
    const waits = vi.fn(() => ({}));
    (card.gl as unknown as { fenceSync: unknown }).fenceSync = waits;
    const previewer = new tiles.LookPreviewer('/a.jpg');
    const drawn = await Promise.all(looks(28).map((look) => previewer.draw(look, target())));
    expect(drawn).toEqual(Array(28).fill(true));
    expect(card.state.presents).toBe(28);
    // one alone, three strips of nine, and the change of size of the canvas
    expect(waits.mock.calls.length).toBeLessThanOrEqual(6);
  });

  it('a card that takes long draws them one by one, so the window keeps its turn', async () => {
    const clock = vi.spyOn(performance, 'now');
    let now = 1000;
    clock.mockImplementation(() => (now += 200));
    const waits = vi.fn(() => ({}));
    (card.gl as unknown as { fenceSync: unknown }).fenceSync = waits;
    const previewer = new tiles.LookPreviewer('/a.jpg');
    await Promise.all(looks(5).map((look) => previewer.draw(look, target())));
    expect(waits.mock.calls.length).toBeGreaterThanOrEqual(5);
  });

  it('waits while a button is held down: what is being dragged goes first', async () => {
    const previewer = new tiles.LookPreviewer('/a.jpg');
    window.dispatchEvent(new Event('pointerdown'));
    const drawn = previewer.draw({ fx: 'none' }, target());
    // what follows the drag itself is drawn meanwhile (a comparison, a histogram: they are not kept)
    expect(await previewer.draw({ fx: 'none' }, target(), { split: 0.5 })).toBe(true);
    expect(card.state.presents).toBe(1);
    // a control that loses the focus is not the button being let go of
    document.body.appendChild(document.createElement('input')).dispatchEvent(new Event('blur'));
    await settle(80);
    expect(card.state.presents).toBe(1);
    window.dispatchEvent(new Event('pointerup'));
    expect(await drawn).toBe(true);
    expect(card.state.presents).toBe(2);
  });

  it('tells the window when there is no graphics card, so its grey blocks stay still', async () => {
    await new tiles.LookPreviewer('/a.jpg').draw({ fx: 'none' }, target());
    expect(document.documentElement.hasAttribute('data-software-drawing')).toBe(false);
    vi.resetModules();
    card.state.name = 'ANGLE (Mesa, llvmpipe (LLVM 20.1.2, 128 bits), OpenGL 4.5)';
    const others = await import('../src/lib/lookPreview');
    await new others.LookPreviewer('/a.jpg').draw({ fx: 'none' }, target());
    expect(document.documentElement.hasAttribute('data-software-drawing')).toBe(true);
  });

  it('one that cannot be drawn does not take the others with it', async () => {
    const { TransitionPreviewer } = await import('../src/lib/transitionPreview');
    const previewer = new TransitionPreviewer('/a.jpg', '/b.jpg');
    await Promise.all(['fade', 'no such transition', 'fadeblack'].map((name) => previewer.draw(name, 0.5, target())));
    expect(previewer.paintKept('fade', target())).toBe(true);
    expect(previewer.paintKept('no such transition', target())).toBe(false);
  });
});

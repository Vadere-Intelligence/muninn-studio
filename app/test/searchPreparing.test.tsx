// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ExcludedDrawer } from '../src/components/ExcludedDrawer';
import { TooltipProvider } from '../src/components/ui/tooltip';
import type { Project } from '../src/lib/types';

const project = { version: 1, films: [{ id: 'f', excluded: [], tracks: { visual: [], audio: [], overlay: [] } }] } as unknown as Project;
const tick = (ms: number): Promise<void> => act(async () => void (await vi.advanceTimersByTimeAsync(ms)));

let root: Root;
let send: (e: unknown) => void = () => undefined;
let finish: (r: { prepared: number; pending: number }) => void = () => undefined;
let prepareId = 0;
const searches: string[] = [];
const cancel = vi.fn();

beforeEach(() => {
  vi.useFakeTimers();
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
  searches.length = 0;
  cancel.mockClear();
  vi.stubGlobal(
    'IntersectionObserver',
    class {
      observe(): void {}
      disconnect(): void {}
    },
  );
  window.muninn = {
    onEvent: (listener: (e: unknown) => void) => {
      send = listener;
      return () => undefined;
    },
    cancel,
    call: (method: string, params: { query?: string }, id: number) => {
      if (method === 'media.prepareSearch') {
        prepareId = id;
        return new Promise((resolve) => (finish = resolve));
      }
      if (method === 'media.search') {
        searches.push(params.query ?? '');
        return Promise.resolve({ hits: [], people: [], english: null, contentSearch: true, textModel: true, filters: [], searched: 0 });
      }
      return Promise.resolve({ people: [], items: [] });
    },
  } as unknown as typeof window.muninn;
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

const show = (open: boolean): Promise<void> =>
  act(async () =>
    root.render(
      <TooltipProvider>
        <ExcludedDrawer open={open} onOpenChange={() => undefined} project={project} onAdded={() => undefined} onAddFiles={() => undefined} />
      </TooltipProvider>,
    ),
  );

async function type(text: string): Promise<void> {
  const input = document.querySelector<HTMLInputElement>('[data-testid="media-search"]')!;
  await act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, text);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  await tick(400);
}

describe('searching among photos added by hand', () => {
  it('says how far the look at the photos is and searches again when it ends', async () => {
    await show(true);
    await type('playa');
    expect(document.querySelector('[data-testid="search-preparing"]')).toBeNull();

    await act(async () => send({ method: 'progress', params: { requestId: prepareId, stage: 'photos', done: 16, total: 40 } }));
    expect(document.querySelector('[data-testid="search-preparing"]')?.textContent).toMatch(/16.*40/);

    const before = searches.filter((q) => q === 'playa').length;
    await act(async () => finish({ prepared: 40, pending: 0 }));
    await tick(400);
    expect(document.querySelector('[data-testid="search-preparing"]')).toBeNull();
    expect(searches.filter((q) => q === 'playa').length).toBe(before + 1);
  });

  it('stops looking when the drawer closes', async () => {
    await show(true);
    await show(false);
    expect(cancel).toHaveBeenCalledWith(prepareId);
  });
});

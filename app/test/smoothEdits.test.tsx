// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { LookTile } from '../src/components/inspector/LookTile';
import { SecondsLock } from '../src/components/inspector/parts';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { lutsSignature, type LookPreviewer } from '../src/lib/lookPreview';
import { beginWorking, type WorkingHandle } from '../src/lib/working';
import { fakeBridge } from './fakeBridge';

let root: Root;
beforeEach(() => {
  fakeBridge({});
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

describe('the length slider', () => {
  it('let go of, the thumb stays where it was left until the film has the new length', async () => {
    let work!: WorkingHandle;
    const sent: number[] = [];
    const show = (value: number): Promise<void> =>
      act(async () =>
        root.render(
          <TooltipProvider>
            <SecondsLock
              label="Duración"
              value={value}
              locked
              min={1}
              max={10}
              step={1}
              onCommit={(v) => {
                sent.push(v);
                work = beginWorking({ title: 'x' }, 'edit');
              }}
              onUnlock={() => undefined}
            />
          </TooltipProvider>,
        ),
      );
    await show(4);
    const thumb = document.querySelector<HTMLElement>('[role="slider"]')!;
    await act(async () => void thumb.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true })));
    expect(sent).toEqual([5]);
    expect(thumb.getAttribute('aria-valuenow')).toBe('5');
    await show(4); // anything that repaints the panel while the server answers
    expect(thumb.getAttribute('aria-valuenow')).toBe('5');
    await show(5);
    await act(async () => work.end());
    expect(thumb.getAttribute('aria-valuenow')).toBe('5');
    await show(3); // undone: the panel follows the film again
    expect(thumb.getAttribute('aria-valuenow')).toBe('3');
  });
});

describe('the tiles of the filters', () => {
  it('breathe until they are drawn, and a repaint with the same look draws nothing', async () => {
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue({} as never);
    let finish!: (drawn: boolean) => void;
    const draw = vi.fn(() => new Promise<boolean>((r) => (finish = r)));
    const previewer = { paintKept: () => false, draw } as unknown as LookPreviewer;
    const show = (): Promise<void> => act(async () => root.render(<LookTile label="Sepia" look={{ preset: 'sepia' }} previewer={previewer} selected={false} onPick={() => undefined} />));
    await show();
    expect(document.querySelector('[data-testid="skeleton"]')).not.toBeNull();
    await act(async () => finish(true));
    expect(document.querySelector('[data-testid="skeleton"]')).toBeNull();
    await show();
    expect(draw).toHaveBeenCalledTimes(1);
  });

  it('colour tables with the same contents in new objects are the same tables', () => {
    const make = (data: string): never => ({ a: { size: 2, data } }) as never;
    expect(lutsSignature(make('abc'))).toBe(lutsSignature(make('abc')));
    expect(lutsSignature(make('abc'))).not.toBe(lutsSignature(make('abd')));
  });
});

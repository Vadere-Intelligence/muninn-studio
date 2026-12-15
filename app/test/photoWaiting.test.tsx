// @vitest-environment happy-dom
import type { Look } from 'muninn-renderer';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { LookEditor, type FaceInfo, type LookEditorProps } from '../src/components/inspector/LookEditor';
import { RestorePanel, type RestorePair } from '../src/components/inspector/RestorePanel';
import { TransitionPicker } from '../src/components/inspector/TransitionPicker';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { t } from '../src/lib/i18n';
import { useLasting } from '../src/lib/lasting';
import { WORKING_DELAY_MS } from '../src/lib/working';
import { fakeBridge } from './fakeBridge';

let root: Root;
const show = (what: React.ReactNode): Promise<void> => act(async () => root.render(<TooltipProvider>{what}</TooltipProvider>));
const skeletons = (): number => document.querySelectorAll('[data-testid="skeleton"]').length;
beforeEach(() => {
  fakeBridge({ call: () => new Promise(() => undefined) });
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(null);
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.useRealTimers();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const nothing = (): void => undefined;
const editor = (more: Partial<LookEditorProps>): React.JSX.Element => <LookEditor scope="clip" part="more" look={null} thumb={null} luts={null} source="/p/a.jpg" onCommit={nothing} onLive={nothing} onCompare={nothing} onAuto={nothing} onImportLut={nothing} {...more} />;
const openFold = (title: string): Promise<void> =>
  act(async () => {
    [...document.querySelectorAll<HTMLElement>('button[data-state="closed"]')].find((b) => b.textContent === title)!.click();
  });

describe('what the photo tools say while they wait', () => {
  it('red eyes: that the photo is being looked at, not that it has no faces', async () => {
    const none: FaceInfo = { available: true, faces: 0, eyes: [], spots: [] };
    await show(editor({ faces: null }));
    await openFold(t('inspector.look.redEye'));
    const state = document.querySelector('[data-testid="redeye-state"]')!;
    expect(state.textContent).toContain(t('inspector.look.lookingAtPhoto'));
    expect(state.textContent).not.toContain(t('inspector.look.noFaces'));
    await show(editor({ faces: none }));
    expect(state.textContent).toBe(t('inspector.look.noFaces'));
  });

  it('the before / after of a restoration keeps its place, with the shape of the photo, until it comes', async () => {
    let finish!: (p: RestorePair) => void;
    await show(<RestorePanel mode="old" amount={1} faceModel onMode={nothing} onAmount={nothing} preview={() => new Promise((r) => (finish = r))} aspect={0.75} />);
    expect(skeletons()).toBe(0);
    await act(async () => document.querySelector<HTMLElement>('[data-testid="restore-preview"]')!.click());
    const place = document.querySelector('[data-testid="skeleton"]')!.closest<HTMLElement>('[style]')!;
    expect(place.style.aspectRatio).toContain('0.75');
    await act(async () => finish({ before: '/a', after: '/b', faces: 1, seconds: 1 }));
    expect(skeletons()).toBe(0);
    expect(document.querySelector<HTMLElement>('[data-testid="restore-compare"]')!.style.aspectRatio).toContain('0.75');
  });

  it('the transitions: a grid of grey tiles while the list comes', async () => {
    await show(<TransitionPicker current="fade" style="soft" fromThumb="/a" toThumb="/b" onPick={nothing} />);
    expect(skeletons()).toBeGreaterThan(5);
    expect(document.querySelector('[aria-busy="true"]')).not.toBeNull();
  });

  it('what answers at once never says that it is working', async () => {
    vi.useFakeTimers();
    const seen: boolean[] = [];
    const Probe = ({ busy }: { busy: boolean }): null => {
      seen.push(useLasting(busy));
      return null;
    };
    await show(<Probe busy />);
    await act(async () => void vi.advanceTimersByTime(WORKING_DELAY_MS - 1));
    await show(<Probe busy={false} />);
    await act(async () => void vi.advanceTimersByTime(5000));
    expect(seen).not.toContain(true);
    await show(<Probe busy />);
    await act(async () => void vi.advanceTimersByTime(WORKING_DELAY_MS));
    expect(seen.at(-1)).toBe(true);
    await show(<Probe busy={false} />);
    expect(seen.at(-1)).toBe(false);
  });
});

describe('a slider of the look', () => {
  it('the answer of the server with the same look in a new object does not take the thumb back', async () => {
    const live: (Look | null)[] = [];
    const look = (): Look => ({ preset: 'sepia', intensity: 0.5 });
    const view = (): React.JSX.Element => editor({ part: 'aspect', look: look(), onLive: (l) => live.push(l) });
    await show(view());
    const thumb = document.querySelector<HTMLElement>(`[role="slider"][aria-label="${t('inspector.look.intensity')}"]`)!;
    expect(thumb.getAttribute('aria-valuenow')).toBe('0.5');
    // a drag that has not ended: the draft is ahead of the film
    const track = thumb.closest<HTMLElement>('[data-orientation]')!;
    await act(async () => {
      thumb.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    });
    expect(track).not.toBeNull();
    const at = thumb.getAttribute('aria-valuenow');
    expect(at).not.toBe('0.5');
    await show(view());
    expect(thumb.getAttribute('aria-valuenow')).toBe(at);
    expect(live.length).toBeGreaterThan(0);
  });
});

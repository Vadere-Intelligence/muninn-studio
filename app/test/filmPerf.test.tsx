// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AtTime, PlayheadLine, PlayTime } from '../src/components/AtTime';
import { inFrameTurn } from '../src/components/ExtrasPanel';
import { CommitSlider } from '../src/components/audio/shared';
import { Storyboard } from '../src/components/Storyboard';
import { SliderRow } from '../src/components/text/TextPanel';
import { Timeline, type TimelineProps } from '../src/components/timeline/Timeline';
import { SkeletonRows } from '../src/components/ui/loading';
import { useSlow } from '../src/lib/slow';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { chapterAt, createClock, sceneAt, useClockValue } from '../src/lib/playhead';
import type { Clip, Film } from '../src/lib/types';
import { beginWorking, shownWorking, type WorkingHandle } from '../src/lib/working';
import { callWorking } from '../src/lib/workingCall';
import { fakeBridge } from './fakeBridge';

let root: Root;
let host: HTMLDivElement;
beforeEach(() => {
  fakeBridge({});
  vi.stubGlobal('ResizeObserver', class { observe(): void {} unobserve(): void {} disconnect(): void {} });
  vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(1280);
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.useRealTimers();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});
const show = (ui: React.ReactNode): Promise<void> => act(async () => root.render(<TooltipProvider>{ui}</TooltipProvider>));

describe('the playhead outside React state', () => {
  it('only what draws it follows it; what depends on it is drawn again when the answer changes', async () => {
    const clock = createClock();
    const drawn = { whole: 0, scene: 0 };
    const clips = [{ id: 'intro', startFrame: 0 }, { id: 'a', startFrame: 50 }, { id: 'b', startFrame: 150 }];
    const Scene = (): React.JSX.Element => {
      drawn.scene++;
      return <b>{useClockValue(clock, (t) => sceneAt(clips, 25, t))}</b>;
    };
    const Whole = (): React.JSX.Element => {
      drawn.whole++;
      return (
        <>
          <Scene />
          <PlayTime clock={clock} duration={10} />
          <PlayheadLine clock={clock} duration={10} className="line" />
          <AtTime clock={clock} step={0.25}>{(t) => <i>{t}</i>}</AtTime>
          <AtTime clock={clock} follow={false}>{(t) => <u>{t}</u>}</AtTime>
        </>
      );
    };
    await show(<Whole />);
    for (let t = 0; t <= 3; t += 0.04) {
      await act(async () => clock.set(t));
    }
    await act(async () => clock.set(3));
    expect(drawn.whole).toBe(1);
    // the cover and then the first scene
    expect(drawn.scene).toBe(2);
    expect(host.querySelector('b')!.textContent).toBe('a');
    expect(host.textContent).toContain('0:03');
    expect(Number.parseFloat(host.querySelector<HTMLElement>('.line')!.style.left)).toBeCloseTo(30, 0);
    expect(Number(host.querySelector('i')!.textContent)).toBeGreaterThan(2.9);
    expect(host.querySelector('u')!.textContent).toBe('0');
  });

  it('chapters and scenes under it', () => {
    expect(sceneAt([], 25, 3)).toBeNull();
    expect(chapterAt([{ title: 'A', time: 0 }, { title: 'B', time: 4 }], 3.99)).toBe('B');
    expect(chapterAt([], 1)).toBeNull();
  });
});

const photo = (n: number): Clip => ({ id: `c${n}`, kind: 'photo', source: `/p/${n}.jpg`, sourceWidth: 4000, sourceHeight: 3000, duration: 4, fit: 'cover', kenBurns: null, transition: { name: 'fade', duration: 1, params: {} } }) as unknown as Clip;
const film: Film = { id: 'f', name: 'x', tracks: { visual: Array.from({ length: 200 }, (_, n) => photo(n)), audio: [] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] } as unknown as Film;
const thumbnails = Object.fromEntries(film.tracks.visual.map((c) => [c.id, `/t/${c.id}.jpg`]));

describe('the strip of scenes', () => {
  it('is not drawn again when nothing it shows changes, and only mounts what is near the view', async () => {
    // how many times the strip looked up a picture: none when it is not drawn
    let looked = 0;
    const pictures = new Proxy(thumbnails, { get: (t, k) => (looked++, t[k as string]) });
    const visible = film.tracks.visual.map(() => 3.5);
    const same = vi.fn();
    const strip = (over: Partial<React.ComponentProps<typeof Storyboard>> = {}): React.JSX.Element => (
      <Storyboard film={film} visible={visible} thumbnails={pictures} currentId="c1" selection={null} onSelect={same} onReorder={same} onAdd={same} onAction={same} {...over} />
    );
    await show(strip());
    const cards = host.querySelectorAll('[data-stop^="card:"]');
    expect(cards.length).toBeGreaterThan(5);
    expect(cards.length).toBeLessThan(60);
    const before = looked;
    expect(before).toBeGreaterThan(0);
    await show(strip());
    expect(looked).toBe(before);
    await show(strip({ currentId: 'c2' }));
    expect(looked).toBeGreaterThan(before);
    await act(async () => (cards[2] as HTMLElement).click());
    expect(same).toHaveBeenCalledWith({ type: 'clips', ids: ['c2'] }, { clipId: 'c2' });
  });

  it('a scene whose picture has not come breathes; a missing file says so instead', async () => {
    const visible = film.tracks.visual.map(() => 3.5);
    const same = vi.fn();
    await show(<Storyboard film={film} visible={visible} thumbnails={{ ...thumbnails, c0: undefined as unknown as string, c1: undefined as unknown as string }} currentId="c1" selection={null} onSelect={same} onReorder={same} onAdd={same} missing={new Set(['/p/1.jpg'])} />);
    expect(host.querySelectorAll('[data-testid="skeleton"]').length).toBe(1);
    expect(host.querySelector('[data-stop="card:c0"] [data-testid="skeleton"]')).not.toBeNull();
  });
});

describe('the timeline', () => {
  const plan = { version: 1, filmId: 'f', width: 960, height: 540, fps: { num: 25, den: 1 }, totalFrames: 800, duration: 32, clips: Array.from({ length: 8 }, (_, n) => ({ id: `c${n}`, kind: 'photo', asset: '', assetWidth: 1, assetHeight: 1, startFrame: n * 100, frames: 100, fit: 'cover' })), transitions: [], titles: [], texts: [], overlays: [] } as unknown as TimelineProps['plan'];
  const short = { ...film, tracks: { ...film.tracks, visual: film.tracks.visual.slice(0, 8) } };
  const clipStarts = new Map(plan.clips.map((c) => [c.id, c.startFrame / 25]));

  it('let go of, a trimmed edge stays where it was put until the film has the new length', async () => {
    let work!: WorkingHandle;
    const edit = vi.fn(() => {
      work = beginWorking({ title: 'x' }, 'edit');
    });
    const clock = createClock();
    const line = (): React.JSX.Element => (
      <Timeline session={{ edit } as never} film={short} plan={plan} thumbnails={thumbnails} fps={25} duration={32} clock={clock} playing={false} selection={null} clipStarts={clipStarts} ripple onRipple={vi.fn()} select={vi.fn()} onSeek={vi.fn()} onReveal={vi.fn()} onAudio={vi.fn()} onSong={vi.fn()} onSongs={vi.fn()} onRemoveSong={vi.fn()} onSplit={vi.fn()} onDuplicate={vi.fn()} canSplit={false} canDuplicate={false} onAddText={vi.fn()} />
    );
    await show(line());
    const edge = host.querySelectorAll('[data-edge="end"][data-scene-edge]')[1]!;
    const shade = (): boolean => /[+−]/.test(host.querySelector('[data-timeline="scenes"]')!.textContent ?? '');
    await act(async () => {
      edge.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, button: 0, clientX: 100 }));
      window.dispatchEvent(new PointerEvent('pointermove', { clientX: 160, altKey: true }));
    });
    expect(shade()).toBe(true);
    await act(async () => void window.dispatchEvent(new PointerEvent('pointerup', { clientX: 160, altKey: true })));
    expect(edit).toHaveBeenCalledTimes(1);
    expect(shade()).toBe(true);
    await act(async () => work.end());
    expect(shade()).toBe(false);
  });
});

describe('the sliders of sound and texts', () => {
  it.each([
    ['sound', (v: number, commit: (n: number) => void) => <CommitSlider label="Volumen" value={v} min={0} max={10} step={1} format={String} onCommit={commit} />],
    ['text', (v: number, commit: (n: number) => void) => <SliderRow label="Tamaño" value={v} min={0} max={10} step={1} onCommit={commit} />],
  ])('%s: moved with the keys, they follow an undo', async (_name, slider) => {
    const sent: number[] = [];
    await show(slider(4, (n) => sent.push(n)));
    const thumb = document.querySelector<HTMLElement>('[role="slider"]')!;
    await act(async () => void thumb.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true })));
    expect(sent).toEqual([5]);
    await show(slider(5, (n) => sent.push(n)));
    expect(thumb.getAttribute('aria-valuenow')).toBe('5');
    await show(slider(4, (n) => sent.push(n)));
    expect(thumb.getAttribute('aria-valuenow')).toBe('4');
  });
});

describe('work that takes a while', () => {
  it('a call that changes the film tells its progress and can be stopped; a quick one shows nothing', async () => {
    vi.useFakeTimers();
    const cancel = vi.fn();
    let finish!: (v: number) => void;
    let tell!: (p: { done: number; total: number; current?: string }) => void;
    const done = callWorking<number>('Añadiendo…', (onProgress) => {
      tell = onProgress as typeof tell;
      return { promise: new Promise((r) => (finish = r)), cancel };
    }, { cancel: true });
    await vi.advanceTimersByTimeAsync(200);
    expect(shownWorking()).toBeNull();
    tell({ done: 0, total: 1 });
    await vi.advanceTimersByTimeAsync(200);
    expect(shownWorking()).toMatchObject({ title: 'Añadiendo…' });
    expect(shownWorking()!.total ?? null).toBeNull();
    tell({ done: 3, total: 9, current: '/fotos/verano.jpg' });
    expect(shownWorking()).toMatchObject({ done: 3, total: 9, detail: 'verano.jpg' });
    shownWorking()!.onCancel!();
    expect(cancel).toHaveBeenCalled();
    finish(7);
    expect(await done).toBe(7);
    await vi.advanceTimersByTimeAsync(500);
    expect(shownWorking()).toBeNull();
  });

  it('the moments of the film are drawn one after the other, also after one that fails', async () => {
    let now = 0;
    let most = 0;
    const draw = (fails: boolean) => async (): Promise<void> => {
      most = Math.max(most, ++now);
      await new Promise((r) => setTimeout(r, 5));
      now--;
      if (fails) {
        throw new Error('no');
      }
    };
    const all = await Promise.allSettled([inFrameTurn(draw(true)), inFrameTurn(draw(false)), inFrameTurn(draw(false))]);
    expect(all.map((r) => r.status)).toEqual(['rejected', 'fulfilled', 'fulfilled']);
    expect(most).toBe(1);
  });

  it('a small spinner waits its turn, and the rows of a list keep its room', async () => {
    vi.useFakeTimers();
    const Row = ({ busy }: { busy: boolean }): React.JSX.Element => <b>{useSlow(busy) ? 'spin' : 'still'}</b>;
    await show(<Row busy />);
    await act(async () => void (await vi.advanceTimersByTimeAsync(250)));
    expect(host.querySelector('b')!.textContent).toBe('still');
    await act(async () => void (await vi.advanceTimersByTimeAsync(100)));
    expect(host.querySelector('b')!.textContent).toBe('spin');
    await show(<Row busy={false} />);
    expect(host.querySelector('b')!.textContent).toBe('still');
    await show(<SkeletonRows rows={4} rowClassName="h-4" label="Cargando" />);
    expect(host.querySelectorAll('[data-testid="skeleton"]').length).toBe(4);
    expect(host.querySelector('[role="status"]')!.getAttribute('aria-busy')).toBe('true');
  });
});

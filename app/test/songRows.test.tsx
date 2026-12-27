// @vitest-environment happy-dom
import { act, useState } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { SongRows, type SongRow } from '../src/components/SongRows';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { stopSongPreview } from '../src/lib/songPreview';
import { moveSong } from '../src/lib/timeline';
import { fakeBridge } from './fakeBridge';

const row = (name: string): SongRow => ({ key: name, file: `/music/${name}.mp3`, title: name, subtitle: 'Bruce Springsteen & The E Street Band', seconds: 100 });
const NAMES = ['One', 'Two', 'Three'];

/** What the engine is asked, answered by the test: a song can take its time to be ready. */
let asked: { file: string; ready: () => void; fail: (e: Error) => void }[];
let sounding: string | null;
let root: Root;
let host: HTMLDivElement;

beforeEach(() => {
  asked = [];
  sounding = null;
  fakeBridge({
    call: (method: string, params: { file: string }) =>
      method === 'media.songPreview' ? new Promise((resolve, reject) => asked.push({ file: params.file, ready: () => resolve({ path: `/cache${params.file}` }), fail: reject })) : new Promise(() => undefined),
  });
  vi.stubGlobal('ResizeObserver', class { observe(): void {} unobserve(): void {} disconnect(): void {} });
  vi.stubGlobal(
    'Audio',
    class {
      src = '';
      onended: (() => void) | null = null;
      play(): Promise<void> {
        sounding = this.src;
        return Promise.resolve();
      }
      pause(): void {
        if (sounding === this.src) {
          sounding = null;
        }
      }
    },
  );
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.unstubAllGlobals();
});

function List({ onBeforePlay }: { onBeforePlay?: () => void }): React.JSX.Element {
  const [rows, setRows] = useState(NAMES.map(row));
  return (
    <TooltipProvider>
      <SongRows rows={rows} label="songs" onMove={(from, to) => setRows((r) => moveSong(r, from, to))} onRemove={(i) => setRows((r) => r.filter((_, k) => k !== i))} onBeforePlay={onBeforePlay} />
    </TooltipProvider>
  );
}
const show = (ui: React.ReactNode): Promise<void> => act(async () => root.render(ui));
const button = (part: string, name: string): HTMLButtonElement => [...host.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? '').startsWith(part) && b.getAttribute('aria-label')!.endsWith(name))!;
const press = (b: HTMLButtonElement): Promise<void> => act(async () => b.click());
const order = (): string[] => [...host.querySelectorAll('li span.font-medium')].map((s) => s.textContent!);

describe('the songs of a film', () => {
  it('plays the engine’s copy, one song at a time, and pauses the film first', async () => {
    const before = vi.fn(() => expect(sounding).toBeNull());
    await show(<List onBeforePlay={before} />);
    await press(button('Escuchar', 'One'));
    expect(asked.map((a) => a.file)).toEqual(['/music/One.mp3']);
    await act(async () => asked[0]!.ready());
    expect(sounding).toContain('/cache/music/One.mp3');
    expect(before).toHaveBeenCalledOnce();

    await press(button('Escuchar', 'Two'));
    expect(sounding, 'the first one stops as soon as another is asked for').toBeNull();
    await act(async () => asked[1]!.ready());
    expect(sounding).toContain('Two.mp3');
    await press(button('Parar', 'Two'));
    expect(sounding).toBeNull();
    expect(button('Escuchar', 'Two')).toBeTruthy();
  });

  it('a song that gets ready late is not heard when another was asked for', async () => {
    await show(<List />);
    await press(button('Escuchar', 'One'));
    await press(button('Escuchar', 'Two'));
    await act(async () => asked[1]!.ready());
    await act(async () => asked[0]!.ready());
    expect(sounding).toContain('Two.mp3');
    expect(button('Escuchar', 'One')).toBeTruthy();
  });

  it('stops when the song is taken out, when the film plays and when the list goes', async () => {
    await show(<List />);
    await press(button('Escuchar', 'One'));
    await act(async () => asked[0]!.ready());
    await press(button('Quitar', 'One'));
    expect(sounding).toBeNull();
    expect(order()).toEqual(['Two', 'Three']);

    await press(button('Escuchar', 'Two'));
    await act(async () => asked[1]!.ready());
    await act(async () => stopSongPreview());
    expect(sounding).toBeNull();
    expect(button('Escuchar', 'Two')).toBeTruthy();

    await press(button('Escuchar', 'Three'));
    await act(async () => asked[2]!.ready());
    await show(null);
    expect(sounding).toBeNull();
  });

  it('says so when a song cannot be heard', async () => {
    await show(<List />);
    await press(button('Escuchar', 'One'));
    await act(async () => asked[0]!.fail(new Error('boom')));
    // in its own row: the list keeps its room and what is under it stays where it is
    expect(host.querySelector('li:first-child [role=alert]')!.textContent).toContain('No se puede oír esa canción');
    expect(button('Escuchar', 'One')).toBeTruthy();
  });

  it('moves with the arrow keys, keeps the focus on the handle and the song keeps playing', async () => {
    await show(<List />);
    await press(button('Escuchar', 'One'));
    await act(async () => asked[0]!.ready());
    const key = (k: string): Promise<void> => act(async () => void document.activeElement!.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true, cancelable: true })));
    button('Mover', 'One').focus();
    await key('ArrowUp');
    expect(order(), 'the first one has nowhere to go up').toEqual(NAMES);
    await key('ArrowDown');
    await key('ArrowDown');
    expect(order()).toEqual(['Two', 'Three', 'One']);
    expect(document.activeElement).toBe(button('Mover', 'One'));
    expect(sounding).toContain('One.mp3');
    expect(button('Parar', 'One')).toBeTruthy();
    expect(host.querySelector('[role=status]')!.textContent, 'and it says where it is now').toBe('One: 3 de 3');
  });

  it('a song dropped between two rows lands where the line shows', async () => {
    await show(<List />);
    const rows = host.querySelectorAll('li');
    const drag = (target: Element, type: string): Promise<void> =>
      act(async () => {
        const e = new Event(type, { bubbles: true, cancelable: true });
        Object.assign(e, { dataTransfer: { setData: () => undefined, effectAllowed: '' } });
        target.dispatchEvent(e);
      });
    await drag(rows[2]!, 'dragstart');
    await drag(rows[0]!, 'dragover');
    expect(rows[0]!.className).toContain('shadow-');
    const list = host.querySelector('ul')!;
    await drag(list, 'dragover');
    await drag(list, 'drop');
    expect(order()).toEqual(['Three', 'One', 'Two']);
  });

  it('the length of a song is seen however long the name of its artist is', async () => {
    await show(<List />);
    const length = [...host.querySelectorAll('li:first-child span')].find((s) => s.textContent === ' · 1:40')!;
    expect(length.className).toContain('shrink-0');
  });
});

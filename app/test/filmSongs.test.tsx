// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FilmSongs } from '../src/components/audio/FilmSongs';
import { FitToMusic } from '../src/components/FitToMusic';
import { MusicLane } from '../src/components/MusicLane';
import { TooltipProvider } from '../src/components/ui/tooltip';
import type { ServerStep, Session } from '../src/lib/session';
import type { Clip, Film, Project, Song } from '../src/lib/types';
import { fakeBridge } from './fakeBridge';

const song = (name: string, duration: number): Song => ({ file: `/${name}.mp3`, in: 0, duration, title: name });
const photo = (id: string, duration: number): Clip => ({ id, kind: 'photo', source: `/${id}.jpg`, sourceWidth: 3000, sourceHeight: 2000, duration, fit: 'cover' }) as unknown as Clip;
const film = (photos: number[], songs: Song[]): Film => ({ id: 'f1', name: 'Navidad', tracks: { visual: photos.map((d, i) => photo(`c${i}`, d)), audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 0, songs }] }, chapters: [], timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' }, excluded: [] }) as unknown as Film;

let host: HTMLDivElement;
let root: Root;
let steps: { project: Project; step?: ServerStep }[];
const session = (of: Film, saveState = 'saved'): Session => {
  const project = { version: 1, name: 'Navidad', films: [of] } as unknown as Project;
  return { project, saveState, current: () => project, edit: (fn: (p: Project) => Project, step?: ServerStep) => void steps.push({ project: fn(project), step }) } as unknown as Session;
};
const show = (ui: React.ReactNode): Promise<void> => act(async () => root.render(<TooltipProvider>{ui}</TooltipProvider>));
const songsList = (of: Film, saveState?: string): React.JSX.Element => <FilmSongs session={session(of, saveState)} onSongs={onSongs} onAdd={onAdd} onRemove={onRemove} onBeforePlay={() => undefined} />;
const press = (name: string): Promise<void> => act(async () => [...document.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent!.trim()) === name)!.click());
const onSongs = vi.fn();
const onAdd = vi.fn();
const onRemove = vi.fn();

beforeEach(() => {
  steps = [];
  vi.clearAllMocks();
  fakeBridge({ call: async (method: string, params: { files?: string[] }) => (method === 'media.songs' ? { songs: params.files!.map((file) => ({ file, duration: 200 })) } : new Promise(() => undefined)) });
  vi.stubGlobal('ResizeObserver', class { observe(): void {} unobserve(): void {} disconnect(): void {} });
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.unstubAllGlobals();
});

describe('«La música de tu película»', () => {
  it('lists the songs with their total, and passes on what is done with them', async () => {
    const [a, b] = [song('a', 100), song('b', 80)];
    await show(songsList(film([90, 90], [a, b, a])));
    expect(host.querySelectorAll('li')).toHaveLength(3);
    expect(host.textContent).toContain('3 canciones · 4:40');
    await act(async () => host.querySelector<HTMLElement>('li:nth-child(2) [data-handle]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true })));
    expect(onSongs.mock.calls[0]![0]([a, b, a])).toEqual([b, a, a]);
    await press('Quitar b');
    expect(onRemove).toHaveBeenCalledWith(1);
    await press('Añadir las mías');
    expect(onAdd).toHaveBeenCalledOnce();
  });

  it('says so when the film ends before its music', async () => {
    await show(songsList(film([60, 60], [song('a', 100), song('b', 100)])));
    expect(host.textContent).toContain('La película acaba antes que la música: los últimos 1:20 no se oyen.');
    // while the film is being put together again its photos are still those of the other music
    await show(songsList(film([60, 60], [song('a', 100), song('b', 100)]), 'working'));
    expect(host.textContent).not.toContain('no se oyen');
    await show(songsList(film([100, 100], [song('a', 100), song('b', 100)])));
    expect(host.textContent).not.toContain('no se oyen');
  });

  it('with no songs it says so and lets you add yours', async () => {
    await show(songsList(film([60], [])));
    expect(host.textContent).toContain('Todavía no tiene canciones.');
    await press('Añadir las mías');
    expect(onAdd).toHaveBeenCalledOnce();
  });
});

describe('the strip of songs under the preview', () => {
  const clock = { get: () => 0, subscribe: () => () => undefined, set: () => undefined } as never;
  const lane = (of: Film, seconds: number): React.JSX.Element => <MusicLane compact film={of} duration={seconds} clock={clock} onChange={onSongs} onRemove={onRemove} onAdd={onAdd} />;
  const widths = (): string[] => [...host.querySelectorAll<HTMLElement>('[aria-label="Canciones"] > div')].map((d) => d.style.width);

  it('each song is where it sounds in the film, also when the music is longer or shorter', async () => {
    const songs = [song('a', 100), song('b', 100)];
    await show(lane(film([200], songs), 200));
    expect(widths()).toEqual(['50%', '50%']);
    await show(lane(film([125], songs), 125));
    expect(widths()).toEqual(['80%', '80%']);
    await show(lane(film([400], songs), 400));
    expect(widths()).toEqual(['25%', '25%']);
  });

  it('its ✕ takes the song out as the list does, with its notice', async () => {
    await show(lane(film([200], [song('a', 100), song('b', 100)]), 200));
    await press('Quitar b');
    expect(onRemove).toHaveBeenCalledWith(1);
    expect(onSongs).not.toHaveBeenCalled();
  });
});

describe('«Ajustar a la música» with songs that change', () => {
  it('puts the film together on them, as any other change of songs', async () => {
    await show(<FitToMusic session={session(film([50, 50], [song('a', 60), song('b', 40)]))} onAddSongs={() => undefined} />);
    await press('Ajustar a la música');
    await vi.waitFor(() => expect(document.querySelector('[data-testid="fit-music-status"]')!.textContent).toContain('6:40'));
    await act(async () => document.querySelector<HTMLElement>('[data-testid="fit-music-apply"]')!.click());
    expect(steps.at(-1)!.step).toEqual({ kind: 'update', options: { newMusic: true, fitNow: true } });
    expect(steps.at(-1)!.project.films[0]!.tracks.audio[0]!.songs.map((s) => s.duration)).toEqual([200, 200]);
  });

  it('repeats them as they are heard now', async () => {
    await show(<FitToMusic session={session(film(Array.from({ length: 30 }, () => 4), [song('a', 8), song('b', 5)]))} onAddSongs={() => undefined} />);
    await press('Ajustar a la música');
    await act(async () => document.querySelector<HTMLElement>('[data-testid="fit-music-repeat"]')!.click());
    expect(steps.at(-1)!.step).toEqual({ kind: 'update', options: { newMusic: true, fitNow: true } });
    expect(steps.at(-1)!.project.films[0]!.tracks.audio[0]!.songs.slice(0, 4).map((s) => s.duration)).toEqual([8, 5, 8, 5]);
  });
});

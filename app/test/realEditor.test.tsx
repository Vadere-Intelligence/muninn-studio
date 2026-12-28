// @vitest-environment happy-dom
import * as React from 'react';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { toast, Toaster } from 'sonner';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { t } from '../src/lib/i18n';
import { JobsProvider } from '../src/lib/jobs';
import type { Session } from '../src/lib/session';
import { shownWorking } from '../src/lib/working';
import type { Look } from 'muninn-renderer';
import type { Clip, Loaded, Project, Song } from '../src/lib/types';

// The real editor (`Editor.tsx`), mounted: the server and the WebGL player are the only stand-ins. The player remembers where it was sent; like the
// real one, the film's reports its place with ticks and the detail's goes nowhere near the film's time (the editor does not listen to it).
const players = vi.hoisted(() => [] as { plan: { filmId: string; clips: { id: string; look?: object | null }[] }; at: number; disposed: boolean }[]);
vi.mock('@/player/Player', () => ({
  PreviewSurface: class {
    constructor(readonly canvas: unknown) {}
    dispose(): void {}
  },
  Player: class {
    at = 0;
    disposed = false;
    duration: number;
    stats = { fps: 0, dropped: 0, framesDrawn: 0 };
    isPlaying = false;
    constructor(
      _canvas: unknown,
      readonly plan: { filmId: string; duration: number; clips: { id: string }[] },
      _audio: unknown,
      private readonly on: { onTick: (t: number, playing: boolean) => void },
    ) {
      this.duration = plan.duration;
      players.push(this);
    }
    get currentTime(): number {
      return this.at;
    }
    seek(t: number): void {
      this.at = t;
      this.on.onTick(t, false);
    }
    dispose(): void {
      this.disposed = true;
    }
    pause(): void {}
    play(): void {}
    toggle(): void {}
    setMuted(): void {}
    setAudio(): void {}
    setDevelopView(): void {}
    setCameraHold(): void {}
    setLookOverrides(): void {}
    setPhotoView(): void {}
    setPhotoDetails(): void {}
    preparePhotoView(): void {}
    photoPartBusy = false;
    setLooksEnabled(): void {}
    refreshTexts(): void {}
    refreshOverlays(): void {}
    debugState(): null {
      return null;
    }
  },
}));
// The side panel is not what is tested here, and asks the server for dozens of things: the test edits the film through the session it is given.
const panel = vi.hoisted(() => ({ session: null as unknown }));
vi.mock('@/components/Inspector', () => ({
  Inspector: ({ session }: { session: unknown }) => {
    panel.session = session;
    return null;
  },
}));

const card = vi.hoisted(() => ({ software: false }));
vi.mock('@/lib/lookPreview', async (original) => ({ ...(await original<object>()), drawnBySoftware: () => card.software }));

import { Editor } from '../src/screens/Editor';
import { fakeBridge } from './fakeBridge';

const whole = { x: 0, y: 0, w: 1, h: 1 };
const photo = (id: string): Clip => ({
  id,
  kind: 'photo',
  source: `/p/${id}.jpg`,
  sourceWidth: 4000,
  sourceHeight: 2250,
  duration: 4,
  fit: 'cover',
  kenBurns: { from: whole, to: { x: 0.1, y: 0.1, w: 0.8, h: 0.8 }, easing: 'ease-in-out' },
  transition: null,
});

const project = (): Project => ({
  version: 1,
  name: 'Viaje',
  seed: 1,
  style: 'soft',
  output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } },
  films: [
    {
      id: 'f',
      name: 'Viaje',
      tracks: { visual: [photo('a'), photo('b')], audio: [] },
      chapters: [],
      timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
      excluded: [],
    },
  ],
});

/** Photo A from 0 to 4 s and photo B from 4 to 8 s. */
const filmPlan = (filmId = 'film') => ({
  version: 1,
  filmId,
  width: 960,
  height: 540,
  fps: { num: 25, den: 1 },
  totalFrames: 200,
  duration: 8,
  fadeInFrames: 0,
  fadeOutFrames: 0,
  clips: ['a', 'b'].map((id, i) => ({ id, kind: 'photo' as const, asset: `/p/${id}.jpg`, assetWidth: 960, assetHeight: 540, startFrame: i * 100, frames: 100, fit: 'cover' as const })),
  transitions: [],
  titles: [],
});

/** The film's preview as the server makes it: the look goes in the plan, and a restored photo is another file. */
const drawn = (p: Project) => {
  const plan = filmPlan();
  const clips = p.films[0]!.tracks.visual;
  return { ...plan, clips: plan.clips.map((c, i) => ({ ...c, look: clips[i]!.look ?? null, asset: clips[i]!.look?.restore ? `/p/${c.id}-restored.jpg` : c.asset })) };
};

/** What the server answers instead of the usual, by method. */
let answers: Record<string, (params: Record<string, unknown>) => unknown> = {};
const asked: { method: string; params: Record<string, unknown> }[] = [];
let picked: string | null = null;

const loaded = (more: Partial<Loaded> = {}): Loaded => ({ project: project(), preview: { plan: filmPlan(), audio: null, thumbnails: {} }, path: '/films/Viaje.muninn', request: null, ...more });

let root: Root;
let host: HTMLDivElement;

beforeEach(() => {
  players.length = 0;
  answers = {};
  asked.length = 0;
  picked = null;
  card.software = false;
  panel.session = null;
  // the window has a size, so the preview has one too
  vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(1280);
  vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(720);
  const call = async (method: string, params: { project?: Project; clipId?: string }): Promise<unknown> => {
    asked.push({ method, params });
    if (answers[method]) {
      return answers[method](params);
    }
    switch (method) {
      case 'preview.detail':
        return { plan: { ...filmPlan(`detail ${params.clipId}`), totalFrames: 100, duration: 4 } };
      case 'project.update':
      case 'project.retime':
        return { project: params.project };
      case 'preview.prepare':
        return { plan: drawn(params.project!), audio: null, thumbnails: {} };
      case 'pano.detect':
        return { available: false, groups: [] };
      case 'map.suggest':
        return { suggestion: null, spreadKm: 0 };
      case 'media.songs':
        return { songs: [] };
      default:
        return {};
    }
  };
  fakeBridge({ call, pickFolder: async () => picked });
  host = document.body.appendChild(document.createElement('div'));
  root = createRoot(host);
});

afterEach(async () => {
  await act(async () => root.unmount());
  host.remove();
  document.body.innerHTML = '';
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

async function open(film: Loaded): Promise<void> {
  await act(async () => {
    root.render(
      <TooltipProvider>
        <JobsProvider>
          <Editor loaded={film} theme="dark" toggleTheme={() => undefined} onHome={() => undefined} onVary={() => undefined} canVary={false} onSaved={() => undefined} openExport={false} onExportOpenChange={() => undefined} onAddSection={() => undefined} />
        </JobsProvider>
      </TooltipProvider>,
    );
  });
}

const byTestId = (id: string): HTMLElement | null => document.querySelector<HTMLElement>(`[data-testid="${id}"]`);
const onScreen = () => players.filter((p) => !p.disposed).at(-1)!;

async function press(el: Element | null): Promise<void> {
  expect(el).not.toBeNull();
  await act(async () => (el as HTMLElement).click());
}

/** Waits for something that comes after a timer (250 ms before the detail is asked for); what it changes is drawn between one look and the next. */
const until = (check: () => void): Promise<void> =>
  vi.waitFor(
    async () => {
      await act(async () => void (await new Promise((resolve) => setTimeout(resolve, 20))));
      check();
    },
    { timeout: 5000, interval: 20 },
  );

describe('the real editor: «Foto siguiente / anterior» moves the film’s playhead (R3-1, R4-3)', () => {
  it('with the detail of the photo before on screen, the film’s preview and the camera points go to the new photo, also after a retouch', async () => {
    await open(loaded());
    const preview = document.querySelector(`canvas[aria-label="${t('editor.preview.label')}"]`)!;
    await act(async () => {
      preview.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
    });
    expect(byTestId('photo-editor')).not.toBeNull();
    await until(() => expect(onScreen().plan.filmId).toBe('detail a'));

    // «Foto siguiente»: until its detail comes, the film's preview shows, and it is on the new photo
    await press(byTestId('photo-editor-next'));
    const film = players.filter((p) => p.plan.filmId === 'film').at(-1)!;
    expect(film.at).toBeGreaterThanOrEqual(4);
    expect(byTestId('camera-layer')).not.toBeNull();
    await until(() => expect(onScreen().plan.filmId).toBe('detail b'));
    expect(byTestId('camera-layer')).not.toBeNull();

    const retouch = (look: Look): Promise<void> =>
      act(async () => {
        (panel.session as Session).edit((p) => ({ ...p, films: p.films.map((f) => ({ ...f, tracks: { ...f.tracks, visual: f.tracks.visual.map((c) => (c.id === 'b' ? { ...c, look } : c)) } })) }));
      });
    // a retouch of the look: the big picture stays on screen with the new look, and then its new detail comes
    let before = players.length;
    await retouch({ exposure: 0.3 });
    await until(() => expect(players.slice(before).map((p) => p.plan.filmId)).toEqual(['detail b', 'detail b']));
    expect(players[before]!.plan.clips.find((c) => c.id === 'b')?.look).toEqual({ exposure: 0.3 });
    expect(byTestId('camera-layer')).not.toBeNull();

    // a retouch that makes another picture: the film's preview (with the change) shows until the new detail comes, on this photo too
    before = players.length;
    await retouch({ exposure: 0.3, restore: 'old' });
    await until(() => expect(players.slice(before).map((p) => p.plan.filmId)).toEqual(['film', 'detail b']));
    expect(players[before]!.at).toBeGreaterThanOrEqual(4);
    expect(byTestId('camera-layer')).not.toBeNull();

    // «Foto anterior», with the detail of B on screen
    await press(byTestId('photo-editor-prev'));
    expect(players.filter((p) => p.plan.filmId === 'film').at(-1)!.at).toBeLessThan(4);
    expect(byTestId('camera-layer')).not.toBeNull();
    await until(() => expect(onScreen().plan.filmId).toBe('detail a'));

    // closing leaves the film on the photo that was open
    await press(byTestId('photo-editor-next'));
    await until(() => expect(onScreen().plan.filmId).toBe('detail b'));
    await press(byTestId('photo-editor-close'));
    expect(onScreen().plan.filmId).toBe('film');
    expect(onScreen().at).toBeGreaterThanOrEqual(4);
  }, 20_000);
});

describe('the real editor: what opening a `.muninn` with photos inside says (R3-5, R4-3)', () => {
  const notice = 'Esta película llevaba las fotos dentro.';

  it('a dialog that waits for «Entendido», and a line in «Fichero del proyecto» that stays', async () => {
    await open(loaded({ notice, package: { keptInside: 0, includedMedia: true, mediaFolders: [] } }));
    expect(byTestId('package-notice')?.textContent).toContain(notice);
    await press([...byTestId('package-notice')!.querySelectorAll('button')].find((b) => b.textContent === t('editor.toast.understood')) ?? null);
    await until(() => expect(byTestId('package-notice')).toBeNull());

    await press(document.querySelector(`button[aria-label="${t('editor.projectFile.button')}"]`));
    expect(byTestId('project-file-status')).not.toBeNull();
  }, 20_000);

  it('no dialog for a film that had nothing inside', async () => {
    await open(loaded({ notice, package: { keptInside: 0, includedMedia: false, mediaFolders: [] } }));
    expect(byTestId('package-notice')).toBeNull();
  });
});

describe('the real editor: a film that opens without some of its files (#46)', () => {
  const missing = ['/p/a.jpg', '/p/b.jpg'];
  const dialog = () => byTestId('missing-dialog');
  const button = (name: string) => [...dialog()!.querySelectorAll('button')].find((b) => b.textContent?.trim() === name) ?? null;
  const toastText = () => toast.getHistory().map((x) => String((x as { title?: unknown }).title ?? ''));
  const search = () => press(button(t('misc.missingDialog.search')));
  const sources = () => (panel.session as Session).current().films[0]!.tracks.visual.map((c) => c.source);
  /** The server finds these and leaves the rest. */
  const finds = (found: Record<string, string>, doubts = {}): void => {
    answers['project.relink'] = (params) => {
      const now = (params.project as Project).films[0]!.tracks.visual.map((c) => found[c.source] ?? c.source);
      return { project: params.project, found, relinked: Object.keys(found).length, missing: now.filter((s) => missing.includes(s)), mediaTotal: 3, doubts };
    };
    answers['preview.prepare'] = (params) => {
      const p = params.project as Project;
      return { plan: drawn(p), audio: null, thumbnails: {}, missing: p.films[0]!.tracks.visual.map((c) => c.source).filter((s) => missing.includes(s)) };
    };
  };

  it('says how many, which ones and where they were, and goes on without them leaving the bar', async () => {
    await open(loaded({ missing, mediaTotal: 3, lastPlaces: { '/p/b.jpg': '/disk/trip/b.jpg' } }));
    expect(dialog()?.getAttribute('role')).toBe('alertdialog');
    expect(dialog()?.textContent).toContain(t('misc.missingDialog.title', { count: 2, total: 3 }));
    expect(dialog()?.textContent).toContain(t('misc.missingDialog.wasIn', { folder: '/p' }));
    expect(dialog()?.textContent).toContain(t('misc.missingDialog.wasIn', { folder: '/disk/trip' }));
    await press(button(t('misc.missingDialog.goOn')));
    expect(dialog()).toBeNull();
    expect(byTestId('missing-banner')).not.toBeNull();
  }, 20_000);

  it('has its own words when none is there', async () => {
    await open(loaded({ missing, mediaTotal: 2 }));
    expect(dialog()?.textContent).toContain(t('misc.missingDialog.titleAll'));
    expect(dialog()?.textContent).toContain(t('misc.missingDialog.bodyAll'));
  });

  it('waits for the dialog about the file of the film: never two at a time', async () => {
    await open(loaded({ missing, mediaTotal: 3, notice: 'Llevaba las fotos dentro.', package: { keptInside: 2, includedMedia: true, mediaFolders: [] } }));
    expect(document.querySelectorAll('[role="alertdialog"], [role="dialog"]')).toHaveLength(1);
    expect(dialog()).toBeNull();
    await press([...byTestId('package-notice')!.querySelectorAll('button')].find((b) => b.textContent === t('editor.toast.understood')) ?? null);
    expect(dialog()).not.toBeNull();
    expect(document.querySelectorAll('[role="alertdialog"], [role="dialog"]')).toHaveLength(1);
  });

  it('a notice that goes away by itself waits until the dialog is closed', async () => {
    await open(loaded({ missing, mediaTotal: 3, recoveredFrom: '/films/backup.bak', notice: 'Recuperada' }));
    expect(toastText()).not.toContain('Recuperada');
    await press(button(t('misc.missingDialog.goOn')));
    expect(toastText()).toContain('Recuperada');
  });

  it('a cancelled folder changes nothing', async () => {
    await open(loaded({ missing, mediaTotal: 3 }));
    await search();
    expect(asked.some((a) => a.method === 'project.relink')).toBe(false);
    expect(dialog()?.textContent).toContain(t('misc.missingDialog.title', { count: 2, total: 3 }));
    expect(asked.some((a) => a.method === 'project.save')).toBe(false);
  });

  it('tells what was found and what is still missing, looks for the rest, and undo does not lose them again', async () => {
    await open(loaded({ missing, mediaTotal: 3 }));
    picked = '/new';
    finds({ '/p/a.jpg': '/new/a.jpg' }, { '/p/b.jpg': 'different' });
    await search();
    await until(() => expect(byTestId('missing-result')?.textContent).toBe(t('misc.missingDialog.found', { count: 1 })));
    expect(asked.find((a) => a.method === 'project.relink')?.params).toMatchObject({ folder: '/new', path: '/films/Viaje.muninn' });
    expect(dialog()?.textContent).toContain(t('misc.missingDialog.title', { count: 1, total: 3 }));
    expect(dialog()?.textContent).toContain(t('misc.missingDialog.different'));

    finds({ '/p/b.jpg': '/other/b.jpg' });
    await search();
    await until(() => expect(dialog()).toBeNull());
    expect(byTestId('missing-banner')).toBeNull();
    await until(() => {
      const saved = asked.filter((a) => a.method === 'project.save').at(-1)?.params.project as Project | undefined;
      expect(saved?.films[0]!.tracks.visual.map((c) => c.source)).toEqual(['/new/a.jpg', '/other/b.jpg']);
    });
  }, 20_000);

  it('the steps from before the search point at the files in their new place too', async () => {
    const before = { ...project(), name: 'Antes' };
    await open(loaded({ missing, mediaTotal: 3, history: { version: 1, past: [before], future: [] } }));
    picked = '/new';
    finds({ '/p/a.jpg': '/new/a.jpg', '/p/b.jpg': '/new/b.jpg' });
    await search();
    await until(() => expect(dialog()).toBeNull());
    await act(async () => {
      document.querySelector(`canvas[aria-label="${t('editor.preview.label')}"]`)!.dispatchEvent(new MouseEvent('dblclick', { bubbles: true }));
    });
    await until(() => expect(panel.session).not.toBeNull());
    await act(async () => (panel.session as Session).undo());
    expect((panel.session as Session).current().name).toBe('Antes');
    expect(sources()).toEqual(['/new/a.jpg', '/new/b.jpg']);
  }, 20_000);
});

describe('the real editor: files of the folder that could not be used', () => {
  it('are told when the premiere is over, not over the film', async () => {
    const said = () => toast.getHistory().map((x) => String((x as { title?: unknown }).title ?? ''));
    const request = { mediaFolder: '/p', songs: [] } as unknown as Loaded['request'];
    await open(loaded({ path: null, request, skipped: [{ file: '/p/texto.jpg', message: 'No es una foto' }, { file: '/p/basura.mp4', message: 'No se puede leer' }] }));
    const notice = t('misc.app.skipped', { count: 2 });
    expect(said()).not.toContain(notice);
    await press([...document.querySelectorAll('button')].find((b) => b.textContent === t('editor.fullOverlay.skip')) ?? null);
    await until(() => expect(said()).toContain(notice));
  });
});

describe('the real editor: a photo bigger than the biggest frame, zoomed in', () => {
  const hundred = async (software: boolean, photoParts: boolean): Promise<string> => {
    card.software = software;
    (window.muninn as { photoParts: boolean }).photoParts = photoParts;
    const big = project();
    Object.assign(big.films[0]!.tracks.visual[0]!, { sourceWidth: 16000, sourceHeight: 9000 });
    await open(loaded({ project: big }));
    await act(async () => void document.querySelector('canvas[aria-label]')!.dispatchEvent(new MouseEvent('dblclick', { bubbles: true })));
    return byTestId('zoom-100')!.textContent!.trim();
  };

  it('is drawn by parts, up to its last pixel, where there is a graphics card', async () => {
    expect(await hundred(false, false)).toBe('100 %');
  });

  it('is made whole and up to 5K where the processor draws: compiling what draws the parts stops the window for twenty seconds', async () => {
    expect(await hundred(true, false)).toMatch(/32 %$/);
  });

  it('unless the tests ask for the parts', async () => {
    expect(await hundred(true, true)).toBe('100 %');
  });
});

describe('the real editor: its songs', () => {
  const song = (name: string, duration = 20): Song => ({ file: `/m/${name}.mp3`, in: 0, duration, title: name });
  /** What the engine leaves in the film: at a fixed photo time, only what the pictures reach. */
  let fits = 99;
  /** The repeats it adds to fill that time. */
  let filler: Song[] = [];
  let broken = false;
  let holding = false;
  let release: (() => void)[] = [];
  const made = (p: Project, fitNow: unknown): Project => ({ ...p, films: p.films.map((f) => ({ ...f, tracks: { ...f.tracks, audio: f.tracks.audio.map((a) => ({ ...a, songs: (fitNow ? a.songs : [...a.songs.slice(0, fits), ...filler]).map((s) => ({ ...s, duration: s.duration || 20 })) })) } })) });
  const updates = () => asked.filter((a) => a.method === 'project.update');
  const list = (p: Project): string[] => p.films[0]!.tracks.audio[0]!.songs.map((s) => s.title!);
  const rows = (): string[] => [...document.querySelectorAll('[data-testid="film-songs"] li span.font-medium')].map((e) => e.textContent!);
  const named = (name: string, within: ParentNode = document): HTMLElement | null => [...within.querySelectorAll<HTMLElement>('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent!.trim()) === name) ?? null;
  const notice = (): HTMLElement | null => byTestId('songs-left-out');
  const key = (el: Element | Window, k: string): Promise<void> => act(async () => void el.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true, cancelable: true })));
  let added: string[] = [];
  let toasts: Root | null = null;

  const remembered = new Map<string, string>();
  beforeEach(() => remembered.clear());

  async function withSongs(songs: Song[]): Promise<void> {
    // what the editor remembers from one film to the next (Node's own `localStorage` depends on its version, and may not be there)
    vi.stubGlobal('localStorage', { getItem: (k: string) => remembered.get(k) ?? null, setItem: (k: string, v: string) => void remembered.set(k, v), removeItem: (k: string) => void remembered.delete(k) });
    fits = 99;
    filler = [];
    broken = holding = false;
    release = [];
    vi.stubGlobal('ResizeObserver', class { observe(): void {} unobserve(): void {} disconnect(): void {} });
    answers = {
      'project.update': (p) => {
        if (broken) {
          throw new Error('damaged file');
        }
        const reply = { project: made(p.project as Project, p.fitNow) };
        return holding ? new Promise((resolve) => release.push(() => resolve(reply))) : reply;
      },
      'preview.prepare': () => ({ plan: filmPlan(), audio: null, thumbnails: {} }),
      // the voices and Muninn's library are not what is tested here
      'audio.tools': () => new Promise(() => undefined),
      'library.list': () => new Promise(() => undefined),
      'media.waveform': () => ({ peaks: [], duration: 20 }),
      'media.songs': (p) => ({ songs: (p.files as string[]).map((file) => ({ file, title: file.replace(/^.*\/|\..*$/g, ''), duration: 20 })) }),
    };
    (window.muninn as unknown as { pickSongs: () => Promise<string[]> }).pickSongs = async () => added.map((n) => `/m/${n}.mp3`);
    const p = project();
    p.films[0]!.tracks.audio = [{ id: 'music', kind: 'music', volume: 1, songs }] as unknown as Project['films'][number]['tracks']['audio'];
    await open(loaded({ project: p }));
    toast.dismiss();
    toasts = createRoot(document.body.appendChild(document.createElement('div')));
    await act(async () => toasts!.render(<Toaster />));
  }
  afterEach(async () => {
    await act(async () => toasts?.unmount());
  });
  const openSongs = async (): Promise<void> => {
    await press([...document.querySelectorAll('button')].find((b) => /^\d+ canci/.test(b.textContent!.trim())) ?? null);
    await until(() => expect(rows().length).toBeGreaterThan(0));
  };
  const add = async (...names: string[]): Promise<void> => {
    added = names;
    await press(named(t('audio.sounds.addMine')));
    await until(() => expect(updates().length).toBeGreaterThan(0));
  };
  const lots = Array.from({ length: 27 }, (_, i) => `extra ${i + 1}`);

  it('says how many did not fit, the first ones, and the rest when asked; and it can be closed', async () => {
    await withSongs([song('uno'), song('dos')]);
    await openSongs();
    fits = 2;
    await add(...lots);
    await until(() => expect(notice()).not.toBeNull());
    expect(notice()!.textContent).toContain('27 canciones no han entrado');
    expect(notice()!.textContent).toContain('extra 1 · extra 2 · extra 3…');
    expect(notice()!.textContent).not.toContain('extra 4');
    await press(named('Ver las 27', notice()!));
    await until(() => expect(notice()!.querySelectorAll('li')).toHaveLength(27));
    await press(named(t('common.close'), notice()!));
    await until(() => expect(notice()).toBeNull());
  });

  it('that notice goes away with the film it speaks of', async () => {
    await withSongs([song('uno'), song('dos')]);
    await openSongs();
    fits = 2;
    await add(...lots);
    await until(() => expect(notice()).not.toBeNull());
    await press(named('Ver las 27', notice()!));
    await act(async () => root.render(null));
    await until(() => expect(notice()).toBeNull());
  });

  it('«Alargar la película» brings back what was left out after the songs, and not the repeats that filled the film', async () => {
    await withSongs([song('uno'), song('dos')]);
    await openSongs();
    fits = 2;
    await add('cuatro', 'cinco');
    await until(() => expect(notice()).not.toBeNull());
    // a photo less, or one more: the engine fills the fixed time again
    filler = [{ ...song('uno', 7), repeat: true }];
    const before = updates().length;
    await press(document.querySelectorAll('[aria-label^="Escena "][aria-pressed]')[1]!);
    await key(window, 'Delete');
    await until(() => expect(updates().length).toBeGreaterThan(before));
    await openSongs();
    await until(() => expect(rows()).toEqual(['uno', 'dos', 'uno']));
    await press(named(t('editor.toast.lengthen'), notice()!));
    await until(() => expect(rows()).toEqual(['uno', 'dos', 'cuatro', 'cinco']));
    expect(updates().at(-1)!.params).toMatchObject({ newMusic: true, fitNow: true });
    expect(list(updates().at(-1)!.params.project as Project)).toEqual(['uno', 'dos', 'cuatro', 'cinco']);
  });

  it('the notice goes with an undo, also when the songs are the same before and after', async () => {
    await withSongs([song('uno'), song('dos')]);
    await openSongs();
    fits = 2;
    await add('tres');
    await until(() => expect(notice()).not.toBeNull());
    expect(rows()).toEqual(['uno', 'dos']);
    await key(window, 'z');
    expect(notice()).not.toBeNull();
    await act(async () => void window.dispatchEvent(new KeyboardEvent('keydown', { key: 'z', ctrlKey: true, bubbles: true, cancelable: true })));
    await until(() => expect(notice()).toBeNull());
  });

  it('and with any other change of songs; the notice of the new one is the only one', async () => {
    await withSongs([song('uno'), song('dos')]);
    await openSongs();
    fits = 2;
    await add('tres');
    await until(() => expect(notice()!.textContent).toContain('tres'));
    await add('cuatro');
    await until(() => expect(notice()?.textContent).toContain('cuatro'));
    await until(() => expect(document.querySelectorAll('[data-testid="songs-left-out"]')).toHaveLength(1));
    expect(notice()!.textContent).toContain('cuatro');
    await key(document.querySelector('[data-testid="film-songs"] [data-handle]')!, 'ArrowDown');
    await until(() => expect(rows()).toEqual(['dos', 'uno']));
    await until(() => expect(notice()).toBeNull());
  });

  it('one still being read when the change is undone never comes', async () => {
    await withSongs([song('uno'), song('dos')]);
    await openSongs();
    fits = 2;
    let read: (() => void) | null = null;
    const songsOf = answers['media.songs']!;
    await add('tres');
    await until(() => expect(notice()).not.toBeNull());
    answers['media.songs'] = (p) => ((p.files as string[]).join() === '/m/cuatro.mp3' && updates().length > 1 ? new Promise((resolve) => (read = () => resolve(songsOf(p)))) : songsOf(p));
    await add('cuatro');
    await until(() => expect(read).not.toBeNull());
    await act(async () => void window.dispatchEvent(new KeyboardEvent('keydown', { key: 'z', ctrlKey: true, bubbles: true, cancelable: true })));
    await until(() => expect(notice()).toBeNull());
    await act(async () => read!());
    await act(async () => void (await new Promise((r) => setTimeout(r, 300))));
    expect(notice()).toBeNull();
  });

  it('a repeat is shown on the timeline, but it is not one of the songs there', async () => {
    await withSongs([song('uno', 2), song('dos', 2), { ...song('uno', 2), repeat: true }]);
    expect(named('2 canciones')).not.toBeNull();
    expect(named(t('editor.musicLane.change'))).toBeNull();
    await press([...document.querySelectorAll('[role=tab]')].find((b) => b.textContent === 'Línea de tiempo') ?? null);
    await until(() => expect(document.querySelectorAll('[data-song]')).toHaveLength(2));
    expect(document.querySelector('[data-song-repeat]')!.textContent).toBe('Se repite: uno');
    // Alt+arrow does not take the last song past the repeat
    await key(document.querySelectorAll('[data-song]')[1]!, 'Enter');
    await until(() => expect(document.querySelector('[data-song="1"][aria-pressed=true]')).not.toBeNull());
    await act(async () => void window.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', altKey: true, bubbles: true, cancelable: true })));
    expect(document.querySelector('[data-song="1"][aria-pressed=true]')).not.toBeNull();
    expect(updates()).toHaveLength(0);
    // the only song left stays, though it is heard twice
    await key(window, 'Delete');
    await until(() => expect(updates()).toHaveLength(1));
    expect(list(updates()[0]!.params.project as Project)).toEqual(['uno']);
  });

  it('with one song and its repeats, the song cannot be taken out', async () => {
    await withSongs([song('uno'), { ...song('uno'), repeat: true }]);
    await openSongs();
    await press(named('Quitar uno'));
    expect(updates()).toHaveLength(0);
    await until(() => expect(document.body.textContent).toContain(t('editor.toast.needSong')));
  });

  /** The engine's answer once the songs have been changed: photo B lasts longer, and so do the voices than the film when there are any. */
  const arranged = (p: Project, scale: number): Project => ({
    ...p,
    films: p.films.map((f) => ({
      ...f,
      timedTo: { songs: [], arranged: true },
      tracks: { visual: f.tracks.visual.map((c) => (c.id === 'b' ? { ...c, duration: 4 * scale } : c)), audio: f.tracks.audio.map((a) => ({ ...a, songs: a.songs.slice(0, fits).map((s) => ({ ...s, duration: s.duration || 20 })) })) },
    })),
  });
  const times = (text: string): number => document.body.textContent!.split(text).length - 1;

  it('says once that the photos last something else, and how to keep the length of one', async () => {
    await withSongs([song('uno'), song('dos')]);
    let scale = 2;
    answers['project.update'] = (p) => ({ project: arranged(p.project as Project, scale) });
    await openSongs();
    await key(document.querySelector('[data-testid="film-songs"] [data-handle]')!, 'ArrowDown');
    await until(() => expect(document.body.textContent).toContain(t('editor.toast.newLengths')));
    expect(document.body.textContent).toContain(t('editor.toast.newLengthsHint'));
    scale = 3;
    await key(document.querySelector('[data-testid="film-songs"] [data-handle]')!, 'ArrowDown');
    await until(() => expect(updates()).toHaveLength(2));
    // (it speaks of the change before, so it goes, and does not come again)
    await until(() => expect(times(t('editor.toast.newLengths'))).toBe(0));
    await act(async () => void (await new Promise((r) => setTimeout(r, 100))));
    expect(times(t('editor.toast.newLengths'))).toBe(0);
  });

  it('not next to the notice of the songs that did not fit, nor with an edit while that one is there: once it is closed', async () => {
    await withSongs([song('uno'), song('dos')]);
    answers['project.update'] = (p) => ({ project: arranged(p.project as Project, 2) });
    await openSongs();
    fits = 2;
    await add('tres');
    await until(() => expect(notice()).not.toBeNull());
    const edit = async (): Promise<void> => {
      const before = updates().length;
      await press(document.querySelectorAll('[aria-label^="Escena "][aria-pressed]')[0]!);
      await act(async () => void window.dispatchEvent(new KeyboardEvent('keydown', { key: 'd', ctrlKey: true, bubbles: true })));
      await until(() => expect(updates().length).toBeGreaterThan(before));
      await act(async () => void (await new Promise((r) => setTimeout(r, 150))));
    };
    expect(times(t('editor.toast.newLengths'))).toBe(0);
    await edit();
    expect(notice()).not.toBeNull();
    expect(times(t('editor.toast.newLengths'))).toBe(0);

    await press([...notice()!.querySelectorAll('button')].at(-1)!);
    await until(() => expect(notice()).toBeNull());
    await edit();
    await until(() => expect(times(t('editor.toast.newLengths'))).toBe(1));
  });

  /** The most notices that are on the screen at once from now on, also while one goes and another comes. */
  const crowd = (): { most: number; stop: () => void } => {
    const seen = { most: 0, stop: (): void => watcher.disconnect() };
    const count = (): void => void (seen.most = Math.max(seen.most, document.querySelectorAll('[data-sonner-toast]').length));
    const watcher = new MutationObserver(count);
    watcher.observe(document.body, { childList: true, subtree: true });
    return seen;
  };
  const down = (): Promise<void> => key(document.querySelector('[data-testid="film-songs"] [data-handle]')!, 'ArrowDown');

  it('one goes before the next one comes', async () => {
    await withSongs([song('uno'), song('dos')]);
    answers['project.update'] = (p) => ({ project: arranged(p.project as Project, 2) });
    await openSongs();
    await until(() => expect(document.querySelectorAll('[data-sonner-toast]')).toHaveLength(0));
    const seen = crowd();
    await down();
    await until(() => expect(times(t('editor.toast.newLengths'))).toBe(1));
    fits = 2;
    await add('tres');
    await until(() => expect(notice()).not.toBeNull());
    expect(times(t('editor.toast.newLengths'))).toBe(0);
    // the same songs left out of another change: the notice of the one before goes first
    await add('cuatro');
    await until(() => expect(notice()?.textContent).toContain('cuatro'));
    seen.stop();
    expect(seen.most).toBe(1);
  });

  it('nothing is said of the photos when they have a fixed time, nor after «Alargar la película»', async () => {
    await withSongs([song('uno'), song('dos')]);
    const timed = (q: Project, timing: object): Project => ({ ...q, films: q.films.map((f) => ({ ...f, timing: { ...f.timing, ...timing } })) });
    answers['project.update'] = (q) => ({ project: timed(arranged(q.project as Project, 2), q.fitNow ? { fitStamp: 'x' } : {}) });
    await openSongs();
    fits = 2;
    await add('tres');
    await until(() => expect(notice()).not.toBeNull());
    fits = 99;
    await press(named(t('editor.toast.lengthen'), notice()!));
    await until(() => expect(rows()).toEqual(['uno', 'dos', 'tres']));
    await act(async () => void (await new Promise((r) => setTimeout(r, 500))));
    expect(times(t('editor.toast.newLengths'))).toBe(0);
  });

  it('«Empujar lo que viene después» says why it does nothing once the songs have changed', async () => {
    remembered.set('muninn.ripple', 'off');
    await withSongs([song('uno'), song('dos')]);
    const tab = (name: string): Promise<void> => press([...document.querySelectorAll('button')].find((b) => b.textContent!.trim() === name) ?? null);
    const push = (): HTMLElement => [...document.querySelectorAll('button')].find((b) => b.textContent!.trim() === t('timeline.ripple'))!;
    await tab(t('editor.mode.timeline'));
    await until(() => expect(push()).toBeTruthy());
    // the choice of the last time, and the new one kept for the next
    expect(push().getAttribute('aria-pressed')).toBe('false');
    await press(push());
    expect(push().getAttribute('aria-pressed')).toBe('true');
    expect(remembered.get('muninn.ripple')).toBe('on');
    expect(push().getAttribute('aria-disabled')).toBeNull();

    answers['project.update'] = (p) => ({ project: arranged(p.project as Project, 1) });
    await tab(t('editor.mode.board'));
    await openSongs();
    await down();
    await tab(t('editor.mode.timeline'));
    await until(() => expect(push()?.getAttribute('aria-disabled')).toBe('true'));
    await press(push());
    expect(push().getAttribute('aria-pressed')).toBe('false');
    expect(remembered.get('muninn.ripple')).toBe('on');
  });

  it('says that the voices do not fit one after another', async () => {
    await withSongs([song('uno'), song('dos')]);
    const voice = (id: string, start: number) => ({ id, file: `/m/${id}.wav`, start, duration: 6, hook: { to: 'b', at: 0, of: 4, start } });
    answers['project.update'] = (p) => {
      const next = arranged(p.project as Project, 2);
      next.films[0]!.tracks.audio.push({ id: 'voice', kind: 'voice', volume: 1, songs: [], clips: [voice('v1', 1), voice('v2', 2)] });
      return { project: next };
    };
    await openSongs();
    await key(document.querySelector('[data-testid="film-songs"] [data-handle]')!, 'ArrowDown');
    await until(() => expect(document.body.textContent).toContain(t('editor.toast.voicesAtOnce')));
    expect(times(t('editor.toast.newLengths'))).toBe(0);
  });

  it('a song that cannot be used is not told as one that did not fit, not even after the next edit', async () => {
    await withSongs([song('uno'), song('dos')]);
    await openSongs();
    broken = true;
    await add('rota');
    await until(() => expect(rows()).toEqual(['uno', 'dos']));
    broken = false;
    const before = updates().length;
    const strip = document.querySelectorAll('[aria-label^="Escena "][aria-pressed]');
    await press(strip[1]!);
    await key(window, 'Delete');
    await until(() => expect(updates().length).toBeGreaterThan(before));
    await act(async () => void (await new Promise((r) => setTimeout(r, 100))));
    expect(notice()).toBeNull();
  });

  it('nor are the ones of a change that was cancelled', async () => {
    await withSongs([song('uno'), song('dos')]);
    await openSongs();
    holding = true;
    await add('tres');
    expect(rows()).toEqual(['uno', 'dos', 'tres']);
    await until(() => expect(shownWorking()?.onCancel).toBeTruthy());
    await act(async () => shownWorking()!.onCancel!());
    await until(() => expect(rows()).toEqual(['uno', 'dos']));
    await act(async () => void (await new Promise((r) => setTimeout(r, 100))));
    expect(notice()).toBeNull();
  }, 15_000);

  it('Supr takes out the song that was selected, wherever it has gone since', async () => {
    await withSongs([song('uno', 2), song('dos', 2), song('tres', 2)]);
    await press([...document.querySelectorAll('[role=tab]')].find((b) => b.textContent === 'Línea de tiempo') ?? null);
    await until(() => expect(document.querySelectorAll('[data-song]')).toHaveLength(3));
    await key(document.querySelector('[data-song]')!, 'Enter');
    await until(() => expect(document.querySelector('[data-song][aria-pressed=true]')).not.toBeNull());
    await press([...document.querySelectorAll('[role=tab], [role=radio]')].find((b) => b.textContent === 'Música') ?? null);
    await until(() => expect(rows()).toEqual(['uno', 'dos', 'tres']));
    await key(document.querySelector('[data-testid="film-songs"] [data-handle]')!, 'ArrowDown');
    await until(() => expect(rows()).toEqual(['dos', 'uno', 'tres']));
    await key(window, 'Delete');
    await until(() => expect(rows()).toEqual(['dos', 'tres']));
  });

  it('the ✕ of the strip under the preview says so, with its undo', async () => {
    await withSongs([song('uno'), song('dos')]);
    await until(() => expect(named('Quitar dos')).not.toBeNull());
    holding = true;
    await press(named('Quitar dos'));
    await until(() => expect(document.body.textContent).toContain('Canción quitada: dos'));
    expect(list(updates().at(-1)!.params.project as Project)).toEqual(['uno']);
  });
});

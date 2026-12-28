// @vitest-environment happy-dom
import { PRESETS } from 'muninn-renderer';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { LookSection, type LiveLook } from '../src/components/inspector/LookSection';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { dataLabel } from '../src/lib/dataLabels';
import type { Session } from '../src/lib/session';
import type { Project } from '../src/lib/types';
import { clip, clipOf, project } from './testFilm';
import { fakeBridge } from './fakeBridge';

let root: Root;
beforeEach(() => {
  fakeBridge({ call: () => new Promise(() => undefined) });
  vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(null);
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

it('the filter of the first photo, chosen again, reaches the others of the selection', async () => {
  let film = project([clip('a', { look: { preset: 'cine' } }), clip('b', { look: { preset: 'retro', intensity: 0.4, warmth: 0.2 } }), clip('c')]);
  const session = { project: film, preview: { thumbnails: { a: 'data:image/png;base64,' }, plan: { luts: {} } }, edit: (change: (p: Project) => Project) => (film = change(film)) } as unknown as Session;
  const live = { set: vi.fn(), compare: vi.fn(), view: vi.fn() } as unknown as LiveLook;
  await act(async () => root.render(<TooltipProvider><LookSection session={session} ids={['a', 'b', 'c']} live={live} part="aspect" /></TooltipProvider>));

  const tile = [...document.querySelectorAll('button')].find((b) => b.getAttribute('aria-label') === dataLabel('preset', 'cine', PRESETS.find((p) => p.id === 'cine')!.label))!;
  await act(async () => tile.click());

  expect(['a', 'b', 'c'].map((id) => clipOf(film, id).look)).toEqual([{ preset: 'cine' }, { preset: 'cine', intensity: 0.4, warmth: 0.2 }, { preset: 'cine' }]);
});

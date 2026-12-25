// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';

const toast = vi.hoisted(() => ({ error: vi.fn(), success: vi.fn(), loading: vi.fn() }));
vi.mock('sonner', () => ({ toast }));

import { CANCELLED_CODE } from '../shared/rpcError';
import type { Project } from '../src/lib/types';
import { ExportDialog } from '../src/components/ExportDialog';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { JobsProvider } from '../src/lib/jobs';
import { MuninnError } from '../src/lib/rpc';
import { fakeBridge } from './fakeBridge';

let root: Root;
beforeEach(() => {
  vi.clearAllMocks();
  fakeBridge({ call: () => new Promise(() => undefined) });
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.unstubAllGlobals();
});

const project = { version: 1, name: 'x', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [], tracks: { visual: [], titles: [], music: [], texts: [], overlays: [], voice: [] } } as unknown as Project;
const press = (id: string): Promise<void> => act(async () => document.querySelector<HTMLElement>(`[data-testid="${id}"]`)!.click());

async function preview(answer: () => Promise<void>): Promise<void> {
  await act(async () =>
    root.render(
      <TooltipProvider>
        <JobsProvider>
          <ExportDialog open onOpenChange={() => undefined} project={project} whole={project} onUseCanvas={answer} />
        </JobsProvider>
      </TooltipProvider>,
    ),
  );
  await press('export-dest-phone');
  await press('export-dest-vertical');
  await press('export-preview-shape');
}

it('cancelling «see it in the preview» is not an error', async () => {
  await preview(() => Promise.reject(new MuninnError('Cancelado', CANCELLED_CODE)));
  expect(toast.error).not.toHaveBeenCalled();
  expect(toast.success).not.toHaveBeenCalled();
});

it('a real failure is told, and so is the film in its new shape', async () => {
  await preview(() => Promise.reject(new Error('no')));
  expect(toast.error).toHaveBeenCalledOnce();
  await act(async () => root.render(null));
  await preview(() => Promise.resolve());
  expect(toast.success).toHaveBeenCalledOnce();
});

// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, expect, it, vi } from 'vitest';
import { ExportFinished } from '../src/components/ExportFinished';
import type { Project } from '../src/lib/types';
import { fakeBridge } from './fakeBridge';

afterEach(() => {
  document.body.innerHTML = '';
  vi.unstubAllGlobals();
});

const project = { version: 1, name: 'x', films: [{ id: 'f', tracks: { visual: [], audio: [] } }] } as unknown as Project;

it('leaving the last screen stops its picture, so the next export finds the server free', async () => {
  const call = vi.fn((..._args: unknown[]) => new Promise(() => undefined));
  fakeBridge({ call, appInfo: async () => ({ cache: '/tmp' }) });
  const cancel = vi.fn();
  window.muninn.cancel = cancel;
  const root = createRoot(document.body.appendChild(document.createElement('div')));
  await act(async () => root.render(<ExportFinished project={project} path="/tmp/x.mp4" seconds={1} kind="film" onAnother={() => undefined} />));
  const frame = call.mock.calls.find((c) => c[0] === 'export.frame');
  expect(frame).toBeTruthy();
  expect(cancel).not.toHaveBeenCalled();
  await act(async () => root.unmount());
  expect(cancel).toHaveBeenCalledWith(frame![2]);
});

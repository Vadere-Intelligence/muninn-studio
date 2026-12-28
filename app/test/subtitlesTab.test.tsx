// @vitest-environment happy-dom
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import type { Transport } from '../src/components/audio/shared';
import { SubtitlesTab } from '../src/components/audio/SubtitlesTab';
import { setLocale } from '../src/lib/i18n';
import { createClock } from '../src/lib/playhead';
import type { Session } from '../src/lib/session';
import type { Project, SubtitleCue, SubtitleTrack } from '../src/lib/types';
import { fakeBridge } from './fakeBridge';

const cue = (text: string): SubtitleCue => ({ id: 's1', start: 1, end: 2, text });

let root: Root;
let project: Project;
let asked: string[];
let answer: (reply: { cues: SubtitleCue[] }) => void;

const show = (subtitles?: SubtitleTrack): Promise<void> => {
  project = { version: 1, name: 'Navidad', films: [{ id: 'f1', name: 'Navidad', tracks: { visual: [], audio: [] }, chapters: [], excluded: [], subtitles }] } as unknown as Project;
  const session = { project, edit: (fn: (p: Project) => Project) => void (project = fn(project)) } as unknown as Session;
  return act(async () => root.render(<SubtitlesTab session={session} transport={{ duration: 10 } as unknown as Transport} clock={createClock()} />));
};
const press = (name: string): Promise<void> => act(async () => [...document.querySelectorAll('button')].find((b) => b.textContent!.trim() === name)!.click());

beforeEach(() => {
  asked = [];
  fakeBridge({
    call: (method: string, params: { language: string }) => {
      if (method === 'audio.tools') {
        return Promise.resolve({ speech: { available: false, voices: [] }, subtitles: { available: true, models: ['small'] }, denoise: { neural: false }, library: { installed: false, count: 0 }, formats: [] });
      }
      asked.push(params.language);
      return new Promise((done) => (answer = done));
    },
  });
  vi.stubGlobal('ResizeObserver', class { observe(): void {} unobserve(): void {} disconnect(): void {} });
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  setLocale('es');
  vi.unstubAllGlobals();
});

it('stores the language it was listened to in, also when the window changes its own meanwhile', async () => {
  setLocale('en');
  await show();
  await press('Create the subtitles');
  await act(async () => setLocale('es'));
  await act(async () => answer({ cues: [cue('Hello')] }));
  expect(asked).toEqual(['en']);
  expect(project.films[0]!.subtitles).toMatchObject({ language: 'en', cues: [cue('Hello')] });
});

it('changes the language of the track that a film already has, and keeps its look', async () => {
  setLocale('en');
  await show({ enabled: true, burn: true, language: 'es', style: { preset: 'karaoke' }, cues: [cue('Hola')] });
  await press('Create them again from the voice');
  await act(async () => answer({ cues: [cue('Hello')] }));
  expect(project.films[0]!.subtitles).toEqual({ enabled: true, burn: true, language: 'en', style: { preset: 'karaoke' }, cues: [cue('Hello')] });
});

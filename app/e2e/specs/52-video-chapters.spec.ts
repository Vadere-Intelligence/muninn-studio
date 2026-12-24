import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';
import { probe } from '../lib/media-tools';

/** Chapters inside a video: put at the playhead, named, gone to and taken out in the inspector; they are chapters of the exported file. */
const j = journey({ name: '52-video-chapters' }, (m) => m.openBaseProject().then(() => undefined));

type Marked = { id: string; kind: string; in: number; duration: number; chapterMarks?: { time: number; title: string }[] | null };
const video = (): Marked => (j.m().visualTrack() as Marked[]).find((c) => c.kind === 'video')!;
const marks = (): string[] => (video().chapterMarks ?? []).map((k) => k.title);

test.describe('chapters inside a video', () => {
  test('several chapters in one video, with their names @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const index = (m.visualTrack() as Marked[]).findIndex((c) => c.kind === 'video');
    expect(index).toBeGreaterThanOrEqual(0);
    const plan = await m.plan();
    const start = plan.clips.find((c) => c.kind === 'video')!.at;
    await m.tiles().nth(index).click();
    await m.inspectorTab('Básico');
    const box = page.getByTestId('video-chapters');
    const add = box.getByRole('button', { name: 'Añadir capítulo aquí' });

    await m.seek(start + 1.2);
    await add.click();
    // there is one here already: no second one at the same moment
    await expect(add).toBeDisabled();
    await m.seek(start + 2.8);
    await add.click();
    await m.settle();
    expect(marks()).toEqual(['Capítulo 1', 'Capítulo 2']);

    const name = box.getByRole('textbox', { name: 'Nombre del capítulo' }).first();
    await name.fill('El baile');
    await name.press('Enter');
    await m.settle();
    expect(marks()).toEqual(['El baile', 'Capítulo 2']);
    await m.shot('chapters', info);

    await box.getByRole('button', { name: 'Ir a «El baile»' }).click();
    await expect.poll(() => m.time()).toBeLessThan(start + 1.5);
    expect(await m.time()).toBeGreaterThan(start + 0.9);
  });

  test('the exported film has them', async () => {
    const m = j.m();
    const file = await m.exportMp4(/Más pequeño/, 'chapters');
    const titles = ((probe(file).raw.chapters ?? []) as { tags?: { title?: string } }[]).map((c) => c.tags?.title);
    expect(titles).toEqual(expect.arrayContaining(['El baile', 'Capítulo 2']));
  });

  test('one is taken out, and undo brings it back', async () => {
    const m = j.m();
    // the export left no scene selected
    await m.tiles().nth((m.visualTrack() as Marked[]).findIndex((c) => c.kind === 'video')).click();
    await m.inspectorTab('Básico');
    const box = m.page.getByTestId('video-chapters');
    await box.getByRole('button', { name: 'Quitar el capítulo «Capítulo 2»' }).click();
    await m.settle();
    expect(marks()).toEqual(['El baile']);
    await m.page.keyboard.press('Control+z');
    await m.settle();
    expect(marks()).toEqual(['El baile', 'Capítulo 2']);
  });
});

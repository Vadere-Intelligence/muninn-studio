import { expect, test } from '@playwright/test';
import { copyFileSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { journey, Muninn, newestFile } from '../lib/app';
import { baseProject } from '../lib/env';
import { probe, run } from '../lib/media-tools';
import { readProjectFile } from '../lib/projectFile';

/** Sections: a film made of parts, each with its own photos, music and strip. They are in one project file, and one video or one disc comes out of them. */
const NAME = '54-sections';
const j = journey({ name: NAME }, (m) => m.openBaseProject().then(() => undefined));

type Film = { id: string; name: string; style?: string | null; tracks: { visual: { id: string; source: string }[]; audio: { songs: { file: string }[] }[] } };
const films = (m: Muninn): Film[] => m.project().films;
const tab = (m: Muninn, name: string | RegExp) => m.page.getByRole('tablist', { name: 'Secciones' }).getByRole('tab', { name });
const sources = (film: Film): string[] => film.tracks.visual.map((c) => c.source);
let before: Film;

test.describe('sections of a film', () => {
  test('a second section is made from its own photos and music, and the first one is not touched', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    before = films(m)[0];
    expect(m.project().version).toBe(1);
    await expect(page.getByTestId('sections')).toHaveCount(0);

    await m.addMenu(/^Sección/);
    await expect(page.getByRole('heading', { name: 'Nueva sección' })).toBeVisible();
    await m.shot('new-section', info);
    await m.setDialogs({ folder: m.media.bw, songs: [m.media.songs[1]] });
    await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
    await page.getByRole('radio', { name: 'Mis canciones' }).click();
    await page.getByText('Arrastra tus canciones aquí').click();
    await page.waitForTimeout(1500);
    await page.getByRole('button', { name: /Crear sección/ }).click();
    await page.getByTestId('sections').waitFor({ timeout: 600000 });
    await m.waitEditor(600000);
    await m.settle();
    await m.fixedPace(1);

    await expect(page.getByRole('tab', { name: /escena/ })).toHaveCount(2);
    const [first, second] = films(m);
    expect(m.project().version).toBe(2);
    expect({ ...first, style: null }).toEqual({ ...before, style: null });
    // two parts that were both «Mi película» could not be told apart: it takes the name of its folder
    expect(second.name).toBe('bw');
    expect(second.tracks.visual.length).toBeGreaterThan(1);
    expect(sources(second).every((s) => s.includes(`${path.sep}bw${path.sep}`)), 'only its own photos').toBe(true);
    expect(second.tracks.audio.flatMap((a) => a.songs).map((s) => path.basename(s.file))).toEqual(expect.arrayContaining([path.basename(m.media.songs[1])]));
    expect(await m.tiles().count()).toBe(second.tracks.visual.length);
    await m.shot('two-sections', info);
  });

  test('each section shows its own strip, and an edit goes to the one on screen', async ({}, info) => {
    const m = j.m();
    const [first, second] = films(m);
    await tab(m, new RegExp(`${first.tracks.visual.length} escenas`)).click();
    await expect(m.tiles()).toHaveCount(first.tracks.visual.length);
    await m.shot('first-section', info);
    // straight after the edit, to the other one: the change must reach the file, in its own section
    await m.tiles().nth(1).click();
    await m.page.keyboard.press('Delete');
    await expect(m.tiles()).toHaveCount(first.tracks.visual.length - 1);
    await tab(m, new RegExp(`${second.tracks.visual.length} escenas`)).click();
    await expect(m.tiles()).toHaveCount(second.tracks.visual.length);
    await m.settle();
    await expect.poll(() => films(m).map((f) => f.tracks.visual.length)).toEqual([first.tracks.visual.length - 1, second.tracks.visual.length]);

    // undo shows the section it changes
    await m.page.keyboard.press('Control+z');
    await expect(m.tiles()).toHaveCount(first.tracks.visual.length);
    await m.settle();
    await expect.poll(() => films(m).map((f) => sources(f))).toEqual([sources(first), sources(second)]);
  });

  test('sections are renamed, put in another order and undone', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const [first, second] = films(m);
    await page.getByRole('button', { name: /^Opciones de la sección/ }).click();
    await m.shot('section-menu', info);
    await page.getByRole('menuitem', { name: 'Cambiar el nombre' }).click();
    await page.getByRole('textbox', { name: 'Nombre de la sección' }).fill('La boda');
    await page.keyboard.press('Enter');
    await expect(tab(m, /La boda/)).toBeVisible();
    await page.getByRole('button', { name: 'Opciones de la sección «La boda»' }).click();
    await page.getByRole('menuitem', { name: 'Mover después' }).click();
    await m.settle();
    await expect.poll(() => films(m).map((f) => f.id)).toEqual([second.id, first.id]);
    await page.keyboard.press('Control+z');
    await m.settle();
    await expect.poll(() => films(m).map((f) => f.id)).toEqual([first.id, second.id]);
    expect(films(m)[0].name).toBe('La boda');
  });

  test('a scene is moved to the other section', async ({}, info) => {
    const m = j.m();
    const [first, second] = films(m);
    await tab(m, /La boda/).click();
    await m.tiles().nth(1).click();
    await m.inspectorTab('Más');
    await m.shot('move-to-section', info);
    const box = m.page.getByRole('button', { name: second.name, exact: true });
    await box.scrollIntoViewIfNeeded();
    await box.click();
    await m.settle();
    await expect.poll(() => films(m).map((f) => f.tracks.visual.length)).toEqual([first.tracks.visual.length - 1, second.tracks.visual.length + 1]);
    expect(sources(films(m)[1])).toContain(first.tracks.visual[1].source);
  });

  test('one video with all the sections: its length, its chapters and its sound', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const lengths: number[] = [];
    for (const name of films(m).map((f) => f.name)) {
      await tab(m, new RegExp(name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'))).click();
      await page.waitForTimeout(1500);
      lengths.push(await m.duration());
    }
    await m.openExport('En este ordenador');
    await expect(page.getByTestId('export-scope')).toBeVisible();
    await m.shot('export-scope', info);
    await page.keyboard.press('Escape');
    const file = await m.exportMp4(/Más pequeño/, 'all');
    const raw = probe(file).raw;
    const total = lengths[0] + lengths[1];
    expect(Math.abs(Number(raw.format.duration) - total)).toBeLessThan(0.15);
    for (const s of raw.streams as { duration: string }[]) {
      expect(Math.abs(Number(s.duration) - total), 'picture and sound end together').toBeLessThan(0.15);
    }
    const chapters = (raw.chapters ?? []) as { start_time: string; tags?: { title?: string } }[];
    const starts = chapters.filter((c) => films(m).some((f) => c.tags?.title?.startsWith(f.name))).map((c) => Number(c.start_time));
    expect(starts[0]).toBeCloseTo(0, 1);
    expect(starts.some((s) => Math.abs(s - lengths[0]) < 0.1), `a chapter where the second section starts (${lengths[0]}): ${JSON.stringify(chapters.map((c) => [c.start_time, c.tags?.title]))}`).toBe(true);
    // every frame can be decoded across the join
    expect(run('ffmpeg', ['-v', 'error', '-i', file, '-f', 'null', '-']).stderr.trim()).toBe('');
  });

  test('one video for each section', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const dir = path.join(m.dir, 'exports', 'each');
    await m.saveTo(dir);
    await m.setDialogs({ folder: dir });
    await m.openExport('En este ordenador');
    await page.getByTestId('export-scope').getByText('Un vídeo por sección').click();
    await page.getByRole('radio', { name: /Más pequeño/ }).click();
    await m.shot('each', info);
    await page.getByRole('button', { name: /^Guardar/ }).click();
    await expect.poll(() => readdirSync(dir).filter((f) => f.endsWith('.mp4')).length, { timeout: 300000 }).toBe(2);
    expect(readdirSync(dir).filter((f) => f.endsWith('.mp4')).sort()[0]).toContain('1 La boda');
    await page.waitForTimeout(3000);
    await m.closeDialogs();
  });

  test('one disc with the sections in its menu', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const dir = path.join(m.dir, 'discs');
    await m.saveTo(dir, { prefix: 'sections-' });
    await m.openExport('En la tele', 'En un Blu-ray');
    await page.waitForTimeout(1500);
    await m.shot('disc', info);
    await page.getByRole('button', { name: /Siguiente: el menú/ }).click();
    await page.getByRole('application').waitFor({ timeout: 90000 });
    await page.waitForTimeout(1500);
    await m.shot('disc-menu', info);
    await page.getByRole('button', { name: 'Crear el disco' }).click();
    const ready = page.getByRole('heading', { name: 'Todo preparado para grabar' });
    const failed = page.getByText(/No se ha podido crear el disco/);
    await expect(ready.or(failed).first()).toBeVisible({ timeout: 1800000 });
    expect(await failed.count(), (await failed.allTextContents()).join(' ')).toBe(0);
    const titles = run('bd_list_titles', [newestFile(dir, 'sections-', '.iso')]).stdout;
    await info.attach('titles', { body: titles, contentType: 'text/plain' });
    expect(titles.split('\n').filter((l) => /duration/i.test(l)).length).toBeGreaterThanOrEqual(2);
    await page.keyboard.press('Escape');
  });

  test('a saved film and an empty one come in as sections too', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const before = films(m);
    const other = path.join(m.dir, 'otra.muninn');
    copyFileSync(baseProject(), other);
    await m.closeDialogs();

    await page.getByTestId('section-add').click();
    await m.setDialogs({ project: other });
    await page.getByTestId('section-from-film').click();
    await expect(page.getByRole('tab', { name: /escena/ })).toHaveCount(3, { timeout: 120000 });
    await m.waitEditor();
    await m.settle();
    const [, , third] = films(m);
    expect(films(m).slice(0, 2)).toEqual(before);
    expect(sources(third)).toEqual(sources(readProjectFile(other).films[0]));
    // the film that came in is a copy: its own file is as it was
    expect(readFileSync(other).equals(readFileSync(baseProject()))).toBe(true);
    await m.shot('three-sections', info);
    // one undo takes it out again
    await page.keyboard.press('Control+z');
    await m.settle();
    await expect.poll(() => films(m)).toEqual(before);

    await page.getByTestId('section-add').click();
    await page.getByRole('button', { name: 'Empezar desde cero' }).click();
    await expect(page.getByRole('tab', { name: /0 escenas/ })).toBeVisible({ timeout: 120000 });
    await m.waitEditor();
    await m.settle();
    expect(films(m).map((f) => f.tracks.visual.length)).toEqual([...before.map((f) => f.tracks.visual.length), 0]);
    await expect(page.getByTestId('editor-empty')).toContainText('Esta sección está vacía');
    await page.waitForTimeout(400);
    await m.shot('empty-section', info);
    await page.getByRole('button', { name: /^Opciones de la sección/ }).click();
    await page.getByRole('menuitem', { name: 'Quitar la sección' }).click();
    await m.settle();
    await expect.poll(() => films(m)).toEqual(before);
    // the tests that follow start from the second section
    await tab(m, new RegExp(`${before[1].tracks.visual.length} escenas`)).click();
    await expect(m.tiles()).toHaveCount(before[1].tracks.visual.length);
  });

  test('closed and opened again, everything is where it was; the file can be copied and opened too', async ({}, info) => {
    const m = j.m();
    const [first, second] = films(m).map((f) => f.tracks.visual.length);
    // «Delete» just after asking for another section takes nothing out: the scene that was chosen is of the one being left
    await expect(m.tiles()).toHaveCount(second);
    await m.tiles().nth(0).click();
    await tab(m, /La boda/).click();
    await m.page.keyboard.press('Delete');
    await expect(m.tiles()).toHaveCount(first);
    await m.settle();
    expect(films(m).map((f) => f.tracks.visual.length)).toEqual([first, second]);

    await m.tiles().nth(0).click();
    await m.page.keyboard.press('Delete');
    // closing right after an edit: it is saved before the window goes
    const left = first - 1;
    await expect(m.tiles()).toHaveCount(left);
    await m.close();
    const file = m.projectFile();
    const saved = films(m);
    expect(saved.map((f) => f.tracks.visual.length)).toEqual([left, second]);

    const again = await Muninn.launch({ name: NAME });
    try {
      const copy = path.join(again.dir, 'copia.muninn');
      copyFileSync(file, copy);
      await again.openProject(copy);
      await expect(again.page.getByTestId('sections')).toBeVisible();
      await expect(again.tiles()).toHaveCount(left);
      await tab(again, new RegExp(`${saved[1].tracks.visual.length} escenas`)).click();
      await expect(again.tiles()).toHaveCount(saved[1].tracks.visual.length);
      await again.shot('opened-again', info);
      expect(again.problems).toEqual([]);
    } finally {
      await again.close();
    }
  });
});

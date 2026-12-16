import { expect, test } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { baseProject } from '../lib/env';

/** Start screen -> analysis -> editor. The film it makes is the base of every other journey. */
const j = journey({ name: '00-create', firstRun: true });

test.describe('create a project', () => {
  test('first-run check screen lists what Muninn needs @smoke', async ({}, info) => {
    const m = j.m();
    await expect(m.page.getByRole('heading', { name: /Todo listo/ })).toBeVisible();
    await m.page.waitForTimeout(800);
    await m.shot('check-screen', info);
    await expect(m.page.getByRole('button', { name: 'Empezar' })).toBeEnabled();
    await expect(m.page.getByRole('button', { name: 'Empezar' }), 'the first thing in focus is Empezar').toBeFocused();
    await expect(m.page.getByText(/\(ffmpeg\)|\(CUDA\)|\(LibRaw\)/), 'no technical names on the first card').toHaveCount(0);
    await m.page.getByRole('button', { name: 'Empezar' }).click();
    await expect(m.page.getByRole('button', { name: 'Elegir la carpeta de fotos' })).toBeVisible();
  });

  test('start screen at both window sizes and both themes @smoke', async ({}, info) => {
    const m = j.m();
    for (const theme of ['dark', 'light'] as const) {
      for (const [w, h] of [[1280, 720], [1920, 1080]]) {
        await m.size(w, h);
        await m.theme(theme);
        await expect(m.page.getByRole('heading', { name: /Tus fotos, hechas película/ })).toBeVisible();
        await m.shot(`start-${theme}-${w}x${h}`, info);
      }
    }
    await m.theme('dark');
    await m.size(1280, 720);
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeDisabled();
  });

  test('pick the folder and the songs @smoke', async ({}, info) => {
    const m = j.m();
    await m.setDialogs({ folder: m.media.short, songs: m.media.songs });
    await m.page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
    await m.page.getByRole('radio', { name: 'Mis canciones' }).click();
    await m.page.getByText('Arrastra tus canciones aquí').click();
    await expect(m.page.getByRole('button', { name: /Crear película/ })).toBeEnabled({ timeout: 20000 });
    await m.shot('start-ready', info);
    // the settings dialog opens from the start screen too
    await m.page.getByRole('button', { name: 'Ajustes' }).click();
    await expect(m.page.getByRole('dialog').or(m.page.getByRole('complementary')).first()).toBeVisible();
    await m.shot('start-settings', info);
    await m.page.keyboard.press('Escape');
  });

  test('analysis runs and the editor opens with a film @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: /Crear película/ }).click();
    await m.page.waitForTimeout(2500);
    await m.shot('analysis', info);
    await m.waitEditor(900000);
    await m.settle();
    await m.shot('editor-first-view', info);
    const scenes = await m.tiles().count();
    expect(scenes, 'a film with the 7 photos and the video').toBeGreaterThanOrEqual(5);
    expect(await m.duration()).toBeGreaterThan(10);
    // the first scene is the opening slide with place and date; both come from the analysis, so a machine without its models has no slide
    await expect(m.page.getByRole('button', { name: 'Portada con el título y la fecha' })).toHaveCount((await m.hasPhotoModels()) ? 1 : 0);
    // the project is written to disk by itself
    const project = m.project();
    expect(project.films[0].tracks.visual.length).toBeGreaterThanOrEqual(5);
    expect(project.films[0].tracks.audio.some((t: any) => t.kind === 'music')).toBe(true);
  });

  test('make the film short and keep it as the base for the other journeys @smoke', async ({}, info) => {
    const m = j.m();
    await m.fixedPace(1);
    await m.shot('pace-fixed', info);
    const duration = await m.duration();
    expect(duration).toBeLessThan(40);
    mkdirSync(path.dirname(baseProject()), { recursive: true });
    copyFileSync(m.projectFile(), baseProject());
  });

  test('playback runs at a steady rate and Space toggles it @smoke', async ({}, info) => {
    const m = j.m();
    await m.seek(0.5);
    await m.page.getByRole('button', { name: 'Reproducir' }).first().click();
    await expect(m.page.getByRole('button', { name: 'Pausa', exact: true }).first()).toBeVisible();
    await m.page.waitForTimeout(1500);
    const samples = [];
    for (let i = 0; i < 3; i++) {
      await m.page.waitForTimeout(1200);
      samples.push(await m.stats());
    }
    expect(samples[2].t, 'the playhead moves').toBeGreaterThan(samples[0].t);
    expect(samples[2].fps, `fps ${JSON.stringify(samples.map((s) => s.fps))}`).toBeGreaterThan(12);
    // back near the start and the button pressed in one go: where the page stops for seconds, this short film could end between the two, and the button
    // started it again
    await m.page.evaluate(() => {
      const film = window.__muninn!;
      film.seek(0.5);
      film.play();
      document.querySelector<HTMLButtonElement>('button[aria-label="Pausa"], button[aria-label="Reproducir"]')!.click();
    });
    await expect(m.page.getByRole('button', { name: 'Reproducir', exact: true }).first()).toBeVisible();
    const t1 = await m.time();
    await m.page.waitForTimeout(600);
    expect(await m.time()).toBeCloseTo(t1, 0);
    await m.page.keyboard.press('Space');
    await m.page.waitForTimeout(900);
    expect(await m.time()).toBeGreaterThan(t1);
    // last: the film is short, and without a card the picture takes seconds
    await m.shot('playing', info);
    await m.page.keyboard.press('Space');
  });
});

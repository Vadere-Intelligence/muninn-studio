import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';
import { loudness, probe } from '../lib/media-tools';

/** Voice and sounds: record with the fake microphone, text to speech, library effects, subtitles, lanes, mix, undo; the export proves the audio. */
const j = journey({ name: '06-sound' }, (m) => m.openBaseProject().then(() => undefined));

const radio = (m: ReturnType<typeof j.m>, name: string) => m.page.getByRole('radio', { name, exact: true });
const audioTracks = (m: ReturnType<typeof j.m>): any[] => m.project().films[0].tracks.audio;
/** Sounds the journey has put in the film so far: the voice and the effect are left out (and their tests skipped) on a machine without those parts. */
let added = 0;
const placed = (m: ReturnType<typeof j.m>): number => audioTracks(m).reduce((n, t) => n + (t.clips?.length ?? 0), 0);

/** In the «Música» tab: whether it offers to download the library instead of showing it. Waits for one or the other. */
async function libraryMissing(m: ReturnType<typeof j.m>): Promise<boolean> {
  const missing = m.page.getByText('La biblioteca no está instalada');
  await expect(missing.or(radio(m, 'Efectos de sonido')).first()).toBeVisible();
  return missing.isVisible();
}

test.describe('sound', () => {
  test('open the sound panel with its tabs @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: 'Sonido', exact: true }).click();
    await m.page.waitForTimeout(700);
    await m.shot('sound-panel', info);
    for (const tab of ['Voz', 'Música', 'Subtítulos', 'Mezcla']) {
      await expect(radio(m, tab).first(), `tab ${tab}`).toBeVisible();
    }
  });

  test('without the library, the Music tab offers a download button and never a script', async ({}, info) => {
    const m = j.m();
    await radio(m, 'Música').first().click();
    test.skip(!(await libraryMissing(m)), 'the sound library is installed here');
    const box = m.page.getByTestId('library-download');
    await expect(box.getByRole('button', { name: /^Descargar la biblioteca/ })).toBeVisible();
    // The library-1 package is published and pinned: the button works (it is not pressed here: it downloads 121 MB).
    await expect(box.getByRole('button', { name: /^Descargar la biblioteca/ })).toBeEnabled();
    await expect(box.getByText(/todavía no puede descargarla/)).toHaveCount(0);
    await expect(m.page.getByText(/tools\/|setup-audio/)).toHaveCount(0);
    await m.shot('library-download', info);
    await radio(m, 'Voz').first().click();
  });

  test('record a voice with the fake microphone while the preview plays @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await radio(m, 'Voz').first().click();
    await m.seek(2);
    await page.getByRole('button', { name: 'Empezar a grabar' }).click();
    await page.getByRole('button', { name: 'Parar la grabación' }).waitFor({ timeout: 10000 });
    await page.waitForTimeout(3200);
    const t = await m.time();
    expect(t, 'the preview plays while recording').toBeGreaterThan(3);
    await m.shot('recording', info);
    await page.getByRole('button', { name: 'Parar la grabación' }).click();
    await page.getByRole('textbox', { name: 'Nombre del sonido' }).waitFor({ timeout: 60000 });
    await m.settle();
    await expect.poll(() => placed(m), { message: 'the recording is a clip on the voice lane', timeout: 15000 }).toBeGreaterThanOrEqual(1);
    added++;
    await m.shot('recording-placed', info);
    await page.getByRole('button', { name: 'Volver al panel de sonido' }).click();
  });

  test('text to speech places a voice clip', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await radio(m, 'Voz').first().click();
    await m.seek(8);
    // without voices the panel says how to get them in place of the box
    const words = page.getByRole('textbox', { name: 'Texto para la voz' });
    const none = page.getByText('Las voces son un extra');
    await expect(words.or(none).first()).toBeVisible();
    test.skip(await none.isVisible(), 'no voice model installed');
    await words.fill('Aquel verano empezó con una caminata hasta la playa. Nos reímos mucho, y fue un día perfecto.');
    const create = page.getByRole('button', { name: 'Crear la voz' });
    test.skip(await create.isDisabled(), 'no voice model installed');
    const before = placed(m);
    await create.click();
    await page.getByRole('textbox', { name: 'Nombre del sonido' }).waitFor({ timeout: 180000 });
    await m.settle();
    await expect.poll(() => placed(m), { timeout: 15000 }).toBe(before + 1);
    added++;
    await m.shot('speech-placed', info);
    await page.getByRole('button', { name: 'Volver al panel de sonido' }).click();
  });

  test('library effect from the «Música» tab', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.seek(12);
    // the tab opens on the songs; the sound effects are its other half
    await radio(m, 'Música').first().click();
    test.skip(await libraryMissing(m), 'sound library not installed');
    await radio(m, 'Efectos de sonido').click();
    await page.waitForTimeout(800);
    const search = page.getByRole('textbox', { name: 'Buscar' });
    await expect(search).toBeVisible();
    await search.fill('aplausos');
    await page.waitForTimeout(800);
    await m.shot('sound-library', info);
    const adds = page.locator('aside[aria-label="Sonido"]').getByRole('button', { name: /^Añadir / });
    test.skip((await adds.count()) === 0, 'no library results');
    const before = placed(m);
    await adds.first().click();
    await page.getByRole('textbox', { name: 'Nombre del sonido' }).waitFor({ timeout: 60000 });
    await m.settle();
    await expect.poll(() => placed(m), { timeout: 15000 }).toBe(before + 1);
    added++;
    await page.getByRole('button', { name: 'Volver al panel de sonido' }).click();
  });

  test('subtitles from the speech of the video', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await radio(m, 'Subtítulos').click();
    await page.waitForTimeout(500);
    const create = page.getByRole('button', { name: /Crear los subtítulos/ });
    test.skip((await create.count()) === 0 || (await create.isDisabled()), 'no speech model installed');
    await create.click();
    await page.getByText(/subtítulos? listos?|No he oído/).first().waitFor({ timeout: 600000 });
    await m.settle();
    const cues = await page.getByLabel('Texto del subtítulo').count();
    info.annotations.push({ type: 'subtitle-cues', description: String(cues) });
    await m.shot('subtitles', info);
  });

  test('mix tab and expanded lanes', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await radio(m, 'Mezcla').click();
    await page.waitForTimeout(500);
    await m.shot('mix', info);
    await page.getByRole('button', { name: 'Cerrar el panel de sonido' }).click();
    await page.getByRole('button', { name: /Voz y sonidos/ }).click();
    await page.waitForTimeout(800);
    expect(await page.locator('[data-clip]').count()).toBeGreaterThanOrEqual(1);
    await m.shot('lanes', info);
  });

  test('undo and redo of audio edits', async ({}) => {
    const m = j.m();
    const n0 = placed(m);
    expect(added, 'at least the recording').toBeGreaterThanOrEqual(1);
    expect(n0).toBeGreaterThanOrEqual(added);
    let undone = 0;
    while (placed(m) >= n0 && undone < 8) {
      await m.page.keyboard.press('Control+z');
      undone++;
      await m.settle();
      await m.page.waitForTimeout(800);
    }
    expect(placed(m), `undo removes a placed sound (after ${undone} undos)`).toBeLessThan(n0);
    for (let i = 0; i < undone; i++) {
      await m.page.keyboard.press('Control+Shift+z');
      await m.settle();
      await m.page.waitForTimeout(800);
    }
    expect(placed(m)).toBe(n0);
  });

  test('the export keeps the music and the voices at a sane loudness @smoke', async ({}, info) => {
    const m = j.m();
    const file = await m.exportMp4(/Alta calidad/, 'sound');
    const p = probe(file);
    expect(p.audio, 'audio stream').toBeTruthy();
    expect(p.audio!.channels).toBeGreaterThanOrEqual(2);
    const lufs = loudness(file);
    info.annotations.push({ type: 'loudness', description: `${lufs} LUFS` });
    expect(lufs).not.toBeNull();
    expect(lufs!, 'file loudness target is -16 LUFS').toBeGreaterThan(-20);
    expect(lufs!).toBeLessThan(-12);
    expect(Math.abs(p.duration - (await m.duration())), 'exported length matches the film').toBeLessThan(1.5);
  });
});

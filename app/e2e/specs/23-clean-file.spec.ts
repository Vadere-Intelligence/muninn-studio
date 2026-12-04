import { expect, test } from '@playwright/test';
import { existsSync, mkdirSync, readFileSync, rmSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { probe, run } from '../lib/media-tools';

/** «Limpiar un archivo»: a short noisy sound and a short shaky video with noise, cleaned without any film. */
const j = journey({ name: '23-clean-file' });

let dir = '';
let wav = '';
let clip = '';

test.beforeAll(() => {
  dir = path.join(j.m().dir, 'media');
  // a fresh folder: an old «(limpio)» from an earlier run would take the name
  rmSync(dir, { recursive: true, force: true });
  mkdirSync(dir, { recursive: true });
  wav = path.join(dir, 'entrevista.wav');
  clip = path.join(dir, 'casa.mp4');
  const a = run('ffmpeg', ['-v', 'error', '-y', '-f', 'lavfi', '-i', 'sine=f=300:d=2.5', '-f', 'lavfi', '-i', 'anoisesrc=d=2.5:a=0.25', '-filter_complex', 'amix=inputs=2:duration=first', '-ar', '44100', wav]);
  expect(a.status, a.stderr).toBe(0);
  const v = run('ffmpeg', ['-v', 'error', '-y', '-f', 'lavfi', '-i', 'testsrc2=s=320x240:r=25:d=2.5', '-f', 'lavfi', '-i', 'sine=f=440:d=2.5', '-vf', 'noise=alls=30:allf=t', '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-c:a', 'aac', '-shortest', clip]);
  expect(v.status, v.stderr).toBe(0);
});

const openDialog = async (m: ReturnType<typeof j.m>, file: string): Promise<void> => {
  await m.passCheck();
  await m.setDialogs({ songs: [file] });
  await m.page.getByRole('button', { name: 'Limpiar archivo' }).click();
  await m.page.getByTestId('clean-pick').click();
  await expect(m.page.getByTestId('clean-pick')).toContainText(path.basename(file));
};

test('a noisy WAV comes out as «(limpio).wav» next to it and differs @smoke', async ({}, info) => {
  const m = j.m();
  await openDialog(m, wav);
  await m.page.waitForTimeout(500);
  // A sound file only offers the sound options.
  await expect(m.page.getByRole('switch', { name: 'Quitar el ruido del audio' })).toBeChecked();
  await expect(m.page.getByRole('radiogroup', { name: 'Estabilizar la imagen' })).toHaveCount(0);
  await m.page.getByRole('switch', { name: 'Normalizar el volumen' }).click();
  await expect(m.page.getByText(/Tardará (aprox\.|menos de un minuto)/)).toBeVisible();
  await m.shot('clean-dialog-audio', info);
  await m.page.getByRole('button', { name: 'Limpiar', exact: true }).click();
  await expect(m.page.getByTestId('clean-done')).toBeVisible({ timeout: 180000 });
  await expect(m.page.getByRole('button', { name: 'Mostrar en la carpeta' })).toBeVisible();
  const out = path.join(dir, 'entrevista (limpio).wav');
  expect(existsSync(out), 'output next to the original').toBe(true);
  expect(probe(out).audio).toMatchObject({ codec: 'pcm_s16le', sampleRate: 44100 });
  expect(Math.abs(probe(out).duration - probe(wav).duration)).toBeLessThan(0.3);
  expect(readFileSync(out).equals(readFileSync(wav)), 'the cleaned file differs from the original').toBe(false);
  expect(existsSync(wav), 'the original is untouched').toBe(true);
  await m.page.getByRole('button', { name: 'Cerrar' }).first().click();
});

test('a video keeps its size and sound, and the noise filter changes the picture @smoke', async ({}, info) => {
  const m = j.m();
  await openDialog(m, clip);
  await m.page.getByRole('radiogroup', { name: 'Quitar el ruido de la imagen' }).or(m.page.getByRole('group', { name: 'Quitar el ruido de la imagen' })).getByText('Fuerte').click();
  await m.page.getByRole('radiogroup', { name: 'Estabilizar la imagen' }).or(m.page.getByRole('group', { name: 'Estabilizar la imagen' })).getByText('Suave').click();
  await m.shot('clean-dialog-video', info);
  await m.page.getByRole('button', { name: 'Limpiar', exact: true }).click();
  await expect(m.page.getByTestId('clean-done')).toBeVisible({ timeout: 240000 });
  const out = path.join(dir, 'casa (limpio).mp4');
  expect(existsSync(out)).toBe(true);
  const p = probe(out);
  expect(p.video).toMatchObject({ codec: 'h264', width: 320, height: 240 });
  expect(p.video!.fps).toBeCloseTo(25, 0);
  expect(p.audio?.codec).toBe('aac');
  expect(readFileSync(out).equals(readFileSync(clip))).toBe(false);
  await m.page.getByRole('button', { name: 'Cerrar' }).first().click();
});

test('«Añadir a la cola» does the clean-up later and shows it in the queue', async () => {
  const m = j.m();
  await openDialog(m, wav);
  await m.page.getByRole('switch', { name: 'Quitar el ruido del audio' }).click();
  await m.page.getByRole('switch', { name: 'Normalizar el volumen' }).click();
  await m.page.getByRole('button', { name: 'Añadir a la cola' }).click();
  await m.page.getByRole('button', { name: /^Cola/ }).click();
  await expect(m.page.locator('[data-testid="queue-job"][data-state="done"]')).toHaveCount(1, { timeout: 180000 });
  expect(existsSync(path.join(dir, 'entrevista (limpio 2).wav')), 'a second clean-up never overwrites the first').toBe(true);
  await m.page.keyboard.press('Escape');
});

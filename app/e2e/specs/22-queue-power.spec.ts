import { expect, test } from '@playwright/test';
import { existsSync, mkdirSync, readFileSync, readdirSync } from 'node:fs';
import path from 'node:path';
import { journey, Muninn } from '../lib/app';
import { runDir } from '../lib/env';
import { probe } from '../lib/media-tools';

/** Job queue, time estimate and «apagar al terminar». The power call is faked (MUNINN_FAKE_POWER): this machine never goes down. */
const fake = path.join(runDir(), '22-queue-power', 'fake-power.log');
const j = journey({ name: '22-queue-power', env: { MUNINN_FAKE_POWER: '1', MUNINN_FAKE_POWER_FILE: fake } }, (m) => m.openBaseProject().then(() => undefined));

const requests = (): string[] => (existsSync(fake) ? readFileSync(fake, 'utf8').trim().split('\n').filter(Boolean).map((l) => (JSON.parse(l) as { request: string }).request) : []);

test('the export dialog says how long it will take, one line per profile @smoke', async ({}, info) => {
  const m = j.m();
  const time = /^· Tardará (aprox\. )?(menos de un minuto|\d+ min|\d+ h( \d+ min)?)$/;
  for (const [steps, ids] of [[['En el móvil', 'En vertical'], ['mobile']], [['En YouTube'], ['youtube']], [['En este ordenador'], ['hq', 'small']]] as const) {
    await m.closeDialogs();
    await m.openExport(...steps);
    for (const id of ids) {
      await expect(m.page.getByTestId(`time-${id}`), id).toHaveText(time, { timeout: 20000 });
    }
  }
  await expect(m.page.getByRole('button', { name: 'Añadir a la cola' })).toBeVisible();
  await expect(m.page.getByRole('switch', { name: /Apagar el ordenador/ })).toBeVisible();
  await m.shot('export-time-and-power', info);
  await m.page.keyboard.press('Escape');
});

test('two exports in the queue both get made, then the countdown and «Apagar ya» ask for poweroff @smoke', async ({}, info) => {
  const m = j.m();
  const page = m.page;
  const dir = path.join(m.dir, 'queue-exports');
  mkdirSync(dir, { recursive: true });
  expect(requests()).toEqual([]);

  const enqueue = async (profile: RegExp, prefix: string, shutdown: boolean): Promise<void> => {
    await m.saveTo(dir, { prefix });
    const route = Muninn.exportSteps(profile);
    await m.openExport(...route.steps);
    if (route.radio) {
      await page.getByRole('radio', { name: route.radio }).click();
    }
    if (shutdown) {
      await page.getByRole('switch', { name: /Apagar el ordenador/ }).click();
      await expect(page.getByRole('radiogroup', { name: 'Qué hacer al terminar' }).or(page.getByRole('group', { name: 'Qué hacer al terminar' }))).toBeVisible();
    }
    await page.getByRole('button', { name: 'Añadir a la cola' }).click();
    await expect(page.getByText('Añadido a la cola').first()).toBeVisible();
    await page.waitForTimeout(500);
  };
  await enqueue(/Alta calidad/, 'q1-', true);
  await enqueue(/Para el móvil/, 'q2-', false);

  // The queue lives in «Exportar»: the button counts the jobs and the first screen opens them.
  await expect(page.getByTestId('export-queue-count')).toHaveText(/^[12]$/);
  await expect(page.getByRole('button', { name: /^Exportar, [12] trabajos? en la cola$/ })).toBeVisible();
  await m.openExport();
  await page.getByTestId('export-queue-entry').click();
  const jobs = page.getByRole('dialog').getByTestId('queue-job');
  await expect(jobs).toHaveCount(2);
  await expect(page.getByTestId('queue-total')).toContainText(/Total: (aprox\. )?/);
  await m.shot('queue-panel', info);

  // Both finish (one after the other), and only then the countdown opens.
  const failed = page.getByText('No ha podido hacerse');
  await expect(page.getByTestId('power-countdown').or(failed).first()).toBeVisible({ timeout: 600000 });
  await expect(failed, 'no export of the queue failed').toHaveCount(0);
  await expect(page.getByText(/El ordenador se apagará en \d+ segundos?/)).toBeVisible();
  // The safe choice is the highlighted, focused one: pressing Enter keeps the computer on.
  await expect(page.getByTestId('power-countdown').getByRole('button', { name: 'No apagar' })).toBeFocused();
  expect(requests(), 'nothing is requested during the countdown').toEqual([]);
  await m.shot('power-countdown', info);
  await page.getByRole('button', { name: 'Apagar ya' }).click();
  await expect.poll(requests, { timeout: 15000 }).toEqual(['poweroff']);
  // The fake call does not stop the machine: the box goes away by itself a few seconds later.
  await expect(page.getByTestId('power-countdown')).toHaveCount(0, { timeout: 15000 });

  const files = readdirSync(dir);
  const first = files.find((f) => f.startsWith('q1-') && f.endsWith('.mp4'));
  const second = files.find((f) => f.startsWith('q2-') && f.endsWith('.mp4'));
  expect(first, 'the first export exists').toBeTruthy();
  expect(second, 'the second export exists').toBeTruthy();
  expect(probe(path.join(dir, first!)).video).toMatchObject({ width: 1920, height: 1080 });
  expect(probe(path.join(dir, second!)).video).toMatchObject({ width: 1080, height: 1920 });

  // Both show as done in the panel, and the measured speed is remembered for the next estimate.
  await expect(page.locator('[data-testid="queue-job"][data-state="done"]')).toHaveCount(2);
  expect(existsSync(path.join(m.dir, 'profile', 'timings.json')), 'timings.json written').toBe(true);
  expect(existsSync(path.join(m.dir, 'profile', 'queue.json')), 'queue.json written').toBe(true);
  await page.keyboard.press('Escape');
});

test('cancelling the countdown after a direct export keeps the computer on', async ({}, info) => {
  const m = j.m();
  const page = m.page;
  const dir = path.join(m.dir, 'direct-export');
  mkdirSync(dir, { recursive: true });
  const before = requests();
  await m.saveTo(dir, { prefix: 'd-' });
  await m.openExport('En este ordenador');
  // The first queue job measured 1080p H.264 on this machine: the same settings no longer say «aprox.» (a short film says «menos de un minuto»).
  await expect(page.getByTestId('time-hq')).toHaveText(/^· Tardará (unos \d+ min|menos de un minuto)$/, { timeout: 20000 });
  await page.getByRole('radio', { name: /Alta calidad/ }).click();
  await page.getByRole('switch', { name: /Apagar el ordenador/ }).click();
  await page.getByRole('button', { name: 'Guardar película…' }).click();
  await expect(page.getByTestId('power-countdown')).toBeVisible({ timeout: 600000 });
  await m.shot('power-countdown-direct', info);
  await page.getByTestId('power-countdown').getByRole('button', { name: 'No apagar' }).click();
  await expect(page.getByTestId('power-countdown')).toHaveCount(0);
  await page.waitForTimeout(1500);
  expect(requests(), 'cancelling asks for nothing').toEqual(before);
  expect(readdirSync(dir).some((f) => f.startsWith('d-') && f.endsWith('.mp4'))).toBe(true);
});

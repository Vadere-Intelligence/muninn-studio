import { expect, test } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';

/** Bulk editing: Ctrl+A, one transition (or a cut) for many scenes, and the camera of many photos at once. */
const j = journey({ name: '20-bulk' }, (m) => m.openBaseProject().then(() => undefined));

test.describe('bulk editing', () => {
  test('Ctrl+A selects every scene and one transition goes to all of them @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().first().click();
    await page.keyboard.press('Control+A');
    const total = m.visualTrack().length;
    await expect(page.getByText(`${total} escenas`).first()).toBeVisible();
    await expect(page.getByText(/transiciones · \d+ (distintas|distinta)/).first()).toBeVisible();

    await page.getByRole('button', { name: 'Elegir una' }).click();
    const first = page.getByRole('group', { name: 'Transiciones' }).locator('button[data-transition]').first();
    const label = (await first.getAttribute('aria-label'))!;
    await first.click();
    await m.settle();
    const clips = m.visualTrack();
    const withTransition = clips.slice(0, -1);
    expect(new Set(withTransition.map((c) => c.transition.name)).size).toBe(1);
    expect(withTransition.every((c) => c.transition.locked === true)).toBe(true);
    expect(clips[clips.length - 1].transition ?? null).toBeNull();
    await expect(page.getByText(/transiciones · 1 distinta/).first()).toBeVisible();
    expect(label.length).toBeGreaterThan(0);
    await m.shot('bulk-all-one', info);

    // random ones differ from their neighbours
    await page.getByRole('button', { name: 'Aleatorias' }).click();
    await m.settle();
    const names = m.visualTrack().slice(0, -1).map((c) => c.transition.name);
    for (let i = 1; i < names.length; i++) {
      expect(names[i]).not.toBe(names[i - 1]);
    }
  });

  test('selected scenes are marked clearly: veil, white line and a ✓ on each one', async ({}, info) => {
    const m = j.m();
    // the mark is of the timeline, where the thumbnails are side by side
    await m.page.getByRole('tab', { name: 'Línea de tiempo' }).click();
    const scenes = m.page.locator('[data-scene][aria-label^="Escena "]');
    await scenes.nth(0).click();
    await scenes.nth(2).click({ modifiers: ['Shift'] });
    for (const i of [0, 1, 2]) {
      await expect(scenes.nth(i)).toHaveAttribute('aria-pressed', 'true');
      await expect(scenes.nth(i).locator('[data-selected-mark]'), `scene ${i + 1} carries the selection mark`).toHaveCount(1);
    }
    await expect(scenes.nth(3).locator('[data-selected-mark]'), 'an unselected scene has none').toHaveCount(0);
    await m.shot('selection-marked', info);
    await m.page.getByRole('tab', { name: 'Escenas' }).click();
  });

  test('«Sin transición» makes hard cuts of the selection', async () => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(0).click();
    await m.tiles().nth(2).click({ modifiers: ['Shift'] });
    await page.getByRole('button', { name: /Sin transición/ }).click();
    await m.settle();
    const clips = m.visualTrack();
    for (const c of clips.slice(0, 3)) {
      expect(c.transition.duration).toBe(0);
      expect(c.transition.locked).toBe(true);
    }
    expect(clips[3].transition.duration).not.toBe(0);
  });

  test('camera «Sin movimiento» for the selected photos', async () => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(0).click();
    await m.tiles().nth(1).click({ modifiers: ['Shift'] });
    await page.getByRole('button', { name: 'Sin movimiento' }).click();
    await m.settle();
    const clips = m.visualTrack();
    for (const c of clips.slice(0, 2).filter((x) => x.kind === 'photo')) {
      expect(c.kenBurns ?? null).toBeNull();
    }
    await page.getByRole('button', { name: 'Automático' }).click();
    await m.settle();
    expect(m.visualTrack().slice(0, 2).some((c) => c.kind === 'photo' && c.kenBurns)).toBe(true);
  });

  test('«Aplicar a todas» copies one transition to the whole film', async () => {
    const m = j.m();
    const page = m.page;
    await m.chips().first().click();
    await page.getByRole('button', { name: 'Aplicar a todas' }).click();
    await m.settle();
    const clips = m.visualTrack();
    const t0 = clips[0].transition;
    for (const c of clips.slice(0, -1)) {
      expect(c.transition.name).toBe(t0.name);
      expect(c.transition.duration).toBe(t0.duration);
      expect(c.transition.locked).toBe(true);
    }
  });

  test('the multi-scene panel looks right in both themes', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.size(1280, 800);
    await m.tiles().first().click();
    await page.keyboard.press('Control+A');
    for (const theme of ['light', 'dark'] as const) {
      await m.theme(theme);
      await page.waitForTimeout(800);
      await page.getByText('Movimiento de cámara').first().scrollIntoViewIfNeeded();
      const file = await m.shot(`bulk-panel-${theme}`, info);
      if (process.env.E2E_SHOTS) {
        mkdirSync(process.env.E2E_SHOTS, { recursive: true });
        copyFileSync(file, path.join(process.env.E2E_SHOTS, `bulk-panel-${theme}.png`));
      }
    }
  });
});

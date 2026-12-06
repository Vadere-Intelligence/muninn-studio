import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { copyFileSync, existsSync, mkdirSync, readFileSync, statSync } from 'node:fs';
import path from 'node:path';
import { journey, type Muninn } from '../lib/app';

/**
 * «Fotolibro (PDF)»: the film becomes a print-ready PDF. The spec lays the book out, looks at the spreads (dark and light), asks for another layout,
 * takes a photo out, saves the PDF and reads it back (the page count is even, the size is the trim plus the bleed), then makes a case booklet
 * (a multiple of 4 pages). With E2E_PHOTOBOOK_PROJECT the spec opens that project instead of the base film; with E2E_REVIEW_DIR the screenshots are copied there.
 */
const j = journey({ name: '42-photobook' }, async (m) => {
  const own = process.env.E2E_PHOTOBOOK_PROJECT;
  if (own && existsSync(own)) {
    const dest = path.join(m.projectsDir, 'photobook.muninn.json');
    copyFileSync(own, dest);
    await m.openProject(dest);
  } else {
    await m.openBaseProject();
  }
});

function keep(file: string, name: string): void {
  const dir = process.env.E2E_REVIEW_DIR;
  if (dir) {
    mkdirSync(dir, { recursive: true });
    copyFileSync(file, path.join(dir, name));
  }
}

const tabs = (page: Page) => page.getByRole('radiogroup', { name: 'Formato' });

async function openTab(m: Muninn): Promise<void> {
  await m.page.getByRole('button', { name: 'Exportar' }).click();
  await m.page.waitForTimeout(600);
  await tabs(m.page).getByRole('radio', { name: 'Fotolibro' }).click();
}

async function pageCount(page: Page): Promise<number> {
  const text = await page.getByText(/^\d+ páginas? · /).first().innerText();
  return Number(/^(\d+)/.exec(text)![1]);
}

async function layOut(m: Muninn): Promise<void> {
  await m.page.getByRole('button', { name: 'Maquetar las páginas' }).click();
  await expect(m.page.getByTestId('photobook-spread').first()).toBeVisible({ timeout: 240000 });
  // every spread gets its picture from the server
  await expect.poll(async () => m.page.getByTestId('photobook-spread').locator('img').count(), { timeout: 240000 }).toBeGreaterThanOrEqual(3);
  await m.page.waitForTimeout(1500);
}

/** The PDF pages of a file written by Skia (page objects are plain text) and the size of the first, in points. */
function readPdf(file: string): { pages: number; width: number; height: number } {
  const text = readFileSync(file).toString('latin1');
  expect(text.startsWith('%PDF-')).toBe(true);
  const pages = (text.match(/\/Type\s*\/Page[^s]/g) ?? []).length;
  const box = /\/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]/.exec(text)!;
  return { pages, width: Number(box[1]), height: Number(box[2]) };
}

test.describe('Photobook', () => {
  test('lays the film out in spreads @smoke', async ({}, info) => {
    const m = j.m();
    // the editor header at the smallest supported window keeps «Carátulas» and «Exportar» visible
    await m.size(1280, 720);
    for (const t of ['dark', 'light'] as const) {
      await m.theme(t);
      await expect(m.page.getByRole('button', { name: 'Carátulas' })).toBeInViewport();
      await expect(m.page.getByRole('button', { name: 'Exportar' })).toBeInViewport();
      keep(await m.shot(`editor-header-${t}-1280x720`, info), `editor-header-${t}-1280x720.png`);
    }
    await m.theme('dark');
    await m.size(1600, 1000);
    await openTab(m);
    await expect(m.page.getByRole('heading', { name: 'Fotolibro (PDF)' })).toBeVisible();
    await m.theme('dark');
    keep(await m.shot('photobook-options-dark', info), 'photobook-options-dark.png');
    await m.theme('light');
    keep(await m.shot('photobook-options-light', info), 'photobook-options-light.png');
    await m.size(1280, 720);
    await m.page.waitForTimeout(600);
    for (const t of ['dark', 'light'] as const) {
      await m.theme(t);
      await expect(m.page.getByRole('button', { name: 'Maquetar las páginas' })).toBeInViewport();
      keep(await m.shot(`photobook-options-${t}-1280x720`, info), `photobook-options-${t}-1280x720.png`);
    }
    await m.size(1600, 1000);
    await m.theme('dark');
    await layOut(m);
    const pages = await pageCount(m.page);
    expect(pages % 2, 'an even number of pages').toBe(0);
    await m.theme('dark');
    keep(await m.shot('photobook-spreads-dark', info), 'photobook-spreads-dark.png');
    await m.theme('light');
    keep(await m.shot('photobook-spreads-light', info), 'photobook-spreads-light.png');
    // the same panel at 1280x720: the spreads and the footer actions fit without a sideways scroll
    await m.size(1280, 720);
    await m.page.waitForTimeout(800);
    for (const t of ['dark', 'light'] as const) {
      await m.theme(t);
      await expect(m.page.getByRole('button', { name: 'Guardar PDF' })).toBeInViewport();
      expect(await m.page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
      keep(await m.shot(`photobook-spreads-${t}-1280x720`, info), `photobook-spreads-${t}-1280x720.png`);
    }
    await m.theme('dark');
    await m.size(1600, 1000);
  });

  test('another layout, a swap and a removed photo keep the count even', async () => {
    const m = j.m();
    const page = m.page;
    const before = await pageCount(page);
    await page.getByRole('button', { name: /Probar otra distribución/ }).first().click();
    await page.waitForTimeout(1200);
    expect(await pageCount(page)).toBe(before);
    const first = page.getByRole('button', { name: /^Foto de la página/ });
    await first.nth(0).click();
    await expect(page.getByRole('button', { name: /elegida/ })).toHaveCount(1);
    await first.nth(1).click();
    await page.waitForTimeout(1200);
    await page.getByTestId('photobook-spread').nth(2).hover();
    await page.getByRole('button', { name: 'Quitar esta foto del libro' }).first().click({ force: true });
    await page.waitForTimeout(1500);
    const after = await pageCount(page);
    expect(after % 2).toBe(0);
    expect(after).toBeLessThanOrEqual(before);
  });

  test('saves a PDF with the bleed and an even page count', async ({}, info) => {
    const m = j.m();
    const dir = path.join(m.dir, 'exports');
    mkdirSync(dir, { recursive: true });
    await m.saveTo(dir, { as: 'fotolibro.pdf' });
    const wanted = await pageCount(m.page);
    await m.page.getByRole('button', { name: 'Guardar PDF' }).click();
    await expect(m.page.getByRole('heading', { name: 'Fotolibro listo' })).toBeVisible({ timeout: 300000 });
    const file = path.join(dir, 'fotolibro.pdf');
    expect(statSync(file).size).toBeGreaterThan(20000);
    const pdf = readPdf(file);
    expect(pdf.pages).toBe(wanted);
    // A4 landscape plus 3 mm of bleed on every side, in points
    expect(pdf.width).toBeCloseTo(((297 + 6) / 25.4) * 72, 0);
    expect(pdf.height).toBeCloseTo(((210 + 6) / 25.4) * 72, 0);
    await m.shot('photobook-done', info);
    await m.page.getByRole('button', { name: 'Hacer otro' }).click();
  });

  test('makes a booklet for a CD case with a multiple of 4 pages @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('radio', { name: 'Libreto para la caja' }).click();
    await m.page.getByRole('radio', { name: 'CD', exact: true }).click();
    await layOut(m);
    expect((await pageCount(m.page)) % 4).toBe(0);
    keep(await m.shot('photobook-booklet', info), 'photobook-booklet.png');
    await m.page.keyboard.press('Escape');
  });
});

import { expect, test } from '@playwright/test';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, frameDiff, probe } from '../lib/media-tools';

/** Texts: template picker, direct editing in the preview, drag and resize, chapter captions, credits; the export proves the text is drawn. */
const j = journey({ name: '03-text' }, (m) => m.openBaseProject().then(() => undefined));
let baseline = '';

test.describe('texts', () => {
  test('baseline export without texts @smoke', async () => {
    baseline = await j.m().exportMp4(/Alta calidad/, 'text-before');
    expect(probe(baseline).video?.width).toBe(1920);
  });

  test('Añadir > Texto opens the template picker with the whole library @smoke', async ({}, info) => {
    const m = j.m();
    await m.seek(7, 1200);
    await m.addMenu(/^Texto/);
    await m.page.waitForTimeout(900);
    await m.shot('text-picker', info);
    const styles = m.page.getByRole('button', { name: /^Estilo / });
    expect(await styles.count(), 'the template library').toBeGreaterThanOrEqual(20);
    await m.page.getByRole('button', { name: 'Estilo Tercio clásico' }).click();
    await m.settle();
    // the example of the template («Gijón · 12 de agosto de 2025») never goes into the film: the text starts with the scene's own place and
    // date (or empty), and the keyboard is already in it with everything selected, so typing replaces it
    expect(JSON.stringify(m.project().films[0].textItems ?? [])).not.toContain('Gijón');
    await expect(m.page.getByRole('textbox', { name: 'Texto', exact: true })).toBeFocused();
    await m.page.keyboard.type('Nuestro verano');
    await expect.poll(() => JSON.stringify(m.project().films[0].textItems), { timeout: 10000 }).toContain('Nuestro verano');
    await m.settle();
    await expect(m.page.getByRole('button', { name: /^Texto: / }).first()).toBeVisible({ timeout: 20000 });
    await m.seek((await m.time()) + 1.0);
    await m.shot('text-added', info);
    expect(m.project().films[0].textItems?.length ?? 0).toBeGreaterThanOrEqual(1);
  });

  test('edit the text in place in the preview @smoke', async ({}, info) => {
    const m = j.m();
    const box = m.page.getByRole('button', { name: /^Texto: / }).first();
    await box.dblclick();
    const area = m.page.getByRole('textbox', { name: 'Escribe el texto' });
    await area.fill('Gijón\nVerano de 2026');
    await m.page.keyboard.press('Enter');
    await m.settle();
    await expect.poll(() => JSON.stringify(m.project().films[0].textItems)).toContain('Gijón');
    await m.shot('text-edited', info);
  });

  test('drag the text and stretch it with the corner handle', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const before = JSON.stringify(m.project().films[0].textItems);
    const b = (await page.getByRole('button', { name: /^Texto: / }).first().boundingBox())!;
    await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2);
    await page.mouse.down();
    await page.mouse.move(b.x + b.width / 2 - 20, b.y - 120, { steps: 10 });
    await page.mouse.up();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.project().films[0].textItems)).not.toEqual(before);
    await m.shot('text-moved', info);
    const afterMove = JSON.stringify(m.project().films[0].textItems);
    const handle = page.getByRole('slider', { name: 'Cambiar el tamaño del texto' });
    const hb = (await handle.boundingBox())!;
    await page.mouse.move(hb.x + 8, hb.y + 8);
    await page.mouse.down();
    await page.mouse.move(hb.x + 40, hb.y + 36, { steps: 8 });
    await page.mouse.up();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.project().films[0].textItems)).not.toEqual(afterMove);
    await m.shot('text-resized', info);
  });

  test('change the style of an existing text @smoke', async ({}, info) => {
    const m = j.m();
    await m.moreOptions();
    await m.page.getByRole('button', { name: 'Cambiar el estilo' }).click();
    await m.page.waitForTimeout(800);
    await m.page.getByRole('button', { name: 'Estilo Gran título' }).click();
    await m.settle();
    await m.shot('text-restyled', info);
    await expect.poll(() => JSON.stringify(m.project().films[0].textItems)).toMatch(/"template":\s*"big-title"/);
  });

  test('chapter captions and credits from the film settings @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: /Ajustes/ }).click();
    await page.waitForTimeout(500);
    await m.settingsFold('Rótulos y créditos');
    await page.getByRole('switch', { name: 'Lugar y fecha en cada capítulo' }).click();
    await m.settle();
    await page.getByRole('switch', { name: 'Créditos al final' }).click();
    await m.settle();
    await page.getByLabel('Tus líneas de los créditos').fill('Gracias a todos\nFotos: la familia');
    await page.getByLabel('Tus líneas de los créditos').blur();
    await m.settle();
    await page.locator('aside').evaluate((el) => {
      const sc = el.querySelector('div.overflow-y-auto');
      if (sc) {
        sc.scrollTop = 700;
      }
    });
    await m.shot('settings-text', info);
    const film = m.project().films[0];
    expect(film.autoText.chapterCaptions).toBe(true);
    expect(film.autoText.credits.enabled).toBe(true);
    await page.keyboard.press('Escape');
  });

  test('the export draws the title, the captions and the credits @smoke', async ({}, info) => {
    const m = j.m();
    const file = await m.exportMp4(/Alta calidad/, 'text-after');
    const plan = await m.plan();
    const frames = (n: string) => path.join(m.dir, 'frames', `${n}.png`);
    const mine = plan.texts.find((t) => t.text.includes('Gijón'));
    expect(mine, 'the title is in the render plan').toBeTruthy();
    const mid = mine!.at + Math.min(mine!.len / 2, 1.2);
    const withText = frameAt(file, mid, { png: frames('with-title') });
    const without = frameAt(baseline, mid, { png: frames('without-title') });
    info.annotations.push({ type: 'title-diff', description: String(frameDiff(withText, without).toFixed(2)) });
    expect(frameDiff(withText, without), 'the title changes the picture').toBeGreaterThan(1.5);
    // credits roll over the end of the film: the picture differs from the film without them
    const pf = probe(file);
    const credits = plan.texts.find((t) => t.id === 'credits' || /Gracias a todos/.test(t.text));
    expect(credits, 'credits are in the plan').toBeTruthy();
    const tc = Math.min(credits!.at + Math.min(2.5, credits!.len / 2), pf.duration - 0.5);
    const cf = frameAt(file, tc, { png: frames('credits') });
    const cb = frameAt(baseline, Math.min(tc, probe(baseline).duration - 0.5));
    expect(frameDiff(cf, cb), 'credits change the picture').toBeGreaterThan(1.5);
    expect(pf.audio, 'the audio is kept').toBeTruthy();
  });
});

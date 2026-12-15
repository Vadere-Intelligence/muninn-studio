import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/**
 * Title and caption suggestions: the opening-slide title, the chapter names and a caption for a scene. The suggestions work from the places and
 * dates of the trip photos even without the optional description model; with it they also look at what each photo shows (that part skips without it).
 */
const j = journey({ name: '27-ai-titles' }, async (m) => {
  await m.createProject(m.media.trip, [m.media.songs[1]]);
});

const BANNED = /inolvidable|mágic|momentos únicos|increíble|especial/i;

test.describe('suggested titles', () => {
  test('opening slide: three options, nothing applied until one is picked @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.openCover();
    await page.waitForTimeout(500);
    const before = m.project().films[0].intro?.place;
    await page.getByRole('button', { name: 'Sugerir un título' }).click();
    const list = page.getByRole('list', { name: 'Sugerencias' });
    await expect(list.getByRole('button')).toHaveCount(3, { timeout: 120000 });
    const texts = await list.getByRole('button').allInnerTexts();
    for (const t of texts) {
      expect(t).not.toMatch(BANNED);
    }
    expect(m.project().films[0].intro?.place).toBe(before);
    await m.shot('ai-title-options', info);

    await page.getByRole('button', { name: 'Otra sugerencia' }).click();
    await expect.poll(async () => (await list.getByRole('button').allInnerTexts()).join('|')).not.toBe(texts.join('|'));

    const chosen = (await list.getByRole('button').first().innerText()).trim();
    await list.getByRole('button').first().click();
    await m.settle();
    await expect.poll(() => m.project().films[0].intro?.place).toBe(chosen);
    await m.shot('ai-title-applied', info);
  });

  test('chapter names are offered and applied one at a time', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: /Ajustes/ }).click();
    await page.waitForTimeout(500);
    await m.settingsFold('Rótulos y créditos');
    const chapters = m.project().films[0].chapters as { title: string }[];
    test.skip(chapters.length < 2, 'the film has a single chapter');
    await page.getByRole('button', { name: 'Sugerir nombres' }).click();
    const list = page.getByRole('list', { name: 'Sugerencias' });
    await expect(list.getByRole('button').first()).toBeVisible({ timeout: 120000 });
    await m.shot('ai-chapter-options', info);
    const chosen = (await list.getByRole('button').first().innerText()).trim();
    await list.getByRole('button').first().click();
    await m.settle();
    await expect.poll(() => (m.project().films[0].chapters as { title: string }[])[0]?.title).toBe(chosen);
  });

  test('a caption for a scene, from what the photo shows', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.seek(7, 1200);
    await m.addMenu(/^Texto/);
    await page.waitForTimeout(900);
    await page.getByRole('button', { name: 'Estilo Tercio clásico' }).click();
    await m.settle();
    // the text starts with the place and the date of the scene, or empty where the scene has none (and then nothing is drawn yet)
    await expect(page.getByRole('textbox', { name: 'Texto', exact: true })).toBeFocused();
    await page.getByRole('button', { name: 'Sugerir', exact: true }).click();
    const list = page.getByRole('list', { name: 'Sugerencias' });
    if (!(await m.hasPart('captions'))) {
      await expect(page.getByText('Las ideas salen solo del lugar'), 'the panel says what is missing').toBeVisible({ timeout: 60000 });
      test.skip(true, 'the photo description model is not installed here');
    }
    await expect(list.getByRole('button').first()).toBeVisible({ timeout: 240000 });
    await m.shot('ai-photo-caption', info);
    const chosen = (await list.getByRole('button').first().innerText()).trim();
    await list.getByRole('button').first().click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.project().films[0].textItems)).toContain(chosen);
  });
});

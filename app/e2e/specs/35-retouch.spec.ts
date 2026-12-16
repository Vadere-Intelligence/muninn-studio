import { test } from '@playwright/test';
import type { Locator } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { Muninn } from '../lib/app';

/**
 * Review material of «Retoque»: the retouch fold, the healing window and the histogram, in English and Spanish, dark and light, in a narrow window.
 * Only runs with E2E_RETOUCH_SHOTS=<folder>; the pictures are copied there as <language>-<screen>-<theme>.png.
 */
const out = process.env.E2E_RETOUCH_SHOTS;
test.skip(!out, 'set E2E_RETOUCH_SHOTS=<folder> to take the retouch screenshots');

const TEXT = {
  en: { scene: 'Scene', chooseFolder: 'Choose the photo folder', mySongs: 'My songs', dragSongs: 'Drag your songs here', create: /Create film/, preview: 'Film preview', saved: 'Saved', more: 'More', look: 'Look', retouch: /^Retouch/, histogram: /^Histogram/, skip: 'Skip', board: 'Scenes' },
  es: { scene: 'Escena', chooseFolder: 'Elegir la carpeta de fotos', mySongs: 'Mis canciones', dragSongs: 'Arrastra tus canciones aquí', create: /Crear película/, preview: 'Vista previa de la película', saved: 'Guardado', more: 'Más', look: 'Aspecto', retouch: /^Retoque/, histogram: /^Histograma/, skip: 'Saltar', board: 'Escenas' },
} as const;

for (const lang of ['en', 'es'] as const) {
  test(`retouch screens in ${lang}`, async ({}, info) => {
    const t = TEXT[lang];
    const tiles = (): Locator => m.page.locator(`[aria-label^="${t.scene} "][aria-pressed]`);
    const m = await Muninn.launch({ name: `35-retouch-${lang}`, lang, width: 980, height: 860 });
    const keep = async (screen: string): Promise<void> => {
      for (const theme of ['dark', 'light'] as const) {
        await m.theme(theme);
        const file = await m.shot(`${lang}-${screen}-${theme}`, info);
        mkdirSync(out!, { recursive: true });
        copyFileSync(file, path.join(out!, `${lang}-${screen}-${theme}.png`));
      }
    };
    try {
      await m.passCheck();
      await m.page.waitForTimeout(800);
      await m.setDialogs({ folder: m.media.short, songs: m.media.songs });
      await m.page.getByRole('button', { name: t.chooseFolder }).click();
      await m.page.getByRole('radio', { name: t.mySongs }).click();
      await m.page.getByText(t.dragSongs).click();
      await m.page.waitForTimeout(1500);
      await m.page.getByRole('button', { name: t.create }).click();
      await m.waitEditorLang(t.preview, t.skip, t.board);
      await m.settle(240000, t.saved);
      await tiles().first().click();
      await m.page.waitForTimeout(800);

      await m.page.getByRole('tab', { name: t.look, exact: true }).click();
      await m.page.getByRole('button', { name: t.histogram }).click();
      await m.page.getByTestId('histogram-panel').waitFor({ timeout: 15000 });
      await m.page.getByTestId('histogram-warn').click();
      await m.page.waitForTimeout(1200);
      await keep('histogram');

      await m.page.getByRole('tab', { name: t.more, exact: true }).click();
      await m.page.getByRole('button', { name: t.retouch }).click();
      await m.page.getByTestId('retouch-panel').waitFor({ timeout: 15000 });
      const models = await m.page.evaluate(async () => (await window.muninn.call('retouch.info', {}, 9004)) as { portrait: boolean });
      if (models.portrait) {
        await m.page.getByTestId('portrait-switch').click();
        await m.page.getByTestId('portrait-more').click();
      }
      await m.page.waitForTimeout(600);
      await keep('panel');

      await m.page.getByTestId('spot-open').click();
      const stage = m.page.getByTestId('spot-stage');
      await stage.waitFor({ timeout: 30000 });
      await m.page.waitForTimeout(1000);
      const b = (await stage.boundingBox())!;
      await m.page.mouse.click(b.x + b.width * 0.5, b.y + b.height * 0.5);
      await m.page.waitForTimeout(2500);
      await keep('dialog');
    } finally {
      await m.close();
    }
  });
}

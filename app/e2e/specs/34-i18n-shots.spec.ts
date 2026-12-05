import { test } from '@playwright/test';
import type { Locator } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { Muninn } from '../lib/app';

/**
 * Review material: the main screens in English and Spanish, dark and light (start, editor, export dialog, settings, erase editor).
 * Only runs with E2E_I18N_SHOTS=<folder>; the pictures are copied there as <language>-<screen>-<theme>.png.
 */
const out = process.env.E2E_I18N_SHOTS;
test.skip(!out, 'set E2E_I18N_SHOTS=<folder> to take the language screenshots');

const TEXT = {
  en: { scene: 'Scene', chooseFolder: 'Choose the photo folder', mySongs: 'My songs', dragSongs: 'Drag your songs here', create: /Create film/, preview: 'Film preview', saved: 'Saved', settings: 'Settings', export: 'Export', more: 'More', erase: /^Remove objects/, board: 'Storyboard', skip: 'Skip' },
  es: { scene: 'Escena', chooseFolder: 'Elegir la carpeta de fotos', mySongs: 'Mis canciones', dragSongs: 'Arrastra tus canciones aquí', create: /Crear película/, preview: 'Vista previa de la película', saved: 'Guardado', settings: 'Ajustes', export: 'Exportar', more: 'Más', erase: /^Borrar objetos/, board: 'Guion gráfico', skip: 'Saltar' },
} as const;

for (const lang of ['en', 'es'] as const) {
  test(`screens in ${lang}`, async ({}, info) => {
    const t = TEXT[lang];
    const tiles = (): Locator => m.page.locator(`[aria-label^="${t.scene} "][aria-pressed]`);
    const m = await Muninn.launch({ name: `34-shots-${lang}`, lang, width: 1280, height: 800 });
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
      await keep('start');
      // the film is made through the start screen in the language under review (texts of the pickers and the dialogs follow it)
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
      await keep('editor');
      await m.page.getByRole('button', { name: t.settings, exact: true }).click();
      await m.page.waitForTimeout(600);
      await keep('settings');
      await m.page.keyboard.press('Escape');
      await m.page.getByRole('button', { name: t.export, exact: true }).click();
      await m.page.waitForTimeout(900);
      await keep('export');
      await m.page.keyboard.press('Escape');
      await tiles().first().click();
      await m.page.getByRole('tab', { name: t.more, exact: true }).click();
      const erase = m.page.getByRole('button', { name: t.erase });
      if ((await erase.count()) > 0) {
        await erase.click();
        const open = m.page.getByTestId('erase-open');
        await open.waitFor({ timeout: 15000 });
        await m.page.waitForTimeout(2500);
        await keep('erase-panel');
        if (await open.isEnabled()) {
          await open.click();
          await m.page.getByTestId('erase-stage').waitFor({ timeout: 30000 });
          await m.page.waitForTimeout(800);
          await keep('erase');
        }
      }
    } finally {
      await m.close();
    }
  });
}

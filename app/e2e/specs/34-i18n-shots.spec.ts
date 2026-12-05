import { test } from '@playwright/test';
import { copyFileSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { Muninn } from '../lib/app';
import { baseProject } from '../lib/env';

/**
 * Review material: the main screens in English and Spanish, dark and light (start, editor, export dialog, settings, erase editor).
 * Only runs with E2E_I18N_SHOTS=<folder>; the pictures are copied there as <language>-<screen>-<theme>.png.
 */
const out = process.env.E2E_I18N_SHOTS;
test.skip(!out, 'set E2E_I18N_SHOTS=<folder> to take the language screenshots');

const TEXT = {
  en: { settings: 'Settings', export: 'Export', more: 'More', erase: /^Remove objects/, board: 'Storyboard', skip: 'Skip' },
  es: { settings: 'Ajustes', export: 'Exportar', more: 'Más', erase: /^Borrar objetos/, board: 'Guion gráfico', skip: 'Saltar' },
} as const;

for (const lang of ['en', 'es'] as const) {
  test(`screens in ${lang}`, async ({}, info) => {
    const t = TEXT[lang];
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
      await m.setDialogs({ folder: m.media.bw, songs: [m.media.songs[1]] });
      const project = path.join(m.projectsDir, 'shots.muninn.json');
      copyFileSync(baseProject(), project);
      await m.openProject(project);
      await m.tiles().first().click();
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
      await m.tiles().first().click();
      await m.page.getByRole('tab', { name: t.more, exact: true }).click();
      const erase = m.page.getByRole('button', { name: t.erase });
      if ((await erase.count()) > 0) {
        await erase.click();
        await m.page.waitForTimeout(1200);
        await keep('erase');
      }
    } finally {
      await m.close();
    }
  });
}

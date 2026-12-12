import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { journey } from '../lib/app';

/**
 * The same main path as 00-create, in English (MUNINN_LANG=en): check screen, start screen, folder, music, create the film, the editor and the
 * export dialog. Every other spec runs forced to Spanish; this one asserts English texts and that no Spanish is left on those screens.
 */
const j = journey({ name: '33-english', firstRun: true, lang: 'en' });

/** Spanish words that never belong on an English screen (the person's own file and song names are not matched by these). */
const SPANISH = /\b(Elegir|Elige|Crear|película|películas|Cancelar|Guardar|Ajustes|Exportar|Añadir|Quitar|Borrar|Cerrar|Aceptar|Siguiente|Abrir|Empezar|Todo listo|fotos|vídeos|canciones|Tus|Mis|Música|Cargando|Buscando|Portada|Escena|Escenas|Guion|Calidad|Transición|Vista previa)\b/;

async function expectNoSpanish(page: Page, where: string): Promise<void> {
  const text = await page.evaluate(() => document.body.innerText);
  const labels = await page.evaluate(() => [...document.querySelectorAll('[aria-label],[title],[placeholder],img[alt]')].map((e) => e.getAttribute('aria-label') ?? e.getAttribute('title') ?? e.getAttribute('placeholder') ?? e.getAttribute('alt') ?? '').join('\n'));
  const hits = `${text}\n${labels}`.split('\n').filter((line) => SPANISH.test(line));
  expect(hits, `Spanish left on ${where}`).toEqual([]);
  expect(`${text}\n${labels}`, `unresolved catalogue key on ${where}`).not.toMatch(/\b(common|start|editor|export|settings|timeline|inspector|music|audio|text|overlay|library|tools|misc|errors|main|data)\.[a-z][A-Za-z0-9]*\.[a-z][A-Za-z0-9.]*/);
}

test.describe('the app in English', () => {
  test('the document language, the check screen and the start screen are English @smoke', async ({}, info) => {
    const m = j.m();
    expect(await m.page.locator('html').getAttribute('lang')).toBe('en');
    await expect(m.page.getByRole('heading', { name: /All set/ })).toBeVisible();
    await m.shot('check-en', info);
    await expectNoSpanish(m.page, 'the check screen');
    await m.page.getByRole('button', { name: 'Get started' }).click();
    await expect(m.page.getByRole('heading', { name: /Your photos, made into a film/ })).toBeVisible();
    await expect(m.page.getByRole('button', { name: /Create film/ })).toBeDisabled();
    await m.shot('start-en', info);
    await expectNoSpanish(m.page, 'the start screen');
  });

  test('add photos and music, then the settings and the language selector @smoke', async ({}, info) => {
    const m = j.m();
    await m.setDialogs({ folder: m.media.short, songs: m.media.songs });
    await m.page.getByRole('button', { name: 'Choose the photo folder' }).click();
    await m.page.getByRole('radio', { name: 'My songs' }).click();
    await m.page.getByText('Drag your songs here').click();
    await expect(m.page.getByRole('button', { name: /Create film/ })).toBeEnabled({ timeout: 20000 });
    await m.shot('start-ready-en', info);
    await expectNoSpanish(m.page, 'the start screen with photos and music');

    await m.page.getByRole('button', { name: 'Settings', exact: true }).click();
    await expect(m.page.getByRole('heading', { name: 'How you want the film' })).toBeVisible();
    await m.shot('settings-en', info);
    await expectNoSpanish(m.page, 'the settings panel');
    await m.page.keyboard.press('Escape');
    // The language lives in the app's own preferences, reachable from every screen.
    await m.page.getByRole('button', { name: 'Muninn preferences' }).first().click();
    await expect(m.page.getByText('Idioma / Language')).toBeVisible();
    await m.shot('preferences-en', info);
    await expectNoSpanish(m.page, 'the preferences');

    // the language changes at once, with no restart, and back again
    await m.choose('Idioma / Language', /^Español$/);
    await expect(m.page.locator('html')).toHaveAttribute('lang', 'es');
    await expect(m.page.getByRole('dialog').getByRole('heading', { name: 'Preferencias de Muninn' })).toBeVisible();
    await m.shot('settings-switched-es', info);
    await m.choose('Idioma / Language', /^English$/);
    await expect(m.page.locator('html')).toHaveAttribute('lang', 'en');
    await m.page.keyboard.press('Escape');
    await expect(m.page.getByRole('button', { name: /Create film/ })).toBeEnabled();
  });

  test('create the film: analysis, editor and export dialog are English @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: /Create film/ }).click();
    await m.page.waitForTimeout(2500);
    await m.shot('analysis-en', info);
    await expectNoSpanish(m.page, 'the analysis screen');
    await m.page.getByLabel('Film preview').waitFor({ timeout: 900000 });
    await m.page.waitForTimeout(1500);
    const skip = m.page.getByRole('button', { name: 'Skip', exact: true });
    if ((await skip.count()) > 0) {
      await skip.click();
    }
    await m.page.getByRole('status').filter({ hasText: 'Saved' }).waitFor({ timeout: 240000 });
    await m.shot('editor-en', info);
    await expect(m.page.getByRole('button', { name: 'Export' })).toBeVisible();
    await expectNoSpanish(m.page, 'the editor');

    // the language lives in the app settings (the gear), not in the film settings
    await m.page.getByRole('button', { name: 'Settings', exact: true }).click();
    await expect(m.page.getByTestId('fold-language')).toHaveCount(0);
    await m.shot('film-settings-en', info);
    await expectNoSpanish(m.page, 'the film settings');
    await m.page.keyboard.press('Escape');

    await m.page.getByRole('button', { name: 'Export' }).click();
    await expect(m.page.getByRole('dialog').getByRole('heading', { name: 'Where will you watch it?' })).toBeVisible();
    await m.page.getByRole('button', { name: 'On this computer', exact: true }).click();
    await expect(m.page.getByRole('radio', { name: /High quality/ })).toBeVisible();
    await expect(m.page.getByRole('button', { name: 'Save film…' })).toBeVisible();
    await m.shot('export-en', info);
    await expectNoSpanish(m.page, 'the export dialog');
    await m.page.keyboard.press('Escape');
  });

  test('the engine speaks English too: an error from the engine is shown in English', async ({}, info) => {
    const m = j.m();
    const message = await m.page.evaluate(async () => {
      try {
        await window.muninn.call('project.open', { path: '/nonexistent/film.muninn.json' }, 990001);
        return '';
      } catch (e) {
        return String((e as Error).message);
      }
    });
    await info.attach('engine-error', { body: message, contentType: 'text/plain' });
    expect(message).not.toMatch(/[áéíóúñ¿¡]|\b(No se|No puede|Falta)\b/);
    expect(message.length).toBeGreaterThan(5);
  });
});

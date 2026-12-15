import { expect, test } from '@playwright/test';
import { existsSync, readdirSync, statSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, loudness, probe } from '../lib/media-tools';

/** Every way out that is not a disc: MP4 profiles (checked with ffprobe, loudness and a frame), GIF, still, picture sequence, sound alone, label and cover. */
const j = journey({ name: '07-exports' }, (m) => m.openBaseProject().then(() => undefined));

test.describe('MP4 profiles', () => {
  test('the export dialog opens on where the film will be watched @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.openExport();
    await m.shot('export-dialog', info);
    await expect(page.getByRole('dialog').getByRole('heading', { name: '¿Dónde la vas a ver?' })).toBeVisible();
    // Real buttons in a real list, named by their title (a screen reader hears «botón, En el móvil»).
    const home = page.getByTestId('export-menu-home');
    await expect(home.getByRole('listitem')).toHaveCount(6);
    for (const name of ['En este ordenador', 'En el móvil', 'En la tele', 'En YouTube', 'Imprimirla', 'Más opciones']) {
      await expect(home.getByRole('button', { name, exact: true }), name).toBeVisible();
    }
    await home.getByRole('button', { name: 'En el móvil', exact: true }).click();
    for (const name of ['Enviar por WhatsApp', 'Enviar por Telegram', 'En vertical, para historias']) {
      await expect(page.getByTestId('export-menu-phone').getByRole('button', { name, exact: true }), name).toBeVisible();
    }
    await page.getByRole('button', { name: 'Atrás' }).click();
    await home.getByRole('button', { name: 'En este ordenador', exact: true }).click();
    for (const [name, id] of [['Alta calidad', 'hq'], ['Más pequeño', 'small']] as const) {
      await expect(page.getByRole('radio', { name: new RegExp(name) }), name).toBeVisible();
      // Every choice says how big the file will be, in Spanish, before anything is exported.
      await expect(page.getByTestId(`size-${id}`), name).toHaveText(/^Ocupará unos [\d.,–]+( MB| GB)?(–[\d.,]+)? (MB|GB)$/, { timeout: 20000 });
    }
    // One stop for the group, arrows to choose: the focused row is not drawn as a second chosen one.
    await page.getByRole('radio', { name: /Alta calidad/ }).focus();
    await page.keyboard.press('ArrowDown');
    await expect(page.getByRole('radio', { name: /Más pequeño/ })).toHaveAttribute('aria-checked', 'true');
    await expect(page.getByRole('radio', { name: /Alta calidad/ })).toHaveAttribute('aria-checked', 'false');
    await page.keyboard.press('Escape');
    await expect(page.getByRole('button', { name: 'Exportar' }), 'focus goes back to the button that opened it').toBeFocused();
  });

  test('the dialog uses the window and keeps one size on every screen @smoke', async () => {
    const m = j.m();
    const page = m.page;
    const dialog = page.getByRole('dialog');
    const sizes: string[] = [];
    const measure = async (): Promise<string> => {
      // Wait until the box stops moving (open and screen animations) before measuring.
      let last = '';
      for (let i = 0; i < 20; i++) {
        await page.waitForTimeout(150);
        const b = (await dialog.boundingBox())!;
        const now = `${Math.round(b.x)},${Math.round(b.y)},${Math.round(b.width)},${Math.round(b.height)}`;
        if (now === last) {
          break;
        }
        last = now;
      }
      return last;
    };
    for (const steps of [[], ['En este ordenador'], ['En la tele', 'En un Blu-ray'], ['En el móvil', 'Enviar por WhatsApp'], ['Más opciones', 'Formato a medida']]) {
      await m.openExport(...steps);
      sizes.push(await measure());
      await page.keyboard.press('Escape');
      await page.waitForTimeout(300);
    }
    expect(new Set(sizes).size, `one size for every screen: ${sizes.join(' | ')}`).toBe(1);
    const [, , , h] = sizes[0]!.split(',').map(Number);
    expect(h, 'at 1280x720 the dialog takes the height of the window, not 640 px').toBeGreaterThan(660);
  });

  test('Alta calidad: H.264 1080p, AAC, -16 LUFS, a real picture @smoke', async ({}, info) => {
    const m = j.m();
    const file = await m.exportMp4(/Alta calidad/, 'hq');
    const p = probe(file);
    expect(p.video).toMatchObject({ codec: 'h264', width: 1920, height: 1080 });
    expect(p.video!.fps).toBeCloseTo(25, 0);
    expect(p.audio?.codec).toBe('aac');
    expect(Math.abs(p.duration - (await m.duration())), 'length matches the film').toBeLessThan(1.5);
    const lufs = loudness(file)!;
    expect(lufs).toBeGreaterThan(-19);
    expect(lufs).toBeLessThan(-13);
    const f = frameAt(file, p.duration / 2, { png: path.join(m.dir, 'frames', 'hq-mid.png') });
    expect(f.meanLuma, 'not a black frame').toBeGreaterThan(12);
    expect(f.stdLuma, 'a picture, not a flat colour').toBeGreaterThan(10);
    info.annotations.push({ type: 'size', description: `${(p.size / 1e6).toFixed(1)} MB, ${lufs} LUFS` });
  });

  test('Más pequeño: HEVC', async () => {
    const file = await j.m().exportMp4(/Más pequeño/, 'hevc');
    const p = probe(file);
    expect(p.video).toMatchObject({ codec: 'hevc', width: 1920, height: 1080 });
    expect(p.audio).toBeTruthy();
  });

  test('Para el móvil: vertical 1080x1920 @smoke', async () => {
    const m = j.m();
    const file = await m.exportMp4(/Para el móvil/, 'vertical');
    const p = probe(file);
    expect(p.video).toMatchObject({ codec: 'h264', width: 1080, height: 1920 });
    const f = frameAt(file, p.duration / 2, { png: path.join(m.dir, 'frames', 'vertical-mid.png') });
    expect(f.meanLuma).toBeGreaterThan(12);
  });

  test('Personalizado: 720p, 30 fps, HEVC, light quality', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.saveTo(path.join(m.dir, 'exports'), { prefix: 'custom-' });
    await m.openExport('Más opciones', 'Formato a medida');
    await page.waitForTimeout(500);
    await expect(page.getByTestId('size-custom')).toBeVisible({ timeout: 20000 });
    await m.shot('export-custom', info);
    await page.getByRole('radiogroup', { name: 'Tamaño' }).getByRole('radio', { name: 'HD', exact: true }).click();
    const fps = page.getByRole('radiogroup', { name: 'Fotogramas por segundo' }).getByRole('radio');
    await fps.nth(1).click();
    await page.getByRole('radiogroup', { name: 'Calidad' }).getByRole('radio', { name: 'Ligera' }).click();
    await page.getByRole('radiogroup', { name: 'Compresión' }).getByRole('radio').nth(1).click();
    await page.getByRole('button', { name: 'Guardar película…' }).click();
    await m.waitExportDone();
    const dir = path.join(m.dir, 'exports');
    const file = readdirSync(dir).filter((f) => f.startsWith('custom-') && f.endsWith('.mp4')).map((f) => path.join(dir, f))[0];
    const p = probe(file);
    await page.getByRole('button', { name: 'Cerrar' }).first().click();
    expect(p.video!.width).toBe(1280);
    expect(p.video!.height).toBe(720);
    expect(p.video!.codec).toBe('hevc');
    expect(p.video!.fps).not.toBeCloseTo(25, 0);
  });

  test('YouTube 4K: 2160p at -14 LUFS', async () => {
    const file = await j.m().exportMp4(/YouTube 4K/, 'youtube');
    expect(await j.m().openedPages(), 'the page to upload it opens').toEqual(['https://www.youtube.com/upload']);
    const p = probe(file);
    expect(p.video).toMatchObject({ width: 3840, height: 2160 });
    const lufs = loudness(file)!;
    expect(lufs, 'online loudness target is -14').toBeGreaterThan(-16.5);
    expect(lufs).toBeLessThan(-11.5);
  });
});

test.describe('extras', () => {
  /** Where each place is in the «¿Dónde la vas a ver?» lists. */
  const ROUTE: Record<string, string[]> = {
    'Enviar por WhatsApp': ['En el móvil', 'Enviar por WhatsApp'],
    'Enviar por Telegram': ['En el móvil', 'Enviar por Telegram'],
    'En un pendrive': ['En la tele', 'En un pendrive'],
    'GIF animado': ['Más opciones', 'GIF animado'],
    'Foto de un momento': ['Más opciones', 'Foto de un momento'],
    'Imágenes sueltas': ['Más opciones', 'Imágenes sueltas'],
    'Solo el sonido': ['Más opciones', 'Solo el sonido'],
  };
  const card = async (m: ReturnType<typeof j.m>, title: string) => {
    const steps = ROUTE[title]!;
    if (await m.page.getByTestId('export-menu-home').isVisible()) {
      // «Hacer otra cosa» left the dialog on its first list.
      for (const step of steps) {
        await m.page.getByRole('dialog').getByRole('button', { name: step, exact: true }).click();
        await m.page.waitForTimeout(300);
      }
    } else {
      await m.saveTo(path.join(m.dir, 'extras'));
      await m.setDialogs({ folder: path.join(m.dir, 'extras') });
      await m.closeDialogs();
      await m.openExport(...steps);
    }
    await m.page.waitForTimeout(400);
  };
  const finish = async (m: ReturnType<typeof j.m>) => {
    await m.page.getByRole('button', { name: /Elegir/ }).last().click();
    // The same progress as a film: a percentage on the way.
    await m.waitExportDone(900000);
  };
  const again = async (m: ReturnType<typeof j.m>) => {
    await m.page.getByRole('button', { name: 'Hacer otra cosa' }).click();
  };
  const files = (dir: string, ext: string) => (existsSync(dir) ? readdirSync(dir).filter((f) => f.endsWith(ext)).map((f) => path.join(dir, f)) : []);

  test('the TV and «Más opciones» lists', async ({}, info) => {
    const m = j.m();
    await m.saveTo(path.join(m.dir, 'extras'));
    await m.setDialogs({ folder: path.join(m.dir, 'extras') });
    await m.openExport('En la tele');
    for (const c of ['En un pendrive', 'En un Blu-ray', 'En un DVD']) {
      await expect(m.page.getByTestId('export-menu-tv').getByRole('button', { name: c, exact: true }), c).toBeVisible();
    }
    await m.page.getByRole('button', { name: 'Atrás' }).click();
    await m.page.getByRole('button', { name: 'Más opciones', exact: true }).click();
    await m.shot('extras-more', info);
    for (const c of ['GIF animado', 'Foto de un momento', 'Solo el sonido', 'Imágenes sueltas', 'Formato a medida']) {
      await expect(m.page.getByTestId('export-menu-more').getByRole('button', { name: c, exact: true }), c).toBeVisible();
    }
    await m.closeDialogs();
  });

  for (const [title, ext, preset] of [['Enviar por WhatsApp', 'WhatsApp', 'whatsapp'], ['Enviar por Telegram', 'Telegram', 'telegram'], ['En un pendrive', 'TV', 'tv']] as const) {
    test(`one-click export: ${preset}`, async ({}, info) => {
      const m = j.m();
      await card(m, title);
      await expect(m.page.getByTestId('share-plan')).toContainText('Ocupará unos', { timeout: 30000 });
      await m.shot(`share-${preset}`, info);
      await finish(m);
      const file = files(path.join(m.dir, 'extras'), '.mp4').filter((f) => f.includes(`(${ext})`))[0];
      expect(file, 'the file is named after the destination').toBeTruthy();
      const p = probe(file);
      const stream = (p.raw.streams as { codec_type: string; profile?: string; pix_fmt?: string }[]).find((s) => s.codec_type === 'video')!;
      expect(p.video!.codec).toBe('h264');
      expect(stream.profile).toBe('High');
      expect(stream.pix_fmt).toBe('yuv420p');
      expect(p.audio).toMatchObject({ codec: 'aac', channels: 2 });
      expect(statSync(file).size).toBeLessThan(preset === 'whatsapp' ? 64_000_000 : 2_000_000_000);
      await again(m);
    });
  }

  test('animated GIF @smoke', async ({}, info) => {
    const m = j.m();
    await card(m, 'GIF animado');
    await m.shot('gif-config', info);
    await finish(m);
    const gif = files(path.join(m.dir, 'extras'), '.gif')[0];
    expect(gif).toBeTruthy();
    const p = probe(gif);
    expect(p.video!.codec).toBe('gif');
    expect(p.video!.width).toBeGreaterThan(100);
    expect(statSync(gif).size).toBeGreaterThan(5000);
    await again(m);
  });

  test('still of one moment', async () => {
    const m = j.m();
    await card(m, 'Foto de un momento');
    await finish(m);
    const jpg = files(path.join(m.dir, 'extras'), '.jpg')[0];
    expect(jpg).toBeTruthy();
    expect(probe(jpg).video!.width).toBeGreaterThanOrEqual(1280);
    await again(m);
  });

  test('picture sequence', async () => {
    const m = j.m();
    await card(m, 'Imágenes sueltas');
    const before = readdirSync(path.join(m.dir, 'extras')).length;
    await finish(m);
    expect(readdirSync(path.join(m.dir, 'extras')).length, 'a folder of frames appeared').toBeGreaterThan(before);
    await again(m);
  });

  test('sound alone as MP3', async () => {
    const m = j.m();
    await card(m, 'Solo el sonido');
    await finish(m);
    const mp3 = files(path.join(m.dir, 'extras'), '.mp3')[0];
    expect(mp3).toBeTruthy();
    const p = probe(mp3);
    expect(p.audio?.codec).toBe('mp3');
    expect(p.duration).toBeGreaterThan(8);
    expect(loudness(mp3)!).toBeLessThan(-10);
    await again(m);
  });

  test('the disc cover opens «Carátulas» on top and comes back to Export', async ({}, info) => {
    const m = j.m();
    await m.closeDialogs();
    await m.openExport('Imprimirla', 'Carátula y etiqueta del disco');
    await expect(m.page.getByTestId('covers-dialog')).toBeVisible();
    await m.shot('covers-from-export', info);
    await m.page.getByTestId('covers-dialog').getByRole('button', { name: /Cerrar/ }).first().click();
    await expect(m.page.getByTestId('export-menu-print'), 'Export is still there, on the same list').toBeVisible();
    await m.closeDialogs();
  });
});

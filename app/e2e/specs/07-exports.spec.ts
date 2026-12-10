import { expect, test } from '@playwright/test';
import { existsSync, readdirSync, statSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, loudness, probe } from '../lib/media-tools';

/** Every way out that is not a disc: MP4 profiles (checked with ffprobe, loudness and a frame), GIF, still, picture sequence, sound alone, label and cover. */
const j = journey({ name: '07-exports' }, (m) => m.openBaseProject().then(() => undefined));

test.describe('MP4 profiles', () => {
  test('the export dialog lists the profiles @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.getByRole('button', { name: 'Exportar' }).click();
    await m.page.waitForTimeout(700);
    await m.shot('export-dialog', info);
    for (const p of ['Alta calidad', 'Más pequeño', 'Para el móvil', 'YouTube 4K', 'Personalizado']) {
      await expect(m.page.getByRole('radio', { name: new RegExp(p) }), p).toBeVisible();
      // Every profile says how big the file will be, in Spanish, before anything is exported.
      await expect(m.page.getByTestId(`size-${({ 'Alta calidad': 'hq', 'Más pequeño': 'small', 'Para el móvil': 'mobile', 'YouTube 4K': 'youtube', Personalizado: 'custom' } as Record<string, string>)[p]}`), p).toHaveText(/^Ocupará unos [\d.,–]+( MB| GB)?(–[\d.,]+)? (MB|GB)$/, { timeout: 20000 });
    }
    await m.page.keyboard.press('Escape');
  });

  test('the dialog keeps its size and its footer on every tab @smoke', async () => {
    const m = j.m();
    const page = m.page;
    await page.getByRole('button', { name: 'Exportar' }).click();
    await page.waitForTimeout(700);
    const dialog = page.getByRole('dialog');
    const tabs = page.getByRole('radiogroup', { name: 'Formato' });
    const sizes: string[] = [];
    for (const name of ['Vídeo MP4', 'Blu-ray', 'DVD', 'Más']) {
      await tabs.getByRole('radio', { name }).click();
      // Wait until the box stops moving (open and tab animations) before measuring.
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
      const box = (await dialog.boundingBox())!;
      sizes.push(`${Math.round(box.x)},${Math.round(box.y)},${Math.round(box.width)},${Math.round(box.height)}`);
      expect(await tabs.getByRole('radio', { name }).isVisible(), `${name} tab stays where it was`).toBe(true);
    }
    expect(new Set(sizes).size, `one size for every tab: ${sizes.join(' | ')}`).toBe(1);
    // The dialog remembers its tab: leave it on the first one for the next tests.
    await tabs.getByRole('radio', { name: 'Vídeo MP4' }).click();
    await page.keyboard.press('Escape');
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
    await page.getByRole('button', { name: 'Exportar' }).click();
    await page.getByRole('radio', { name: /Personalizado/ }).click();
    await page.waitForTimeout(500);
    await m.shot('export-custom', info);
    await page.getByRole('radiogroup', { name: 'Tamaño' }).getByRole('radio', { name: 'HD', exact: true }).click();
    const fps = page.getByRole('radiogroup', { name: 'Fotogramas por segundo' }).getByRole('radio');
    await fps.nth(1).click();
    await page.getByRole('radiogroup', { name: 'Calidad' }).getByRole('radio', { name: 'Ligera' }).click();
    await page.getByRole('radiogroup', { name: 'Formato de vídeo' }).getByRole('radio').nth(1).click();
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
    const p = probe(file);
    expect(p.video).toMatchObject({ width: 3840, height: 2160 });
    const lufs = loudness(file)!;
    expect(lufs, 'online loudness target is -14').toBeGreaterThan(-16.5);
    expect(lufs).toBeLessThan(-11.5);
  });
});

test.describe('extras', () => {
  const card = async (m: ReturnType<typeof j.m>, title: string | RegExp) => {
    const item = m.page.getByRole('listitem').filter({ hasText: title });
    if ((await item.count()) === 0) {
      await m.saveTo(path.join(m.dir, 'extras'));
      await m.setDialogs({ folder: path.join(m.dir, 'extras') });
      await m.closeDialogs();
      await m.page.getByRole('button', { name: 'Exportar' }).click();
      await m.page.waitForTimeout(500);
      await m.page.getByText('Más', { exact: true }).first().click();
      await m.page.waitForTimeout(600);
    }
    await m.page.getByRole('listitem').filter({ hasText: title }).click();
    await m.page.waitForTimeout(400);
  };
  const finish = async (m: ReturnType<typeof j.m>) => {
    await m.page.getByRole('button', { name: /Elegir/ }).last().click();
    await expect(m.page.getByText('Ya está')).toBeVisible({ timeout: 900000 });
  };
  const again = async (m: ReturnType<typeof j.m>) => {
    await m.page.getByRole('button', { name: 'Hacer otra cosa' }).click();
  };
  const files = (dir: string, ext: string) => (existsSync(dir) ? readdirSync(dir).filter((f) => f.endsWith(ext)).map((f) => path.join(dir, f)) : []);

  test('open the Más tab', async ({}, info) => {
    const m = j.m();
    await m.saveTo(path.join(m.dir, 'extras'));
    await m.setDialogs({ folder: path.join(m.dir, 'extras') });
    await m.page.getByRole('button', { name: 'Exportar' }).click();
    await m.page.waitForTimeout(500);
    await m.page.getByText('Más', { exact: true }).first().click();
    await m.page.waitForTimeout(600);
    await m.shot('extras-home', info);
    for (const c of ['Enviar por WhatsApp', 'Enviar por Telegram', 'Para la tele (USB)', 'GIF animado', 'Foto de un momento', 'Secuencia de imágenes', 'Solo el sonido', 'Etiqueta y carátula']) {
      await expect(m.page.getByRole('listitem').filter({ hasText: c }), c).toBeVisible();
    }
  });

  for (const [title, ext, preset] of [['Enviar por WhatsApp', 'WhatsApp', 'whatsapp'], ['Enviar por Telegram', 'Telegram', 'telegram'], ['Para la tele (USB)', 'TV', 'tv']] as const) {
    test(`one-click export: ${preset}`, async ({}, info) => {
      const m = j.m();
      await card(m, title);
      await expect(m.page.getByTestId('share-plan')).toContainText('fotogramas por segundo', { timeout: 30000 });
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
    await card(m, 'Secuencia de imágenes');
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

  test('printable label and case cover', async ({}, info) => {
    const m = j.m();
    await card(m, 'Etiqueta y carátula');
    await expect(m.page.getByTestId('artwork-preview').getByRole('img').first(), 'a live picture of what will be printed').toBeVisible({ timeout: 90000 });
    await m.shot('print-config', info);
    await finish(m);
    const out = readdirSync(path.join(m.dir, 'extras'));
    expect(out.some((f) => f.endsWith('.pdf')) || out.some((f) => /etiqueta|label|caratula|cover/i.test(f)), `label files: ${out.join(', ')}`).toBe(true);
    await m.shot('print-done', info);
    await again(m);
  });
});

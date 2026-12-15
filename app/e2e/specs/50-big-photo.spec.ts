import { mkdirSync } from 'node:fs';
import path from 'node:path';
import { expect, type Locator, type Page, test } from '@playwright/test';
import { backgroundAt, makeBigPhoto, markAt } from '../../scripts/make-big-photo.mjs';
import { journey, type Muninn } from '../lib/app';

/**
 * A photo with more pixels than a frame of 5120 can show (issue #47): at 100 % the big photo editor, «Borrar objetos» and the healing brush show every
 * one of them, in its place. The photo has lines one pixel wide, so the test knows the colour of each pixel and compares the screen with it: a blur, a
 * seam between tiles or a picture one pixel off all show.
 */
const W = 4608;
const H = 3072;
const j = journey({ name: '50-big-photo', width: 1280, height: 800 });

interface Box {
  x: number;
  y: number;
  width: number;
  height: number;
}

/** What is on the screen there, as the compositor shows it. */
async function pixels(m: Muninn, r: Box): Promise<{ w: number; h: number; at: (x: number, y: number) => [number, number, number] }> {
  const shot = await m.app.evaluate(async ({ BrowserWindow }, rect) => {
    const image = await BrowserWindow.getAllWindows()[0]!.webContents.capturePage(rect);
    return { ...image.getSize(), data: image.toBitmap().toString('base64') };
  }, r);
  const data = Buffer.from(shot.data, 'base64');
  // BGRA
  return { w: shot.width, h: shot.height, at: (x, y) => [data[(y * shot.width + x) * 4 + 2]!, data[(y * shot.width + x) * 4 + 1]!, data[(y * shot.width + x) * 4]!] };
}

interface Match {
  /** Share of the pixels of the thin lines that are as in the photo. */
  lines: number;
  /** The worst difference of colour of a block of 16 x 16 pixels of plain background. */
  worst: number;
  counted: number;
}

/** Compares a piece of the screen with the photo, of which `photo` is the place on the screen at one pixel per pixel. `skip` leaves out what was changed on purpose. */
async function compare(m: Muninn, area: Box, photo: Box, skip: (x: number, y: number) => boolean = () => false): Promise<Match> {
  const r = { x: Math.ceil(area.x), y: Math.ceil(area.y), width: Math.floor(area.width), height: Math.floor(area.height) };
  const s = await pixels(m, r);
  // the sharp pixels go on whole pixels of the screen and the box of the photo may end between two: the nearest place, at most one pixel away
  let lines = 0;
  let right = 0;
  let ox = 0;
  let oy = 0;
  for (const dx of [0, -1, 1]) {
    for (const dy of [0, -1, 1]) {
      const [tx, ty] = [Math.round(photo.x) + dx, Math.round(photo.y) + dy];
      let n = 0;
      let ok = 0;
      for (let y = 0; y < s.h; y++) {
        for (let x = 0; x < s.w; x++) {
          const px = r.x + x - tx;
          const py = r.y + y - ty;
          const mark = px < 2 || py < 2 || px >= W - 2 || py >= H - 2 || skip(px, py) ? -1 : markAt(px, py);
          if (mark >= 0) {
            n++;
            ok += Math.abs(s.at(x, y)[1] - mark * 255) < 90 ? 1 : 0;
          }
        }
      }
      if (n > 0 && ok / n > right / Math.max(1, lines)) {
        [lines, right, ox, oy] = [n, ok, tx, ty];
      }
    }
  }
  let worst = 0;
  for (let by = 0; by + 16 <= s.h; by += 16) {
    for (let bx = 0; bx + 16 <= s.w; bx += 16) {
      const sum = [0, 0, 0];
      let plain = true;
      for (let y = by; y < by + 16; y++) {
        for (let x = bx; x < bx + 16; x++) {
          const px = r.x + x - ox;
          const py = r.y + y - oy;
          if (px < 2 || py < 2 || px >= W - 2 || py >= H - 2 || skip(px, py)) {
            plain = false;
            continue;
          }
          const mark = markAt(px, py);
          const got = s.at(x, y);
          if (mark >= 0) {
            plain = false;
          } else {
            // the halo of a JPEG next to a line is not a seam
            plain &&= [[-8, 0], [8, 0], [0, -8], [0, 8], [-8, -8], [8, 8]].every(([dx, dy]) => markAt(Math.max(0, px + dx!), Math.max(0, py + dy!)) < 0);
            const want = backgroundAt(px, py, W, H);
            got.forEach((v, i) => (sum[i]! += v - want[i]!));
          }
        }
      }
      if (plain) {
        worst = Math.max(worst, ...sum.map((v) => Math.abs(v) / 256));
      }
    }
  }
  return { lines: lines > 0 ? right / lines : 0, worst, counted: lines };
}

async function boxOf(l: Locator): Promise<Box> {
  return l.evaluate((el) => {
    const r = el.getBoundingClientRect();
    return { x: r.x, y: r.y, width: r.width, height: r.height };
  });
}

/** The part of a viewport that nothing covers (the zoom bar and the notes are at the bottom, the corners are round). */
const clear = (v: Box): Box => ({ x: v.x + 12, y: v.y + 40, width: v.width - 24, height: v.height - 100 });

/** The photo inside the frame of the big editor: whole, with the film's bands at its sides. */
async function photoInEditor(page: Page): Promise<Box> {
  const f = await boxOf(page.getByTestId('photo-zoomed'));
  const width = (f.height * W) / H;
  return { x: f.x + (f.width - width) / 2, y: f.y, width, height: f.height };
}

/** The big editor on the photo, whether the test before left it open or not. */
async function openEditor(page: Page): Promise<void> {
  if (!(await page.getByTestId('photo-editor').isVisible())) {
    await page.getByTestId('photo-editor-open').click();
  }
  await expect(page.getByTestId('photo-editor')).toBeVisible();
}

const editorViewport = (page: Page): Promise<Box> => boxOf(page.getByTestId('photo-editor').getByTestId('zoom-bar').locator('xpath=..'));

async function openAt100(page: Page): Promise<void> {
  await page.getByTestId('zoom-100').click();
  await expect(page.getByTestId('zoom-percent')).toHaveText('100 %');
}

test.describe('a very big photo', () => {
  test.beforeAll(async () => {
    const m = j.m();
    const folder = path.join(m.dir, 'fotos');
    mkdirSync(folder, { recursive: true });
    await makeBigPhoto(path.join(folder, 'grande.jpg'), { width: W, height: H });
    await m.passCheck();
    await m.page.getByTestId('start-blank').click();
    await m.waitEditor();
    await m.setDialogs({ folder });
    await m.page.getByTestId('editor-empty-folder').click();
    await expect(m.page.getByTestId('editor-empty')).toHaveCount(0, { timeout: 120000 });
    await m.settle();
    await m.tiles().first().click();
    // no camera move: its frames are drawn over the photo
    await m.page.getByRole('button', { name: 'Quieta', exact: true }).or(m.page.getByRole('radio', { name: 'Quieta', exact: true })).first().click();
    await m.settle();
    // the models are not here: only the selection with the brush is used, which needs none. What the page asks for is kept
    await m.app.evaluate(({ ipcMain }) => {
      const real = (ipcMain as any)._invokeHandlers.get('rpc:call');
      (globalThis as any).__asked = [];
      ipcMain.removeHandler('rpc:call');
      ipcMain.handle('rpc:call', (event, method, params, id) => {
        if (method === 'erase.select' || method === 'photo.tiles') {
          (globalThis as any).__asked.push({ method, params });
        }
        return method === 'erase.info' ? { fill: true, select: false, high: false, people: false } : real(event, method, params, id);
      });
    });
  });

  test('100 % in the big editor is every pixel of the photo, and moving it leaves no gap', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await openEditor(page);
    await expect(page.getByTestId('zoom-100')).toHaveText('100 %');
    await openAt100(page);
    const look = async (): Promise<Match> => compare(m, clear(await editorViewport(page)), await photoInEditor(page));
    await expect.poll(async () => (await look()).lines, { timeout: 60000 }).toBeGreaterThan(0.98);
    const still = await look();
    expect(still.counted).toBeGreaterThan(2000);
    expect(still.worst).toBeLessThan(5);
    await m.shot('editor-100', info);

    // a long drag, looked at while the button is down: soft at worst, never black nor with a jump of colour
    const v = await editorViewport(page);
    const from = { x: v.x + v.width / 2, y: v.y + v.height / 2 };
    await page.mouse.move(from.x, from.y);
    await page.mouse.down();
    for (let i = 1; i <= 24; i++) {
      await page.mouse.move(from.x - i * 25, from.y - i * 12);
      if (i % 6 === 0) {
        const now = await look();
        expect(now.worst, `step ${i}`).toBeLessThan(9);
      }
    }
    await page.mouse.up();
    await expect.poll(async () => (await look()).lines, { timeout: 60000 }).toBeGreaterThan(0.98);
    expect((await look()).worst).toBeLessThan(5);
    await m.shot('editor-moved', info);
  });

  test('the look of the part is the look of the whole photo', async () => {
    const m = j.m();
    const page = m.page;
    await openEditor(page);
    await openAt100(page);
    await m.inspectorTab('Aspecto');
    // a filter with a vignette and grain: both depend on the place in the frame
    await page.getByRole('button', { name: 'Película antigua', exact: true }).click();
    await m.settle();
    const difference = (): Promise<number> =>
      page.evaluate(() => {
        // the part as it was drawn and the same piece of the whole frame that stays behind it, both reduced
        const part = (window as any).__muninn.part() as { x: number; y: number; w: number; h: number } | null;
        const whole = document.querySelector<HTMLCanvasElement>('[data-testid="photo-behind"]')!;
        const drawn = document.querySelector<HTMLCanvasElement>('[data-testid="preview-freeze"]')!;
        if (!part || drawn.width <= whole.width / 2) {
          return 999;
        }
        const read = (c: HTMLCanvasElement, x: number, y: number, w: number, h: number): Uint8ClampedArray => {
          let from: CanvasImageSource = c;
          let box = [x, y, w, h] as [number, number, number, number];
          while (box[2] > 48) {
            const half = new OffscreenCanvas(Math.max(24, Math.round(box[2] / 2)), Math.max(16, Math.round(box[3] / 2)));
            half.getContext('2d')!.drawImage(from, ...box, 0, 0, half.width, half.height);
            from = half;
            box = [0, 0, half.width, half.height];
          }
          const out = new OffscreenCanvas(24, 16).getContext('2d')!;
          out.drawImage(from, ...box, 0, 0, 24, 16);
          return out.getImageData(0, 0, 24, 16).data;
        };
        const a = read(whole, part.x * whole.width, part.y * whole.height, part.w * whole.width, part.h * whole.height);
        const b = read(drawn, 0, 0, drawn.width, drawn.height);
        return a.reduce((s, v, i) => s + Math.abs(v - b[i]!), 0) / a.length;
      });
    await expect.poll(difference, { timeout: 60000 }).toBeLessThan(4);
    await page.getByRole('button', { name: 'Original', exact: true }).first().click();
    await m.settle();
    await page.keyboard.press('Escape');
    await expect(page.getByTestId('photo-editor')).toBeHidden();
  });

  test('«Borrar objetos» shows every pixel and the brush paints where it is seen', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.inspectorTab('Más');
    await page.locator('aside').last().getByRole('button', { name: 'Borrar objetos', exact: true }).first().click();
    await page.getByTestId('erase-open').click();
    const stage = page.getByTestId('erase-stage');
    await expect.poll(() => stage.locator('img').first().evaluate((i: HTMLImageElement) => i.naturalWidth)).toBeGreaterThan(0);
    await openAt100(page);
    const look = async (skip?: (x: number, y: number) => boolean): Promise<Match> => compare(m, clear(await boxOf(page.getByTestId('erase-viewport'))), await boxOf(stage), skip);
    await expect.poll(async () => (await look()).lines, { timeout: 60000 }).toBeGreaterThan(0.98);
    expect((await look()).worst).toBeLessThan(5);
    await m.shot('erase-100', info);

    const v = await boxOf(page.getByTestId('erase-viewport'));
    const from = { x: Math.round(v.x + v.width * 0.4), y: Math.round(v.y + v.height * 0.4) };
    const to = { x: from.x + 120, y: from.y + 40 };
    const photo = await boxOf(stage);
    await page.mouse.move(from.x, from.y);
    await page.mouse.down();
    await page.mouse.move(to.x, to.y, { steps: 8 });
    await page.mouse.up();
    await expect(page.getByTestId('erase-overlay')).toBeVisible({ timeout: 30000 });
    const asked = await m.app.evaluate(() => (globalThis as any).__asked.filter((a: any) => a.method === 'erase.select').at(-1).params);
    const points = asked.strokes[0].points as [number, number][];
    // the stroke is kept in the photo's own coordinates: to the pixel
    expect(Math.abs(points[0]![0] * W - (from.x - photo.x))).toBeLessThan(1);
    expect(Math.abs(points[0]![1] * H - (from.y - photo.y))).toBeLessThan(1);
    expect(Math.abs(points.at(-1)![0] * W - (to.x - photo.x))).toBeLessThan(1);
    // and what the server selected is drawn where it was painted (the brush is 55 pixels of radius here)
    await page.mouse.move(v.x + 5, v.y + 5);
    const red = async (x: number, y: number): Promise<number> => {
      const s = await pixels(m, { x: Math.round(x) - 3, y: Math.round(y) - 3, width: 7, height: 7 });
      let sum = 0;
      for (let i = 0; i < 49; i++) {
        const [r, g] = s.at(i % 7, Math.floor(i / 7));
        sum += r - g;
      }
      return sum / 49;
    };
    await expect.poll(() => red(from.x, from.y)).toBeGreaterThan(50);
    expect(await red(to.x, to.y)).toBeGreaterThan(50);
    expect(await red(from.x, from.y - 75)).toBeLessThan(50);
    expect(await red(to.x, to.y + 75)).toBeLessThan(50);
    await m.shot('erase-brush', info);
    await page.getByRole('dialog').getByRole('button', { name: 'Cancelar' }).click();
  });

  test('a healed spot leaves every other pixel of the photo as it was, in its dialog and in the editor', async ({}, info) => {
    test.setTimeout(400000);
    const m = j.m();
    const page = m.page;
    await m.inspectorTab('Más');
    if (!(await page.getByTestId('spot-open').isVisible())) {
      await page.locator('aside').last().getByRole('button', { name: /^Retoque/ }).first().click();
    }
    await page.getByTestId('spot-open').click();
    const stage = page.getByTestId('spot-stage');
    const picture = page.getByTestId('spot-image').locator('xpath=..');
    await expect.poll(() => page.getByTestId('spot-image').evaluate((i: HTMLImageElement) => i.naturalWidth)).toBeGreaterThan(0);
    await page.getByTestId('spot-actual').click();
    const v = await boxOf(stage);
    const spot = { x: Math.round(v.x + v.width / 2), y: Math.round(v.y + v.height / 2) };
    const photo = await boxOf(picture);
    const centre = { x: spot.x - photo.x, y: spot.y - photo.y };
    const near = (x: number, y: number): boolean => Math.hypot(x - centre.x, y - centre.y) < 160;
    const look = async (): Promise<Match> => compare(m, clear(await boxOf(stage)), await boxOf(picture), near);
    await page.mouse.move(v.x + 4, v.y + 4);
    await expect.poll(async () => (await look()).lines, { timeout: 60000 }).toBeGreaterThan(0.98);
    await page.mouse.move(spot.x, spot.y);
    await page.mouse.down();
    await page.mouse.move(spot.x + 12, spot.y, { steps: 3 });
    await page.mouse.up();
    await page.mouse.move(v.x + 4, v.y + 4);
    await expect(page.getByTestId('spot-total')).toContainText('1');
    await expect(page.getByTestId('spot-busy')).toBeHidden({ timeout: 120000 });
    await expect.poll(async () => (await look()).lines, { timeout: 120000 }).toBeGreaterThan(0.98);
    await expect(page.getByTestId('photo-sharpening')).toHaveCount(0, { timeout: 120000 });
    expect((await look()).worst).toBeLessThan(5);
    await m.shot('spot-100', info);
    await page.getByTestId('spot-done').click();
    await m.settle();

    // the big editor gets the healed photo from the engine, also at its own size
    await page.getByTestId('photo-editor-open').click();
    await openAt100(page);
    const inEditor = async (): Promise<Match> => compare(m, clear(await editorViewport(page)), await photoInEditor(page), near);
    await expect.poll(() => m.app.evaluate(() => (globalThis as any).__asked.some((a: any) => a.method === 'photo.tiles' && a.params.edit && a.params.tiles)), { timeout: 180000 }).toBe(true);
    await expect.poll(async () => (await inEditor()).lines, { timeout: 180000 }).toBeGreaterThan(0.98);
    expect((await inEditor()).worst).toBeLessThan(5);
    await m.shot('editor-healed', info);
    await page.keyboard.press('Escape');
  });
});

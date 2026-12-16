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
// drawn by parts whatever draws it: without a graphics card, as in the CI, the app does not do it on its own
const j = journey({ name: '50-big-photo', width: 1280, height: 800, env: { MUNINN_PHOTO_PARTS: '1' }, apart: true });

interface Box {
  x: number;
  y: number;
  width: number;
  height: number;
}

interface Shot {
  w: number;
  h: number;
  at: (x: number, y: number) => [number, number, number];
}

let moment = 0;
/** The last picture of the window that was looked at. */
let lastSeen = '';

/**
 * What is on the screen there. A capture is of the last frame composed, which may be of some time ago while the card is compiling: the page says which moment
 * it is with a small square in its corner, and the capture that counts is the one that shows it. A frame holds the place of everything and what is drawn on it.
 */
async function pixels(m: Muninn, r: Box): Promise<Shot> {
  moment = (moment + 1) % 343;
  const now = [moment % 7, Math.floor(moment / 7) % 7, Math.floor(moment / 49)].map((n) => n * 40);
  await m.page.evaluate((colour) => {
    let square = document.getElementById('e2e-moment');
    if (!square) {
      square = document.body.appendChild(document.createElement('div'));
      square.id = 'e2e-moment';
      square.style.cssText = 'position:fixed;left:0;top:0;width:8px;height:8px;z-index:2147483647;pointer-events:none';
    }
    square.style.background = `rgb(${colour.join()})`;
  }, now);
  for (const until = Date.now() + 60000; ; ) {
    const shot = await m.app.evaluate(async ({ BrowserWindow }) => {
      const image = await BrowserWindow.getAllWindows()[0]!.webContents.capturePage();
      return { ...image.getSize(), data: image.toBitmap().toString('base64'), png: image.toPNG().toString('base64') };
    });
    const data = Buffer.from(shot.data, 'base64');
    // BGRA
    const at = (x: number, y: number): [number, number, number] => [data[(y * shot.width + x) * 4 + 2]!, data[(y * shot.width + x) * 4 + 1]!, data[(y * shot.width + x) * 4]!];
    if (shot.width > 0 && at(4, 4).every((v, k) => Math.abs(v - now[k]!) < 16)) {
      lastSeen = shot.png;
      return { w: Math.min(r.width, shot.width - r.x), h: Math.min(r.height, shot.height - r.y), at: (x, y) => at(r.x + x, r.y + y) };
    }
    if (Date.now() > until) {
      throw new Error('the window does not show what the page has drawn');
    }
    await new Promise((resolve) => setTimeout(resolve, 20));
  }
}

interface Match {
  /** Share of the pixels of the thin lines that are as in the photo; 0 when there are too few of them to say anything. */
  lines: number;
  /** The worst difference of colour of a block of 16 x 16 pixels of plain background; Infinity when there is none to look at. */
  worst: number;
  counted: number;
}

/** A comparison of fewer pixels than this says nothing. */
const ENOUGH = 2000;
const NOTHING: Match = { lines: 0, worst: Infinity, counted: 0 };

/**
 * Compares what is on the screen inside `area` with the photo, one pixel for one, where the app says that it drew it (`photo`; null when it has not drawn it
 * at its own size). A photo one pixel away from there, or between two pixels, does not match.
 */
async function compare(m: Muninn, area: Box, photo: Box | null, skip: (x: number, y: number) => boolean = () => false): Promise<Match> {
  return photo && atItsSize(photo) ? matches(await pixels(m, whole(area)), whole(area), photo, skip) : NOTHING;
}

const atItsSize = (photo: Box): boolean => Math.abs(photo.width - W) <= 0.5 && Math.abs(photo.height - H) <= 0.5;
const whole = (area: Box): Box => ({ x: Math.ceil(area.x), y: Math.ceil(area.y), width: Math.floor(area.width), height: Math.floor(area.height) });

function matches(s: Shot, r: Box, photo: Box, skip: (x: number, y: number) => boolean = () => false): Match {
  const ox = Math.round(photo.x);
  const oy = Math.round(photo.y);
  let lines = 0;
  let right = 0;
  for (let y = 0; y < s.h; y++) {
    for (let x = 0; x < s.w; x++) {
      const px = r.x + x - ox;
      const py = r.y + y - oy;
      const mark = px < 2 || py < 2 || px >= W - 2 || py >= H - 2 || skip(px, py) ? -1 : markAt(px, py);
      if (mark >= 0) {
        lines++;
        right += Math.abs(s.at(x, y)[1] - mark * 255) < 90 ? 1 : 0;
      }
    }
  }
  let worst = -1;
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
  return { lines: lines >= ENOUGH ? right / lines : 0, worst: worst < 0 ? Infinity : worst, counted: lines };
}

async function boxOf(l: Locator): Promise<Box> {
  return l.evaluate((el) => {
    const r = el.getBoundingClientRect();
    return { x: r.x, y: r.y, width: r.width, height: r.height };
  });
}

/** The part of a viewport that nothing covers (the zoom bar and the notes are at the bottom, the corners are round). */
const clear = (v: Box): Box => ({ x: v.x + 12, y: v.y + 40, width: v.width - 24, height: v.height - 100 });

/**
 * Where the photo is in the big editor, from the part of the frame that the canvas holds and the place of the canvas: whole inside the frame, with the film's
 * bands at its sides. Null while the canvas shows the whole frame, or enlarged.
 */
async function photoInEditor(page: Page): Promise<Box | null> {
  return page.locator('canvas[aria-label="Vista previa de la película"]').evaluate(
    (canvas: HTMLCanvasElement, [w, h]) => {
      const part = (window as any).__muninn.part() as { x: number; y: number; w: number; h: number } | null;
      const r = canvas.getBoundingClientRect();
      if (!part || Math.abs(r.width - canvas.width) > 0.1 || Math.abs(r.height - canvas.height) > 0.1) {
        return null;
      }
      const frame = { width: r.width / part.w, height: r.height / part.h };
      const width = (frame.height * w!) / h!;
      return { x: r.x - part.x * frame.width + (frame.width - width) / 2, y: r.y - part.y * frame.height, width, height: frame.height };
    },
    [W, H],
  );
}

/**
 * Where the photo is in a dialog, from the canvas with its tiles that is seen: it starts at a tile of the photo, so the picture underneath (`stage`) only says
 * which one. Null while there is none, or it is enlarged.
 */
async function photoInDialog(stage: Locator): Promise<Box | null> {
  return stage.evaluate(
    (el, [w, h, tile]) => {
      const canvas = [...el.querySelectorAll<HTMLCanvasElement>('[data-testid="photo-tiles"]')].find((c) => c.style.visibility !== 'hidden');
      const r = canvas?.getBoundingClientRect();
      if (!canvas || !r || Math.abs(r.width - canvas.width) > 0.1 || Math.abs(r.height - canvas.height) > 0.1) {
        return null;
      }
      const under = el.getBoundingClientRect();
      const before = (from: number): number => Math.round(from / tile!) * tile!;
      return { x: r.x - before(r.x - under.x), y: r.y - before(r.y - under.y), width: w!, height: h! };
    },
    [W, H, 512],
  );
}

/** The big editor on the photo, whether the test before left it open or not. */
async function openEditor(page: Page): Promise<void> {
  if (!(await page.getByTestId('photo-editor').isVisible())) {
    await page.getByTestId('photo-editor-open').click();
  }
  await expect(page.getByTestId('photo-editor')).toBeVisible();
}

/** The film's own editor, whatever the test before left open. */
async function closeEditor(page: Page): Promise<void> {
  if (await page.getByTestId('photo-editor').isVisible()) {
    await page.keyboard.press('Escape');
  }
  await expect(page.getByTestId('photo-editor')).toBeHidden();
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
    // without a graphics card the first part ever drawn waits for its shader, from twenty seconds to more than a minute when the computer has more to do: that is
    // waited for here, once, and what the tests look at afterwards has the time of something that is ready
    await openEditor(m.page);
    await openAt100(m.page);
    await expect.poll(() => photoInEditor(m.page).then((at) => at !== null), { timeout: 300000 }).toBe(true);
    await expect(m.page.getByTestId('photo-sharpening')).toHaveCount(0, { timeout: 300000 });
    await pixels(m, { x: 0, y: 0, width: 8, height: 8 });
    await closeEditor(m.page);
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
    expect(still.worst).toBeLessThan(5);
    await m.shot('editor-100', info);
    // the whole frame behind the part, which shows when the photo is moved faster than it is drawn
    const behind = await page.getByTestId('photo-behind').evaluate((c: HTMLCanvasElement) => {
      const small = new OffscreenCanvas(8, 8).getContext('2d')!;
      small.drawImage(c, 0, 0, 8, 8);
      return [...small.getImageData(4, 4, 1, 1).data].slice(0, 3);
    });
    backgroundAt(W / 2, H / 2, W, H).forEach((v: number, k: number) => expect(Math.abs(behind[k]! - v), `behind: ${behind.join()}`).toBeLessThan(40));

    // a long drag, looked at while the button is down: soft at worst, never black nor with a jump of colour
    const v = await editorViewport(page);
    const from = { x: v.x + v.width / 2, y: v.y + v.height / 2 };
    await page.mouse.move(from.x, from.y);
    await page.mouse.down();
    // without a graphics card the screen can be a few steps behind what the page says: all of it has to be the photo in one of the places it went through
    const places: Box[] = [];
    const place = async (): Promise<void> => {
      const p = await photoInEditor(page);
      if (p && atItsSize(p)) {
        places.push(p);
      }
    };
    await place();
    const area = whole(clear(v));
    for (let i = 1; i <= 24; i++) {
      await page.mouse.move(from.x - i * 25, from.y - i * 12);
      await place();
      if (i % 6 === 0) {
        const shot = await pixels(m, area);
        const worst = Math.min(...places.map((p) => matches(shot, area, p).worst));
        if (worst >= 9) {
          await info.attach(`step ${i}`, { body: Buffer.from(lastSeen, 'base64'), contentType: 'image/png' });
        }
        expect(worst, `step ${i}`).toBeLessThan(9);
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
    await closeEditor(page);
    await m.inspectorTab('Más');
    await page.locator('aside').last().getByRole('button', { name: 'Borrar objetos', exact: true }).first().click();
    await page.getByTestId('erase-open').click();
    const stage = page.getByTestId('erase-stage');
    await expect.poll(() => stage.locator('img').first().evaluate((i: HTMLImageElement) => i.naturalWidth)).toBeGreaterThan(0);
    await openAt100(page);
    const look = async (skip?: (x: number, y: number) => boolean): Promise<Match> => compare(m, clear(await boxOf(page.getByTestId('erase-viewport'))), await photoInDialog(stage), skip);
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
    await closeEditor(page);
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
    const look = async (): Promise<Match> => compare(m, clear(await boxOf(stage)), await photoInDialog(picture), near);
    // off the photo: over it, the pointer is the ring of the brush, which is not in the photo
    const away = { x: v.x + v.width / 2, y: v.y - 8 };
    await page.mouse.move(away.x, away.y);
    await expect.poll(async () => (await look()).lines, { timeout: 60000 }).toBeGreaterThan(0.98);
    const shown = (): Promise<string> => page.getByTestId('spot-image').evaluate((i: HTMLImageElement) => i.src);
    const untouched = await shown();
    await page.mouse.move(spot.x, spot.y);
    await page.mouse.down();
    await page.mouse.move(spot.x + 12, spot.y, { steps: 3 });
    await page.mouse.up();
    await page.mouse.move(away.x, away.y);
    await expect(page.getByTestId('spot-total')).toContainText('1');
    // the notice takes a moment to come out: the healed picture says that the work was done
    await expect.poll(shown, { timeout: 120000 }).not.toBe(untouched);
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

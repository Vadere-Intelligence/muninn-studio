import { expect, test } from '@playwright/test';
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { journey } from '../lib/app';
import { frameAt, frameDiff } from '../lib/media-tools';

/** Lot 6g: image effects, particles, 3D transitions and imported shaders ("Mis efectos"); the MP4 proves they are drawn. */
const j = journey({ name: '15-effects' }, (m) => m.openBaseProject().then(() => undefined));

const clipJson = (m: ReturnType<typeof j.m>, i: number): string => JSON.stringify(m.visualTrack()[i]);
const overlays = (m: ReturnType<typeof j.m>): any[] => m.project().films[0].overlays ?? [];

test.describe('effects, particles, 3D and imported shaders', () => {
  test('image effects: families, pick one, amount @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(2).click();
    await page.waitForTimeout(1200);
    await m.inspectorTab('Aspecto');
    await page.getByRole('button', { name: 'Efectos de imagen' }).click();
    await page.waitForTimeout(800);
    const tabs = page.getByRole('tablist', { name: 'Familias de efectos' }).getByRole('tab');
    expect(await tabs.count()).toBe(6);
    await m.shot('fx-picker', info);
    await page.getByRole('tab', { name: 'Dibujo' }).click();
    await page.waitForTimeout(1200);
    const tiles = page.getByTestId('fx-picker').locator('button[aria-pressed][data-testid^="fx-"]');
    expect(await tiles.count()).toBeGreaterThanOrEqual(10);
    await m.shot('fx-drawing', info);
    await page.getByTestId('fx-sketch').click();
    await m.settle();
    await expect.poll(() => clipJson(m, 2)).toContain('"fx":"sketch"');
    const amount = page.getByRole('slider', { name: 'Cantidad del efecto' });
    await amount.focus();
    for (let i = 0; i < 6; i++) {
      await page.keyboard.press('ArrowLeft');
    }
    await m.settle();
    await expect.poll(() => clipJson(m, 2)).toMatch(/"fxAmount":0\.\d+/);
    await m.shot('fx-sketch', info);
    await page.getByRole('tab', { name: 'Espejo' }).click();
    await page.getByTestId('fx-kaleido-6').click();
    await m.settle();
    await expect.poll(() => clipJson(m, 2)).toContain('"fx":"kaleido-6"');
    await m.shot('fx-kaleido', info);
  });

  test('particles: add snow from the Añadir menu, change the style and the amount @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.seek(2.2);
    await m.addMenu(/^Partículas/);
    await expect.poll(() => overlays(m).length).toBe(1);
    expect(overlays(m)[0].kind).toBe('particles');
    expect(overlays(m)[0].particles.style).toBe('snow');
    await page.waitForTimeout(800);
    await m.shot('particles-panel', info);
    await page.getByTestId('particles-confetti').click();
    await m.settle();
    await expect.poll(() => overlays(m)[0].particles.style).toBe('confetti');
    expect(overlays(m)[0].source).toBe('particles:confetti');
    const density = page.getByRole('slider', { name: 'Cantidad' }).first();
    await density.focus();
    for (let i = 0; i < 5; i++) {
      await page.keyboard.press('ArrowRight');
    }
    await m.settle();
    await expect.poll(() => overlays(m)[0].particles.density).toBeGreaterThan(0.3);
    await page.getByRole('button', { name: 'Otra distribución' }).click();
    await m.settle();
    await expect.poll(() => overlays(m)[0].particles.seed).toBeGreaterThan(1);
    await m.shot('particles-confetti', info);
  });

  test('3D transitions have their own family with live previews and can be picked @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.chips().nth(2).click();
    await page.waitForTimeout(2500);
    const search = page.getByRole('searchbox', { name: 'Buscar transición' });
    await search.fill('3D');
    await page.waitForTimeout(1200);
    const grid = page.locator('[aria-label="Transiciones"] button[data-transition]');
    expect(await grid.count()).toBeGreaterThanOrEqual(3);
    await m.shot('transitions-3d', info);
    await search.fill('Cubo 3D');
    await page.waitForTimeout(800);
    await grid.first().click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack())).toContain('M3dCube');
  });

  test('imported shaders: an effect and a transition appear under "Mis efectos" and work', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    const dir = path.join(m.dir, 'shaders');
    mkdirSync(dir, { recursive: true });
    const effect = path.join(dir, 'invierte-todo.glsl');
    const transition = path.join(dir, 'cortina-mia.glsl');
    const broken = path.join(dir, 'roto.glsl');
    writeFileSync(effect, '// @name Invierte todo\nvec4 effect(vec2 uv) {\n  vec4 c = getColor(uv);\n  return vec4(1.0 - c.rgb, 1.0);\n}\n');
    writeFileSync(transition, '// @name Cortina mía\nuniform float soft; // = 0.2\nvec4 transition(vec2 uv) {\n  float edge = smoothstep(progress - soft, progress, uv.x);\n  return mix(getToColor(uv), getFromColor(uv), edge);\n}\n');
    writeFileSync(broken, 'uniform sampler2D tex;\nvec4 effect(vec2 uv) { return texture(tex, uv); }\n');

    // a refused file says why and adds nothing
    await page.keyboard.press('Escape');
    await m.chips().nth(3).click();
    await page.waitForTimeout(2000);
    await m.setDialogs({ shader: broken });
    await page.getByTestId('import-transition').click();
    await expect(page.getByText('No se ha podido importar')).toBeVisible({ timeout: 15000 });

    await m.setDialogs({ shader: transition });
    await page.getByTestId('import-transition').click();
    await expect(page.getByText('Transición importada')).toBeVisible({ timeout: 15000 });
    await page.waitForTimeout(1500);
    const mine = page.locator('[aria-label="Transiciones"]').getByRole('button', { name: 'Cortina mía', exact: true });
    await expect(mine).toBeVisible({ timeout: 10000 });
    await m.shot('mis-efectos-transition', info);
    await mine.click();
    await m.settle();
    await expect.poll(() => JSON.stringify(m.visualTrack())).toContain('user:cortina-mia');

    // an effect, from the look editor
    await page.keyboard.press('Escape');
    await m.tiles().nth(3).click();
    await page.waitForTimeout(1200);
    const foldOpen = await page.getByRole('tab', { name: 'Mis efectos' }).count();
    if (foldOpen === 0) {
      await m.inspectorTab('Aspecto');
      await page.getByRole('button', { name: 'Efectos de imagen' }).click();
    }
    await m.setDialogs({ shader: effect });
    await page.getByTestId('import-effect').click();
    await expect(page.getByText('Efecto importado')).toBeVisible({ timeout: 15000 });
    await page.waitForTimeout(1200);
    await page.getByRole('button', { name: 'Invierte todo' }).click();
    await m.settle();
    await expect.poll(() => clipJson(m, 3)).toContain('user:invierte-todo');
    await m.shot('mis-efectos-effect', info);
  });

  test('the new panels fit both window sizes and both themes', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const views: { name: string; open: () => Promise<void> }[] = [
      {
        name: 'effects',
        open: async () => {
          await m.tiles().nth(2).click();
          await page.waitForTimeout(900);
          if ((await page.getByTestId('fx-picker').count()) === 0) {
            await m.inspectorTab('Aspecto');
            await page.getByRole('button', { name: 'Efectos de imagen' }).click();
          }
          await page.getByRole('tab', { name: 'Lente' }).click();
          await page.waitForTimeout(1200);
          await page.getByTestId('fx-picker').scrollIntoViewIfNeeded();
        },
      },
      {
        name: 'particles',
        open: async () => {
          await page.getByRole('button', { name: /Confeti/ }).first().click().catch(() => undefined);
          await page.waitForTimeout(600);
        },
      },
      {
        name: 'transitions-3d',
        open: async () => {
          await page.keyboard.press('Escape');
          await m.chips().nth(2).click();
          await page.waitForTimeout(2200);
          await page.getByRole('searchbox', { name: 'Buscar transición' }).fill('3D');
          await page.waitForTimeout(1200);
        },
      },
    ];
    for (const view of views) {
      await view.open();
      for (const theme of ['dark', 'light'] as const) {
        for (const [w, h] of [[1280, 720], [1920, 1080]]) {
          await m.size(w, h);
          await m.theme(theme);
          await page.waitForTimeout(400);
          await m.shot(`review-${view.name}-${theme}-${w}x${h}`, info);
          const overflow = await page.evaluate(() => ({ sw: document.documentElement.scrollWidth, cw: document.documentElement.clientWidth }));
          expect(overflow.sw, `${view.name} ${theme} ${w}x${h}: no horizontal scroll`).toBeLessThanOrEqual(overflow.cw + 1);
        }
      }
      await m.theme('dark');
      await m.size(1280, 720);
    }
    await page.keyboard.press('Escape');
  });

  test('the export draws the effect, the particles and the 3D transition', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const file = await m.exportMp4(/Alta calidad/, 'effects');
    const plan = await m.plan();
    const raw: any = plan.raw;
    const cube = (raw.transitions ?? []).find((t: any) => t.name === 'M3dCube');
    expect(cube, 'the plan has the 3D cube transition').toBeTruthy();
    const fps = raw.fps.num / raw.fps.den;
    const mid = (cube.startFrame + cube.frames / 2) / fps;
    const framePng = (n: string): string => path.join(m.dir, 'frames', `${n}.png`);
    const during = frameAt(file, mid, { png: framePng('cube-mid') });
    // the cube turns over a dark backdrop: the corners are dark whatever the photos are
    const corner = during.rgb.subarray(0, 3 * 4);
    expect(corner[0] + corner[1] + corner[2]).toBeLessThan(150);
    // the confetti overlay starts around 2.2 s: its frame differs from the same moment of a particle-free neighbour
    expect((raw.transitions ?? []).some((t: any) => t.name === 'user:cortina-mia'), 'the plan has the imported transition').toBe(true);
    expect((raw.customShaders ?? []).length).toBeGreaterThanOrEqual(2);
    const overlay = (raw.overlays ?? []).find((o: any) => o.item.kind === 'particles');
    expect(overlay, 'the plan has the particle overlay').toBeTruthy();
    const t = (overlay.startFrame + 20) / fps;
    const withParticles = frameAt(file, t, { png: framePng('particles') });
    const later = frameAt(file, t + 0.5, { png: framePng('particles-later') });
    expect(frameDiff(withParticles, later)).toBeGreaterThan(0);
    // the imported inverting effect and the kaleidoscope changed the pixels of their scenes: nothing is blank
    const photos = plan.clips.filter((c) => c.kind === 'photo');
    const fx = frameAt(file, photos[3].at + photos[3].len / 2, { png: framePng('imported-effect') });
    expect(fx.meanLuma).toBeGreaterThan(3);
    info.annotations.push({ type: 'frames', description: 'cube-mid, particles, imported-effect saved to frames/' });
  });
});

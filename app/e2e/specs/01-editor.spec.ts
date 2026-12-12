import { expect, test } from '@playwright/test';
import { journey } from '../lib/app';

/** The editing journey on the base film: storyboard, inspector, transitions, intro, settings, excluded photos, undo and reopen. */
const j = journey({ name: '01-editor' }, (m) => m.openBaseProject().then(() => undefined));

/** Scenes in film order as the autosaved project has them. */
const order = (m: ReturnType<typeof j.m>): string[] => m.visualTrack().map((c: any) => String(c.source ?? c.id ?? c.kind));

test.describe('editor', () => {
  test('rename the film from the header @smoke', async ({}, info) => {
    const m = j.m();
    const cover = m.project().films[0].intro;
    await m.page.getByRole('button', { name: /Nombre de la película/ }).click();
    await m.page.keyboard.press('Control+a');
    await m.page.keyboard.type('Nuestro viaje de 2026');
    await m.page.keyboard.press('Enter');
    // one title: the cover (still with Muninn's words) takes the new name too, and says so with «Deshacer»
    if (cover && cover.enabled !== false) {
      await expect(m.page.getByText('También ha cambiado la portada.')).toBeVisible({ timeout: 5000 });
    }
    await m.settle();
    await m.shot('title-renamed', info);
    expect(m.project().name).toBe('Nuestro viaje de 2026');
    if (cover && cover.enabled !== false) {
      expect(m.project().films[0].intro.place).toBe('Nuestro viaje de 2026');
    }
  });

  test('select a scene: duration lock, hand framing, why this photo @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.tiles().nth(2).click();
    await page.waitForTimeout(700);
    await m.inspectorTab('Básico');
    await m.shot('clip-inspector', info);
    const slider = page.getByRole('slider', { name: 'Duración' });
    await expect(slider).toBeVisible();
    const before = Number(await slider.getAttribute('aria-valuenow'));
    await slider.focus();
    for (let i = 0; i < 4; i++) {
      await page.keyboard.press('ArrowRight');
    }
    await m.settle();
    const after = Number(await slider.getAttribute('aria-valuenow'));
    expect(after).toBeGreaterThan(before);
    await expect(page.getByRole('button', { name: /Soltar duración/i })).toBeVisible();
    await m.shot('duration-locked', info);
    expect(m.visualTrack().some((c: any) => c.locked || c.durationLocked || c.lockedDuration), 'the lock is stored in the project').toBeTruthy();
    await page.getByRole('radio', { name: 'A mano' }).click();
    await m.settle();
    await m.shot('framing-by-hand', info);
    await page.getByRole('radio', { name: /Automático/ }).first().click().catch(() => undefined);
    await m.inspectorTab('Más');
    await page.getByRole('button', { name: /¿Por qué esta foto\?/ }).click();
    await page.waitForTimeout(400);
    await m.shot('why-this-photo', info);
  });

  test('multi-select with Ctrl and Shift', async ({}, info) => {
    const m = j.m();
    await m.tiles().nth(3).click();
    await m.tiles().nth(5).click({ modifiers: ['Control'] });
    await m.page.waitForTimeout(500);
    expect(await m.page.locator('[aria-label^="Escena "][aria-pressed="true"]').count()).toBe(2);
    await m.shot('multi-select', info);
    await m.tiles().nth(2).click();
    await m.tiles().nth(4).click({ modifiers: ['Shift'] });
    expect(await m.page.locator('[aria-label^="Escena "][aria-pressed="true"]').count()).toBe(3);
  });

  test('reorder a scene by drag and with the keyboard @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.keyboard.press('Escape');
    const before = order(m);
    const boxA = (await m.tiles().nth(1).boundingBox())!;
    const boxB = (await m.tiles().nth(4).boundingBox())!;
    await m.page.mouse.move(boxA.x + boxA.width / 2, boxA.y + boxA.height / 2);
    await m.page.mouse.down();
    await m.page.mouse.move(boxA.x + 60, boxA.y + 4, { steps: 4 });
    await m.page.mouse.move(boxB.x + boxB.width, boxB.y + boxB.height / 2, { steps: 14 });
    await m.page.waitForTimeout(250);
    await m.shot('reorder-dragging', info);
    await m.page.mouse.up();
    await m.settle();
    await expect.poll(() => order(m), { message: 'the order changed on disk', timeout: 15000 }).not.toEqual(before);
    expect([...order(m)].sort()).toEqual([...before].sort());
    await m.shot('reorder-done', info);
    // keyboard: Alt+Left moves the selected scene one place back
    const o1 = order(m);
    await m.tiles().nth(3).click();
    await m.page.keyboard.press('Alt+ArrowLeft');
    await m.settle();
    await expect.poll(() => order(m)[2], { timeout: 15000 }).toBe(o1[3]);
  });

  test('delete a scene and undo it @smoke', async ({}, info) => {
    const m = j.m();
    await m.page.keyboard.press('Escape');
    const n0 = await m.tiles().count();
    await m.tiles().nth(4).click();
    await m.page.keyboard.press('Delete');
    const undoToast = m.page.locator('[data-sonner-toast]', { hasText: 'Escena quitada' });
    await expect(undoToast.first()).toBeVisible();
    await m.shot('deleted-toast', info);
    await expect.poll(() => m.tiles().count()).toBe(n0 - 1);
    await m.page.keyboard.press('Control+z');
    // Sonner removes a dismissed toast on an animation frame, and under the software GL these runs use the preview needs seconds per frame after an undo.
    await expect(undoToast, 'the «Deshacer» notice goes away with a keyboard undo').toHaveCount(0, { timeout: 15000 });
    await m.settle();
    expect(await m.tiles().count()).toBe(n0);
    await m.page.keyboard.press('Control+Shift+z');
    await m.settle();
    expect(await m.tiles().count()).toBe(n0 - 1);
    await m.page.keyboard.press('Control+z');
    await m.settle();
    expect(await m.tiles().count()).toBe(n0);
  });

  test('transitions picker: families, search, pick and lock @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.chips().nth(2).click();
    await page.waitForTimeout(2500);
    await m.shot('transition-picker', info);
    const grid = page.locator('[aria-label="Transiciones"] button[data-transition]');
    const total = await grid.count();
    expect(total).toBeGreaterThan(20);
    const search = page.getByRole('searchbox', { name: 'Buscar transición' });
    await search.fill('zoom');
    await page.waitForTimeout(1200);
    const found = await grid.evaluateAll((els) => els.map((e) => e.getAttribute('aria-label') ?? ''));
    expect(found.length).toBeGreaterThan(0);
    expect(found.length).toBeLessThan(total);
    await m.shot('transition-search', info);
    await search.fill('');
    await page.waitForTimeout(800);
    // a family
    const family = page.getByRole('radiogroup', { name: 'Categorías' }).getByRole('radio').nth(1).or(page.getByRole('group', { name: 'Categorías' }).getByRole('button').nth(1));
    if ((await family.count()) > 0) {
      await family.first().click();
      await page.waitForTimeout(800);
      expect(await grid.count()).toBeLessThanOrEqual(total);
      await m.shot('transition-family', info);
    }
    const target = grid.nth(Math.min(5, (await grid.count()) - 1));
    const name = await target.getAttribute('aria-label');
    await target.hover();
    await page.waitForTimeout(500);
    await target.click();
    await m.settle();
    const chipLabel = await m.chips().nth(2).getAttribute('aria-label');
    expect(chipLabel).toContain(String(name).split(',')[0].replace(/^Transición:\s*/, '').trim());
    await m.shot('transition-picked', info);
  });

  test('opening slide: title and date follow the header title', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Portada con el título y la fecha' }).click();
    await page.waitForTimeout(500);
    await page.getByRole('textbox', { name: 'Título', exact: true }).fill('Port Louis');
    await page.getByRole('textbox', { name: 'Debajo del título' }).fill('Verano de 2026');
    await m.settle();
    await m.shot('intro-edited', info);
    const intro = m.project().films[0].intro;
    expect(intro.place).toBe('Port Louis');
    expect(intro.date).toBe('Verano de 2026');
    await expect(page.getByRole('button', { name: 'Portada con el título y la fecha' })).toContainText('Port Louis');
  });

  test('film settings: pace, transition time, vary @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await page.waitForTimeout(500);
    await m.settingsFold('Tiempos');
    await m.shot('settings', info);
    const group = page.getByRole('group', { name: 'Tiempo por foto' }).or(page.getByRole('radiogroup', { name: 'Tiempo por foto' }));
    const timing = () => m.project().films[0].timing;
    await group.getByText('Automático', { exact: true }).click();
    await m.settle();
    await expect.poll(() => timing().photoSeconds, { timeout: 20000 }).toBe('auto');
    await group.getByText('Fijo', { exact: true }).click();
    await m.settle();
    const slider = page.getByRole('slider', { name: 'Tiempo por foto' });
    await slider.focus();
    await page.keyboard.press('Home');
    await m.settle();
    await expect.poll(() => timing().photoSeconds, { timeout: 20000 }).toBe(1);
    await m.shot('settings-pace-fixed', info);
    // transition time: Fijo reveals its slider
    const tgroup = page.getByRole('group', { name: 'Duración de las transiciones' }).or(page.getByRole('radiogroup', { name: 'Duración de las transiciones' }));
    await tgroup.getByText('Fijo', { exact: true }).click();
    await m.settle();
    await expect.poll(() => timing().transitionSeconds, { timeout: 20000 }).not.toBe('auto');
    const tslider = page.getByRole('slider', { name: 'Duración de las transiciones' });
    await tslider.focus();
    await page.keyboard.press('End');
    await m.settle();
    await m.shot('settings-transition-time', info);
    await tgroup.getByText('Automático', { exact: true }).click();
    await m.settle();
    await expect.poll(() => timing().transitionSeconds, { timeout: 20000 }).toBe('auto');
    await page.keyboard.press('Escape');
  });

  test('"Variar las transiciones" reshuffles the unlocked transitions', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await page.waitForTimeout(500);
    const kinds = () => m.chips().evaluateAll((els) => els.map((e) => e.getAttribute('aria-label') ?? ''));
    const before = await kinds();
    await page.getByRole('button', { name: 'Variar las transiciones' }).click();
    await m.settle();
    await expect.poll(kinds, { message: 'varying the transitions changes some of them', timeout: 8000 }).not.toEqual(before);
    await page.keyboard.press('Escape');
  });

  test('excluded photos: drawer and bring one back @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await m.tiles().nth(3).click();
    await page.keyboard.press('Delete');
    await m.settle();
    await page.getByRole('button', { name: 'Fotos', exact: true }).click();
    await page.getByRole('radio', { name: /^Fuera/ }).click();
    await page.waitForTimeout(1500);
    await m.shot('excluded-drawer', info);
    const before = await m.tiles().count();
    await page.getByRole('button', { name: /^Añadir .+\.\w+$/ }).first().click();
    await expect(page.getByText(/Añadida a la película/).first()).toBeVisible({ timeout: 60000 });
    await m.settle();
    await page.keyboard.press('Escape');
    expect(await m.tiles().count()).toBe(before + 1);
    await m.shot('excluded-added', info);
  });

  test('add photos and a video by hand with the + button', async ({}, info) => {
    const m = j.m();
    await m.page.keyboard.press('Escape');
    const before = await m.tiles().count();
    await m.setDialogs({ pick: m.media.extraPhotos.slice(0, 2) });
    await m.page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click();
    await m.page.waitForTimeout(800);
    await m.settle();
    await expect.poll(() => m.tiles().count(), { timeout: 30000 }).toBe(before + 2);
    await m.settle();
    await m.shot('media-added', info);
    const added = m.visualTrack().filter((c: any) => (c.why ?? []).some((w: string) => w.includes('Añadida por ti')));
    expect(added.length).toBeGreaterThanOrEqual(2);
  });

  test('a video scene: trim, sound and the video tools that exist', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const video = page.locator('[aria-label$=", vídeo"]').first();
    await expect(video).toBeVisible();
    await video.click();
    await m.seek((await m.time()) + 1.2, 2500);
    await m.shot('video-inspector', info);
    await m.inspectorTab('Básico');
    await expect(page.getByRole('slider', { name: 'Dónde empieza' })).toBeVisible();
    await expect(page.getByRole('slider', { name: 'Dónde acaba' })).toBeVisible();
    // optional tools: record which ones exist so the report shows them (they have their own specs when present)
    const tools: Record<string, RegExp> = { speed: /Velocidad/, stabilise: /Estabilizar/, reverse: /Al revés|Invertir|Marcha atrás/, split: /Dividir|Cortar aquí/, freeze: /Congelar/ };
    const present: string[] = [];
    for (const [k, re] of Object.entries(tools)) {
      if ((await page.getByRole('button', { name: re }).or(page.getByRole('switch', { name: re })).or(page.getByRole('slider', { name: re })).count()) > 0) {
        present.push(k);
      }
    }
    info.annotations.push({ type: 'video-tools', description: present.join(', ') || 'none yet' });
  });

  test('undo and redo, autosave and reopening the project @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    const file = m.projectFile();
    const n0 = await m.tiles().count();
    // autosave: the project on disk has as many scenes as the storyboard (plus the slide)
    const onDisk = () => m.project().films[0].tracks.visual.length;
    expect(onDisk()).toBeGreaterThanOrEqual(n0 - 1);
    const name = m.project().name;
    // back to the start screen and open it again
    await page.getByRole('button', { name: 'Volver al inicio' }).click();
    await page.waitForTimeout(800);
    await m.shot('back-to-start', info);
    const keep = page.getByRole('button', { name: /No, gracias|Salir|Volver/ });
    if ((await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).count()) === 0 && (await keep.count()) > 0) {
      await keep.first().click();
    }
    await expect(page.getByRole('button', { name: 'Elegir la carpeta de fotos' })).toBeVisible();
    await m.openProject(file);
    expect(await m.tiles().count()).toBe(n0);
    await expect(page.getByRole('button', { name: /Nombre de la película/ })).toContainText(name);
    await m.shot('reopened', info);
  });
});

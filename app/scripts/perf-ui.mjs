// What a person feels while editing: the length slider with several photos selected, and the tabs of the big photo editor.
// Usage: node app/scripts/perf-ui.mjs --open project.json [--out out/review/perf] [--tag after] [--select 12] [--profile]
import { finish, openProject, page, phase, saved, shot, stat, opt } from './perf-lib.mjs';

const selectCount = Number(opt('select', '12'));

await phase('open', openProject);
await page.waitForTimeout(4000);

// ---- nothing happens: the editor at rest should cost nothing ----
await phase('idle', async () => {
  const frames = await page.evaluate(async () => {
    const t0 = performance.now();
    let n = 0;
    while (performance.now() - t0 < 2000) {
      await new Promise((r) => requestAnimationFrame(r));
      n++;
    }
    return n / 2;
  });
  return { fps: Math.round(frames) };
});

// ---- several photos, the length slider ----
const tiles = page.locator('[aria-label^="Escena "][aria-pressed]');
await tiles.nth(0).click();
await page.waitForTimeout(800);
await phase('selectRange', async () => {
  await tiles.nth(Math.min(selectCount, await tiles.count()) - 1).click({ modifiers: ['Shift'] });
});
const slider = page.getByRole('slider', { name: 'Duración' }).first();
/** Drags the thumb step by step and times each step from the event to the second frame after it. */
async function drag(fromEnd = false) {
  const track = await slider.evaluate((el) => {
    const r = el.parentElement.parentElement.getBoundingClientRect();
    const b = el.getBoundingClientRect();
    return { x: r.x, w: r.width, tx: b.x + b.width / 2, y: b.y + b.height / 2 };
  });
  await page.mouse.move(track.tx, track.y);
  await page.mouse.down();
  const steps = [];
  const shown = new Set();
  const goal = fromEnd ? track.x + track.w * 0.15 : track.x + track.w * 0.6;
  for (let i = 1; i <= 40; i++) {
    const t = performance.now();
    await page.mouse.move(track.tx + ((goal - track.tx) * i) / 40, track.y);
    shown.add(await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(() => r(document.querySelector('[role="slider"][aria-label="Duración"]')?.getAttribute('aria-valuenow')))))));
    steps.push(performance.now() - t);
  }
  const before = await slider.getAttribute('aria-valuenow');
  await page.mouse.up();
  await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
  const after = await slider.getAttribute('aria-valuenow');
  return { step: stat(steps), positions: shown.size, releasedAt: before, rightAfterRelease: after };
}
await phase('sliderDrag', () => drag());
await phase('sliderSettle', saved);
/** From letting go of the thumb to the film with the change being drawn. */
await phase('sliderApplied', async () => {
  const before = await page.evaluate(() => window.__muninn.duration());
  await drag(true);
  const t = performance.now();
  await page.waitForFunction((d) => window.__muninn && window.__muninn.duration() !== d && window.__muninn.stats().framesDrawn > 0, before, { polling: 16 });
  const appliedMs = Math.round(performance.now() - t);
  const noticed = (await page.getByTestId('working-overlay').count()) > 0;
  await saved();
  return { appliedMs, noticed };
});
await phase('sliderTwoDrags', async () => {
  await drag(true);
  const second = await drag();
  await saved();
  return second;
});
await phase('sliderKeys', async () => {
  await slider.focus();
  for (let i = 0; i < 10; i++) {
    await page.keyboard.press('ArrowRight');
    await page.waitForTimeout(60);
  }
  await saved();
});

// ---- the big photo editor ----
await page.keyboard.press('Escape');
await tiles.nth(2).click();
await page.waitForTimeout(800);
await phase('photoEditorOpen', async () => {
  await page.getByTestId('photo-editor-open').click();
  await page.getByTestId('photo-editor').waitFor();
  await page.waitForTimeout(3000);
});
const tab = async (name) => {
  const ms = await page.evaluate(async (label) => {
    const el = [...document.querySelectorAll('[data-testid="photo-editor"] [role="tab"]')].find((e) => e.textContent.trim() === label);
    const t0 = performance.now();
    el.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, button: 0 }));
    el.focus();
    await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
    return performance.now() - t0;
  }, name);
  await page.waitForTimeout(700);
  return ms;
};
/** Until every filter of the panel has its picture (nothing to wait for in builds without skeletons). */
const filled = () => page.waitForFunction(() => document.querySelectorAll('[data-testid="photo-editor"] [data-testid="skeleton"]').length === 0, null, { polling: 16, timeout: 60000 });
const tabs = await page.locator('[data-testid="photo-editor"] [role="tab"]').allTextContents();
for (const name of tabs.slice(1).concat(tabs[0])) {
  await phase(`tab:${name.trim()}`, async () => {
    const t = performance.now();
    const firstMs = Math.round(await tab(name.trim()));
    await filled();
    return { firstMs, filledWithinMs: Math.round(performance.now() - t) };
  });
}
await phase('tabRounds', async () => {
  const times = [];
  for (let round = 0; round < 3; round++) {
    for (const name of tabs.slice(1).concat(tabs[0])) {
      times.push(await tab(name.trim()));
    }
  }
  return { change: stat(times) };
});
await shot('photo-editor');
await finish('ui');

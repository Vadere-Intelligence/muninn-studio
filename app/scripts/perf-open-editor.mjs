// Opening the big photo editor: how long the window takes to answer the first click in it, and how long it stands still. Without a graphics card this is
// where a shader that the film had not needed is compiled. Works on older builds too (MUNINN_PERF_APP, as in perf-lib.mjs).
// Usage: node app/scripts/perf-open-editor.mjs --photo photo.jpg --cache dir [--size 1920x1080] [--out dir] [--tag name]
// Start with Mesa's cache empty (MESA_SHADER_CACHE_DIR) to see the first time on a computer.
import { spawn } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, rmSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const root = path.resolve(process.env.MUNINN_PERF_APP ?? path.join(import.meta.dirname, '..'), '..');
const cache = path.resolve(opt('cache'));
const work = mkdtempSync(path.join(os.tmpdir(), 'muninn-open-editor-'));
const media = path.join(work, 'photos');
mkdirSync(media);
mkdirSync(cache, { recursive: true });
copyFileSync(path.resolve(opt('photo')), path.join(media, 'a.jpg'));

/** A film with the photo alone, made by the server of the build being measured. */
const project = path.join(work, 'foto.muninn.json');
{
  const child = spawn(process.env.MUNINN_DOTNET ?? 'dotnet', [path.join(root, 'src/Muninn.Server/bin/Release/net10.0/muninn-server.dll'), '--cache', cache], { stdio: ['pipe', 'pipe', 'ignore'] });
  const waiting = new Map();
  let rest = '';
  child.stdout.setEncoding('utf8').on('data', (text) => {
    const lines = (rest + text).split('\n');
    rest = lines.pop();
    lines.filter(Boolean).map((l) => JSON.parse(l)).forEach((m) => waiting.get(m.id)?.(m));
  });
  let id = 0;
  const call = (method, params) =>
    new Promise((resolve, reject) => {
      waiting.set(++id, (m) => (m.error ? reject(new Error(m.error.message)) : resolve(m.result)));
      child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
    });
  const made = await call('project.blank', { mediaFolder: media, name: 'Foto', useAi: false });
  await call('project.save', { path: project, project: made.project });
  child.kill();
}
process.argv.push('--open', project);
const { app, page, report, openProject, finish } = await import('./perf-lib.mjs');
page.setDefaultTimeout(180000);
await openProject();
const [width, height] = opt('size', '1920x1080').split('x').map(Number);
await app.evaluate(({ BrowserWindow }, s) => BrowserWindow.getAllWindows()[0].setContentSize(...s), [width, height]);
await page.locator('[aria-label^="Escena "][aria-pressed]').first().click();
// the film is drawn and the small pictures are made
await page.waitForTimeout(15000);
await page.evaluate(() => {
  window.__frames = [];
  let last = performance.now();
  const step = (t) => {
    window.__frames.push(Math.round(t - last));
    last = t;
    requestAnimationFrame(step);
  };
  requestAnimationFrame((t) => ((last = t), requestAnimationFrame(step)));
});
const began = performance.now();
const since = () => Math.round(performance.now() - began);
await page.getByTestId('photo-editor-open').click();
await page.getByTestId('photo-editor').waitFor();
report.shown = since();
// as a person does: one moment to look, and the first click
await page.waitForTimeout(1500);
const t = performance.now();
await page.getByRole('radio', { name: 'Quieta', exact: true }).click();
await page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))));
report.firstClickMs = Math.round(performance.now() - t);
await page.waitForFunction(() => document.querySelector('canvas[aria-label="Vista previa de la película"]').width > 960);
report.ownPictureMs = since();
await page.waitForTimeout(8000);
const frames = await page.evaluate(() => window.__frames);
report.slowestFrameMs = Math.max(...frames);
report.stoppedMs = frames.filter((f) => f > 250).reduce((a, b) => a + b, 0);
report.picture = await page.evaluate(() => {
  const plan = window.__muninn.plan();
  const c = document.querySelector('canvas[aria-label="Vista previa de la película"]');
  return { film: `${plan.clips[0].assetWidth}x${plan.clips[0].assetHeight}`, fit: plan.clips[0].fit, canvas: `${c.width}x${c.height}` };
});
console.log(opt('tag', 'run'), JSON.stringify({ shown: report.shown, firstClickMs: report.firstClickMs, ownPictureMs: report.ownPictureMs, slowestFrameMs: report.slowestFrameMs, stoppedMs: report.stoppedMs, ...report.picture }));
await finish('open-editor');
rmSync(work, { recursive: true, force: true });
process.exit(0);

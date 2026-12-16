// Compares versions of the app with perf-first-use.mjs: the versions take turns (first, second, first, second…), every run opens the app anew, and the
// result is the median and the range of each number.
// Usage: node app/scripts/perf-compare.mjs --open project.json --app 1.1.0=/path/v110/app --app main=/path/main/app
//          [--runs 5] [--host electron|chromium] [--out dir] [--parts drag,transitions] [--cold] [--append]
// Mesa (Linux) keeps the compiled shaders on disk: with --cold every run starts without them, as the first time Muninn is used on a computer;
// without it, as any other day. --append adds the runs to the ones already in <out>/compare.json (long comparisons, in several sittings).
// Every version keeps its own cache (<out>/cache-<name>): one run of each, not counted, fills it.
import { spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const args = process.argv.slice(2);
const opt = (name, fallback) => (args.includes(`--${name}`) ? args[args.indexOf(`--${name}`) + 1] : fallback);
const apps = args.flatMap((a, i) => (a === '--app' ? [args[i + 1].split('=')] : []));
const runs = Number(opt('runs', '5'));
const parts = opt('parts', 'drag,transitions').split(',');
const out = path.resolve(opt('out', 'out/review/perf'));
mkdirSync(out, { recursive: true });
if (apps.length === 0 || !opt('open')) {
  console.error('usage: perf-compare.mjs --open project.json --app name=folder [--app name=folder] [--runs 5] [--host electron|chromium] [--out dir]');
  process.exit(2);
}

/** One run in a process of its own; null when it fails (it is said, and tried once more). */
function run(name, folder, part, tag) {
  const file = path.join(out, `${tag}-${name}-first-use-${part}-result.json`);
  const shaders = path.join(os.tmpdir(), args.includes('--cold') ? 'muninn-perf-shaders-cold' : `muninn-perf-shaders-${name}`);
  for (let attempt = 0; attempt < 2; attempt++) {
    if (args.includes('--cold')) {
      rmSync(shaders, { recursive: true, force: true });
    }
    rmSync(file, { force: true });
    const r = spawnSync(process.execPath, [path.join(import.meta.dirname, 'perf-first-use.mjs'), '--open', opt('open'), '--host', opt('host', 'electron'), '--out', out, '--cache', path.join(out, `cache-${name}`), '--tag', `${tag}-${name}`, '--part', part], {
      env: { ...process.env, MUNINN_PERF_APP: path.resolve(folder), MESA_SHADER_CACHE_DIR: shaders, MUNINN_PERF_HOME: process.env.MUNINN_PERF_HOME ?? path.join(out, 'home') },
      encoding: 'utf8',
      timeout: 600000,
    });
    try {
      return JSON.parse(readFileSync(file, 'utf8'));
    } catch {
      console.error(`FAILED ${tag} ${name} ${part}: ${(r.stderr || r.stdout || String(r.error)).trim().split('\n').slice(0, 6).join(' | ')}`);
    }
  }
  return null;
}

const before = args.includes('--append') && existsSync(path.join(out, 'compare.json')) ? JSON.parse(readFileSync(path.join(out, 'compare.json'), 'utf8')) : null;
const results = Object.fromEntries(apps.map(([name]) => [name, before?.results[name] ?? {}]));
const total = runs + (before?.runs ?? 0);
const flat = (value, prefix = '') => Object.entries(value).flatMap(([k, v]) => (v && typeof v === 'object' ? flat(v, `${prefix}${k}.`) : typeof v === 'number' ? [[prefix + k, v]] : []));
let gpu = before?.gpu ?? '';
for (let i = before ? 1 : 0; i <= runs; i++) {
  for (const part of parts) {
    // another version goes first in each round: what one leaves the computer doing must not always fall on the same
    const turn = (i + (before?.runs ?? 0)) % apps.length;
    for (const [name, folder] of [...apps.slice(turn), ...apps.slice(0, turn)]) {
      const r = run(name, folder, part, i === 0 ? 'warm' : `r${i}`);
      gpu = r?.gpu ?? gpu;
      console.error(i === 0 ? 'warm-up' : `run ${i}/${runs}`, name, part, JSON.stringify(r?.firstDrag ?? r?.transitions ?? null));
      for (const [key, value] of i > 0 && r ? flat(r) : []) {
        (results[name][key] ??= []).push(value);
      }
    }
  }
}
const median = (list) => {
  const s = [...list].sort((a, b) => a - b);
  return s.length % 2 ? s[(s.length - 1) / 2] : Math.round((s[s.length / 2 - 1] + s[s.length / 2]) / 2);
};
const cell = (list) => (list ? `${median(list)} (${Math.min(...list)}–${Math.max(...list)}${list.length < total ? `, n=${list.length}` : ''})` : '–');
const ROWS = [
  ['firstDrag.p95', 'Primer arrastre, p95 de los pasos'],
  ['firstDrag.median', 'Primer arrastre, mediana de los pasos'],
  ['firstDrag.max', 'Primer arrastre, el paso más largo'],
  ['selectAndDragMs', 'Elegir 20 fotos y terminar el primer arrastre'],
  ['firstDrag.longestTaskMs', 'Primer arrastre, la tarea más larga de la página'],
  ['filters.ms', 'Todos los filtros del panel dibujados'],
  ['secondDrag.p95', 'Segundo arrastre, p95'],
  ['lengthAppliedMs', 'Aplicar la duración a 20 fotos'],
  ['lookTabMs', 'Abrir la pestaña Aspecto'],
  ['transitions.listMs', 'Transiciones: aparece la lista'],
  ['transitions.firstMs', 'Transiciones: primera miniatura'],
  ['transitions.allMs', 'Transiciones: las 27 miniaturas'],
  ['transitions.longestTaskMs', 'Transiciones: la tarea más larga de la página'],
  ['transitions.longestFrameMs', 'Transiciones: el fotograma más largo'],
];
const table = [
  `Medianas (mínimo–máximo) de ${total} repeticiones alternadas, en ms. ${opt('host', 'electron')}${args.includes('--cold') ? ', sin shaders guardados' : ''}, ${gpu}`,
  '',
  `| Medida | ${apps.map(([n]) => n).join(' | ')} |`,
  `| --- |${apps.map(() => ' --- |').join('')}`,
  ...ROWS.filter(([key]) => apps.some(([n]) => results[n][key])).map(([key, label]) => `| ${label} | ${apps.map(([n]) => cell(results[n][key])).join(' | ')} |`),
].join('\n');
writeFileSync(path.join(out, 'compare.json'), JSON.stringify({ gpu, runs: total, results }, null, 2));
writeFileSync(path.join(out, 'compare.md'), `${table}\n`);
console.log(table);

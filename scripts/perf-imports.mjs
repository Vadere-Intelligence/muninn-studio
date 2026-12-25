#!/usr/bin/env node
// Measures the engine (JSON-RPC over stdio) while it takes in many photos or very big videos, several builds by turns.
// Every run starts with an empty Muninn cache; with --drop-cache the media also leave the system's file cache first (Linux, no root needed).
//   node scripts/perf-imports.mjs --work DIR --runs 3 --server before=DIR --server after=DIR --scenario NAME=FOLDER[,FOLDER] ...
// Scenarios: blank (an empty film with a folder, preview included), add (files added to a film), auto (project.new with the AI),
// library (watch a folder and index it), bigvideo (blank plus waveforms, thumbnails and an edit). See docs/rendimiento/cargas-grandes.md.
import { spawn, execFileSync } from 'node:child_process';
import { mkdirSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';

const args = process.argv.slice(2);
const values = (name) => args.flatMap((a, i) => (a === name ? [args[i + 1]] : []));
const flag = (name, fallback) => values(name)[0] ?? fallback;
const work = resolve(flag('--work', '/var/tmp/muninn-perf'));
const runs = Number(flag('--runs', '3'));
const servers = values('--server').map((s) => ({ name: s.slice(0, s.indexOf('=')), dir: resolve(s.slice(s.indexOf('=') + 1)) }));
const scenarios = values('--scenario').map((s) => ({ name: s.slice(0, s.indexOf('=')), folders: s.slice(s.indexOf('=') + 1).split(',') }));
if (servers.length === 0 || scenarios.length === 0) {
  console.error('usage: perf-imports.mjs --work DIR --runs N --server NAME=DIR ... --scenario NAME=FOLDER[,FOLDER] ... [--drop-cache] [--keep-cache] [--out FILE]');
  process.exit(2);
}

const mediaIn = (folder) => readdirSync(folder, { recursive: true }).map((f) => join(folder, f)).filter((f) => statSync(f).isFile()).sort();

/** Drops the pages of the files from the system's cache, so they are read from the disk again. */
function dropFromSystemCache(folder) {
  execFileSync('python3', ['-I', '-c', 'import os,sys\nfor p in sys.argv[1:]:\n f=os.open(p,os.O_RDONLY); os.fsync(f); os.posix_fadvise(f,0,0,os.POSIX_FADV_DONTNEED); os.close(f)', ...mediaIn(folder)]);
}

/** Memory (proportional set) and running ffmpeg/ffprobe of a process and its children, and the bytes they read. */
function sampleTree(root) {
  const children = new Map();
  for (const pid of readdirSync('/proc').filter((p) => /^\d+$/.test(p))) {
    try {
      const stat = readFileSync(`/proc/${pid}/stat`, 'utf8');
      const parent = Number(stat.slice(stat.lastIndexOf(')') + 2).split(' ')[1]);
      children.set(parent, [...(children.get(parent) ?? []), Number(pid)]);
    } catch {
      // the process ended
    }
  }
  const all = [root];
  for (let i = 0; i < all.length; i++) {
    all.push(...(children.get(all[i]) ?? []));
  }
  let rssMb = 0;
  let serverMb = 0;
  let tools = 0;
  for (const pid of all) {
    try {
      const status = readFileSync(`/proc/${pid}/status`, 'utf8');
      const mb = Number(/RssAnon:\s+(\d+)/.exec(status)?.[1] ?? 0) / 1024;
      rssMb += mb;
      if (pid === root) {
        serverMb = mb;
      } else if (/^Name:\s+ff(mpeg|probe)/m.test(status)) {
        tools++;
      }
    } catch {
      // the process ended
    }
  }
  return { rssMb, serverMb, tools };
}

/** The engine that is running, one at a time: however this script ends, it does not stay behind. */
let running = null;
process.on('exit', () => running?.kill('SIGKILL'));
for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) {
  process.on(signal, () => process.exit(1));
}

class Engine {
  constructor(dir, home) {
    const cache = join(home, 'cache');
    mkdirSync(cache, { recursive: true });
    this.waiting = new Map();
    this.nextId = 1;
    this.peak = { rssMb: 0, serverMb: 0, tools: 0 };
    this.stages = [];
    this.child = spawn('dotnet', [join(dir, 'muninn-server.dll'), '--cache', cache, '--library', join(home, 'library.db')], {
      stdio: ['pipe', 'pipe', 'ignore'],
      env: { ...process.env, MUNINN_APP_CACHE: cache, XDG_CACHE_HOME: join(home, 'xdg') },
    });
    running = this.child;
    let pending = [];
    this.child.stdout.on('data', (chunk) => {
      let from = 0;
      for (let nl = chunk.indexOf(10); nl >= 0; nl = chunk.indexOf(10, from)) {
        pending.push(chunk.subarray(from, nl));
        this.receive(Buffer.concat(pending));
        pending = [];
        from = nl + 1;
      }
      pending.push(chunk.subarray(from));
    });
    this.sampler = setInterval(() => {
      const s = sampleTree(this.child.pid);
      for (const key of Object.keys(s)) {
        this.peak[key] = Math.max(this.peak[key], s[key]);
      }
    }, 250);
  }

  receive(line) {
    const msg = JSON.parse(line.toString());
    if (msg.id !== undefined && this.waiting.has(msg.id)) {
      const w = this.waiting.get(msg.id);
      this.waiting.delete(msg.id);
      msg.error ? w.reject(new Error(msg.error.message)) : w.resolve({ result: msg.result, ms: performance.now() - w.start, replyKb: line.length / 1024, firstProgressMs: w.first });
    } else if (msg.method === 'progress') {
      const w = this.waiting.get(Number(msg.params.requestId));
      if (w && msg.params.done > 0) {
        w.first ??= performance.now() - w.start;
      }
      this.stages.push({ at: performance.now(), stage: msg.params.stage });
    }
  }

  call(method, params) {
    const id = this.nextId++;
    return new Promise((done, reject) => {
      this.waiting.set(id, { resolve: done, reject, start: performance.now() });
      this.child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
    });
  }

  async stop() {
    clearInterval(this.sampler);
    const gone = new Promise((r) => this.child.once('exit', r));
    this.child.stdin.end();
    await gone;
    running = null;
  }
}

const steps = {
  async blank(engine, folder, put) {
    const made = await engine.call('project.blank', { mediaFolder: folder, useAi: true });
    put('new film', made.ms);
    put('new film: first progress', made.firstProgressMs);
    put('new film: reply KB', made.replyKb);
    const project = made.result.project;
    const cold = await engine.call('preview.prepare', { project, width: 960, deferAudio: true });
    put('preview, first time', cold.ms);
    if (cold.result.audioPending) {
      put('preview sound', (await engine.call('preview.audio', { path: cold.result.audioPending })).ms);
    }
    put('preview, again', (await engine.call('preview.prepare', { project, width: 960, deferAudio: true })).ms);
    return project;
  },
  async add(engine, folder, put) {
    const empty = (await engine.call('project.blank', {})).result.project;
    const added = await engine.call('project.addMedia', { project: empty, sources: mediaIn(folder), useAi: true, skipUnusable: true });
    put('add', added.ms);
    put('add: first progress', added.firstProgressMs);
    const again = await engine.call('project.addMedia', { project: empty, sources: mediaIn(folder), useAi: true, skipUnusable: true });
    put('add, already analysed', again.ms);
    put('edit', (await engine.call('project.update', { project: added.result.project, includePlan: false })).ms);
  },
  async auto(engine, folder, put) {
    const from = performance.now();
    const made = await engine.call('project.new', { mediaFolder: folder, songs: [], style: 'travel', seed: 7, useAi: true });
    put('automatic film', made.ms);
    const starts = new Map();
    for (const s of engine.stages) {
      if (!starts.has(s.stage)) {
        starts.set(s.stage, s.at);
      }
    }
    const list = [...starts, ['end', from + made.ms]];
    for (let i = 0; i + 1 < list.length; i++) {
      put(`automatic film: ${list[i][0]}`, list[i + 1][1] - list[i][1]);
    }
    if (flag('--save-project')) {
      writeFileSync(`${flag('--save-project')}-${engine.label}.json`, JSON.stringify(made.result.project, null, 1));
    }
  },
  async library(engine, folder, put) {
    await engine.call('library.addFolder', { path: folder });
    const scan = await engine.call('library.scan', {});
    put('library: scan and index', scan.ms);
    put('library: scan again', (await engine.call('library.scan', {})).ms);
    const query = await engine.call('library.query', {});
    put('library: list', query.ms);
    put('library: list KB', query.replyKb);
  },
  async bigvideo(engine, folder, put) {
    const project = await steps.blank(engine, folder, put);
    const files = mediaIn(folder);
    let start = performance.now();
    await Promise.all(files.map((file) => engine.call('media.waveform', { file, buckets: 400 })));
    put('waveforms', performance.now() - start);
    start = performance.now();
    for (const file of files) {
      await engine.call('media.thumbnail', { path: file, size: 320, at: 200 });
    }
    put('thumbnails at 200 s', performance.now() - start);
    put('edit', (await engine.call('project.update', { project, includePlan: false })).ms);
  },
};

const rows = new Map();
for (let run = 0; run < runs; run++) {
  for (const { name, folders } of scenarios) {
    // by turns, and the first one changes every round
    for (const server of servers.map((_, i) => servers[(i + run) % servers.length])) {
      for (const folder of folders) {
        const home = join(work, `run-${process.pid}`);
        rmSync(home, { recursive: true, force: true });
        if (args.includes('--drop-cache')) {
          dropFromSystemCache(folder);
        }
        const engine = new Engine(server.dir, home);
        engine.label = `${server.name}-${run}`;
        const put = (what, value) => {
          const key = `${name} ${folder.split('/').at(-1)} | ${what}`;
          const row = rows.get(key) ?? {};
          (row[server.name] ??= []).push(value === undefined ? null : Math.round(value));
          rows.set(key, row);
        };
        await engine.call('server.info', {});
        try {
          await steps[name](engine, folder, put);
        } catch (error) {
          console.error(`${server.name} ${name} ${folder}: ${error.message}`);
        }
        put('peak MB, engine and its tools', engine.peak.rssMb);
        put('peak MB, engine', engine.peak.serverMb);
        put('ffmpeg at once', engine.peak.tools);
        await engine.stop();
        put('cache MB', Number(execFileSync('du', ['-sm', home]).toString().split('\t')[0]));
        if (!args.includes('--keep-cache')) {
          rmSync(home, { recursive: true, force: true });
        }
        console.error(`round ${run + 1}: ${server.name} ${name} ${folder} done`);
      }
    }
  }
}

const median = (list) => [...list].sort((a, b) => a - b)[Math.floor(list.length / 2)];
const cell = (list) => {
  const known = (list ?? []).filter((v) => v !== null);
  return known.length === 0 ? '-' : `${median(known)} (${Math.min(...known)}–${Math.max(...known)})`;
};
console.log(`| measure (ms unless it says otherwise) | ${servers.map((s) => s.name).join(' | ')} |\n|---|${servers.map(() => '---|').join('')}`);
for (const [key, row] of rows) {
  console.log(`| ${key.replace(' | ', ': ')} | ${servers.map((s) => cell(row[s.name])).join(' | ')} |`);
}
if (flag('--out')) {
  writeFileSync(flag('--out'), JSON.stringify(Object.fromEntries(rows), null, 1));
}

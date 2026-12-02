#!/usr/bin/env node
// Start-up time of the app server: process start -> server.info, and the two calls the first screen makes (system.check, transition.list).
//   node scripts/perf-startup.mjs [dir with muninn-server.dll] [ENV=VALUE,ENV=VALUE]
import { spawn } from 'node:child_process';
import { homedir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = resolve(fileURLToPath(import.meta.url), '..', '..');
const dir = process.argv[2] ?? join(here, 'src/Muninn.Server/bin/Release/net10.0');
const extra = process.argv[3] ? Object.fromEntries(process.argv[3].split(',').map((kv) => kv.split('='))) : {};
const t0 = performance.now();
const child = spawn('dotnet', [join(dir, 'muninn-server.dll'), '--cache', join(homedir(), '.cache', 'muninn-perf', 'startup-cache')], { stdio: ['pipe', 'pipe', 'ignore'], env: { ...process.env, ...extra } });
let buffer = '';
const marks = {};
let sent = 0;
const send = (method) => {
  child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: ++sent, method, params: {} }) + '\n');
  marks[sent] = [method, performance.now()];
};
child.stdout.on('data', (d) => {
  buffer += d;
  let i;
  while ((i = buffer.indexOf('\n')) >= 0) {
    const line = JSON.parse(buffer.slice(0, i));
    buffer = buffer.slice(i + 1);
    if (line.id) {
      marks[line.id].push(performance.now());
      if (line.id === 1) {
        send('system.check');
        send('transition.list');
      }
      if (line.id === 3) {
        child.stdin.end();
      }
    }
  }
});
send('server.info');
child.on('exit', () => {
  console.log(
    Object.values(marks)
      .map(([m, a, b]) => `${m} ${Math.round(b - a)} ms (ready at ${Math.round(b - t0)} ms)`)
      .join(' | '),
  );
});

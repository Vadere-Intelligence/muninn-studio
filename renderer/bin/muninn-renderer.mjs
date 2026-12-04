#!/usr/bin/env node
// Standalone entry point: muninn-renderer --plan plan.json --out video.mp4 [--hw vaapi|nvenc|videotoolbox]
import { spawn } from 'node:child_process';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const here = path.dirname(fileURLToPath(import.meta.url));
const electron = require('electron');
const main = path.join(here, '..', 'dist', 'main.cjs');
const child = spawn(electron, ['--no-sandbox', main, ...process.argv.slice(2)], { stdio: 'inherit' });
child.on('exit', (code) => process.exit(code ?? 1));

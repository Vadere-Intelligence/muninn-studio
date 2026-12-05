// CI helper: puts the same pinned ffmpeg/ffprobe the installers bundle (SHA-256 checked) into a folder and prints that folder, for the test jobs
// of Windows and macOS. Usage: node scripts/ci-ffmpeg.mjs <folder>   (Linux uses the distribution's ffmpeg)
import { spawnSync } from 'node:child_process';
import { chmodSync, copyFileSync, mkdirSync, readFileSync, rmSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { download } from './dist-common.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const dest = path.resolve(process.argv[2] ?? path.join(root, 'out', 'ci-ffmpeg'));
const cache = path.join(dest, 'downloads');
mkdirSync(dest, { recursive: true });

function unzip(zip, to) {
  rmSync(to, { recursive: true, force: true });
  mkdirSync(to, { recursive: true });
  const tar = process.platform === 'win32' ? `${process.env.SystemRoot ?? 'C:\\Windows'}\\System32\\tar.exe` : 'tar';
  const r = spawnSync(tar, ['-xf', zip, '-C', to], { stdio: 'inherit' });
  if (r.status !== 0) {
    throw new Error(`could not unpack ${zip}`);
  }
}

if (process.platform === 'win32') {
  const m = JSON.parse(readFileSync(path.join(root, 'scripts', 'win-deps.json'), 'utf8')).ffmpeg;
  const work = path.join(dest, 'unpacked');
  unzip(await download(m, cache), work);
  for (const f of ['ffmpeg.exe', 'ffprobe.exe']) {
    copyFileSync(path.join(work, m.folder, 'bin', f), path.join(dest, f));
  }
  rmSync(work, { recursive: true, force: true });
} else if (process.platform === 'darwin') {
  const m = JSON.parse(readFileSync(path.join(root, 'scripts', 'mac-bundle.json'), 'utf8')).ffmpeg;
  for (const tool of ['ffmpeg', 'ffprobe']) {
    const work = path.join(dest, `unpacked-${tool}`);
    unzip(await download(m[tool], cache), work);
    copyFileSync(path.join(work, tool), path.join(dest, tool));
    chmodSync(path.join(dest, tool), 0o755);
    rmSync(work, { recursive: true, force: true });
  }
} else {
  throw new Error('Linux uses the distribution ffmpeg (apt-get install ffmpeg).');
}
console.log(dest);

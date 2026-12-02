import { existsSync, mkdirSync, rmSync, symlinkSync } from 'node:fs';
import path from 'node:path';
import { e2eRoot, runDir, runName } from './lib/env';
import { ensureMedia } from './lib/media';

export default async function globalSetup(): Promise<void> {
  runName();
  mkdirSync(runDir(), { recursive: true });
  ensureMedia();
  const latest = path.join(e2eRoot, 'latest');
  try {
    rmSync(latest, { force: true });
    symlinkSync(runDir(), latest);
  } catch {
    // not important
  }
  if (!existsSync(runDir())) {
    throw new Error('could not create the run folder');
  }
  console.log(`e2e run: ${runDir()}`);
}

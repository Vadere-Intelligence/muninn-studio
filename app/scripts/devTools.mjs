// Developer convenience, never shipped: the optional packs (models, piper, whisper, OpenBDAuth...) live in the developer's own tools folder.
// Returns { MUNINN_TOOLS } for `npm run app:dev` and the e2e runs when the variable is not set and that folder exists, else {}.
import { existsSync } from 'node:fs';
import os from 'node:os';
import path from 'node:path';

export const devToolsFolder = path.join(os.homedir(), 'projects', 'photostory-tools');

export function devToolsEnv(env = process.env) {
  if (env.MUNINN_TOOLS && env.MUNINN_TOOLS.trim()) {
    return {};
  }
  return existsSync(devToolsFolder) ? { MUNINN_TOOLS: devToolsFolder } : {};
}

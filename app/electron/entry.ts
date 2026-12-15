// First file Electron runs. The same executable is also the headless exporter: the .NET server starts it with MUNINN_RENDERER_MAIN as its
// first script argument, and then it must behave exactly like `electron renderer/dist/main.cjs` (a packaged app would otherwise ignore that argument).
import { app } from 'electron';
import path from 'node:path';
import { startOnRightPlatform } from './ozoneStart';

/** The packaged app only runs the exporter it ships (inside its resources), never a script an environment variable points to elsewhere. */
function trusted(script: string): boolean {
  if (!app.isPackaged) {
    return true;
  }
  const resources = path.resolve(process.resourcesPath) + path.sep;
  return path.resolve(script).startsWith(resources);
}

const exporter = process.env.MUNINN_RENDERER_MAIN;
if (exporter && process.argv.includes(exporter) && trusted(exporter)) {
  require(exporter);
} else {
  startOnRightPlatform();
  require(path.join(__dirname, 'app.cjs'));
}

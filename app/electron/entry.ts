// First file Electron runs. The same executable is also the headless exporter: the .NET server starts it with MUNINN_RENDERER_MAIN as its
// first script argument, and then it must behave exactly like `electron renderer/dist/main.cjs` (a packaged app would otherwise ignore that argument).
import path from 'node:path';

const exporter = process.env.MUNINN_RENDERER_MAIN;
if (exporter && process.argv.includes(exporter)) {
  require(exporter);
} else {
  require(path.join(__dirname, 'app.cjs'));
}

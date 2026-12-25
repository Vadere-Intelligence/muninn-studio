import { isProjectFileName, readProjectFile } from './projectFile';
import { _electron as electron, expect, test } from '@playwright/test';
import type { ElectronApplication, Locator, Page, TestInfo } from '@playwright/test';
import { createRequire } from 'node:module';
import { copyFileSync, existsSync, mkdirSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { appDir, baseProject, cacheDir, devToolsEnv, runDir } from './env';
import { ensureMedia } from './media';
import type { Media } from './media';

const require = createRequire(import.meta.url);

/** Console noise that is known and harmless. Anything else of type error counts as a failure. */
const IGNORED_CONSOLE = [
  /Autofill\./,
  /Electron Security Warning/,
  /Download the React DevTools/,
  /ResizeObserver loop/,
  /Failed to load resource: net::ERR_(FILE_NOT_FOUND|ABORTED)/,
  /GPU stall due to ReadPixels/,
  /Automatic fallback to software WebGL/,
];
/** Lines on the main process stderr that mean the GPU or the exporter went wrong. */
const GL_PROBLEM = /GL_INVALID_|GL ERROR|WebGL: INVALID|CONTEXT_LOST|Context Lost|GLES2: \[|Unhandled(Promise)?Rejection/i;

export interface LaunchOptions {
  /** Spec name: folder under the run directory. */
  name: string;
  env?: Record<string, string>;
  /** Show the first-run check screen (MUNINN_FIRST_RUN=1). Default false: the helper skips it if it shows up. */
  firstRun?: boolean;
  /** Language of the app for this launch (MUNINN_LANG). Every spec selects by Spanish text, so Spanish is the default. */
  lang?: 'es' | 'en';
  width?: number;
  height?: number;
}

export class Muninn {
  readonly problems: string[] = [];
  private shotIndex = 0;
  private problemMark = 0;
  curSize = '';
  /** Names of the tests whose problems have been reported already. */
  constructor(
    readonly app: ElectronApplication,
    readonly page: Page,
    readonly dir: string,
    readonly projectsDir: string,
    readonly media: Media,
  ) {}

  static async launch(opts: LaunchOptions): Promise<Muninn> {
    const media = ensureMedia();
    const dir = path.join(runDir(), opts.name);
    const userData = path.join(dir, 'profile');
    const projectsDir = path.join(dir, 'projects');
    mkdirSync(userData, { recursive: true });
    mkdirSync(projectsDir, { recursive: true });
    mkdirSync(cacheDir(), { recursive: true });
    const env: Record<string, string> = {
      ...devToolsEnv(),
      ...(process.env as Record<string, string>),
      MUNINN_USER_DATA: userData,
      MUNINN_APP_CACHE: cacheDir(),
      MUNINN_PROJECTS: projectsDir,
      MUNINN_SHADERS: path.join(userData, 'shaders'),
      MUNINN_FAKE_DRIVE: '1',
      MUNINN_BURN_DRYRUN: '1',
      // the library and the camera-import folder of a spec are its own: nothing touches the real ones
      MUNINN_LIBRARY: path.join(dir, 'library', 'library.db'),
      MUNINN_IMPORT_DEST: path.join(dir, 'imported'),
      // window.__muninn (seek, play, stats...): only installed when asked for.
      MUNINN_DEBUG_HOOKS: '1',
      // the whole battery reads Spanish texts: force it whatever the machine's language is (the English spec asks for 'en')
      MUNINN_LANG: opts.lang ?? 'es',
      ...(opts.firstRun ? { MUNINN_FIRST_RUN: '1' } : {}),
      ...opts.env,
    };
    const app = await electron.launch({
      executablePath: require('electron') as string,
      // E2E_ELECTRON_ARGS: switches only the machine of the run needs (the CI runner, see e2e-linux in ci.yml)
      args: [...(process.env.E2E_ELECTRON_ARGS ?? '').split(' ').filter(Boolean), '--no-sandbox', '--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream', appDir],
      env,
      timeout: 120000,
    });
    const page = await app.firstWindow();
    const m = new Muninn(app, page, dir, projectsDir, media);
    page.setDefaultTimeout(30000);
    page.on('console', (msg) => {
      if (msg.type() === 'error' && !IGNORED_CONSOLE.some((re) => re.test(msg.text()))) {
        m.problems.push(`console.error: ${msg.text().slice(0, 300)}`);
      }
      // Closing a preview calls loseContext(); when the browser dropped that context a moment earlier (it keeps 16 and drops the oldest, and a busy GPU process does
      // the same) Chrome logs this line. The context is gone either way and nothing leaks, so it is not a failure of the app.
      if (msg.type() === 'warning' && GL_PROBLEM.test(msg.text()) && !/CONTEXT_LOST_WEBGL: loseContext: context lost/.test(msg.text())) {
        const at = msg.location();
        m.problems.push(`console.warning (GL): ${msg.text().slice(0, 300)} @ ${at.url.split('/').pop()}:${at.lineNumber}:${at.columnNumber}`);
      }
    });
    page.on('pageerror', (e) => m.problems.push(`pageerror: ${e.message.slice(0, 300)}`));
    app.process().stderr?.on('data', (b: Buffer) => {
      for (const line of b.toString().split('\n')) {
        if (GL_PROBLEM.test(line) && !/Automatic fallback/.test(line)) {
          m.problems.push(`main stderr: ${line.slice(0, 300)}`);
        }
      }
    });
    await page.waitForLoadState('domcontentloaded');
    await m.installDialogs();
    await m.size(opts.width ?? 1280, opts.height ?? 720);
    return m;
  }

  async close(): Promise<void> {
    await this.app.close().catch(() => undefined);
  }

  // ---------- problems ----------

  /** Starts counting problems for a test. */
  beginTest(): void {
    this.problemMark = this.problems.length;
  }

  /** Problems since `beginTest`. */
  newProblems(): string[] {
    return this.problems.slice(this.problemMark);
  }

  // ---------- window, theme, screenshots ----------

  async size(w: number, h: number): Promise<void> {
    this.curSize = `${w}x${h}`;
    await this.app.evaluate(({ BrowserWindow }, [cw, ch]) => BrowserWindow.getAllWindows()[0].setContentSize(cw, ch), [w, h]);
    await this.page.waitForTimeout(500);
  }

  async theme(t: 'dark' | 'light'): Promise<void> {
    await this.page.evaluate((v) => {
      document.documentElement.dataset.theme = v;
    }, t);
    await this.page.waitForTimeout(250);
  }

  /** Screenshot of the whole window into the run folder (and attached to the report). */
  async shot(label: string, info?: TestInfo): Promise<string> {
    const file = path.join(this.dir, 'shots', `${String(++this.shotIndex).padStart(3, '0')}-${label.replace(/[^a-z0-9-_]+/gi, '-')}.png`);
    mkdirSync(path.dirname(file), { recursive: true });
    let b64: string | null = null;
    for (let attempt = 0; attempt < 6 && !b64; attempt++) {
      try {
        b64 = await this.app.evaluate(async ({ BrowserWindow }) => (await BrowserWindow.getAllWindows()[0].webContents.capturePage()).toPNG().toString('base64'));
      } catch {
        await this.page.waitForTimeout(700);
      }
    }
    if (b64) {
      writeFileSync(file, Buffer.from(b64, 'base64'));
      if (info) {
        await info.attach(label, { path: file, contentType: 'image/png' });
      }
    }
    return file;
  }

  // ---------- dialogs (native pickers are replaced by values the test sets) ----------

  private async installDialogs(): Promise<void> {
    await this.app.evaluate(({ dialog, shell }) => {
      const g = globalThis as any;
      // The real browser must not open: it is not what is tried, and it keeps the pipes of the app, so Playwright waited for ever for the app to close.
      g.__opened = [];
      shell.openExternal = (async (url: string) => void g.__opened.push(url)) as any;
      g.__dlg = { folder: '', songs: [], pick: [], iso: '', project: '', lut: '', shader: '', gpx: '', saveDir: '', savePrefix: '', saveAs: '', messages: [], answer: 1, asked: 0 };
      // Questions (e.g. "close anyway?" with work in progress): answered with `answer` (1 = the second button) and remembered.
      dialog.showMessageBox = (async (_w: unknown, options: any) => {
        const d = g.__dlg;
        d.messages.push(String((options ?? _w)?.message ?? ''));
        return { response: d.answer, checkboxChecked: false };
      }) as any;
      dialog.showOpenDialog = (async (_w: unknown, options: any) => {
        const d = g.__dlg;
        d.asked++;
        const title: string = options?.title ?? '';
        if (options?.properties?.includes('openDirectory')) {
          return { canceled: !d.folder, filePaths: d.folder ? [d.folder] : [] };
        }
        if (/fotos o vídeos|photos or videos/.test(title)) {
          return { canceled: d.pick.length === 0, filePaths: d.pick };
        }
        if (/imagen del disco|copia del disco|disc image|disc copy/.test(title)) {
          return { canceled: !d.iso, filePaths: d.iso ? [d.iso] : [] };
        }
        if (/proyecto|project/i.test(title)) {
          return { canceled: !d.project, filePaths: d.project ? [d.project] : [] };
        }
        if (title.includes('.gpx')) {
          return { canceled: !d.gpx, filePaths: d.gpx ? [d.gpx] : [] };
        }
        if (title.includes('.glsl')) {
          return { canceled: !d.shader, filePaths: d.shader ? [d.shader] : [] };
        }
        if (/filtro de color|colour filter/.test(title)) {
          return { canceled: !d.lut, filePaths: d.lut ? [d.lut] : [] };
        }
        return { canceled: d.songs.length === 0, filePaths: d.songs };
      }) as any;
      dialog.showSaveDialog = (async (_w: unknown, options: any) => {
        const d = g.__dlg;
        const base = d.saveAs || `${d.savePrefix}${(options?.defaultPath ?? 'out').split('/').pop()}`;
        return { canceled: !d.saveDir, filePath: `${d.saveDir}/${base}` };
      }) as any;
    });
  }

  async setDialogs(v: Partial<{ folder: string; songs: string[]; pick: string[]; iso: string; project: string; lut: string; shader: string; gpx: string; saveDir: string; savePrefix: string; saveAs: string; answer: number }>): Promise<void> {
    await this.app.evaluate((_e, patch) => Object.assign((globalThis as any).__dlg, patch), v);
  }

  /** The web pages the app has asked the system to open. */
  async openedPages(): Promise<string[]> {
    return this.app.evaluate(() => (globalThis as any).__opened);
  }

  /** How many times the app has asked for files or a folder: a change means it already has the answer of that moment. */
  async timesAsked(): Promise<number> {
    return this.app.evaluate(() => (globalThis as any).__dlg.asked);
  }

  /** Folder where the save dialogs write. Pass `as` for an exact file name, `prefix` to tell exports apart. */
  async saveTo(dir: string, opts: { prefix?: string; as?: string } = {}): Promise<void> {
    mkdirSync(dir, { recursive: true });
    await this.setDialogs({ saveDir: dir, savePrefix: opts.prefix ?? '', saveAs: opts.as ?? '' });
  }

  // ---------- start, check, create ----------

  /** Goes through the first-run check screen if it is showing. */
  async passCheck(): Promise<void> {
    const start = this.page.getByRole('button', { name: /^(Empezar|Get started)$/ });
    await start.click({ timeout: 8000 }).catch(() => undefined);
  }

  /** Start screen: pick a folder and songs with the (stubbed) pickers and press "Crear película". Resolves when the editor is open. */
  async createProject(folder: string, songs: string[], opts: { fixedPace?: number | null } = {}): Promise<void> {
    const page = this.page;
    await this.passCheck();
    await this.setDialogs({ folder, songs });
    await page.getByRole('button', { name: 'Elegir la carpeta de fotos' }).click();
    await page.getByRole('radio', { name: 'Mis canciones' }).click();
    await page.getByText('Arrastra tus canciones aquí').click();
    await page.waitForTimeout(1500);
    await page.getByRole('button', { name: /Crear película/ }).click();
    await this.waitEditor(900000);
    await this.settle();
    if (opts.fixedPace !== null) {
      await this.fixedPace(opts.fixedPace ?? 1);
    }
  }

  /**
   * Leaves the premiere of a film that was just made, if it is showing. While it plays the button is «Saltar»; its end screen has «Retocarla antes» instead, and
   * the film can end between looking for a button and pressing it: press whichever is there until the premiere is gone. Without a graphics card the first
   * frames stop the page for half a minute, and a press waits for them.
   */
  private async leavePremiere(skip: string): Promise<void> {
    const leave = this.page.getByRole('button', { name: skip, exact: true }).or(this.page.getByRole('button', { name: /^(Retocarla antes|Touch it up first)$/ }));
    if ((await leave.count()) === 0) {
      return;
    }
    await expect(async () => {
      if ((await leave.count()) > 0) {
        await leave.first().click({ timeout: 20000 });
      }
      await expect(leave).toHaveCount(0, { timeout: 1000 });
    }, 'the premiere closes').toPass({ timeout: 180000 });
    await this.page.waitForTimeout(400);
  }

  async waitEditor(timeout = 120000): Promise<void> {
    await this.page.getByLabel('Vista previa de la película').waitFor({ timeout });
    await this.page.waitForTimeout(1200);
    // a film that was just made opens with its premiere: skip it
    await this.leavePremiere('Saltar');
    // the window may have been resized by the app while it was loading: put it back
    const [w, h] = (this.curSize || '1280x720').split('x').map(Number);
    await this.size(w, h);
    // a remembered timeline mode would hide the storyboard the journeys use
    const board = this.page.getByRole('tab', { name: 'Escenas', exact: true });
    if ((await board.count()) > 0 && (await board.getAttribute('aria-selected')) !== 'true') {
      await board.click();
    }
  }

  /** `waitEditor` for a run in another language: the names of the preview, the premiere's «Skip» button and the storyboard tab are passed in. */
  async waitEditorLang(preview: string, skip: string, board: string): Promise<void> {
    await this.page.getByLabel(preview).waitFor({ timeout: 900000 });
    await this.page.waitForTimeout(1200);
    await this.leavePremiere(skip);
    const [w, h] = (this.curSize || '1280x720').split('x').map(Number);
    await this.size(w, h);
    const tab = this.page.getByRole('tab', { name: board, exact: true });
    if ((await tab.count()) > 0 && (await tab.getAttribute('aria-selected')) !== 'true') {
      await tab.click();
    }
  }

  /** Opens a project file with the stubbed "Abrir proyecto" picker. */
  async openProject(file: string): Promise<void> {
    await this.passCheck();
    await this.setDialogs({ project: file });
    // Ctrl+O can be lost while the window is still settling: ask again until the editor shows up
    for (let attempt = 0; attempt < 4; attempt++) {
      await this.page.keyboard.press('Control+o');
      if (await this.page.getByLabel('Vista previa de la película').waitFor({ timeout: 25000 }).then(() => true, () => false)) {
        break;
      }
    }
    await this.waitEditor(240000);
    await this.settle();
  }

  /** Copies the project made by the "create" spec into this spec's projects folder and opens it. */
  async openBaseProject(): Promise<string> {
    const src = baseProject();
    if (!existsSync(src)) {
      throw new Error('the base project is missing: run the "create" spec first (npm run e2e runs it before the others)');
    }
    const dest = path.join(this.projectsDir, 'journey.muninn');
    copyFileSync(src, dest);
    await this.openProject(dest);
    return dest;
  }

  /** Film settings: fixed time per photo, in seconds (1 = the minimum, so exports stay short). */
  async fixedPace(seconds = 1): Promise<void> {
    const page = this.page;
    await page.getByRole('button', { name: 'Ajustes' }).click();
    await page.waitForTimeout(400);
    await this.settingsFold('Tiempos');
    await page.getByRole('group', { name: 'Tiempo por foto' }).or(page.getByRole('radiogroup', { name: 'Tiempo por foto' })).getByText('Fijo').click();
    await this.settle();
    const slider = page.getByRole('slider', { name: 'Tiempo por foto' });
    await slider.focus();
    await page.keyboard.press('Home');
    for (let i = 1; i < seconds; i++) {
      await page.keyboard.press('ArrowRight');
    }
    await this.settle();
    await page.keyboard.press('Escape');
    await page.waitForTimeout(400);
  }

  // ---------- editor helpers ----------

  /** Waits for the "Guardado" badge: every edit has been applied and written to the project file. */
  async settle(timeout = 240000, saved = 'Guardado'): Promise<void> {
    await this.page.waitForTimeout(400);
    await this.page.getByRole('status').filter({ hasText: saved }).waitFor({ timeout });
    await this.page.waitForTimeout(400);
  }

  tiles(): Locator {
    return this.page.locator('[aria-label^="Escena "][aria-pressed]');
  }

  chips(): Locator {
    return this.page.locator('button[aria-label^="Transición:"]');
  }

  async seek(t: number, wait = 900): Promise<void> {
    await this.page.evaluate((x) => window.__muninn?.seek(x), t);
    await this.page.waitForTimeout(wait);
  }

  time(): Promise<number> {
    return this.page.evaluate(() => window.__muninn!.time());
  }

  duration(): Promise<number> {
    return this.page.evaluate(() => window.__muninn!.duration());
  }

  stats(): Promise<{ fps: number; framesDrawn: number; [k: string]: number }> {
    return this.page.evaluate(() => ({ t: window.__muninn!.time(), ...(window.__muninn!.stats() as any) }));
  }

  async addMenu(item: RegExp | string): Promise<void> {
    await this.page.getByRole('button', { name: 'Añadir', exact: true }).click();
    await this.page.getByRole('menuitem', { name: item }).click();
  }

  /** Picks an option of one of the app's drop-downs (`components/ui/select.tsx`, a Radix Select: role combobox, items role option). */
  async choose(label: string | RegExp, option: string | RegExp, scope: Locator | Page = this.page): Promise<void> {
    await scope.getByRole('combobox', { name: label }).click();
    await this.page.getByRole('option', { name: option }).first().click();
  }

  /** Opens a tab of the scene panel («Básico», «Aspecto» or «Más»). The panel remembers the last one, so always call this before using a control that lives in a tab. */
  async inspectorTab(name: 'Básico' | 'Aspecto' | 'Más'): Promise<void> {
    const tab = this.page.getByRole('tab', { name, exact: true });
    await tab.click();
  }

  /** Opens a folded block of the film settings (e.g. «Tiempos», «Formato») if it is closed. */
  async settingsFold(title: string): Promise<void> {
    const trigger = this.page.getByRole('button', { name: new RegExp(`^${title}`) }).first();
    if ((await trigger.getAttribute('aria-expanded')) !== 'true') {
      await trigger.click();
    }
  }

  /** Whether an optional part is installed, as the check screen says it (the ids of `system.check`). */
  async hasPart(id: string): Promise<boolean> {
    return this.page.evaluate(async (part) => {
      const check = (await window.muninn.call('system.check', {}, 9003)) as { items: { id: string; ok: boolean }[] };
      const item = check.items.find((i) => i.id === part);
      if (!item) {
        throw new Error(`the system check no longer lists ${part}`);
      }
      return item.ok;
    }, id);
  }

  /** Whether the models that look at the photos are installed. Without them Muninn knows no place and no date, and a new film has no opening slide by itself. */
  hasPhotoModels(): Promise<boolean> {
    return this.hasPart('models-photos');
  }

  /** Whether the library of music and effects is installed. Without it the start screen does not offer «Música de Muninn». */
  hasSoundLibrary(): Promise<boolean> {
    return this.hasPart('audio-library');
  }

  /** Opens the panel of the opening slide: from its card, or from the settings («Portada › Editar el texto») when the film has none yet. */
  async openCover(): Promise<void> {
    const card = this.page.getByRole('button', { name: 'Portada con el título y la fecha' });
    if ((await card.count()) > 0) {
      await card.click();
    } else {
      await this.page.getByRole('button', { name: 'Ajustes' }).click();
      await this.settingsFold('Portada');
      await this.page.getByRole('button', { name: /Editar el texto/ }).click();
    }
    await this.page.getByRole('textbox', { name: 'Título', exact: true }).waitFor();
  }

  async moreOptions(): Promise<void> {
    const b = this.page.getByRole('button', { name: 'Más opciones' }).first();
    if ((await b.count()) > 0 && (await b.getAttribute('aria-expanded')) !== 'true') {
      await b.click();
    }
  }

  /** Newest project file of this run's projects folder, parsed. */
  project(): any {
    const files = readdirSync(this.projectsDir).filter(isProjectFileName).map((f) => path.join(this.projectsDir, f));
    files.sort((a, b) => statSync(b).mtimeMs - statSync(a).mtimeMs);
    if (files.length === 0) {
      throw new Error('no project file yet');
    }
    return readProjectFile(files[0]);
  }

  projectFile(): string {
    const files = readdirSync(this.projectsDir).filter(isProjectFileName).map((f) => path.join(this.projectsDir, f));
    files.sort((a, b) => statSync(b).mtimeMs - statSync(a).mtimeMs);
    return files[0];
  }

  visualTrack(): any[] {
    return this.project().films[0].tracks.visual;
  }

  private rpcId = 900000;

  /** Render plan of the current project as the server computes it: where every clip, text and overlay sits (seconds). */
  async plan(): Promise<{ fps: number; duration: number; clips: { kind: string; at: number; len: number; source?: string }[]; texts: { id: string; at: number; len: number; text: string }[]; raw: any }> {
    const file = this.projectFile();
    const id = this.rpcId++;
    const opened = await this.page.evaluate(([f, i]) => (window as any).muninn.call('project.open', { path: f }, i), [file, id] as [string, number]);
    const plan = opened.plan;
    const fps = plan.fps.num / plan.fps.den;
    return {
      fps,
      duration: plan.duration,
      clips: plan.clips.map((c: any) => ({ kind: c.kind, at: c.startFrame / fps, len: c.frames / fps, source: c.source ?? c.path })),
      texts: (plan.texts ?? []).map((x: any) => ({ id: x.id, at: x.startFrame / fps, len: x.frames / fps, text: String(x.item?.text ?? '') })),
      raw: plan,
    };
  }

  /** Scene `index` of the project in a plan: the plan has one clip more, first, when the film opens with its slide. */
  sceneClip(plan: Awaited<ReturnType<Muninn['plan']>>, index: number): { kind: string; at: number; len: number; source?: string } {
    const clip = plan.clips[index + plan.clips.length - this.visualTrack().length];
    if (!clip) {
      throw new Error(`scene ${index} is not in the render plan`);
    }
    return clip;
  }

  /** Exports with the MP4 dialog. `profile` is the name of the profile radio (e.g. /Alta calidad/). Returns the written file. */
  /**
   * Opens «Exportar» and walks the «¿Dónde la vas a ver?» lists: `openExport('En el móvil', 'Enviar por WhatsApp')`. Each step is the visible
   * name of a row (a string is matched from its start).
   */
  async openExport(...steps: (string | RegExp)[]): Promise<void> {
    const page = this.page;
    await page.getByRole('button', { name: 'Exportar' }).click();
    await page.waitForTimeout(600);
    for (const step of steps) {
      await page
        .getByRole('dialog')
        .getByRole('button', { name: typeof step === 'string' ? new RegExp(`^${step.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}`) : step })
        .first()
        .click();
      await page.waitForTimeout(300);
    }
  }

  /** The rows that lead to an MP4 profile, by the profile's old name (Alta calidad, Más pequeño, Para el móvil, YouTube 4K, Personalizado). */
  static exportSteps(profile: RegExp | string): { steps: string[]; radio: RegExp | string | null } {
    const name = String(profile);
    if (/Para el móvil|vertical/i.test(name)) {
      return { steps: ['En el móvil', 'En vertical'], radio: null };
    }
    if (/YouTube/.test(name)) {
      return { steps: ['En YouTube'], radio: null };
    }
    if (/Personalizado|medida/.test(name)) {
      return { steps: ['Más opciones', 'Formato a medida'], radio: null };
    }
    return { steps: ['En este ordenador'], radio: profile };
  }

  async exportMp4(profile: RegExp | string, prefix: string): Promise<string> {
    const page = this.page;
    const dir = path.join(this.dir, 'exports');
    await this.saveTo(dir, { prefix: `${prefix}-` });
    await this.closeDialogs();
    const route = Muninn.exportSteps(profile);
    await this.openExport(...route.steps);
    if (route.radio) {
      await page.getByRole('radio', { name: route.radio }).click();
    }
    await page.getByRole('button', { name: 'Guardar película…' }).click();
    await this.waitExportDone();
    // The last screen: watch it, open its folder, nothing left to choose, and no second «exported» toast over the dialog.
    await expect(page.getByRole('button', { name: 'Ver la película' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Abrir carpeta' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Guardar película…' })).toHaveCount(0);
    await expect(page.getByText('Película exportada')).toHaveCount(0);
    await expect(page.getByTestId('export-poster').getByRole('img'), 'a frame of the film as the poster').toBeVisible({ timeout: 60000 });
    const file = newestFile(dir, `${prefix}-`, '.mp4');
    await page.getByRole('button', { name: 'Cerrar' }).first().click();
    await page.waitForTimeout(400);
    return file;
  }

  async waitExportDone(timeout = 1200000): Promise<void> {
    const page = this.page;
    const done = page.getByRole('dialog').getByText(/Tu película está lista|Todo preparado para grabar|Tu (GIF|foto) está list[oa]|Tus imágenes están listas|El sonido está listo/);
    const failed = page.getByText(/No ha podido crearse|No se ha podido (guardar|crear)/);
    await expect(done.or(failed).first()).toBeVisible({ timeout });
    expect(await failed.count(), 'the export reported a failure').toBe(0);
  }

  async closeDialogs(): Promise<void> {
    await this.page.keyboard.press('Escape');
    await this.page.waitForTimeout(300);
  }
}

export function newestFile(dir: string, prefix = '', ext = ''): string {
  const files = readdirSync(dir).filter((f) => f.startsWith(prefix) && f.endsWith(ext)).map((f) => path.join(dir, f));
  files.sort((a, b) => statSync(b).mtimeMs - statSync(a).mtimeMs);
  if (files.length === 0) {
    throw new Error(`no file with prefix "${prefix}" in ${dir}`);
  }
  return files[0];
}

/**
 * Registers the beforeAll/afterAll/afterEach of a journey: one app per spec file, shared by its serial tests.
 * `setup` runs once after launch (e.g. open the base project). `apart`: no test needs what another one did, so the ones after a failure run too (with the
 * app opened and set up again).
 */
export function journey(opts: LaunchOptions & { apart?: boolean }, setup?: (m: Muninn) => Promise<void>): { m: () => Muninn } {
  let current: Muninn | null = null;
  test.describe.configure({ mode: opts.apart ? 'default' : 'serial' });
  test.beforeAll(async () => {
    current = await Muninn.launch(opts);
    if (setup) {
      await setup(current);
    }
  });
  test.beforeEach(async () => {
    current?.beginTest();
  });
  test.afterEach(async ({}, info) => {
    const m = current;
    if (!m) {
      return;
    }
    if (info.status !== info.expectedStatus) {
      await m.shot(`FAILED-${info.title}`, info).catch(() => undefined);
    }
    if (info.status === 'skipped') {
      return;
    }
    const problems = m.newProblems();
    if (problems.length > 0) {
      await info.attach('console-problems', { body: problems.join('\n'), contentType: 'text/plain' });
    }
    expect(problems, 'console errors, GL errors or unhandled rejections during this test').toEqual([]);
  });
  test.afterAll(async () => {
    await current?.close();
    current = null;
  });
  return { m: () => current! };
}

declare global {
  interface Window {
    __muninn?: { debug?: () => unknown; stats: () => unknown; seek: (t: number) => void; play: () => void; pause: () => void; time: () => number; duration: () => number };
  }
}

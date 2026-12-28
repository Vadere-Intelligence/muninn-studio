// The extras (AI models and the sound library) for the agent server: the downloader, the installer and the remover of the app, run in plain Node.
import { readFileSync, promises as fs } from 'node:fs';
import { installLibrary } from '../../electron/libraryInstaller';
import { downloadPacks, ModelDownloadError, packStates } from '../../electron/modelDownloader';
import { freeSpace, removePack } from '../../electron/modelRemoval';
import { LIBRARY_PACKAGE, libraryDownloadable, type LibraryPackage } from '@shared/library';
import { MODEL_PACKS, packBytes, resolvePacks, type ModelPack } from '@shared/models';
import { bytesToDownload } from '@/lib/models';
import { f, t, tDynamic } from '@/lib/i18n';
import type { Query } from './queries';
import { RuleError } from './rules';

/** Another program (the app) is writing a part that changed this recently. */
const WRITING_MS = 30_000;

/** What can be downloaded. MUNINN_AGENT_EXTRAS names a file with other packs, for the tests: only then may an address be `http:`. */
function catalogue(): { packs: readonly ModelPack[]; library: LibraryPackage; allowHttp: boolean } {
  const file = process.env.MUNINN_AGENT_EXTRAS;
  return file ? { ...(JSON.parse(readFileSync(file, 'utf8')) as { packs: ModelPack[]; library: LibraryPackage }), allowHttp: true } : { packs: MODEL_PACKS, library: LIBRARY_PACKAGE, allowHttp: false };
}

async function refuseWhileWriting(files: string[]): Promise<void> {
  for (const file of files) {
    const changed = await fs.stat(`${file}.part`).then((s) => s.mtimeMs, () => 0);
    if (Date.now() - changed < WRITING_MS) {
      throw new RuleError('download-running');
    }
  }
}

function failed(e: unknown): never {
  if (e instanceof RuleError || (e instanceof Error && e.name === 'AbortError')) {
    throw e;
  }
  if (e instanceof ModelDownloadError) {
    const detail = e.space ? t('models.error.diskFullSizes', { need: f.bytes(e.space.needBytes), free: f.bytes(e.space.freeBytes) }) : t(`models.error.${e.code}` as 'models.error.network', { file: e.file });
    throw new RuleError('download-failed', { detail });
  }
  throw new RuleError('download-failed', { detail: e instanceof Error ? e.message : String(e) });
}

export const extras: Readonly<Record<string, Query>> = {
  'extras.list': async (a) => {
    const dir = a.dir as string;
    const { packs, library } = catalogue();
    const states = await packStates(dir, packs);
    const views = packs.map((pack) => ({ pack, status: states.find((s) => s.id === pack.id)!.status, bytesOnDisk: states.find((s) => s.id === pack.id)!.bytesOnDisk }));
    return {
      packs: views.map(({ pack, status }) => ({
        id: pack.id,
        name: tDynamic(`models.pack.${pack.id}.name`, pack.id),
        enables: tDynamic(`models.pack.${pack.id}.enables`, ''),
        status,
        bytes: packBytes(pack),
        toDownload: status === 'installed' ? 0 : bytesToDownload([pack.id], views, packs),
        licence: pack.licence,
        download: pack.download,
        requires: pack.requires ?? [],
      })),
      sounds: { downloadable: libraryDownloadable(library), bytes: library.size },
      freeBytes: await freeSpace(dir),
    };
  },

  'extras.download': async (a, { progress, signal }) => {
    const { packs, allowHttp } = catalogue();
    const dir = a.dir as string;
    const ids = a.ids as string[];
    await refuseWhileWriting(resolvePacks(ids, packs).flatMap((p) => p.files.map((file) => `${dir}/${file.path}`)));
    try {
      return { installed: await downloadPacks({ dir, ids, packs, allowHttp, signal, onProgress: (p) => progress({ stage: 'download', done: p.overallDone, total: p.overallTotal }) }) };
    } catch (e) {
      return failed(e);
    }
  },

  'extras.sounds': async (a, { progress, signal }) => {
    const { library, allowHttp } = catalogue();
    const libraryDir = a.dir as string;
    await refuseWhileWriting([`${libraryDir}.download/${library.file}`]);
    try {
      await installLibrary({ libraryDir, pkg: library, allowHttp, signal, onProgress: (p) => progress({ stage: p.phase, done: p.done, total: p.total }) });
      return { installed: ['sounds'] };
    } catch (e) {
      return failed(e);
    }
  },

  'extras.remove': async (a) => {
    const { packs } = catalogue();
    const dir = a.dir as string;
    await refuseWhileWriting((packs.find((p) => p.id === a.id)?.files ?? []).map((file) => `${dir}/${file.path}`));
    const result = await removePack(dir, a.id as string, packs);
    if (!result.ok) {
      throw new RuleError(result.code === 'unknown' ? 'unknown-extra' : 'extra-not-removed', { extra: a.id as string });
    }
    return { freed: result.freed };
  },
};

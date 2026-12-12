import { describe, expect, it } from 'vitest';
import type { ModelsSnapshot } from '../shared/api';
import { bytesToDownload, downloadMessage, missingFreeIds, packViews } from '../src/lib/models';
import { en, es } from '../src/locales';
import { MODEL_PACKS, packBytes } from '../shared/models';

const snap = (packs: ModelsSnapshot['packs']): ModelsSnapshot => ({ dir: '/m', packs, download: null });

describe('models in the page', () => {
  it('treats everything as missing before the state is known', () => {
    expect(packViews(null).every((v) => v.status === 'missing')).toBe(true);
  });

  it('«Download all» is the free packs that are not complete, never the separate one', () => {
    const views = packViews(snap([{ id: 'faces', status: 'installed', bytesOnDisk: 0 }]));
    const ids = missingFreeIds(views);
    expect(ids).not.toContain('faces');
    expect(ids).not.toContain('erase-hq');
    expect(ids).toContain('speech');
  });

  it('counts only what is still to download, with what a pack needs', () => {
    const views = packViews(snap([{ id: 'search', status: 'partial', bytesOnDisk: 1000 }]));
    const search = MODEL_PACKS.find((p) => p.id === 'search')!;
    const hq = MODEL_PACKS.find((p) => p.id === 'erase-hq')!;
    expect(bytesToDownload(['search'], views)).toBe(packBytes(search) - 1000);
    expect(bytesToDownload(['erase-hq'], views)).toBe(packBytes(hq) + packBytes(search) - 1000);
  });

  it('has a name, a sentence and every error in both languages', () => {
    for (const catalog of [en, es] as Record<string, string>[]) {
      for (const pack of MODEL_PACKS) {
        expect(catalog[`models.pack.${pack.id}.name`], pack.id).toBeTruthy();
        expect(catalog[`models.pack.${pack.id}.enables`], pack.id).toBeTruthy();
      }
      for (const code of ['sha-mismatch', 'http', 'network', 'disk-full', 'write', 'size', 'unsafe-path', 'unsafe-url', 'busy', 'invalid']) {
        expect(catalog[`models.error.${code}`], code).toBeTruthy();
      }
    }
  });

  it('says what happened', () => {
    expect(downloadMessage({ ok: true })).toBeTruthy();
    expect(downloadMessage({ ok: false, cancelled: true })).toBeTruthy();
    expect(downloadMessage({ ok: false, cancelled: false, code: 'sha-mismatch', file: 'yunet.onnx' })).toContain('yunet.onnx');
    // a full disk found before the download says both sizes
    const full = downloadMessage({ ok: false, cancelled: false, code: 'disk-full', file: '', needBytes: 2.5 * 1024 ** 3, freeBytes: 800 * 1024 ** 2 });
    expect(full).toMatch(/2[,.]5 GB/);
    expect(full).toMatch(/800 MB/);
    expect(downloadMessage({ ok: false, cancelled: false, code: 'disk-full', file: 'a.onnx' })).toContain('a.onnx');
  });
});

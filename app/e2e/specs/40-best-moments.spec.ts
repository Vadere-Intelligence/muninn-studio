import { expect, test } from '@playwright/test';
import { copyFileSync, existsSync, mkdirSync, readdirSync, writeFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import os from 'node:os';
import path from 'node:path';
import { journey } from '../lib/app';
import { probe } from '../lib/media-tools';

/**
 * «Mejores momentos»: a long video is trimmed to its best seconds when it is added (with a notice and undo, never over a hand trim), the trim editor
 * shows the score strip and the suggested range(s) and applies them in one undoable step, and the project setting switches the automatic trim off.
 * The film is written by the spec; the long video is made with ffmpeg (45 s, dull, with a lively stretch and a loud burst) unless `E2E_LONG_VIDEO` points to a real one.
 */
const j = journey({ name: '40-best-moments' });

const words = { basic: 'Básico', find: 'Mejores momentos', settings: 'Ajustes', fold: 'Vídeos largos', auto: 'Recortar los vídeos largos automáticamente', undo: 'Deshacer' };

function longVideo(dir: string): string {
  const real = process.env.E2E_LONG_VIDEO ?? path.join(os.homedir(), 'projects/muninn-review/best-moments/long-test-video.mp4');
  if (existsSync(real)) {
    return real;
  }
  const out = path.join(dir, 'best-long.mp4');
  if (!existsSync(out)) {
    mkdirSync(dir, { recursive: true });
    const r = spawnSync('ffmpeg', [
      '-v', 'error', '-y',
      '-f', 'lavfi', '-i', 'color=c=0x303030:size=640x360:rate=25:duration=18',
      '-f', 'lavfi', '-i', 'testsrc2=size=640x360:rate=25:duration=8',
      '-f', 'lavfi', '-i', 'color=c=0x303030:size=640x360:rate=25:duration=19',
      '-f', 'lavfi', '-i', 'anoisesrc=d=18:c=white:a=0.002:r=44100',
      '-f', 'lavfi', '-i', 'anoisesrc=d=8:c=white:a=0.5:r=44100',
      '-f', 'lavfi', '-i', 'anoisesrc=d=19:c=white:a=0.002:r=44100',
      '-filter_complex', '[0:v][1:v][2:v]concat=n=3:v=1:a=0[v];[3:a][4:a][5:a]concat=n=3:v=0:a=1[a]',
      '-map', '[v]', '-map', '[a]', '-pix_fmt', 'yuv420p', '-c:v', 'libx264', '-c:a', 'aac', out,
    ], { encoding: 'utf8' });
    if (r.status !== 0) {
      throw new Error(`ffmpeg failed: ${r.stderr}`);
    }
  }
  return out;
}

/** Three photos and no video: the long video comes in later, through «Añadir fotos o vídeos». */
function writeFilm(m: ReturnType<typeof j.m>, name: string, highlights?: object): string {
  const dir = m.media.short;
  const files = readdirSync(dir).filter((f) => /\.jpe?g$/i.test(f)).sort();
  const visual: any[] = [];
  for (let i = 0; i < 3; i++) {
    const file = path.join(dir, files[i]);
    const v = probe(file).video!;
    visual.push({ id: `c${String(i + 1).padStart(3, '0')}`, kind: 'photo', source: file, sourceWidth: v.width, sourceHeight: v.height, duration: 5, fit: 'contain-blur', transition: { name: 'fade', duration: 1 } });
  }
  const songs = [{ file: m.media.songs[0], duration: Math.min(30, probe(m.media.songs[0]).duration) }];
  const film = {
    id: 'f1',
    name,
    tracks: { visual, audio: [{ id: 'music', kind: 'music', volume: 1, crossfade: 2, songs }] },
    chapters: [],
    timing: { photoSeconds: 'auto', snapToBeat: true, transitionSeconds: 'auto' },
    excluded: [],
    ...(highlights ? { highlights } : {}),
  };
  const project = { version: 1, name, seed: 1, style: 'soft', output: { width: 1920, height: 1080, fps: { num: 25, den: 1 } }, films: [film] };
  mkdirSync(m.projectsDir, { recursive: true });
  const file = path.join(m.projectsDir, `${name}.muninn.json`);
  writeFileSync(file, JSON.stringify(project, null, 2));
  return file;
}

const videos = (m: ReturnType<typeof j.m>): any[] => m.visualTrack().filter((c: any) => c.kind === 'video');

test.describe('best moments of a long video', () => {
  let long = '';

  test('a long video that is added is trimmed on its own, with a notice and an undo @smoke', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    long = longVideo(path.join(m.dir, 'media'));
    await m.openProject(writeFilm(m, 'mejores-uno'));
    await m.setDialogs({ pick: [long] });
    await page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click();
    const notice = page.getByText(/recortado a sus mejores/);
    await expect(notice.first()).toBeVisible({ timeout: 180000 });
    await m.shot('auto-trim-notice', info);
    await m.settle();
    const [clip] = videos(m);
    expect(clip.in, 'the clip starts at its best moment, not at the beginning').toBeGreaterThan(2);
    expect(clip.durationLocked).toBe(true);
    expect(clip.duration).toBeGreaterThan(4.5);
    expect(clip.duration).toBeLessThan(9);

    await page.locator('button[data-action="true"]', { hasText: words.undo }).click();
    await m.settle();
    const [back] = videos(m);
    expect(back.in ?? 0).toBe(0);
    expect(back.durationLocked ?? false).toBe(false);
  });

  test('the trim editor shows the score strip and applies the range in one step', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await m.closeDialogs();
    await page.locator('[aria-label$=", vídeo"]').first().click();
    await page.waitForTimeout(1200);
    await m.inspectorTab(words.basic);
    const find = page.getByTestId('best-moments-find');
    await find.scrollIntoViewIfNeeded();
    await m.shot('trim-editor-before', info);
    await find.click();
    const strip = page.getByTestId('heat-strip');
    await expect(strip).toBeVisible({ timeout: 180000 });
    await expect(page.getByTestId('heat-range')).toHaveCount(1);
    await strip.scrollIntoViewIfNeeded();
    await m.theme('dark');
    await m.shot('trim-editor-strip-dark', info);
    await m.theme('light');
    await m.shot('trim-editor-strip-light', info);
    await m.theme('dark');
    await page.getByTestId('best-moments-apply').click();
    await m.settle();
    const [clip] = videos(m);
    expect(clip.in).toBeGreaterThan(2);
    expect(clip.durationLocked).toBe(true);
    await expect(page.getByTestId('best-moments-applied')).toBeVisible();
    await m.shot('trim-editor-applied', info);
    await page.getByTestId('best-moments-undo').click();
    await m.settle();
    expect(videos(m)[0].in ?? 0).toBe(0);
  });

  test('two pieces become two scenes of the same video, in order', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.locator('[aria-label$=", vídeo"]').first().click();
    await page.waitForTimeout(1000);
    await m.inspectorTab(words.basic);
    await page.getByTestId('best-moments-find').click();
    await expect(page.getByTestId('heat-strip')).toBeVisible({ timeout: 120000 });
    await page.getByRole('radio', { name: 'Dos', exact: true }).click();
    await expect(page.getByTestId('heat-range')).toHaveCount(2, { timeout: 60000 });
    await page.getByTestId('heat-strip').scrollIntoViewIfNeeded();
    await m.shot('trim-editor-two-pieces', info);
    await page.getByTestId('best-moments-apply').click();
    await m.settle();
    const clips = videos(m);
    expect(clips).toHaveLength(2);
    expect(clips[0].source).toBe(clips[1].source);
    expect(clips[0].in).toBeLessThan(clips[1].in);
    expect(clips.every((c: any) => c.durationLocked)).toBe(true);
    await page.getByTestId('best-moments-undo').click();
    await m.settle();
    expect(videos(m)).toHaveLength(1);
  });

  test('the project setting switches the automatic trim off and keeps new videos whole', async ({}, info) => {
    const m = j.m();
    const page = m.page;
    await page.keyboard.press('Escape');
    await page.getByRole('button', { name: words.settings }).click();
    await page.waitForTimeout(400);
    await m.settingsFold(words.fold);
    const toggle = page.getByRole('switch', { name: words.auto });
    await expect(toggle).toBeChecked();
    await m.shot('setting-on-dark', info);
    await m.theme('light');
    await m.shot('setting-on-light', info);
    await m.theme('dark');
    await toggle.click();
    await m.settle();
    expect(m.project().films[0].highlights.auto).toBe(false);
    await expect(toggle).not.toBeChecked();

    // a copy of the long video (a new file) comes in untouched
    const copy = path.join(m.dir, 'media', 'copy-of-long.mp4');
    mkdirSync(path.dirname(copy), { recursive: true });
    copyFileSync(long, copy);
    await page.keyboard.press('Escape');
    await m.setDialogs({ pick: [copy] });
    await page.getByRole('button', { name: 'Añadir fotos o vídeos' }).click();
    await expect.poll(() => videos(m).length, { timeout: 60000 }).toBe(2);
    await m.settle();
    await page.waitForTimeout(3000);
    const added = videos(m).find((c: any) => c.source === copy);
    expect(added.in ?? 0).toBe(0);
    await expect(page.getByText(/recortado a sus mejores/)).toHaveCount(0);
  });
});

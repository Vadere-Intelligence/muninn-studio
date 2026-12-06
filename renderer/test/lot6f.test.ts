import { spawnSync } from 'node:child_process';
import * as fs from 'node:fs';
import * as os from 'node:os';
import * as path from 'node:path';
import { describe, expect, it } from 'vitest';
import { encoderArgs } from '../src/host/encoder.js';
import { type RenderPlan } from '../src/plan.js';
import { safeRect } from '../src/text.js';

const plan = (width: number, height: number): RenderPlan => ({
  version: 1, filmId: 'f', width, height, fps: { num: 25, den: 1 }, totalFrames: 100, duration: 4,
  fadeInFrames: 5, fadeOutFrames: 5, clips: [], transitions: [], titles: [],
});

describe('HDR10 encoder arguments', () => {
  it('maps the SDR picture to PQ at 203 nits, BT.2020, 10 bit, and signals it', () => {
    const soft = encoderArgs(plan(3840, 2160), 'o.mp4', undefined, 18, 'hevc', true).join(' ');
    expect(soft).toContain('zscale=t=linear:npl=203');
    expect(soft).toContain('zscale=p=bt2020:t=smpte2084:m=bt2020nc:r=tv:npl=203');
    expect(soft).toContain('format=yuv420p10le');
    expect(soft).toContain('libx265');
    expect(soft).toContain('transfer=smpte2084');
    expect(soft).toContain('master-display=');
    expect(soft).toContain('max-cll=203,100');
    expect(soft).toContain('-colorspace bt2020nc -color_primaries bt2020 -color_trc smpte2084');
    expect(soft).toContain('hvc1');
    expect(soft).not.toContain('-color_trc bt709');
  });

  it('uses 10-bit surfaces and the Main10 profile on the graphics card', () => {
    const nv = encoderArgs(plan(1920, 1080), 'o.mp4', 'nvenc', 18, 'hevc', true).join(' ');
    expect(nv).toContain('format=p010le');
    expect(nv).toContain('hevc_nvenc');
    expect(nv).toContain('-profile:v main10');
    expect(nv).toContain('-color_trc smpte2084');
    const va = encoderArgs(plan(1920, 1080), 'o.mp4', 'vaapi', 18, 'hevc', true).join(' ');
    expect(va).toContain('format=p010,hwupload');
    expect(va).toContain('-profile:v main10');
  });

  it('refuses HDR10 without HEVC and leaves the normal export untouched', () => {
    expect(() => encoderArgs(plan(1920, 1080), 'o.mp4', undefined, 18, 'h264', true)).toThrow(/hevc/);
    const sdr = encoderArgs(plan(1920, 1080), 'o.mp4', undefined, 18, 'hevc').join(' ');
    expect(sdr).toContain('-color_trc bt709');
    expect(sdr).toContain('scale=out_color_matrix=bt709:out_range=tv,setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=tv,format=yuv420p');
    expect(sdr).not.toContain('smpte2084');
  });

  it('encodes 8K frames', () => {
    const args = encoderArgs(plan(7680, 4320), 'o.mp4', 'nvenc', 18, 'hevc').join(' ');
    expect(args).toContain('-s 7680x4320');
    expect(args).toContain('hevc_nvenc');
  });
});

describe('safe area per canvas', () => {
  it('keeps the phone controls free only on tall frames', () => {
    const tall = safeRect(1080, 1920);
    const square = safeRect(1080, 1080);
    const portrait45 = safeRect(1080, 1350);
    const wide = safeRect(1920, 1080);
    expect((tall.y + tall.h) / 1920).toBeCloseTo(0.8, 3);
    expect((square.y + square.h) / 1080).toBeCloseTo(0.9, 3);
    expect((portrait45.y + portrait45.h) / 1350).toBeCloseTo(0.9, 3);
    expect((wide.y + wide.h) / 1080).toBeCloseTo(0.93, 3);
    expect(wide.x / 1920).toBeCloseTo(0.06, 3);
  });
});

describe('colour tags of the exported MP4 (RB-30)', () => {
  const probe = (file: string): string =>
    spawnSync('ffprobe', ['-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=color_space,color_transfer,color_primaries,color_range', '-of', 'default=nw=1', file], { encoding: 'utf8' }).stdout;

  for (const codec of ['h264', 'hevc']) {
    it(`an SDR ${codec} export says bt709 in the file, not only in the command line`, () => {
      const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'muninn-tags-'));
      try {
        const out = path.join(dir, 'o.mp4');
        const frame = Buffer.alloc(64 * 48 * 4, 128);
        const args = encoderArgs(plan(64, 48), out, undefined, 30, codec).map((a) => (a === 'medium' ? 'ultrafast' : a));
        const r = spawnSync('ffmpeg', args, { input: Buffer.concat([frame, frame, frame, frame, frame]) });
        expect(r.status).toBe(0);
        const tags = probe(out);
        expect(tags).toContain('color_transfer=bt709');
        expect(tags).toContain('color_primaries=bt709');
        expect(tags).toContain('color_space=bt709');
        expect(tags).toContain('color_range=tv');
      } finally {
        fs.rmSync(dir, { recursive: true, force: true });
      }
      // A real ffmpeg encode: x265 can take more than the default 5 s to start on a busy Windows runner.
    }, 30000);
  }
});

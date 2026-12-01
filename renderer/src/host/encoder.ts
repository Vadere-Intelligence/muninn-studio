import { existsSync, readdirSync, readlinkSync } from 'node:fs';
import type { RenderPlan } from '../plan.js';

/** VAAPI render node: MUNINN_VAAPI_DEVICE, else the first node driven by i915/xe/amdgpu (skips NVIDIA). */
export function findVaapiDevice(): string {
  const fromEnv = (process.env.MUNINN_VAAPI_DEVICE ?? process.env.PHOTOSTORY_VAAPI_DEVICE);
  if (fromEnv) {
    return fromEnv;
  }
  try {
    for (const node of readdirSync('/sys/class/drm').filter((n) => n.startsWith('renderD')).sort()) {
      const driver = readlinkSync(`/sys/class/drm/${node}/device/driver`).split('/').pop() ?? '';
      if (['i915', 'xe', 'amdgpu'].includes(driver) && existsSync(`/dev/dri/${node}`)) {
        return `/dev/dri/${node}`;
      }
    }
  } catch {
    // fall through to the default
  }
  return '/dev/dri/renderD128';
}

/** Quality offsets: `crf` is the x264-equivalent quality; HEVC reaches it with a higher number (and about half the bitrate). */
const HEVC_OFFSET = { software: 4, nvenc: 5, vaapi: 6 } as const;

/** ffmpeg arguments that encode raw RGBA frames from stdin (bottom-up rows) into a video-only MP4 (H.264 or HEVC). */
export function encoderArgs(plan: RenderPlan, out: string, hw: string | undefined, crf: number, codec: string = 'h264'): string[] {
  const rate = `${plan.fps.num}/${plan.fps.den}`;
  const hevc = codec === 'hevc' || codec === 'h265';
  if (!hevc && codec !== 'h264') {
    throw new Error(`Unknown --codec '${codec}' (use h264 or hevc)`);
  }
  const args = [
    '-v', 'error', '-y',
    '-f', 'rawvideo', '-pix_fmt', 'rgba', '-s', `${plan.width}x${plan.height}`, '-framerate', rate, '-i', '-',
  ];
  const convert = 'vflip,scale=out_color_matrix=bt709:out_range=tv';
  if (hw === 'vaapi') {
    args.push('-vaapi_device', findVaapiDevice(), '-vf', `${convert},format=nv12,hwupload`, '-c:v', hevc ? 'hevc_vaapi' : 'h264_vaapi', '-qp', String(crf + (hevc ? HEVC_OFFSET.vaapi : 2)));
  } else if (hw === 'nvenc') {
    args.push('-vf', `${convert},format=yuv420p`, '-c:v', hevc ? 'hevc_nvenc' : 'h264_nvenc', '-preset', 'p5', '-rc', 'vbr', '-cq', String(crf + (hevc ? HEVC_OFFSET.nvenc : 1)), '-b:v', '0');
  } else if (hw === undefined || hw === '') {
    args.push('-vf', `${convert},format=yuv420p`);
    if (hevc) {
      args.push('-c:v', 'libx265', '-preset', 'medium', '-crf', String(crf + HEVC_OFFSET.software), '-x265-params', 'log-level=error');
    } else {
      args.push('-c:v', 'libx264', '-preset', 'medium', '-crf', String(crf));
    }
  } else {
    throw new Error(`Unknown --hw '${hw}' (use vaapi or nvenc)`);
  }
  if (hevc) {
    // Apple players and most TVs only open HEVC in MP4 with the hvc1 tag.
    args.push('-tag:v', 'hvc1');
  }
  args.push(
    '-r', rate,
    '-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709', '-color_range', 'tv',
    '-movflags', '+faststart', out,
  );
  return args;
}

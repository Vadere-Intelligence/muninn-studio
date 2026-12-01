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

/** ffmpeg arguments that encode raw RGBA frames from stdin (bottom-up rows) into a video-only MP4. */
export function encoderArgs(plan: RenderPlan, out: string, hw: string | undefined, crf: number): string[] {
  const rate = `${plan.fps.num}/${plan.fps.den}`;
  const args = [
    '-v', 'error', '-y',
    '-f', 'rawvideo', '-pix_fmt', 'rgba', '-s', `${plan.width}x${plan.height}`, '-framerate', rate, '-i', '-',
  ];
  const convert = 'vflip,scale=out_color_matrix=bt709:out_range=tv';
  if (hw === 'vaapi') {
    args.push('-vaapi_device', findVaapiDevice(), '-vf', `${convert},format=nv12,hwupload`, '-c:v', 'h264_vaapi', '-qp', String(crf + 2));
  } else if (hw === 'nvenc') {
    args.push('-vf', `${convert},format=yuv420p`, '-c:v', 'h264_nvenc', '-preset', 'p5', '-rc', 'vbr', '-cq', String(crf + 1), '-b:v', '0');
  } else if (hw === undefined || hw === '') {
    args.push('-vf', `${convert},format=yuv420p`, '-c:v', 'libx264', '-preset', 'medium', '-crf', String(crf));
  } else {
    throw new Error(`Unknown --hw '${hw}' (use vaapi or nvenc)`);
  }
  args.push(
    '-r', rate,
    '-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709', '-color_range', 'tv',
    '-movflags', '+faststart', out,
  );
  return args;
}

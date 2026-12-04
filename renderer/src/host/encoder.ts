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
const HEVC_OFFSET = { software: 4, nvenc: 5, vaapi: 6, qsv: 5, amf: 5 } as const;

/**
 * VideoToolbox (macOS). Apple Silicon takes a quality (`-q:v` 1..100, higher is better: crf 18 -> 62, one crf step = 2.5 points); the media engine of
 * Intel Macs ignores it, so there the bitrate is derived from the frame size: x264 crf 18 needs about 0.2 bit per pixel and frame, one crf step is a factor 2^(1/4.4),
 * HEVC needs 0.65 of that, and VideoToolbox is about 25 % less efficient than x264 medium.
 */
export function videotoolboxRate(plan: RenderPlan, crf: number, hevc: boolean, arm64: boolean = process.arch === 'arm64'): string[] {
  if (arm64) {
    return ['-q:v', String(Math.max(1, Math.min(100, Math.round(62 - (crf - 18) * 2.5))))];
  }
  const bitsPerFrame = plan.width * plan.height * 0.2 * 1.25 * (hevc ? 0.65 : 1) * 2 ** ((18 - crf) / 4.4);
  const kbps = Math.max(500, Math.round((bitsPerFrame * (plan.fps.num / plan.fps.den)) / 1000));
  return ['-b:v', `${kbps}k`, '-maxrate', `${Math.round(kbps * 1.5)}k`, '-bufsize', `${kbps * 2}k`];
}

/**
 * HDR10: the film is graded in SDR (sRGB / BT.709), so it is mapped the way ITU-R BT.2408 says: linear light with the diffuse white of the SDR
 * picture at 203 cd/m2, BT.2020 primaries, PQ (SMPTE ST 2084) and BT.2020 non-constant luminance, limited range. A white pixel lands on PQ 58 %.
 */
export const HDR10_CONVERT =
  'vflip,format=gbrp,setparams=colorspace=gbr:color_primaries=bt709:color_trc=iec61966-2-1:range=pc,zscale=t=linear:npl=203,format=gbrpf32le,zscale=p=bt2020:t=smpte2084:m=bt2020nc:r=tv:npl=203';

/** x265 signalling of HDR10: BT.2020 / PQ, a 1000 cd/m2 BT.2020 mastering display and the brightest and average light of an SDR-derived picture. */
export const HDR10_X265 =
  'colorprim=bt2020:transfer=smpte2084:colormatrix=bt2020nc:range=limited:hdr10=1:hdr10-opt=1:repeat-headers=1:master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,1):max-cll=203,100';

/**
 * SDR: BT.709 limited range. The final setparams puts the colour tags on the frames themselves: the -color_* output options alone leave the
 * transfer and primaries "unknown" in the MP4 (the encoders read them from the frames), and some players and TVs then guess wrong.
 */
export const SDR_CONVERT = 'vflip,scale=out_color_matrix=bt709:out_range=tv,setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=tv';

/** ffmpeg arguments that encode raw RGBA frames from stdin (bottom-up rows) into a video-only MP4 (H.264 or HEVC). */
export function encoderArgs(plan: RenderPlan, out: string, hw: string | undefined, crf: number, codec: string = 'h264', hdr: boolean = false): string[] {
  const rate = `${plan.fps.num}/${plan.fps.den}`;
  const hevc = codec === 'hevc' || codec === 'h265';
  if (!hevc && codec !== 'h264') {
    throw new Error(`Unknown --codec '${codec}' (use h264 or hevc)`);
  }
  if (hdr && !hevc) {
    throw new Error('HDR10 needs --codec hevc');
  }
  const args = [
    '-v', 'error', '-y',
    '-f', 'rawvideo', '-pix_fmt', 'rgba', '-s', `${plan.width}x${plan.height}`, '-framerate', rate, '-i', '-',
  ];
  const convert = hdr ? HDR10_CONVERT : SDR_CONVERT;
  // 10-bit surfaces for HDR10, 8-bit for everything else
  const sw = hdr ? 'yuv420p10le' : 'yuv420p';
  const vaapiFormat = hdr ? 'p010' : 'nv12';
  const nvencFormat = hdr ? 'p010le' : 'yuv420p';
  if (hw === 'vaapi') {
    args.push('-vaapi_device', findVaapiDevice(), '-vf', `${convert},format=${vaapiFormat},hwupload`, '-c:v', hevc ? 'hevc_vaapi' : 'h264_vaapi', '-qp', String(crf + (hevc ? HEVC_OFFSET.vaapi : 2)));
    if (hdr) {
      args.push('-profile:v', 'main10');
    }
  } else if (hw === 'nvenc') {
    args.push('-vf', `${convert},format=${nvencFormat}`, '-c:v', hevc ? 'hevc_nvenc' : 'h264_nvenc', '-preset', 'p5', '-rc', 'vbr', '-cq', String(crf + (hevc ? HEVC_OFFSET.nvenc : 1)), '-b:v', '0');
    if (hdr) {
      args.push('-profile:v', 'main10');
    }
  } else if (hw === 'qsv') {
    // Intel Quick Sync (Windows, also Linux with oneVPL): ICQ rate control, frames go in as system-memory surfaces.
    args.push('-vf', `${convert},format=${hdr ? 'p010le' : 'nv12'}`, '-c:v', hevc ? 'hevc_qsv' : 'h264_qsv', '-preset', 'medium', '-global_quality', String(crf + (hevc ? HEVC_OFFSET.qsv : 2)));
    if (hdr) {
      args.push('-profile:v', 'main10');
    }
  } else if (hw === 'amf') {
    // AMD AMF (Windows): constant quantiser, balanced preset.
    const qp = String(crf + (hevc ? HEVC_OFFSET.amf : 2));
    args.push('-vf', `${convert},format=${hdr ? 'p010le' : 'nv12'}`, '-c:v', hevc ? 'hevc_amf' : 'h264_amf', '-quality', 'balanced', '-rc', 'cqp', '-qp_i', qp, '-qp_p', qp);
    if (hdr) {
      args.push('-profile:v', 'main10');
    }
  } else if (hw === 'videotoolbox') {
    args.push('-vf', `${convert},format=${hdr ? 'p010le' : 'nv12'}`, '-c:v', hevc ? 'hevc_videotoolbox' : 'h264_videotoolbox', '-allow_sw', '0', ...videotoolboxRate(plan, crf, hevc));
    if (hdr) {
      args.push('-profile:v', 'main10');
    } else if (!hevc) {
      args.push('-profile:v', 'high');
    }
  } else if (hw === undefined || hw === '') {
    args.push('-vf', `${convert},format=${sw}`);
    if (hevc) {
      args.push('-c:v', 'libx265', '-preset', 'medium', '-crf', String(crf + HEVC_OFFSET.software), '-x265-params', hdr ? `log-level=error:${HDR10_X265}` : 'log-level=error');
    } else {
      args.push('-c:v', 'libx264', '-preset', 'medium', '-crf', String(crf));
    }
  } else {
    throw new Error(`Unknown --hw '${hw}' (use vaapi, nvenc, qsv, amf or videotoolbox)`);
  }
  if (hevc) {
    // Apple players and most TVs only open HEVC in MP4 with the hvc1 tag.
    args.push('-tag:v', 'hvc1');
  }
  args.push(
    '-r', rate,
    ...(hdr
      ? ['-colorspace', 'bt2020nc', '-color_primaries', 'bt2020', '-color_trc', 'smpte2084', '-color_range', 'tv']
      : ['-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709', '-color_range', 'tv']),
    '-movflags', '+faststart', out,
  );
  return args;
}

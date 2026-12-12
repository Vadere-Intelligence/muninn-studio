// The AI models Muninn can fetch for itself. This list is bundled with the app and is the only thing the downloader ever fetches:
// the page only sends pack ids. Every URL points to an immutable revision (a commit) or to an asset of the `models-1` release of this
// repository (the models Muninn exports itself, see tools/export-models/MODELS.md). A release asset is not a commit and could be replaced,
// but every file has its SHA-256 and size, so a moved branch or a changed or replaced file can never put something else on the user's
// disk. The server looks for the files by these paths in the models folder (src/Muninn.Analysis/Runtime/ModelFeatures.cs lists the same
// files by feature).
//
// A pack with `download: 'none'` would have no public direct download: its files are listed so the app can say what is missing and they
// have no URL. No pack uses it today.

export interface ModelFile {
  /** Path inside the models folder, with `/` (never absolute, never `..`). */
  path: string;
  /** https URL of an immutable revision; null when there is no public download. */
  url: string | null;
  /** SHA-256 in lower-case hex; null for a generated file that has no fixed hash. */
  sha256: string | null;
  /** Exact size in bytes (approximate for a pack that cannot be downloaded). */
  size: number;
}

export interface ModelPack {
  /** Same id as the server feature (`models.status`). */
  id: string;
  files: ModelFile[];
  /** Licence of the weights, as written in tools/export-models/MODELS.md. */
  licence: string;
  /** `free`: part of «Download all»; `separate`: offered on its own with its licence named; `none`: no public download yet. */
  download: 'free' | 'separate' | 'none';
  /** Packs whose files this one also needs (they are fetched with it). */
  requires?: string[];
}

const OPENCV_ZOO = 'https://github.com/opencv/opencv_zoo/raw/48b10fa505aeb51fbd127fc60a5c660040e823b7/models';
const SILERO = 'https://github.com/snakers4/silero-vad/raw/446da2ad95fc90d67a3b12e12ea3f5410b9b3ec4/src/silero_vad/data';
const CLIP_TEXT = 'https://huggingface.co/Xenova/clip-vit-large-patch14/resolve/c307790166907339eed5a9a53a249af534102536';
const RIFE = 'https://huggingface.co/t9749/rife-4.25-lite-onnx/resolve/8d1488a82e19fd2f2ca5b3ee1d1bfacd6787b9df';
const LAMA = 'https://huggingface.co/Carve/LaMa-ONNX/resolve/c3c0c9e468934d62e79c329e35d82dd09ff8c444';
const SAM2 = 'https://huggingface.co/vietanhdev/segment-anything-2-onnx-models/resolve/071f58077599431edd0e5d2ac52ecca4c78f1cab';
const FLORENCE = 'https://huggingface.co/onnx-community/Florence-2-base/resolve/d59e079711c57174f29265539fb4cc9f0f335916';
const HTDEMUCS = 'https://huggingface.co/smank/htdemucs-onnx/resolve/fb1fd25aa6260c253d86bbb4aa26b73aebc79f10';
const MUNINN_MODELS = 'https://github.com/Vadere-Intelligence/muninn-studio/releases/download/models-1';
const DEPTH_ANYTHING = 'https://huggingface.co/onnx-community/depth-anything-v2-small/resolve/4472b7362082ad9968fee890ca0f1e5aca36b93d';
const SD15 = 'https://huggingface.co/RanaLLC/stable-diffusion-v1-5-inpainting-onnx-fp16/resolve/a612b433500340de363966b9305a204e734822f6';
// The same file as rembg's release v0.0.0 `isnet-general-use.onnx` (identical SHA-256), from a Hugging Face mirror pinned to a commit.
const ISNET = 'https://huggingface.co/skillsafe-ai/isnet-general-use/resolve/63a3042f10276918a44e1a3f397440a7107ee398';

export const MODEL_PACKS: readonly ModelPack[] = [
  {
    id: 'faces',
    licence: 'MIT (YuNet), Apache-2.0 (SFace)',
    download: 'free',
    files: [
      { path: 'yunet.onnx', url: `${OPENCV_ZOO}/face_detection_yunet/face_detection_yunet_2023mar.onnx`, sha256: '8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4', size: 232589 },
      { path: 'sface.onnx', url: `${OPENCV_ZOO}/face_recognition_sface/face_recognition_sface_2021dec.onnx`, sha256: '0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79', size: 38696353 },
    ],
  },
  {
    id: 'speech',
    licence: 'MIT',
    download: 'free',
    files: [{ path: 'silero_vad.onnx', url: `${SILERO}/silero_vad.onnx`, sha256: 'f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31', size: 2204103 }],
  },
  {
    id: 'search',
    licence: 'MIT (OpenAI CLIP)',
    download: 'free',
    files: [
      { path: 'clip_vit_l14_text.onnx', url: `${CLIP_TEXT}/onnx/text_model.onnx`, sha256: 'a86051a90491b97e2ea1d0351ef664926735bca7536034384f901915ee91fd69', size: 494947485 },
      { path: 'clip_vocab.json', url: `${CLIP_TEXT}/vocab.json`, sha256: '5047b556ce86ccaf6aa22b3ffccfc52d391ea4accdab9c2f2407da5b742d4363', size: 862328 },
      { path: 'clip_merges.txt', url: `${CLIP_TEXT}/merges.txt`, sha256: '9fd691f7c8039210e0fced15865466c65820d09b63988b0174bfe25de299051a', size: 524619 },
    ],
  },
  {
    id: 'slow-motion',
    licence: 'MIT (Practical-RIFE)',
    download: 'free',
    files: [{ path: 'rife_v425lite.onnx', url: `${RIFE}/rife_v425lite.onnx`, sha256: '702802d0862ab78f2d72133c6bc3768e7e89b81756f7cd51d1055a2fe3d06577', size: 22677513 }],
  },
  {
    id: 'erase',
    licence: 'Apache-2.0 (LaMa)',
    download: 'free',
    files: [{ path: 'lama_fp32.onnx', url: `${LAMA}/lama_fp32.onnx`, sha256: '1faef5301d78db7dda502fe59966957ec4b79dd64e16f03ed96913c7a4eb68d6', size: 208044816 }],
  },
  {
    id: 'erase-select',
    licence: 'Apache-2.0 (Meta SAM 2)',
    download: 'free',
    files: [
      { path: 'sam2_small_encoder.onnx', url: `${SAM2}/sam2_hiera_small.encoder.onnx`, sha256: 'f6a7c74dee5b2e71cce3f0475b778f0f28fa3e6c3646c79027302123d2197f40', size: 162703493 },
      { path: 'sam2_small_decoder.onnx', url: `${SAM2}/sam2_hiera_small.decoder.onnx`, sha256: 'e07f799d2afe8640ef21f47096ad154d9289bb53041191499ebbea8933ef047b', size: 20640886 },
    ],
  },
  {
    id: 'select',
    licence: 'Apache-2.0 (ISNet / DIS)',
    download: 'free',
    files: [{ path: 'isnet-general-use.onnx', url: `${ISNET}/isnet-general-use.onnx`, sha256: '60920e99c45464f2ba57bee2ad08c919a52bbf852739e96947fbb4358c0d964a', size: 178648008 }],
  },
  {
    id: 'depth',
    licence: 'Apache-2.0 (Depth Anything V2 Small)',
    download: 'free',
    files: [{ path: 'depth_anything_v2_small.onnx', url: `${DEPTH_ANYTHING}/onnx/model.onnx`, sha256: 'afb6a5c28f3b6bf1618c6e43f02073ef9dfdc70e937502d51603e57b0a1df10c', size: 99060839 }],
  },
  {
    id: 'captions',
    licence: 'MIT (Microsoft Florence-2)',
    download: 'free',
    files: [
      { path: 'florence2/vision_encoder.onnx', url: `${FLORENCE}/onnx/vision_encoder.onnx`, sha256: '2c7464fce495ea43b415b48afe7dbe84a9ebbe0cfe3c31fdd81c6dd66b39ff75', size: 366591558 },
      { path: 'florence2/embed_tokens.onnx', url: `${FLORENCE}/onnx/embed_tokens.onnx`, sha256: 'fec0fd20276af861afb6a23a11544bf1378c05e2a41001b610cc281e244c4b20', size: 157560107 },
      { path: 'florence2/encoder_model.onnx', url: `${FLORENCE}/onnx/encoder_model.onnx`, sha256: 'b155b5a0e56a4244c62060751bb1b70dfe481015d0dbfa6d19b1912d9e58da0d', size: 173380723 },
      { path: 'florence2/decoder_model.onnx', url: `${FLORENCE}/onnx/decoder_model.onnx`, sha256: '783ca1b3f3a47fe5771d1150a3a569cae00433fd78a927d662f50809d0010b72', size: 388077195 },
      { path: 'florence2/vocab.json', url: `${FLORENCE}/vocab.json`, sha256: 'ed19656ea1707df69134c4af35c8ceda2cc9860bf2c3495026153a133670ab5e', size: 798293 },
      { path: 'florence2/merges.txt', url: `${FLORENCE}/merges.txt`, sha256: '1ce1664773c50f3e0cc8842619a93edc4624525b728b188a9e0be33b7726adc5', size: 456318 },
    ],
  },
  {
    id: 'sound-separation',
    licence: 'MIT (Meta HTDemucs)',
    download: 'free',
    files: [{ path: 'htdemucs.onnx', url: `${HTDEMUCS}/htdemucs.onnx`, sha256: 'd2b401f322558cd57d67a752ed7be3fa55178a0626011eda8ac7bb74e17280c0', size: 304321552 }],
  },
  {
    id: 'erase-hq',
    licence: 'CreativeML OpenRAIL-M',
    download: 'separate',
    requires: ['search'],
    files: [
      { path: 'sd15-inpaint/unet/model.onnx', url: `${SD15}/unet/model.onnx`, sha256: 'a3726e1944ec2fbc9596096cd001520aea789367f329360ee34eb520c751de16', size: 1720173976 },
      { path: 'sd15-inpaint/text_encoder/model.onnx', url: `${SD15}/text_encoder/model.onnx`, sha256: '8af516fb184866f8caed192ca3bf0636ef9d40d4f7799c05600cae431d18d8d1', size: 246368629 },
      { path: 'sd15-inpaint/vae_encoder/model.onnx', url: `${SD15}/vae_encoder/model.onnx`, sha256: 'f0da9070d007def0d6a4e7c10a21462bb6172e460ef2587c3fe91191397b4cea', size: 68430178 },
      { path: 'sd15-inpaint/vae_decoder/model.onnx', url: `${SD15}/vae_decoder/model.onnx`, sha256: 'ce0ffca3fcfd0a2729a88d8d90dabf35c66d237404997e0461d52e46ac7a91bc', size: 99093889 },
    ],
  },
  // Exported by us (tools/export-models) and hosted as assets of the `models-1` release of this repository.
  {
    id: 'photos',
    licence: 'MIT (OpenAI CLIP), Apache-2.0 (LAION aesthetic predictor)',
    download: 'free',
    files: [
      { path: 'clip_vit_l14_image.onnx', url: `${MUNINN_MODELS}/clip_vit_l14_image.onnx`, sha256: 'ea16a909fadd4ebd2b8d9d87ad9e4e488f6c473e03e1c4ed5fcca4e4824e2dd1', size: 1216201115 },
      { path: 'aesthetic_l14.onnx', url: `${MUNINN_MODELS}/aesthetic_l14.onnx`, sha256: '2c9bd62ba21890d1c34437b89eb08657d46732ecc6b136cb1d765538d131ccd7', size: 3713389 },
      { path: 'clip_tags.json', url: `${MUNINN_MODELS}/clip_tags.json`, sha256: '1c1b029e891fd7558c9674134ff6b41e96d96f654d6c644e86644fd18db48bfb', size: 225971 },
    ],
  },
  {
    id: 'beats',
    licence: 'MIT (Beat This)',
    download: 'free',
    files: [
      { path: 'beat_this.onnx', url: `${MUNINN_MODELS}/beat_this.onnx`, sha256: '82f2ca7d8c390d5841920b5b102cba0d752478c004a5873931a55e59b645d03c', size: 83106022 },
      { path: 'beat_this_melfb_513x128.f32', url: `${MUNINN_MODELS}/beat_this_melfb_513x128.f32`, sha256: '399f3f8df8c2e16f80c5f932b65de69033733f9c74d176a8b64143c6e3657b03', size: 262656 },
    ],
  },
  {
    id: 'upscale',
    licence: 'BSD-3-Clause (Real-ESRGAN)',
    download: 'free',
    files: [{ path: 'realesrgan_x4v3.onnx', url: `${MUNINN_MODELS}/realesrgan_x4v3.onnx`, sha256: 'c7093bae91097cd424f041a45e3cf8ffcdf0cf9a590f528bb0212f05322af91b', size: 4866398 }],
  },
  {
    id: 'restore',
    licence: 'Apache-2.0 (GFPGAN)',
    download: 'free',
    requires: ['faces'],
    files: [{ path: 'gfpgan_v14.onnx', url: `${MUNINN_MODELS}/gfpgan_v14.onnx`, sha256: '8fa71ac5ca7d494467594d6637d3c6588b46ca9ccf4c0c2e5bdff9c182bf5643', size: 340351418 }],
  },
  {
    id: 'colorize',
    licence: 'Apache-2.0 (DDColor)',
    download: 'free',
    files: [{ path: 'ddcolor_tiny.onnx', url: `${MUNINN_MODELS}/ddcolor_tiny.onnx`, sha256: '34bbb199bb50408e3e6e5166438835648031630ffd707009bdba3870d65e52a7', size: 270255122 }],
  },
  {
    id: 'style',
    licence: 'BSD-3-Clause (ONNX model zoo, fast neural style)',
    download: 'free',
    files: [
      { path: 'style_mosaic.onnx', url: `${MUNINN_MODELS}/style_mosaic.onnx`, sha256: '4b5329c9997d31b46841ae289955fd4e0d4252c6c1a282a1012e7d94f021ef1f', size: 6725750 },
      { path: 'style_candy.onnx', url: `${MUNINN_MODELS}/style_candy.onnx`, sha256: '331a88f9548489d8ee9545475bf4a14e8544f15b8e370f563385af7b4659983e', size: 6725750 },
      { path: 'style_udnie.onnx', url: `${MUNINN_MODELS}/style_udnie.onnx`, sha256: '9cb8bd30dbfd626838df451fcff90d6e05b07698b6dea2af28bc945c88130993', size: 6725750 },
      { path: 'style_rain_princess.onnx', url: `${MUNINN_MODELS}/style_rain_princess.onnx`, sha256: 'd07c692a1ed8939cf81cc5a05a5a6b6b1aae43d4a9e0ce20a947cfc0b1975fe8', size: 6725750 },
      { path: 'style_pointilism.onnx', url: `${MUNINN_MODELS}/style_pointilism.onnx`, sha256: 'e21cc29c396205cef58866ca95169a09c11abf52a8d04a4fa6b688078e4feec4', size: 6725750 },
    ],
  },
];

export const MODELS_DOC_URL = 'https://github.com/Vadere-Intelligence/muninn-studio/blob/main/tools/export-models/MODELS.md';

export function findPack(id: string, packs: readonly ModelPack[] = MODEL_PACKS): ModelPack | undefined {
  return packs.find((p) => p.id === id);
}

/** The packs to fetch for these ids: unknown ids and packs without a download are dropped, required packs come first, nothing twice. */
export function resolvePacks(ids: readonly string[], packs: readonly ModelPack[] = MODEL_PACKS): ModelPack[] {
  const out: ModelPack[] = [];
  const add = (id: string, depth: number): void => {
    const pack = findPack(id, packs);
    if (!pack || pack.download === 'none' || out.includes(pack) || depth > 4) {
      return;
    }
    for (const dep of pack.requires ?? []) {
      add(dep, depth + 1);
    }
    out.push(pack);
  };
  ids.forEach((id) => add(id, 0));
  return out;
}

/** The packs «Download all» fetches: the free ones. The separately licensed pack is never part of it. */
export function freePackIds(packs: readonly ModelPack[] = MODEL_PACKS): string[] {
  return packs.filter((p) => p.download === 'free').map((p) => p.id);
}

export function packBytes(pack: ModelPack): number {
  return pack.files.reduce((sum, f) => sum + f.size, 0);
}

/** What is wrong with a manifest (empty when it is fine): the checks that keep the downloader from fetching or writing something unexpected. */
export function manifestProblems(packs: readonly ModelPack[] = MODEL_PACKS, options: { allowHttp?: boolean } = {}): string[] {
  const problems: string[] = [];
  const seenPaths = new Set<string>();
  const ids = new Set<string>();
  for (const pack of packs) {
    if (ids.has(pack.id)) {
      problems.push(`${pack.id}: duplicate pack id`);
    }
    ids.add(pack.id);
    for (const dep of pack.requires ?? []) {
      if (!packs.some((p) => p.id === dep)) {
        problems.push(`${pack.id}: requires unknown pack ${dep}`);
      }
    }
    for (const file of pack.files) {
      const where = `${pack.id}/${file.path}`;
      if (!isSafeRelativePath(file.path)) {
        problems.push(`${where}: unsafe path`);
      }
      if (seenPaths.has(file.path)) {
        problems.push(`${where}: path used twice`);
      }
      seenPaths.add(file.path);
      if (!Number.isInteger(file.size) || file.size <= 0) {
        problems.push(`${where}: bad size`);
      }
      if (file.sha256 !== null && !/^[0-9a-f]{64}$/.test(file.sha256)) {
        problems.push(`${where}: bad sha256`);
      }
      if (pack.download === 'none') {
        if (file.url !== null) {
          problems.push(`${where}: has a URL but the pack is marked as not downloadable`);
        }
        continue;
      }
      if (file.sha256 === null) {
        problems.push(`${where}: downloadable file without sha256`);
      }
      if (file.url === null) {
        problems.push(`${where}: no URL`);
        continue;
      }
      const url = safeUrl(file.url);
      if (!url || (url.protocol !== 'https:' && !(options.allowHttp && url.protocol === 'http:'))) {
        problems.push(`${where}: URL is not https`);
      } else if (url.protocol === 'https:' && !/\/(resolve|raw)\/[0-9a-f]{40}\//.test(url.pathname) && !file.url.startsWith(`${MUNINN_MODELS}/`)) {
        problems.push(`${where}: URL is not pinned to a commit or to the models release`);
      }
    }
  }
  return problems;
}

/** A path made only of plain names: no `..`, no drive or leading slash, no backslash, no empty or dotted segment. */
export function isSafeRelativePath(p: string): boolean {
  if (p.length === 0 || p.includes('\0') || p.includes('\\') || p.startsWith('/') || /^[a-zA-Z]:/.test(p)) {
    return false;
  }
  return p.split('/').every((segment) => segment.length > 0 && segment !== '.' && segment !== '..');
}

function safeUrl(text: string): URL | null {
  try {
    return new URL(text);
  } catch {
    return null;
  }
}

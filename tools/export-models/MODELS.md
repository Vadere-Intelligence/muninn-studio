# Models used by Muninn.Analysis

All models run through ONNX Runtime from .NET. Python is used only once, to export them (isolated `uv` environment, CPU torch).
Files live in `$MUNINN_MODELS` (default `~/.local/share/photostory/models`, dev machine: `~/projects/photostory-tools/models`).
Reproduce everything with `tools/export-models/setup_models.sh [TOOLS_DIR]`. Hashes below were taken on 01/12/2026.

| File | What | Source | Licence | Size | SHA256 |
|---|---|---|---|---|---|
| `clip_vit_l14_image.onnx` | CLIP ViT-L/14 image encoder (OpenAI weights), un-normalised 768-d embedding | open_clip `ViT-L-14-quickgelu` / `openai` (HF `timm/vit_large_patch14_clip_224.openai`), exported by `export_clip.py` (opset 17) | MIT (OpenAI CLIP) | 1.2 GB | `ea16a909fadd4ebd2b8d9d87ad9e4e488f6c473e03e1c4ed5fcca4e4824e2dd1` |
| `clip_vit_l14_text.onnx` + `clip_vocab.json` + `clip_merges.txt` | CLIP ViT-L/14 text encoder (same OpenAI weights as the image encoder; `input_ids` int64 `[N,L]` to `text_embeds` `[N,768]`) and the BPE vocabulary, for the free-text search of photos by content | Xenova/clip-vit-large-patch14 (ONNX export of the HF model), fetched by `setup_models.sh` | MIT (OpenAI CLIP) | 495 MB + 1.4 MB | `a86051a9...fd69` (model) |
| `aesthetic_l14.onnx` | LAION "improved aesthetic predictor" MLP (`sac+logos+ava1-l14-linearMSE`), input = CLIP embedding (L2-normalised inside the graph), output = score ~1..10 | https://github.com/christophschuhmann/improved-aesthetic-predictor (`.pth` SHA256 `21dd590f...f0e0`) | Apache-2.0 (code and weights). Training data includes AVA (research use): fine for personal use, check before commercial distribution | 3.7 MB | `2c9bd62ba21890d1c34437b89eb08657d46732ecc6b136cb1d765538d131ccd7` |
| `clip_tags.json` | Precomputed CLIP text embeddings of the zero-shot labels (ES+EN names, `exclude` flag for screenshots/documents/memes), logit scale | `tag-labels.json` + `export_clip.py` | MIT (derived from CLIP) | 0.2 MB | regenerated on label edits (`--tags-only`, seconds) |
| `yunet.onnx` | YuNet face detector (2023mar): boxes, 5 landmarks, score | opencv_zoo `face_detection_yunet_2023mar.onnx` | MIT | 0.23 MB | `8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4` |
| `sface.onnx` | SFace face recognition (2021dec), 128-d embedding | opencv_zoo `face_recognition_sface_2021dec.onnx` | Apache-2.0 | 38.7 MB | `0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79` |
| `silero_vad.onnx` | Silero VAD v5, speech probability per 32 ms window at 16 kHz | https://github.com/snakers4/silero-vad (`src/silero_vad/data/silero_vad.onnx`) | MIT | 2.2 MB | `f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31` |
| `beat_this.onnx` | beat_this `final0` beat/downbeat transformer | https://github.com/CPJKU/beat_this checkpoint `final0` (SHA256 of the `.ckpt`: `8c328b45...b8331`), exported by `export_beat_this.py` | MIT (code and weights; some training audio has limited licences, see the beat_this README) | 83 MB | `82f2ca7d8c390d5841920b5b102cba0d752478c004a5873931a55e59b645d03c` |
| `beat_this_melfb_513x128.f32` | torchaudio mel filterbank used by beat_this (float32 LE, [513 freqs][128 mels]), dumped so the C# front end is identical | `export_beat_this.py` | MIT | 0.26 MB | `399f3f8df8c2e16f80c5f932b65de69033733f9c74d176a8b64143c6e3657b03` |
| `realesrgan_x4v3.onnx` | Real-ESRGAN `realesr-general-x4v3` (SRVGGNetCompact, 32 conv, x4; general photos, also softens noise), dynamic H and W, exported by `export_realesrgan.py` (opset 17, max abs diff vs torch 4e-6) | https://github.com/xinntao/Real-ESRGAN release v0.2.5.0 `realesr-general-x4v3.pth` (SHA256 `8dc7edb9...6292`) | BSD-3-Clause (code and weights) | 4.9 MB | `c7093bae91097cd424f041a45e3cf8ffcdf0cf9a590f528bb0212f05322af91b` |
| `gfpgan_v14.onnx` | GFPGAN v1.4 face restoration (StyleGAN2-clean decoder with SFT, 512x512 aligned face in, restored face out), deterministic (stored noise buffers), exported by `export_gfpgan.py` (opset 17, max abs diff vs torch 1.5e-5) | https://github.com/TencentARC/GFPGAN release v1.3.4 `GFPGANv1.4.pth` (SHA256 `e2cd4703...e5ad`); network code from the `gfpgan` pip package | Apache-2.0 (code and weights). CodeFormer was not used: its S-Lab licence is non-commercial | 325 MB | `8fa71ac5ca7d494467594d6637d3c6588b46ca9ccf4c0c2e5bdff9c182bf5643` |
| `ddcolor_tiny.onnx` | DDColor-T `ddcolor_paper_tiny` (ConvNeXt-T encoder + multi-scale colour decoder with 100 queries): colourises black and white and sepia photos. It takes the lightness of the photo as a grey picture at a fixed 512x512 and answers with the Lab a and b channels at that size, exported by `export_ddcolor.py` (opset 17, max abs diff vs torch 2e-3 on a +-150 range, i.e. 1e-5 relative) | https://github.com/piddnad/DDColor (commit `2adb63f2`) + weights https://huggingface.co/piddnad/ddcolor_paper_tiny `pytorch_model.bin` (SHA256 `8a1277bc...fce`) | Apache-2.0 (code, repo LICENSE, and weights, model card). Trained on ImageNet (research data): fine for personal use, check before commercial distribution | 258 MB | `34bbb199bb50408e3e6e5166438835648031630ffd707009bdba3870d65e52a7` |
| `beat_this_reference.json` | Python reference beats/downbeats of the test songs (only for parity checks) | `export_beat_this.py <audio...>` | n/a | small | n/a |

## Shapes

| Model | Input | Output |
|---|---|---|
| CLIP image | `pixel_values` float32 `[N,3,224,224]`, RGB, resize short side to 224 + centre crop, mean `[0.4815,0.4578,0.4082]`, std `[0.2686,0.2613,0.2758]` | `embedding` `[N,768]` |
| Aesthetic MLP | `clip_embedding` `[N,768]` | `score` `[N,1]` |
| YuNet | `input` float32 `[1,3,640,640]`, **BGR 0..255** (letterboxed top-left) | `cls_{8,16,32}` `[1,HW,1]`, `obj_*` `[1,HW,1]`, `bbox_*` `[1,HW,4]`, `kps_*` `[1,HW,10]` (anchor-free, decoded in `FaceService`) |
| SFace | `data` float32 `[1,3,112,112]`, **RGB 0..255**, aligned crop (similarity transform to the 5 canonical points) | `fc1` `[1,128]` (cosine same-person threshold ~0.36) |
| Silero VAD | `input` `[1,576]` (64 samples context + 512 new, 16 kHz mono), `state` `[2,1,128]`, `sr` int64 scalar | `output` `[1,1]` probability, `stateN` |
| beat_this | `spect` float32 `[B,T,128]` (log-mel, 50 fps, any T; the C# code feeds 1500-frame chunks with 6-frame borders) | `beat` `[B,T]`, `downbeat` `[B,T]` (logits) |
| GFPGAN v1.4 | `face` float32 `[1,3,512,512]`, RGB, **-1..1** (mean 0.5, std 0.5), the face aligned to the FFHQ 512 template (similarity transform of the 5 YuNet landmarks, see `FaceAlignment.Ffhq512`) | `restored` `[1,3,512,512]`, -1..1 |
| DDColor-T | `gray` float32 `[1,3,512,512]`, RGB 0..1: the lightness L of the photo with a = b = 0 converted back to sRGB (so a grey photo goes in as it is), the photo squashed to 512x512 (area average) | `ab` `[1,2,512,512]`: CIE Lab a and b (OpenCV float scale, about -110..110) to be combined with the full-size L (`ChromaTransfer`) |
| Real-ESRGAN x4v3 | `image` float32 `[1,3,H,W]`, RGB 0..1 (the C# code feeds 256 px tiles with a 12 px border, clamped at the picture edges) | `upscaled` `[1,3,4H,4W]`, not clamped |

## Verification done

* CLIP ONNX vs torch on a random tensor: cosine 1.0000, max abs diff 4e-6. The first export used the non-QuickGELU config by mistake (a degraded model); `ViT-L-14-quickgelu` is required for the OpenAI weights.
* beat_this ONNX vs torch for T = 700/1500/1800: max logit diff 8e-6. End-to-end C# vs Python on 4 real songs + 2 synthetic ones: see the main report (recall/precision of beats within +-30 ms >= 99 %).

* DDColor-T ONNX vs torch on two random 512x512 tensors: max abs diff 1.6e-3 and 2.0e-3 (outputs range -170..240). End to end on 12 real photos (grey and sepia copies, see `out/lot3c`): about 1 s per photo on the RTX 4060 including the full-size transfer; the colour is plausible on landscapes, streets, portraits and food, and over-saturates a few greens and cyans (the app holds chroma back above Lab 42). The larger `ddcolor_modelscope` (ConvNeXt-L, about 900 MB) was not used: the tiny one is good enough and four times smaller.

## GPU runtime

ONNX Runtime GPU 1.30 targets **CUDA 13 + cuDNN 9**. Nothing is installed system-wide on this machine, so `setup_models.sh` pulls the
runtime libraries from PyPI wheels (`nvidia-cuda-runtime`, `nvidia-cublas`, `nvidia-curand`, `nvidia-cufft`, `nvidia-cudnn-cu13`, ~2.1 GB) into
`<TOOLS>/cuda13-libs`. `OnnxRuntimeFactory` preloads them with `dlopen` (so no `LD_LIBRARY_PATH` is needed), runs a real probe inference and
falls back to CPU with a reason if anything fails. To get the GPU path without those wheels, install the distro packages `cuda` (13.x runtime)
and `cudnn` (9.x), or point `MUNINN_CUDA_LIBS` at any directory containing `libcudart.so.13`, `libcublas.so.13`, `libcublasLt.so.13`,
`libcurand.so.10`, `libcufft.so.12`, `libnvJitLink.so.13` and `libcudnn.so.9`. The NVIDIA driver must support CUDA 13 (driver >= 580).

## GeoNames (offline reverse geocoding)

`setup_models.sh` also downloads `cities1000.zip` (unzipped to `cities1000.txt`), `admin1CodesASCII.txt` and `countryInfo.txt` from https://download.geonames.org/export/dump/ into `<tools>/geonames` (licence CC-BY 4.0, attribution: GeoNames, https://www.geonames.org). Used by `Muninn.Analysis/Places/ReverseGeocoder.cs` for the opening slide; nothing is sent anywhere.

"""Export beat_this (final0) to ONNX + mel filterbank + Python reference outputs for parity.
  export-env/.venv/bin/python export_beat_this.py <models_dir> [audio files...]
"""
import sys, json, pathlib, numpy as np, torch
from beat_this.inference import load_model, Audio2Frames, Audio2Beats, load_audio
import soxr

out = pathlib.Path(sys.argv[1]); audio = sys.argv[2:]
model = load_model("final0", "cpu")
class W(torch.nn.Module):
    def __init__(s, m): super().__init__(); s.m = m
    def forward(s, x):
        p = s.m(x); return p["beat"], p["downbeat"]
dummy = torch.randn(1, 1500, 128)
torch.onnx.export(W(model), dummy, str(out / "beat_this.onnx"), input_names=["spect"],
    output_names=["beat", "downbeat"],
    dynamic_axes={"spect": {0: "b", 1: "t"}, "beat": {0: "b", 1: "t"}, "downbeat": {0: "b", 1: "t"}},
    opset_version=17, dynamo=False)
a2b = Audio2Beats("final0", "cpu")
fb = a2b.spect.spect_class.mel_scale.fb.numpy().astype("<f4")  # (n_freqs=513, 128)
fb.tofile(out / "beat_this_melfb_513x128.f32")
print("fb", fb.shape)
refs = {}
for f in audio:
    sig, sr = load_audio(f)
    if sig.ndim == 2: sig = sig.mean(1)
    sig22 = soxr.resample(sig, in_rate=sr, out_rate=22050)
    beats, downbeats = a2b(sig, sr)
    refs[pathlib.Path(f).name] = {"beats": [float(b) for b in beats], "downbeats": [float(b) for b in downbeats]}
    # also dump the reference mel for one-off check
    np.save(out / (pathlib.Path(f).stem + ".mel.npy"), a2b.signal2spect(sig, sr).numpy())
json.dump(refs, open(out / "beat_this_reference.json", "w"))
print("ok", list(refs))

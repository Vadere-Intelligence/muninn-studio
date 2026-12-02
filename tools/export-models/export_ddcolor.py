"""Export DDColor-T (`ddcolor_paper_tiny`, ConvNeXt-T encoder + multi-scale colour decoder) to ONNX.
  export-env/.venv/bin/python export_ddcolor.py <models_dir> <pytorch_model.bin> <DDColor-source-dir>
The network code is the `ddcolor/model.py` + `basicsr/archs/ddcolor_arch_utils` of https://github.com/piddnad/DDColor (Apache-2.0), added to sys.path.
Input `gray` float32 [1,3,512,512]: the grey picture as RGB 0..1 (L of the photo with a = b = 0, converted back to sRGB), fixed 512 x 512.
Output `ab` float32 [1,2,512,512]: the CIE Lab a and b channels (OpenCV float scale, about -110..110) to be combined with the L of the photo.
"""
import sys, pathlib, numpy as np, torch

out = pathlib.Path(sys.argv[1])
sys.path.insert(0, sys.argv[3])
from ddcolor.model import DDColor  # noqa: E402

SIZE = 512
model = DDColor(encoder_name="convnext-t", decoder_name="MultiScaleColorDecoder", input_size=[SIZE, SIZE], num_output_channels=2,
                last_norm="Spectral", do_normalize=False, num_queries=100, num_scales=3, dec_layers=9)
state = torch.load(sys.argv[2], map_location="cpu", weights_only=True)
state = state.get("params", state)
missing = model.load_state_dict(state, strict=False)
print("missing", len(missing.missing_keys), "unexpected", len(missing.unexpected_keys))
assert len(missing.missing_keys) == 0, missing.missing_keys[:5]
model.eval()
dummy = torch.rand(1, 3, SIZE, SIZE)
with torch.no_grad():
    torch.onnx.export(model, dummy, str(out / "ddcolor_tiny.onnx"), input_names=["gray"], output_names=["ab"], opset_version=17, dynamo=False)
import onnxruntime as ort
s = ort.InferenceSession(str(out / "ddcolor_tiny.onnx"), providers=["CPUExecutionProvider"])
for seed in (1, 2):
    g = torch.Generator().manual_seed(seed)
    x = torch.rand(1, 3, SIZE, SIZE, generator=g)
    with torch.no_grad():
        a = model(x).numpy()
    b = s.run(None, {"gray": x.numpy()})[0]
    print("shape", b.shape, "max abs diff", float(np.abs(a - b).max()), "range", float(a.min()), float(a.max()))

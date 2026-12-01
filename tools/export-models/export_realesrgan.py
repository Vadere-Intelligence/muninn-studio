"""Export Real-ESRGAN `realesr-general-x4v3` (SRVGGNetCompact, x4) to ONNX with dynamic height and width.
  export-env/.venv/bin/python export_realesrgan.py <models_dir> <realesr-general-x4v3.pth>
The network is defined here (same layout as basicsr's SRVGGNetCompact) so no basicsr / realesrgan install is needed.
Input `image` float32 [1,3,H,W] RGB 0..1, output `upscaled` float32 [1,3,4H,4W] (not clamped).
"""
import sys, pathlib, numpy as np, torch
import torch.nn as nn
import torch.nn.functional as F


class SRVGGNetCompact(nn.Module):
    def __init__(self, num_in_ch=3, num_out_ch=3, num_feat=64, num_conv=32, upscale=4):
        super().__init__()
        self.upscale = upscale
        body = [nn.Conv2d(num_in_ch, num_feat, 3, 1, 1), nn.PReLU(num_parameters=num_feat)]
        for _ in range(num_conv):
            body += [nn.Conv2d(num_feat, num_feat, 3, 1, 1), nn.PReLU(num_parameters=num_feat)]
        body.append(nn.Conv2d(num_feat, num_out_ch * upscale * upscale, 3, 1, 1))
        self.body = nn.ModuleList(body)
        self.upsampler = nn.PixelShuffle(upscale)

    def forward(self, x):
        out = x
        for layer in self.body:
            out = layer(out)
        out = self.upsampler(out)
        return out + F.interpolate(x, scale_factor=self.upscale, mode="nearest")


out = pathlib.Path(sys.argv[1])
state = torch.load(sys.argv[2], map_location="cpu", weights_only=True)
model = SRVGGNetCompact()
model.load_state_dict(state["params"], strict=True)
model.eval()
dummy = torch.rand(1, 3, 64, 64)
torch.onnx.export(model, dummy, str(out / "realesrgan_x4v3.onnx"), input_names=["image"], output_names=["upscaled"],
                  dynamic_axes={"image": {2: "h", 3: "w"}, "upscaled": {2: "H", 3: "W"}}, opset_version=17, dynamo=False)
import onnxruntime as ort
s = ort.InferenceSession(str(out / "realesrgan_x4v3.onnx"), providers=["CPUExecutionProvider"])
x = torch.rand(1, 3, 40, 56)
a = model(x).detach().numpy()
b = s.run(None, {"image": x.numpy()})[0]
print("shape", b.shape, "max abs diff", float(np.abs(a - b).max()))

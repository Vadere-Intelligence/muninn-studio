"""Export GFPGAN v1.4 (TencentARC, Apache-2.0) to ONNX: 512x512 aligned face in, restored 512x512 face out.
  export-env/.venv/bin/python export_gfpgan.py <models_dir> <GFPGANv1.4.pth> <package_dir>
`package_dir` is a directory holding the `gfpgan` pip package installed with `--no-deps` (only its `archs/` files are imported, for the
network definition; basicsr is replaced by a tiny registry stub so nothing else has to be installed).
Input `face` float32 [1,3,512,512], RGB, range -1..1 (mean 0.5 / std 0.5). Output `restored` same layout and range.
The stored noise buffers are used (randomize_noise=False) so the result is deterministic.
"""
import sys, types, pathlib, importlib.util, numpy as np, torch

out = pathlib.Path(sys.argv[1])
pth = sys.argv[2]
pkg = pathlib.Path(sys.argv[3]) / "gfpgan" / "archs"


class _Registry:
    def register(self, *a, **k):
        return lambda cls: cls


for name in ("basicsr", "basicsr.utils", "basicsr.utils.registry", "basicsr.archs", "basicsr.archs.arch_util"):
    sys.modules[name] = types.ModuleType(name)
sys.modules["basicsr.utils.registry"].ARCH_REGISTRY = _Registry()
sys.modules["basicsr.archs.arch_util"].default_init_weights = lambda *a, **k: None  # weights come from the checkpoint
pk = types.ModuleType("archs")
pk.__path__ = [str(pkg)]
sys.modules["archs"] = pk
for mod in ("stylegan2_clean_arch", "gfpganv1_clean_arch"):
    spec = importlib.util.spec_from_file_location(f"archs.{mod}", pkg / f"{mod}.py")
    m = importlib.util.module_from_spec(spec)
    sys.modules[f"archs.{mod}"] = m
    spec.loader.exec_module(m)
from archs.gfpganv1_clean_arch import GFPGANv1Clean  # noqa: E402


class Wrapper(torch.nn.Module):
    def __init__(self, net):
        super().__init__()
        self.net = net

    def forward(self, face):
        return self.net(face, return_rgb=False, randomize_noise=False)[0]


net = GFPGANv1Clean(out_size=512, num_style_feat=512, channel_multiplier=2, decoder_load_path=None, fix_decoder=False,
                    num_mlp=8, input_is_latent=True, different_w=True, narrow=1, sft_half=True)
state = torch.load(pth, map_location="cpu", weights_only=True)
net.load_state_dict(state["params_ema"], strict=True)
net.eval()
model = Wrapper(net).eval()
dummy = torch.rand(1, 3, 512, 512) * 2 - 1
target = out / "gfpgan_v14.onnx"
torch.onnx.export(model, dummy, str(target), input_names=["face"], output_names=["restored"], opset_version=17, dynamo=False)
import onnxruntime as ort
s = ort.InferenceSession(str(target), providers=["CPUExecutionProvider"])
with torch.no_grad():
    a = model(dummy).numpy()
b = s.run(None, {"face": dummy.numpy()})[0]
print("shape", b.shape, "max abs diff", float(np.abs(a - b).max()))

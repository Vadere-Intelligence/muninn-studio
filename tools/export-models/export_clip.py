"""Export CLIP ViT-L/14 (OpenAI weights) image encoder + LAION aesthetic MLP to ONNX,
and precompute zero-shot tag text embeddings. Run inside the export env:
  export-env/.venv/bin/python export_clip.py <models_dir>
"""
import json, sys, pathlib, torch, numpy as np
import open_clip

out = pathlib.Path(sys.argv[1]); out.mkdir(parents=True, exist_ok=True)
here = pathlib.Path(__file__).parent
model, _, _ = open_clip.create_model_and_transforms("ViT-L-14-quickgelu", pretrained="openai")
model.eval()
tok = open_clip.get_tokenizer("ViT-L-14-quickgelu")

class Img(torch.nn.Module):
    def __init__(s, m): super().__init__(); s.m = m
    def forward(s, x): return s.m.encode_image(x)  # un-normalised, [N,768]

TAGS_ONLY = "--tags-only" in sys.argv
dummy = torch.randn(2, 3, 224, 224)
if not TAGS_ONLY:
  torch.onnx.export(Img(model), dummy, str(out / "clip_vit_l14_image.onnx"),
      input_names=["pixel_values"], output_names=["embedding"],
      dynamic_axes={"pixel_values": {0: "n"}, "embedding": {0: "n"}},
      opset_version=17, dynamo=False)

# Tag text embeddings (normalised), averaged over prompt templates.
cfg = json.load(open(here / "tag-labels.json"))
tags = []
with torch.no_grad():
    for lab in cfg["labels"]:
        t = tok([tpl.format(lab["en"]) for tpl in cfg["templates"]])
        e = model.encode_text(t); e = e / e.norm(dim=-1, keepdim=True)
        e = e.mean(0); e = e / e.norm()
        tags.append({**lab, "embedding": [round(float(v), 6) for v in e]})
    scale = float(model.logit_scale.exp())
json.dump({"model": "ViT-L-14-quickgelu/openai", "logitScale": scale, "tags": tags},
          open(out / "clip_tags.json", "w"), ensure_ascii=False)

if TAGS_ONLY:
    print('tags only ok'); sys.exit(0)

# LAION improved aesthetic predictor (sac+logos+ava1-l14-linearMSE)
class MLP(torch.nn.Module):
    def __init__(s):
        super().__init__()
        s.layers = torch.nn.Sequential(
            torch.nn.Linear(768, 1024), torch.nn.Dropout(0.2),
            torch.nn.Linear(1024, 128), torch.nn.Dropout(0.2),
            torch.nn.Linear(128, 64), torch.nn.Dropout(0.1),
            torch.nn.Linear(64, 16), torch.nn.Linear(16, 1))
    def forward(s, x): return s.layers(x)
mlp = MLP(); mlp.load_state_dict(torch.load(out / "aesthetic_l14.pth", map_location="cpu")); mlp.eval()
class Aes(torch.nn.Module):
    """input: un-normalised CLIP embedding; L2-normalises, then MLP."""
    def __init__(s): super().__init__(); s.mlp = mlp
    def forward(s, x): return s.mlp(x / x.norm(dim=-1, keepdim=True))
torch.onnx.export(Aes(), torch.randn(2, 768), str(out / "aesthetic_l14.onnx"),
    input_names=["clip_embedding"], output_names=["score"],
    dynamic_axes={"clip_embedding": {0: "n"}, "score": {0: "n"}}, opset_version=17, dynamo=False)

# parity reference
torch.manual_seed(0); x = torch.randn(1, 3, 224, 224)
with torch.no_grad():
    np.save(out / "clip_ref_in.npy", x.numpy()); np.save(out / "clip_ref_out.npy", model.encode_image(x).numpy())
print("ok")

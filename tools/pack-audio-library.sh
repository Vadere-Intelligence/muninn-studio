#!/usr/bin/env bash
# Muninn: makes the sound library package that the app downloads with its «Download the library» button (app/shared/library.ts).
#
#   tools/pack-audio-library.sh [OUT_DIR]
#
# It builds the library with tools/setup-audio-library.sh into a fresh folder (or packs LIB_DIR as it is when that is set), then writes
# OUT_DIR/muninn-audio-library-1.zip (default OUT_DIR: ./out/library) with manifest.json, CREDITS.md, LICENSES.txt and the music/ and
# effects/ folders at its root: the layout the app unpacks into <tools>/library. Entries are sorted and dated 1980-01-01 so the same files
# always give the same zip. At the end it prints the SHA-256 and the size to paste into LIBRARY_PACKAGE (app/shared/library.ts).
#
# The zip is then attached to the `library-1` release of the repository. ⚠️ Publishing it is Pedro's decision: this script never uploads.
#
# Requires: bash, python3 (and what setup-audio-library.sh needs: curl, ffmpeg, ffprobe).

set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
out_dir="${1:-out/library}"
name="muninn-audio-library-1.zip"

if [ -n "${LIB_DIR:-}" ]; then
  lib="$LIB_DIR"
else
  lib="$(mktemp -d)/library"
  LIB_DIR="$lib" KEEP_DL=0 "$here/setup-audio-library.sh"
fi
[ -f "$lib/manifest.json" ] || { echo "no manifest.json in $lib: the library was not built" >&2; exit 1; }

mkdir -p "$out_dir"
LIB="$lib" OUT="$out_dir/$name" python3 -I - <<'PYEOF'
import hashlib, json, os, zipfile

lib = os.environ["LIB"]
out = os.environ["OUT"]
manifest = json.load(open(os.path.join(lib, "manifest.json"), encoding="utf-8"))
wanted = {"manifest.json", "CREDITS.md", "LICENSES.txt"} | {item["file"] for item in manifest.get("items", [])}
missing = sorted(p for p in wanted if not os.path.isfile(os.path.join(lib, p)))
if missing:
    raise SystemExit("missing from the library: " + ", ".join(missing))
for p in wanted:
    if p.startswith("/") or ".." in p.split("/") or "\\" in p:
        raise SystemExit("unsafe path in the manifest: " + p)

# The app's zip reader (app/electron/zipExtract.ts) does not read zip64: fewer than 65 535 entries, under 4 GiB, each entry under 512 MiB.
MAX_ENTRIES, MAX_ZIP, MAX_ENTRY = 20000, 4 * 1024**3 - 1, 512 * 1024**2
if len(wanted) >= MAX_ENTRIES:
    raise SystemExit(f"{len(wanted)} files: the app reads at most {MAX_ENTRIES} entries")
for p in wanted:
    if os.path.getsize(os.path.join(lib, p)) >= MAX_ENTRY:
        raise SystemExit(f"{p} is over 512 MiB: the app refuses an entry that big")

tmp = out + ".tmp"
with zipfile.ZipFile(tmp, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9, allowZip64=False) as z:
    for p in sorted(wanted):
        info = zipfile.ZipInfo(p, date_time=(1980, 1, 1, 0, 0, 0))
        info.external_attr = 0o100644 << 16
        info.create_system = 3
        # MP3 and OGG are already compressed: stored, so the app does not inflate them for nothing.
        info.compress_type = zipfile.ZIP_STORED if p.endswith((".mp3", ".ogg", ".opus", ".m4a")) else zipfile.ZIP_DEFLATED
        with open(os.path.join(lib, p), "rb") as f:
            z.writestr(info, f.read())
if os.path.getsize(tmp) > MAX_ZIP:
    os.remove(tmp)
    raise SystemExit("the zip is over 4 GiB: the app would need zip64, which it does not read")
os.replace(tmp, out)

h = hashlib.sha256()
with open(out, "rb") as f:
    for chunk in iter(lambda: f.read(1 << 20), b""):
        h.update(chunk)
size = os.path.getsize(out)
print(f"\n{out}\n  items:  {len(manifest.get('items', []))}\n  size:   {size}\n  sha256: {h.hexdigest()}\n")
print("Paste into LIBRARY_PACKAGE (app/shared/library.ts) once the zip is attached to the library-1 release:")
print(f"  sha256: '{h.hexdigest()}',\n  size: {size},")
PYEOF

// The sound library (music, effects and ambiences) as one package Muninn downloads with a button, like the AI models (shared/models.ts):
// a fixed zip, attached to the `library-1` release of this repository, checked by its SHA-256 and exact size before it is unpacked into
// `<tools>/library`. The zip is made by tools/pack-audio-library.sh from tools/setup-audio-library.sh (manifest.json, the files, and the
// credits of the CC BY pieces: CREDITS.md and LICENSES.txt).
//
// tools/pack-audio-library.sh prints the SHA-256 and the size to paste here. A package that is not published yet has null in both, and the
// app then shows the button disabled with a sentence that says so.
import type { ModelPack } from './models';

export interface LibraryPackage {
  /** Name of the asset in the release. */
  file: string;
  url: string;
  /** SHA-256 in lower-case hex; null until the package is published. */
  sha256: string | null;
  /** Exact size in bytes; null until the package is published. */
  size: number | null;
}

export const LIBRARY_RELEASE = 'library-1';
const RELEASE_URL = `https://github.com/Vadere-Intelligence/muninn-studio/releases/download/${LIBRARY_RELEASE}`;

export const LIBRARY_PACKAGE: LibraryPackage = {
  file: 'muninn-audio-library-1.zip',
  url: `${RELEASE_URL}/muninn-audio-library-1.zip`,
  sha256: 'cda200530d0515ebfb4f71e73c05ea209e811b38032c30b0d5ad70b16e56159b',
  size: 121_087_963,
};

/** The download id of the library (it is not a model pack: it never shows in the models list). */
export const LIBRARY_PACK_ID = 'audio-library';

/** The package can be fetched: it has a fixed hash and size. */
export function libraryDownloadable(pkg: LibraryPackage = LIBRARY_PACKAGE): pkg is LibraryPackage & { sha256: string; size: number } {
  return pkg.sha256 !== null && /^[0-9a-f]{64}$/.test(pkg.sha256) && pkg.size !== null && Number.isInteger(pkg.size) && pkg.size > 0;
}

/** The package as a one-file pack for the models downloader (same fetch, resume, size and SHA-256 checks). Null when not downloadable. */
export function libraryAsPack(pkg: LibraryPackage = LIBRARY_PACKAGE): ModelPack | null {
  if (!libraryDownloadable(pkg)) {
    return null;
  }
  return { id: LIBRARY_PACK_ID, licence: 'CC-BY-4.0, CC0-1.0', download: 'separate', files: [{ path: pkg.file, url: pkg.url, sha256: pkg.sha256, size: pkg.size }] };
}

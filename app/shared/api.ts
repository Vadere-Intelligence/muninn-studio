// Contract between the Electron preload (window.muninn) and the UI. Kept narrow on purpose: the UI cannot reach Node or the file system.

export const RPC_METHODS = [
  'server.info',
  'app.setLocale',
  'project.new',
  'project.open',
  'project.save',
  'project.mediaSize',
  'project.sections',
  'project.retime',
  'preview.prepare',
  'preview.detail',
  'photo.tiles',
  'preview.audio',
  'media.list',
  'media.thumbnail',
  'render.start',
  'export.formats',
  'render.cancel',
  'render.estimate',
  'share.plan',
  'media.songs',
  'media.waveform',
  'media.songPreview',
  'media.info',
  'media.clean',
  'transition.list',
  'transition.setPrefs',
  'project.update',
  'project.excluded',
  'project.addMedia',
  'project.blank',
  'disc.estimate',
  'disc.start',
  'disc.cancel',
  'disc.themes',
  'disc.menuPreview',
  'disc.artwork',
  'covers.formats',
  'covers.basics',
  'covers.propose',
  'covers.analyze',
  'covers.palettes',
  'covers.preview',
  'covers.export',
  'covers.save',
  'covers.load',
  'export.extra',
  'export.frame',
  'burn.devices',
  'burn.start',
  'burn.cancel',
  'system.check',
  'models.status',
  'text.templates',
  'text.create',
  'text.suggest',
  'project.autoText',
  'map.suggest',
  'map.stops',
  'look.auto',
  'look.autoAll',
  'look.importLut',
  'shaders.list',
  'shaders.import',
  'shaders.delete',
  'look.upscaleInfo',
  'gpx.import',
  'gpx.clear',
  'miniMap.set',
  'theme.list',
  'blur.faces',
  'faceblur.analyze',
  'faceblur.addRegion',
  'theme.apply',

  'audio.tools',
  'audio.import',
  'audio.fromRecording',
  'audio.export',
  'audio.credits',
  'tts.voices',
  'tts.speak',
  'subtitles.generate',
  'subtitles.save',
  'library.list',
  'library.preview',
  'library.use',
  'music.suggest',
  'look.faces',
  'look.restoreInfo',
  'look.restorePreview',
  'erase.info',
  'erase.select',
  'erase.preview',
  'erase.variants',
  'erase.people',
  'retouch.info',
  'retouch.faces',
  'retouch.preview',
  'masks.info',
  'masks.select',
  'perspective.detect',
  'videoErase.info',
  'videoErase.select',
  'videoErase.propagate',
  'videoErase.run',
  'videoErase.status',
  'videoErase.cleanup',
  'sound.separateInfo',
  'sound.separate',
  'overlay.stickers',
  'overlay.create',
  'collage.templates',
  'collage.create',
  'depth3d.info',
  'depth3d.bake',
  'depth3d.set',
  'depth3d.apply',
  'pair.apply',
  'pair.join',
  'pair.split',
  'pair.swap',
  'structure.apply',
  'look.colorInfo',
  'look.styleInfo',
  'look.stylePreview',
  'preview.photos',
  'track.start',
  'look.match',
  'canvas.set',
  'canvas.list',
  'media.search',
  'media.people',
  'media.prepareSearch',
  'photo.faces',
  'pano.detect',
  'pano.stitch',
  'render.limits',
  'library.status',
  'library.addFolder',
  'library.removeFolder',
  'library.scan',
  'library.query',
  'library.facets',
  'library.item',
  'library.rate',
  'library.tag',
  'library.namePerson',
  'library.hidePerson',
  'library.albumCreate',
  'library.albumUpdate',
  'library.albumDelete',
  'library.stage',
  'memories.list',
  'memories.dismiss',
  'memories.create',
  'devices.list',
  'devices.align',
  'devices.groups',
  'devices.apply',
  'devices.reset',
  'photobook.formats',
  'photobook.plan',
  'photobook.edit',
  'photobook.preview',
  'photobook.export',
  'import.devices',
  'import.start',
  'import.destination',
  'scan.devices',
  'scan.start',
  'project.relink',
  'project.close',
  'project.missing',
  'video.still',
  'video.shake',
  'video.highlights',
  'video.bestFrame',
  'video.motion',
] as const;

export type RpcMethod = (typeof RPC_METHODS)[number];

export interface RpcEvent {
  /** `engine.stopped`: the .NET server ended on its own (a crash); the next call starts it again. `engine.restarted`: it was stopped on purpose (a new models folder). */
  method: 'progress' | 'log' | 'engine.stopped' | 'engine.restarted' | 'rife.progress';
  params: Record<string, unknown>;
}

/** What the UI answers when the window is about to close (after saving what it could). */
export interface CloseReply {
  /** Changes that could not be written. */
  unsaved: boolean;
  /** Work that closing would throw away (an export, a disc), in plain words; null when there is none. */
  busy: string | null;
}

export interface RecentProject {
  path: string;
  name: string;
  openedAt: number;
  /** Cover picture (a thumbnail in the app cache) and film length in seconds; missing in entries saved by older versions. */
  cover?: string | null;
  seconds?: number | null;
}

export interface PathInfo {
  path: string;
  kind: 'folder' | 'audio' | 'project' | 'photo' | 'video' | 'other';
}

export interface LanguageInfo {
  /** What the person chose in Settings (`auto` follows the system). */
  pref: 'auto' | 'en' | 'es';
  /** The language in use. */
  locale: 'en' | 'es';
  /** The language of the system. */
  system: 'en' | 'es';
}

/** Linux AppImage: the launcher in the applications menu (Settings, General). */
export interface DesktopIntegrationStatus {
  /** Only an AppImage needs it (the other installers add Muninn to the menu themselves). */
  available: boolean;
  /** The launcher of this AppImage is in ~/.local/share/applications. */
  installed: boolean;
  /** There is a `muninn.desktop` there that Muninn did not write: it is left alone, and the switch cannot be used. */
  foreign?: boolean;
}

export interface AppInfo {
  language: LanguageInfo;
  version: string;
  /** `auto` lets the server pick NVENC or VAAPI when they really work (and fall back to the CPU); null forces the CPU. */
  hw: 'auto' | null;
  home: string;
  /** The app's cache folder: what is written here can be shown with `muninn-file://` (see `fileUrl`). */
  cache: string;
  /** True when the check screen must show itself even if everything is fine (MUNINN_FIRST_RUN=1, used to review it). */
  firstRun: boolean;
  /** window.__muninn hooks for the e2e battery and the review scripts (development builds, or MUNINN_DEBUG_HOOKS=1). */
  debugHooks: boolean;
}

/** Linux: native Wayland, X11 inside a Wayland session, or an X11 session. */
export type WindowSystem = 'wayland' | 'xwayland' | 'x11';

/** How Muninn is drawing right now (Settings, General). */
export interface GraphicsInfo {
  /** The window and the preview are drawn by the graphics card; false = by software, which is slow; null = it could not be found out. */
  accelerated: boolean | null;
  /** The card, or null when it is not known. With `accelerated` false: the card the computer has but Muninn is not using; with null: the one it has. */
  card: string | null;
  /** Null outside Linux. */
  windowing: WindowSystem | null;
}

/** One pack of AI models as it is on disk (the list of packs itself is shared/models.ts). */
export interface ModelPackState {
  id: string;
  status: 'installed' | 'partial' | 'missing';
  /** Bytes already on disk for what is still missing (a download that can resume). */
  bytesOnDisk: number;
}

export interface ModelsSnapshot {
  /** The folder the engine reads the models from (the downloader writes there). */
  dir: string;
  packs: ModelPackState[];
  /** The download running now (also one started from another screen), with its last progress; null when idle. */
  download: { ids: string[]; progress: ModelsProgress | null } | null;
}

export interface LibraryDownloadProgress {
  phase: 'download' | 'unpack';
  done: number;
  total: number;
}

export interface LibraryDownloadState {
  /** False until the package is published with its SHA-256 (the button stays disabled and says so). */
  downloadable: boolean;
  /** Bytes of the package, or null while unknown. */
  size: number | null;
  running: { progress: LibraryDownloadProgress | null } | null;
}

export type LibraryDownloadResult =
  | { ok: true }
  | { ok: false; cancelled: true }
  | { ok: false; cancelled: false; code: string; needBytes?: number; freeBytes?: number };

export interface ModelsProgress {
  packId: string;
  file: string;
  packDone: number;
  packTotal: number;
  overallDone: number;
  overallTotal: number;
}

export type ModelsDownloadResult =
  | { ok: true }
  | { ok: false; cancelled: true }
  | {
      ok: false;
      cancelled: false;
      code: 'sha-mismatch' | 'http' | 'network' | 'disk-full' | 'write' | 'size' | 'unsafe-path' | 'unsafe-url' | 'busy' | 'invalid';
      file: string;
      /** `disk-full` before the download started: the bytes it needs (with a margin) and the bytes free on the disk of the models folder. */
      needBytes?: number;
      freeBytes?: number;
    };

export interface MuninnApi {
  /** Calls the .NET server. `callId` identifies the call so it can be cancelled. */
  call<T = unknown>(method: RpcMethod, params: unknown, callId: number): Promise<T>;
  cancel(callId: number): void;
  onEvent(listener: (event: RpcEvent) => void): () => void;
  appInfo(): Promise<AppInfo>;
  graphics(): Promise<GraphicsInfo>;
  /**
   * Closes Muninn and opens it again at once (main process `app:restart`: the engine is stopped, the download cancelled, then relaunch and exit).
   * It does not ask about unsaved work: save first. Meant for when the graphics stopped working and only a new process brings them back.
   */
  restart(): Promise<void>;
  /** Linux AppImage launcher: its state, and adding or removing it (the choice is kept). */
  launcher: {
    status(): Promise<DesktopIntegrationStatus>;
    set(on: boolean): Promise<DesktopIntegrationStatus>;
  };
  /** Saves the language (`auto`, `en`, `es`), tells the engine and returns what is in use now. */
  setLanguage(pref: 'auto' | 'en' | 'es'): Promise<LanguageInfo>;
  /** One image tile of the optional online map (disk cache, polite rate); null when it cannot be had. */
  tile(z: number, x: number, y: number): Promise<Uint8Array | null>;
  pickFolder(): Promise<string | null>;
  pickSongs(): Promise<string[]>;
  pickProject(): Promise<string | null>;
  pickPhotos(): Promise<string[]>;
  /** Opens a .cube 3D LUT. */
  pickLut(): Promise<string | null>;
  /** A GLSL file to import as a transition or image effect. */
  pickShader(): Promise<string | null>;
  /** Opens a GPX track (a walk or a drive recorded with a phone or a watch). */
  pickGpx(): Promise<string | null>;
  pickIsoPath(defaultName: string): Promise<string | null>;
  /** Opens an existing disc image (.iso) to burn it. */
  pickIsoFile(): Promise<string | null>;
  /** A fresh path for the project file of a new film, in the user's Muninn folder. */
  defaultProjectPath(name: string): Promise<string>;
  /** Where to save the film as a `.muninn` (`copy`: a copy of it, offered in the documents folder). */
  pickProjectSavePath(defaultName: string, copy?: boolean): Promise<string | null>;
  pickExportPath(defaultName: string, extension?: string): Promise<string | null>;
  /** Classifies dropped paths (folder, song, project). */
  classify(paths: string[]): Promise<PathInfo[]>;
  pathForFile(file: File): string;
  showInFolder(path: string): void;
  /** Opens a file with the system's default program (the film in the video player). Resolves to an error text, empty when it worked. */
  openPath(path: string): Promise<string>;
  /** Save dialog for any extension (GIF, audio, picture...). */
  pickSaveAs(defaultName: string, ext: string, label: string): Promise<string | null>;
  /** A folder to write into (not to read from). */
  pickOutputFolder(): Promise<string | null>;
  /** A folder to write several files into, asked for once: their paths in it, in the same order, none of them there yet. */
  pickOutputFiles(names: string[], ext: string): Promise<string[] | null>;
  /** One file of a kind: a photo, a video or a song. */
  pickFile(kind: 'image' | 'video' | 'audio'): Promise<string | null>;
  /** Asks for the folder with the AI models, keeps it in the app settings and restarts the server with it. Null when cancelled. */
  pickModelsFolder(): Promise<string | null>;
  /** The AI models that can be downloaded from inside the app. The page only sends pack ids: the addresses and checksums are bundled with the app. */
  models: {
    /** What is on disk, pack by pack, in the folder the engine uses. */
    states(): Promise<ModelsSnapshot>;
    /** Downloads these packs (and the ones they need). One download at a time; resumes what a previous try left. */
    download(ids: string[]): Promise<ModelsDownloadResult>;
    cancel(): void;
    /** Deletes the files of one pack (not those another pack also uses). Refused while a download runs. */
    remove(id: string): Promise<{ ok: boolean; freed: number; code?: 'busy' | 'unknown' | 'write' }>;
    /** Free bytes on the disk of the models folder, or null. */
    freeSpace(): Promise<number | null>;
    onProgress(listener: (progress: ModelsProgress) => void): () => void;
    /** Called when a download ends, whichever screen started it. */
    onFinished(listener: (result: ModelsDownloadResult) => void): () => void;
  };
  /** The sound library package (shared/library.ts), downloaded with a button and unpacked into `<tools>/library`. The page sends no address or path. */
  library: {
    /** Whether the package can be downloaded yet (published, with its SHA-256), its size, and a download in progress. */
    state(): Promise<LibraryDownloadState>;
    download(): Promise<LibraryDownloadResult>;
    cancel(): void;
    onProgress(listener: (progress: LibraryDownloadProgress) => void): () => void;
    /** The download ended (done, failed or cancelled), also one started by a panel that has been closed since. */
    onFinished(listener: (result: LibraryDownloadResult) => void): () => void;
  };
  /** Opens an https page in the default browser. */
  openExternal(url: string): void;
  /** Opens the copy of the licence or the notices shipped with the app; false when there is none (the caller opens the web copy). */
  openLegal(name: 'LICENSE' | 'THIRD_PARTY_NOTICES.md'): Promise<boolean>;
  /** Size in bytes of a file (0 when it does not exist). */
  fileSize(path: string): Promise<number>;
  /** Saves what the microphone recorded (WebM/Opus) in the app folder and returns its path. */
  saveRecording(bytes: ArrayBuffer): Promise<string>;
  /** Save dialog for a file of the given extension (`srt`, `wav`, `mp3`...). */
  pickSavePath(defaultName: string, extension: string, title: string): Promise<string | null>;
  /** Shutting down or suspending when a long job ends, and keeping the computer awake while it works. */
  power: {
    /** Asks the OS to shut down or suspend. Resolves when the request is made (the machine may go down before). */
    request(action: 'shutdown' | 'suspend'): Promise<void>;
    /** Prevents (on) or allows (off) the computer to go to sleep while `reason` is working. */
    keepAwake(reason: string, on: boolean): Promise<void>;
  };
  /** Small JSON files in the app data folder: the job queue and the measured export speeds. */
  store: {
    read(name: 'queue' | 'timings'): Promise<unknown>;
    write(name: 'queue' | 'timings', value: unknown): Promise<void>;
  };
  /** Open dialog for an audio or video file (the «Limpiar un archivo» tool). */
  pickMediaFile(): Promise<string | null>;
  recent: {
    list(): Promise<RecentProject[]>;
    add(entry: { path: string; name: string; cover?: string | null; seconds?: number | null }): Promise<void>;
    remove(path: string): Promise<void>;
  };
  /** Same as AppInfo.debugHooks, readable at once (the editor installs window.__muninn only then). */
  debugHooks: boolean;
  /** MUNINN_PHOTO_PARTS=1: the big photo editor draws by parts also without a graphics card (the tests, on a computer that has none). */
  photoParts: boolean;
  /** Called when the window is about to close: save what is pending and say what would be lost. */
  onCloseRequest(handler: () => Promise<CloseReply>): () => void;
  /** The person chose to stay when Muninn asked before closing: the window is not closing any more. */
  onCloseKept(handler: () => void): () => void;
  /** Project files the system asks Muninn to open (a double click on a `.muninn`, also one made before the window existed). */
  onOpenProject(handler: (path: string) => void): () => void;
}

declare global {
  interface Window {
    muninn: MuninnApi;
  }
}

/**
 * The page says it is saving before closing once that has lasted this long, and from then on closing again asks at once (R4-2). A save that is
 * quicker shows nothing, and a double click on the X never asks.
 */
export const CLOSING_NOTICE_AFTER_MS = 600;

/** How often the page tells the window it is still saving while the window waits to close (see `flushWaitLeft` in `electron/closing.ts`). */
export const FLUSH_ALIVE_EVERY_MS = 2_000;

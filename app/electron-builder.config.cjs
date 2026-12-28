// Packaging: Linux AppImage, Windows NSIS installer, macOS dmg for Apple Silicon (run through `npm run app:dist` at the repository root, on each OS).
const path = require('node:path');

const root = path.resolve(__dirname, '..');
const stage = path.join(root, 'out', 'dist', 'stage');

module.exports = {
  appId: 'ai.vadere.muninn',
  productName: 'Muninn',
  // Every icon (here, and in linux, win and mac) is drawn from docs/brand/svg by scripts/make-icons.mjs.
  icon: path.join(__dirname, 'build', 'icons', 'icon.icns'),
  directories: { output: path.join(root, 'out', 'dist'), buildResources: path.join(__dirname, 'build') },
  // The Electron of the target architecture is downloaded (and its checksum verified) by electron-builder, at the version installed in node_modules
  // (the one the exporter was tested with). Pointing electronDist at node_modules would pack the build machine's own Electron and Electron's sample app.
  electronVersion: require(path.join(root, 'node_modules', 'electron', 'package.json')).version,
  npmRebuild: false,
  nodeGypRebuild: false,
  // The main process and the interface are bundled (esbuild, Vite): no runtime dependency is loaded from node_modules, so none is packed. The rules of the
  // agent server go outside, below.
  files: ['dist/**/*', 'dist-electron/**/*', '!dist-electron/agent-rules.cjs', 'package.json', '!**/node_modules{,/**/*}'],
  extraResources: [
    { from: path.join(stage, 'server'), to: 'server' },
    { from: path.join(stage, 'renderer', 'dist'), to: 'renderer/dist' },
    { from: path.join(stage, 'bluray'), to: 'bluray' },
    { from: path.join(stage, 'fonts'), to: 'fonts' },
    // The panorama stitcher (tools/stitch/stitch.py): the server looks for it under MUNINN_ROOT; without it "Join as a panorama" is never offered.
    { from: path.join(stage, 'tools'), to: 'tools' },
    // The editing rules the agent server runs (docs/MCP.md). The installers do not start that server yet.
    { from: path.join(stage, 'agent-rules.cjs'), to: 'agent-rules.cjs' },
    // Muninn's licence and the third-party notices (Settings, About opens these local copies).
    { from: path.join(stage, 'LICENSE'), to: 'LICENSE' },
    { from: path.join(stage, 'THIRD_PARTY_NOTICES.md'), to: 'THIRD_PARTY_NOTICES.md' },
    // Binaries of each OS (ffmpeg, ffprobe, tsMuxeR...), found by the server through MUNINN_BIN. app/bin/<os>-<arch>/ is filled by the port of each system.
    { from: 'bin/${os}-${arch}', to: 'bin/${os}-${arch}', filter: ['**/*'] },
  ],
  // Double-clicking a project opens it in Muninn (Windows registry, macOS Info.plist, the MimeType of the Linux .desktop entry).
  fileAssociations: [{ ext: 'muninn', name: 'Muninn project', description: 'Muninn project', role: 'Editor', mimeType: 'application/x-muninn-project' }],
  linux: { artifactName: 'Muninn-${version}-x86_64.AppImage', target: [{ target: 'AppImage', arch: ['x64'] }], category: 'AudioVideo',
    // Lower-case program name on Linux only (the convention there); Windows and macOS use the product name (Muninn.exe, Muninn.app).
    executableName: 'muninn',
    // The launcher inside the AppImage is muninn.desktop, the same name as `desktopName` in package.json: the window's app id (Wayland)
    // and the StartupWMClass then match, so the dock shows Muninn's icon. The launcher Muninn writes on first start uses the same name.
    syncDesktopName: true,
    // a folder with one PNG per size: all go to usr/share/icons/hicolor of the AppImage, and the largest is its .DirIcon
    icon: path.join(__dirname, 'build', 'icons', 'linux'),
    maintainer: 'Pedro Manso',
    synopsis: 'Photos, videos and music turned into a film',
    description: 'Photos, videos and music turned into a film',
    // The system menu shows the comment in the language of the session; English is the default.
    desktop: {
      entry: {
        'Comment[es]': 'Fotos, vídeos y música hechos película',
        GenericName: 'Film maker',
        'GenericName[es]': 'Creador de películas',
        // the same words as the launcher Muninn writes itself (desktopIntegration.ts, main.launcher.keywords)
        Keywords: 'photos;videos;film;movie;slideshow;munnin;muninn;',
        'Keywords[es]': 'fotos;vídeos;película;pase de diapositivas;presentación;munnin;muninn;',
      },
    },
  },
  win: { target: [{ target: 'nsis', arch: ['x64'] }], artifactName: 'Muninn-${version}-win-${arch}.${ext}', icon: path.join(__dirname, 'build', 'icons', 'icon.ico') },
  // Per-user install (no administrator rights), shortcuts on the desktop and in the start menu. The installer is built in English and Spanish:
  // it opens in the language of Windows (Spanish for any Spanish variant, English otherwise); there is no extra language picker.
  // `language` is the fallback LCID when the system language is neither (1033 = English).
  nsis: {
    oneClick: false,
    perMachine: false,
    allowToChangeInstallationDirectory: true,
    installerLanguages: ['en_US', 'es_ES'],
    multiLanguageInstaller: true,
    displayLanguageSelector: false,
    language: '1033',
    createDesktopShortcut: 'always',
    createStartMenuShortcut: true,
    shortcutName: 'Muninn',
    deleteAppDataOnUninstall: false,
  },
  // macOS: the Info.plist lists both languages so Finder and the permission prompts use the system one (the app name stays «Muninn»).
  mac: {
    extendInfo: {
      CFBundleDevelopmentRegion: 'en',
      CFBundleLocalizations: ['en', 'es'],
      NSMicrophoneUsageDescription: 'Muninn uses the microphone to record voice-overs for your film.',
      NSCameraUsageDescription: 'Muninn uses the camera to record yourself into your film.',
    },
    // The Spanish (and English) texts of those prompts: macOS reads Resources/<lang>.lproj/InfoPlist.strings in the system language.
    extraResources: [{ from: path.join(__dirname, 'build', 'mac'), to: '.', filter: ['*.lproj/InfoPlist.strings'] }],
    // Apple Silicon only: ONNX Runtime 1.30 has no macOS x86_64 library. macOS 14 is the real floor (.NET 10, the ONNX Runtime library).
    target: [{ target: 'dmg', arch: ['arm64'] }],
    minimumSystemVersion: '14.0',
    category: 'public.app-category.video',
    // Ad-hoc signature (no Apple Developer ID): the bundle is sealed and consistent, so macOS offers "Open Anyway" instead of "damaged".
    // Hardened runtime is only needed for notarisation, and with an ad-hoc signature it would break library loading.
    identity: '-',
    hardenedRuntime: false,
    artifactName: 'Muninn-${version}-mac-${arch}.${ext}',
  },
  compression: 'normal',
  asar: true,
};

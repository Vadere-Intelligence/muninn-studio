// Packaging: Linux AppImage, Windows NSIS installer, macOS dmg (run through `npm run app:dist` at the repository root, on each OS).
const path = require('node:path');

const root = path.resolve(__dirname, '..');
const stage = path.join(root, 'out', 'dist', 'stage');

module.exports = {
  appId: 'ai.vadere.muninn',
  productName: 'Muninn',
  executableName: 'muninn',
  icon: path.join(__dirname, 'build', 'icons', 'icon'),
  directories: { output: path.join(root, 'out', 'dist'), buildResources: path.join(__dirname, 'build') },
  // The Electron that is already installed in node_modules (same version the exporter was tested with): nothing is downloaded.
  electronDist: path.join(root, 'node_modules', 'electron', 'dist'),
  electronVersion: require(path.join(root, 'node_modules', 'electron', 'package.json')).version,
  npmRebuild: false,
  nodeGypRebuild: false,
  files: ['dist/**/*', 'dist-electron/**/*', 'package.json'],
  extraResources: [
    { from: path.join(stage, 'server'), to: 'server' },
    { from: path.join(stage, 'renderer', 'dist'), to: 'renderer/dist' },
    { from: path.join(stage, 'bluray'), to: 'bluray' },
    { from: path.join(stage, 'fonts'), to: 'fonts' },
    // The panorama stitcher (tools/stitch/stitch.py): the server looks for it under MUNINN_ROOT; without it "Join as a panorama" is never offered.
    { from: path.join(stage, 'tools'), to: 'tools' },
    // Binaries of each OS (ffmpeg, ffprobe, tsMuxeR...), found by the server through MUNINN_BIN. app/bin/<os>-<arch>/ is filled by the port of each system.
    { from: 'bin/${os}-${arch}', to: 'bin/${os}-${arch}', filter: ['**/*'] },
  ],
  linux: { artifactName: 'Muninn-${version}-x86_64.AppImage', target: [{ target: 'AppImage', arch: ['x64'] }], category: 'AudioVideo',
    maintainer: 'Pedro Manso',
    synopsis: 'Photos, videos and music turned into a film',
    description: 'Photos, videos and music turned into a film',
    // The system menu shows the comment in the language of the session; English is the default.
    desktop: { entry: { 'Comment[es]': 'Fotos, vídeos y música hechos película', GenericName: 'Film maker', 'GenericName[es]': 'Creador de películas' } },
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
    target: [{ target: 'dmg', arch: ['x64', 'arm64'] }],
    category: 'public.app-category.video',
    identity: null,
    artifactName: 'Muninn-${version}-mac-${arch}.${ext}',
  },
  compression: 'normal',
  asar: true,
};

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
    // Binaries of each OS (ffmpeg, ffprobe, tsMuxeR...), found by the server through MUNINN_BIN. app/bin/<os>-<arch>/ is filled by the port of each system.
    { from: 'bin/${os}-${arch}', to: 'bin/${os}-${arch}', filter: ['**/*'] },
  ],
  linux: { artifactName: 'Muninn-${version}-x86_64.AppImage', target: [{ target: 'AppImage', arch: ['x64'] }], category: 'AudioVideo', maintainer: 'Pedro Manso', synopsis: 'Fotos, vídeos y música hechos película' },
  win: { target: [{ target: 'nsis', arch: ['x64'] }], artifactName: 'Muninn-${version}-win-${arch}.${ext}', icon: path.join(__dirname, 'build', 'icons', 'icon.ico') },
  // Per-user install (no administrator rights), Spanish installer, shortcuts on the desktop and in the start menu.
  nsis: {
    oneClick: false,
    perMachine: false,
    allowToChangeInstallationDirectory: true,
    installerLanguages: ['es_ES'],
    language: '3082',
    createDesktopShortcut: 'always',
    createStartMenuShortcut: true,
    shortcutName: 'Muninn',
    deleteAppDataOnUninstall: false,
  },
  mac: { target: [{ target: 'dmg', arch: ['x64', 'arm64'] }], category: 'public.app-category.video', identity: null, artifactName: 'Muninn-${version}-mac-${arch}.${ext}' },
  compression: 'normal',
  asar: true,
};

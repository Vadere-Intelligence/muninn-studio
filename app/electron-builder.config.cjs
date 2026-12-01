// Packaging of the Linux AppImage (run through `npm run app:dist` at the repository root).
const path = require('node:path');

const root = path.resolve(__dirname, '..');
const stage = path.join(root, 'out', 'dist', 'stage');

module.exports = {
  appId: 'ai.vadere.muninn',
  productName: 'Muninn',
  executableName: 'muninn',
  artifactName: 'Muninn-${version}-x86_64.AppImage',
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
  ],
  linux: { target: [{ target: 'AppImage', arch: ['x64'] }], category: 'AudioVideo', maintainer: 'Pedro Manso', synopsis: 'Fotos, vídeos y música hechos película' },
  compression: 'normal',
  asar: true,
};

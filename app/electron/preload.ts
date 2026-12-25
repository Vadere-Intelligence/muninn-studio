import { contextBridge, ipcRenderer, webUtils } from 'electron';
import { FLUSH_ALIVE_EVERY_MS } from '../shared/api';
import { throwIfCancelled } from '../shared/rpcError';
import type { CloseReply, LibraryDownloadProgress, LibraryDownloadResult, ModelsDownloadResult, ModelsProgress, MuninnApi, RpcEvent } from '../shared/api';

const api: MuninnApi = {
  call: (method, params, callId) => ipcRenderer.invoke('rpc:call', method, params, callId).then(throwIfCancelled),
  cancel: (callId) => ipcRenderer.send('rpc:cancel', callId),
  onEvent: (listener) => {
    const handler = (_event: unknown, payload: RpcEvent): void => listener(payload);
    ipcRenderer.on('rpc:event', handler);
    return () => ipcRenderer.removeListener('rpc:event', handler);
  },
  appInfo: () => ipcRenderer.invoke('app:info'),
  graphics: () => ipcRenderer.invoke('app:graphics'),
  launcher: {
    status: () => ipcRenderer.invoke('launcher:status'),
    set: (on) => ipcRenderer.invoke('launcher:set', on),
  },
  restart: () => ipcRenderer.invoke('app:restart'),
  setLanguage: (pref) => ipcRenderer.invoke('language:set', pref),
  tile: (z, x, y) => ipcRenderer.invoke('map:tile', z, x, y),
  pickFolder: () => ipcRenderer.invoke('dialog:folder'),
  pickSongs: () => ipcRenderer.invoke('dialog:songs'),
  pickProject: () => ipcRenderer.invoke('dialog:project'),
  pickPhotos: () => ipcRenderer.invoke('dialog:photos'),
  pickLut: () => ipcRenderer.invoke('dialog:lut'),
  pickShader: () => ipcRenderer.invoke('dialog:shader'),
  pickGpx: () => ipcRenderer.invoke('dialog:gpx'),
  pickIsoPath: (defaultName) => ipcRenderer.invoke('dialog:save-iso', defaultName),
  pickIsoFile: () => ipcRenderer.invoke('dialog:open-iso'),
  defaultProjectPath: (name) => ipcRenderer.invoke('project:default-path', name),
  pickProjectSavePath: (defaultName, copy) => ipcRenderer.invoke('dialog:save-project', defaultName, copy),
  pickExportPath: (defaultName, extension) => ipcRenderer.invoke('dialog:save-export', defaultName, extension),
  classify: (paths) => ipcRenderer.invoke('fs:classify', paths),
  pathForFile: (file) => webUtils.getPathForFile(file),
  showInFolder: (p) => ipcRenderer.send('shell:show', p),
  openPath: (p) => ipcRenderer.invoke('shell:open-path', p),
  pickSaveAs: (defaultName, ext, label) => ipcRenderer.invoke('dialog:save-as', defaultName, ext, label),
  pickOutputFolder: () => ipcRenderer.invoke('dialog:out-folder'),
  pickOutputFiles: (names, ext) => ipcRenderer.invoke('dialog:out-files', names, ext),
  pickFile: (kind) => ipcRenderer.invoke('dialog:file', kind),
  pickModelsFolder: () => ipcRenderer.invoke('dialog:models-folder'),
  library: {
    state: () => ipcRenderer.invoke('library:state'),
    download: () => ipcRenderer.invoke('library:download'),
    cancel: () => ipcRenderer.send('library:cancel'),
    onProgress: (listener) => {
      const handler = (_event: unknown, payload: LibraryDownloadProgress): void => listener(payload);
      ipcRenderer.on('library:progress', handler);
      return () => ipcRenderer.removeListener('library:progress', handler);
    },
    onFinished: (listener) => {
      const handler = (_event: unknown, payload: LibraryDownloadResult): void => listener(payload);
      ipcRenderer.on('library:finished', handler);
      return () => ipcRenderer.removeListener('library:finished', handler);
    },
  },
  models: {
    states: () => ipcRenderer.invoke('models:states'),
    download: (ids) => ipcRenderer.invoke('models:download', ids),
    cancel: () => ipcRenderer.send('models:cancel'),
    remove: (id) => ipcRenderer.invoke('models:remove', id),
    freeSpace: () => ipcRenderer.invoke('models:free-space'),
    onProgress: (listener) => {
      const handler = (_event: unknown, payload: ModelsProgress): void => listener(payload);
      ipcRenderer.on('models:progress', handler);
      return () => ipcRenderer.removeListener('models:progress', handler);
    },
    onFinished: (listener) => {
      const handler = (_event: unknown, payload: ModelsDownloadResult): void => listener(payload);
      ipcRenderer.on('models:finished', handler);
      return () => ipcRenderer.removeListener('models:finished', handler);
    },
  },
  openExternal: (url) => ipcRenderer.send('shell:open-url', url),
  openLegal: (name) => ipcRenderer.invoke('legal:open', name),
  fileSize: (p) => ipcRenderer.invoke('fs:size', p),
  saveRecording: (bytes) => ipcRenderer.invoke('recording:save', bytes),
  pickSavePath: (defaultName, extension, title) => ipcRenderer.invoke('dialog:save-file', defaultName, extension, title),
  power: {
    request: (action) => ipcRenderer.invoke('power:request', action),
    keepAwake: (reason, on) => ipcRenderer.invoke('power:keep-awake', reason, on),
  },
  store: {
    read: (name) => ipcRenderer.invoke('store:read', name),
    write: (name, value) => ipcRenderer.invoke('store:write', name, value),
  },
  pickMediaFile: () => ipcRenderer.invoke('dialog:media-file'),
  recent: {
    list: () => ipcRenderer.invoke('recent:list'),
    add: (entry) => ipcRenderer.invoke('recent:add', entry),
    remove: (p) => ipcRenderer.invoke('recent:remove', p),
  },
  debugHooks: process.argv.includes('--muninn-debug-hooks'),
  photoParts: process.argv.includes('--muninn-photo-parts'),
  onCloseRequest: (handler) => {
    const listener = (_event: unknown, token: string): void => {
      // while the last save runs, the window is told every couple of seconds that it is still at it (it may take long: R3-7)
      const alive = setInterval(() => ipcRenderer.send('app:flushing', token), FLUSH_ALIVE_EVERY_MS);
      void handler()
        .catch((): CloseReply => ({ unsaved: true, busy: null }))
        .then((reply) => {
          clearInterval(alive);
          ipcRenderer.send('app:flushed', token, reply);
        });
    };
    ipcRenderer.on('app:flush', listener);
    return () => ipcRenderer.removeListener('app:flush', listener);
  },
  onCloseKept: (handler) => {
    const listener = (): void => handler();
    ipcRenderer.on('app:close-kept', listener);
    return () => ipcRenderer.removeListener('app:close-kept', listener);
  },
  onOpenProject: (handler) => {
    const listener = (_event: unknown, file: string): void => handler(file);
    ipcRenderer.on('app:open-project', listener);
    ipcRenderer.send('app:open-ready');
    return () => ipcRenderer.removeListener('app:open-project', listener);
  },
};

contextBridge.exposeInMainWorld('muninn', api);

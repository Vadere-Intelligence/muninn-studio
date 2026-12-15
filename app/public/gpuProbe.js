// The worker that asks WebGL which card draws (see WEBGL_RENDERER_SCRIPT in electron/graphics.ts). It is a file of the app because the page's Content
// Security Policy refuses a worker made from a blob.
let name = '';
try {
  const gl = new OffscreenCanvas(1, 1).getContext('webgl2');
  if (gl) {
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    name = String(gl.getParameter(ext ? ext.UNMASKED_RENDERER_WEBGL : gl.RENDERER));
    gl.getExtension('WEBGL_lose_context')?.loseContext();
  }
} catch {
  // no WebGL in a worker: the name is not known
}
postMessage(name);

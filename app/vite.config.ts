import react from '@vitejs/plugin-react';
import tailwindcss from '@tailwindcss/vite';
import path from 'node:path';
import { defineConfig, type Plugin } from 'vite';

// Content Security Policy: only the app itself, and files served from the cache through muninn-file://.
function csp(): Plugin {
  return {
    name: 'muninn-csp',
    transformIndexHtml(html, ctx) {
      const dev = ctx.server !== undefined;
      const policy = [
        "default-src 'self'",
        dev ? "script-src 'self' 'unsafe-inline'" : "script-src 'self'",
        "style-src 'self' 'unsafe-inline'",
        "img-src 'self' muninn-file: data: blob:",
        "media-src 'self' muninn-file: blob:",
        "font-src 'self' data:",
        dev ? "connect-src 'self' muninn-file: ws: http:" : "connect-src 'self' muninn-file:",
        "object-src 'none'",
        "base-uri 'none'",
        "form-action 'none'",
      ].join('; ');
      return html.replace('<!--csp-->', `<meta http-equiv="Content-Security-Policy" content="${policy}" />`);
    },
  };
}

export default defineConfig({
  base: './',
  plugins: [react(), tailwindcss(), csp()],
  resolve: { alias: { '@': path.resolve(__dirname, 'src'), '@shared': path.resolve(__dirname, 'shared') } },
  build: { outDir: 'dist', emptyOutDir: true, target: 'chrome140', sourcemap: false },
  server: { fs: { allow: ['..'] } },
});

import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './index.css';
import { setTileProvider } from 'muninn-renderer';
import { App } from './App';
import { initLanguage } from './lib/language';

// The optional online map asks the main process for tiles (it caches them and keeps the service's usage policy).
setTileProvider({
  async get(z, x, y) {
    const bytes = await window.muninn.tile(z, x, y);
    return bytes ? createImageBitmap(new Blob([bytes as BlobPart])) : null;
  },
});

// The language is known before the first screen is drawn, so nothing flashes in the wrong one.
void initLanguage().then(() => {
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
});

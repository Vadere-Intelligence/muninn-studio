// @vitest-environment happy-dom
import * as React from 'react';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { useZoomPan } from '../src/components/photo/useZoomPan';
import { Dialog, DialogContent } from '../src/components/ui/dialog';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { fakeBridge } from './fakeBridge';

let root: Root;
beforeEach(() => {
  fakeBridge({});
  vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(800);
  vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(400);
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

function Photo(): React.JSX.Element {
  const [, loaded] = React.useState(0);
  const zoom = useZoomPan({ aspect: 1, naturalWidth: 1600, resetKey: 'a' });
  // the photo arrives from the server
  React.useEffect(() => {
    const timer = setTimeout(() => loaded(1), 5);
    return () => clearTimeout(timer);
  }, []);
  return (
    <Dialog open>
      <DialogContent title="t" description="d">
        <div ref={zoom.viewportRef} data-testid="viewport">
          <div data-testid="picture" data-size={`${zoom.fitted.w}x${zoom.fitted.h}`} />
        </div>
      </DialogContent>
    </Dialog>
  );
}

it('a picture in a dialog gets its size although the dialog is mounted a moment later', async () => {
  await act(async () => root.render(<TooltipProvider><Photo /></TooltipProvider>));
  await act(async () => void (await new Promise((r) => setTimeout(r, 30))));
  expect(document.querySelector('[data-testid="picture"]')?.getAttribute('data-size')).toBe('400x400');
});

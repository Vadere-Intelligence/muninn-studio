// @vitest-environment happy-dom
import { ContextMenu } from 'radix-ui';
import * as React from 'react';
import { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Dialog, DialogContent } from '../src/components/ui/dialog';
import { Popover, PopoverContent, PopoverTrigger } from '../src/components/ui/popover';
import { Select } from '../src/components/ui/select';
import { TooltipProvider } from '../src/components/ui/tooltip';
import { WorkingOverlay } from '../src/components/WorkingOverlay';
import { beginWorking, WORKING_MIN_MS, type WorkingHandle } from '../src/lib/working';
import { fakeBridge } from './fakeBridge';

let root: Root;
let notice: WorkingHandle | null = null;
const nativeFocus = HTMLElement.prototype.focus;

beforeEach(() => {
  fakeBridge({});
  // happy-dom knows nothing of `inert`: what is inside cannot take the focus
  vi.spyOn(HTMLElement.prototype, 'focus').mockImplementation(function (this: HTMLElement, options?: FocusOptions) {
    for (let el: HTMLElement | null = this; el; el = el.parentElement) {
      if (el.inert) {
        return;
      }
    }
    nativeFocus.call(this, options);
  });
  root = createRoot(document.body.appendChild(document.createElement('div')));
});
afterEach(async () => {
  notice?.end();
  notice = null;
  await wait(WORKING_MIN_MS + 50);
  await act(async () => root.unmount());
  document.body.innerHTML = '';
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const wait = (ms: number): Promise<void> => act(async () => void (await new Promise((r) => setTimeout(r, ms))));
const render = (node: React.ReactNode): Promise<void> =>
  act(async () =>
    root.render(
      <TooltipProvider>
        {node}
        <WorkingOverlay />
      </TooltipProvider>,
    ),
  );
const overlay = (): HTMLElement => document.querySelector('[data-testid="working-overlay"]')!;
const pointer = (type: string): Event => new PointerEvent(type, { bubbles: true, cancelable: true, button: 0, pointerType: 'mouse' });

async function show(onCancel: () => void = () => undefined): Promise<void> {
  notice = beginWorking({ title: 'Working', onCancel }, 'work', 0);
  await wait(30);
  expect(overlay()).not.toBeNull();
}

async function press(el: Element): Promise<void> {
  await act(async () => {
    for (const type of ['pointerdown', 'pointerup', 'click']) {
      el.dispatchEvent(type === 'click' ? new MouseEvent('click', { bubbles: true, cancelable: true }) : pointer(type));
    }
  });
  await wait(10);
}

describe('the notice does not close what is under it', () => {
  const changes: boolean[] = [];
  const changed = (open: boolean): void => void changes.push(open);
  beforeEach(() => void (changes.length = 0));

  const cases: Record<string, { node: () => React.ReactNode; open?: () => Promise<void>; shown: string }> = {
    dialog: {
      node: () => (
        <Dialog open onOpenChange={changed}>
          <DialogContent title="t" description="d">
            <button>in</button>
          </DialogContent>
        </Dialog>
      ),
      shown: '[role="dialog"]',
    },
    popover: {
      node: () => (
        <Popover defaultOpen onOpenChange={changed}>
          <PopoverTrigger>open</PopoverTrigger>
          <PopoverContent>
            <button>in</button>
          </PopoverContent>
        </Popover>
      ),
      shown: '[role="dialog"]',
    },
    'drop-down': {
      node: () => <Select value="a" onChange={() => undefined} label="pick" options={[{ value: 'a', label: 'A' }, { value: 'b', label: 'B' }]} />,
      open: () => act(async () => void document.querySelector('[role="combobox"]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }))),
      shown: '[role="listbox"]',
    },
    menu: {
      node: () => (
        <ContextMenu.Root onOpenChange={changed}>
          <ContextMenu.Trigger data-testid="scene">scene</ContextMenu.Trigger>
          <ContextMenu.Portal>
            <ContextMenu.Content>
              <ContextMenu.Item>Remove</ContextMenu.Item>
            </ContextMenu.Content>
          </ContextMenu.Portal>
        </ContextMenu.Root>
      ),
      open: () => act(async () => void document.querySelector('[data-testid="scene"]')!.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))),
      shown: '[role="menu"]',
    },
  };

  for (const [name, { node, open, shown }] of Object.entries(cases)) {
    it(`a ${name} stays open when the notice takes the focus, and when it is pressed or cancelled`, async () => {
      await render(node());
      await open?.();
      await wait(30);
      expect(document.querySelector(shown)).not.toBeNull();
      changes.length = 0;
      const cancel = vi.fn();
      await show(cancel);
      expect(overlay().contains(document.activeElement)).toBe(true);
      await press(overlay());
      await press(overlay().querySelector('button')!);
      expect(cancel).toHaveBeenCalledOnce();
      expect(changes).toEqual([]);
      expect(document.querySelector(shown)).not.toBeNull();
    });
  }

  it('a press outside of a dialog still closes it when there is no notice', async () => {
    await render(cases.dialog!.node());
    await wait(30);
    await press(document.body);
    expect(changes).toEqual([false]);
  });
});

describe('the focus after the notice', () => {
  let ask: (what: 'dialog' | 'popover') => void = () => undefined;
  function Window(): React.JSX.Element {
    const [open, setOpen] = React.useState<string | null>(null);
    ask = setOpen;
    return (
      <>
        <button id="behind">behind</button>
        <Dialog open={open === 'dialog'} onOpenChange={() => setOpen(null)}>
          <DialogContent title="t" description="d">
            <button id="first">first</button>
          </DialogContent>
        </Dialog>
        <Popover open={open === 'popover'} onOpenChange={() => setOpen(null)}>
          <PopoverTrigger>trigger</PopoverTrigger>
          <PopoverContent>
            <button id="first">first</button>
          </PopoverContent>
        </Popover>
      </>
    );
  }
  const focused = (): string => document.activeElement?.id ?? '';
  /** As the answer of the server does, without `act`: it draws and looks for the focus in one go, and the app does not. */
  const opens = async (what: 'dialog' | 'popover'): Promise<void> => {
    vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', false);
    ask(what);
    await new Promise((r) => setTimeout(r, 50));
    vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
    expect(document.querySelector('[role="dialog"]')).not.toBeNull();
  };
  const start = async (): Promise<void> => {
    await render(<Window />);
    document.getElementById('behind')!.focus();
    await show();
  };

  it('goes back where it was', async () => {
    await start();
    notice!.end();
    await wait(WORKING_MIN_MS + 50);
    expect(overlay()).toBeNull();
    expect(focused()).toBe('behind');
  });

  for (const what of ['dialog', 'popover'] as const) {
    it(`is of the ${what} that opens as the operation ends, although the notice is still there, and it stays open`, async () => {
      await start();
      notice!.end();
      await opens(what);
      expect(overlay()).not.toBeNull();
      await wait(WORKING_MIN_MS + 50);
      expect(overlay()).toBeNull();
      expect(focused()).toBe('first');
    });

    it(`is of the ${what} that opened while the operation was still going on, and it stays open`, async () => {
      await start();
      await opens(what);
      notice!.end();
      await wait(WORKING_MIN_MS + 50);
      expect(focused()).toBe('first');
    });
  }

  it('is taken again by an operation that starts while the notice was going away', async () => {
    await start();
    notice!.end();
    await wait(10);
    expect(focused()).toBe('behind');
    notice = beginWorking({ title: 'More' }, 'work', 0);
    await wait(30);
    expect(overlay().contains(document.activeElement)).toBe(true);
    expect(document.getElementById('behind')!.closest<HTMLElement>('body > *')!.inert).toBe(true);
  });
});

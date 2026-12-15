import * as React from 'react';
import { useLayoutEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Spinner } from '@/components/ui/spinner';
import { useT } from '@/lib/i18n';
import { useShownWorking, useWorkingOver, type WorkingInfo } from '@/lib/working';

/** What opens over the window and takes the focus. */
const OPENED = '[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"]';
const FOCUSABLE = ['button', 'input', 'select', 'textarea'].map((tag) => `${tag}:not([disabled])`).join() + ', a[href], [tabindex="0"]';

/**
 * Keeps the keyboard and the pointer away from everything under the notice. Once the operation is `over` (the notice stays a moment more, to be read)
 * the window can take the focus again: it goes back where it was, and a dialog that opens then gets it as always.
 */
function useBlockedWindow(box: React.RefObject<HTMLDivElement | null>, over: boolean): void {
  // before the notice takes the focus, below
  useLayoutEffect(() => {
    const own = box.current;
    const onKey = (e: KeyboardEvent): void => {
      if (own && e.target instanceof Node && own.contains(e.target) && (e.key === 'Tab' || e.key === 'Enter' || e.key === ' ')) {
        return;
      }
      e.preventDefault();
      e.stopImmediatePropagation();
    };
    // The notice is outside of every dialog, menu and popover: a press on it, or its taking the focus, must not reach the document, where Radix
    // listens for what happens «outside» to close them. The click of the notice's own button is another event.
    const keep = (e: Event): void => {
      if (own && e.target instanceof Node && own.contains(e.target)) {
        e.stopPropagation();
      }
    };
    window.addEventListener('keydown', onKey, true);
    own?.addEventListener('pointerdown', keep);
    own?.addEventListener('focusin', keep);
    return () => {
      window.removeEventListener('keydown', onKey, true);
      own?.removeEventListener('pointerdown', keep);
      own?.removeEventListener('focusin', keep);
    };
  }, [box]);

  // A layout effect: the window is free before a dialog drawn at the same time looks for its focus. Not in its cleanup, because React gives the focus
  // back to what had it before the cleanups (the notice).
  const free = useRef<(() => void) | null>(null);
  useLayoutEffect(() => {
    if (over) {
      free.current?.();
      return;
    }
    const before = document.activeElement;
    const own = box.current;
    const under = new Set(document.body.children);
    const blocked: HTMLElement[] = [];
    const block = (): void => {
      for (const el of Array.from(document.body.children)) {
        if (el instanceof HTMLElement && el !== own && !el.inert) {
          el.inert = true;
          blocked.push(el);
        }
      }
    };
    block();
    // a menu or a dialog that opens meanwhile is blocked too
    const watch = new MutationObserver(block);
    watch.observe(document.body, { childList: true });
    own?.focus();
    free.current = () => {
      free.current = null;
      watch.disconnect();
      blocked.forEach((el) => {
        el.inert = false;
      });
      // what opened while the window was blocked could not take the focus; giving it to something behind would close a popover
      const opened = blocked
        .filter((el) => el.isConnected && !under.has(el))
        .map((el) => (el.matches(OPENED) ? el : el.querySelector<HTMLElement>(OPENED)))
        .findLast((el) => el !== null);
      const next = opened ? (opened.querySelector<HTMLElement>(FOCUSABLE) ?? opened) : before;
      if (next instanceof HTMLElement && next.isConnected) {
        next.focus({ preventScroll: true });
      }
    };
  }, [box, over]);
  useLayoutEffect(() => () => free.current?.(), []);
}

function Notice({ info }: { info: WorkingInfo }): React.JSX.Element {
  const { t, f } = useT();
  const box = useRef<HTMLDivElement>(null);
  useBlockedWindow(box, useWorkingOver());
  // the operation told to stop: pressing «Cancelar» must answer at once, although stopping takes a moment
  const [stopped, setStopped] = useState<WorkingInfo['onCancel']>(null);
  const stopping = Boolean(info.onCancel) && stopped === info.onCancel;
  const share = info.total && info.total > 0 ? Math.min(1, Math.max(0, (info.done ?? 0) / info.total)) : null;
  return createPortal(
    <div ref={box} tabIndex={-1} role="alertdialog" aria-modal="true" aria-busy="true" aria-label={info.title} data-testid="working-overlay" className="pointer-events-auto fixed inset-0 z-[200] grid cursor-progress place-items-center bg-black/45 p-6 outline-none">
      <div className="w-full max-w-[380px] space-y-3 rounded-2xl border border-border bg-surface p-5 text-foreground shadow-xl">
        <p role="status" className="flex items-center gap-3 font-medium">
          <Spinner className="size-5 text-accent-text" />
          <span className="min-w-0 flex-1">{info.title}</span>
          {share !== null ? <span className="text-sm tabular text-muted-foreground">{f.percent(share)}</span> : null}
        </p>
        {share !== null ? <Progress value={share} label={info.title} /> : null}
        {info.detail ? <p className="truncate text-xs text-muted-foreground">{info.detail}</p> : null}
        {info.onCancel ? (
          <div className="flex justify-end">
            <Button
              variant="secondary"
              disabled={stopping}
              onClick={() => {
                setStopped(() => info.onCancel);
                info.onCancel?.();
              }}
            >
              {stopping ? t('misc.working.cancelling') : t('common.cancel')}
            </Button>
          </div>
        ) : null}
      </div>
    </div>,
    document.body,
  );
}

/** «Aplicando el cambio…»: one notice for every slow operation of the app (see `lib/working.ts`). Mounted once, in `App`. */
export function WorkingOverlay(): React.JSX.Element | null {
  const info = useShownWorking();
  return info ? <Notice info={info} /> : null;
}

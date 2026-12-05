import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { describeAction, keyOf, pageById, percentRect, press, startSim, type MenuPage, type MenuTheme, type SimAction, type SimKey, type SimState } from '@/lib/disc';
import { useT } from '@/lib/i18n';
import { fileUrl } from '@/lib/rpc';
import { cn } from '@/lib/utils';

/** The menu picture with a remote control on top: arrow keys move the highlight, Intro chooses, Esc goes back to the main menu. Buttons can also be clicked. */
export function MenuSimulator({ pages, theme, filmNames, onFocus, className }: { pages: MenuPage[]; theme: MenuTheme; filmNames: string[]; onFocus?: (page: MenuPage, buttonId: string) => void; className?: string }): React.JSX.Element {
  const { t } = useT();
  const [sim, setSim] = useState<SimState>(() => startSim(pages));
  const [message, setMessage] = useState('');
  const box = useRef<HTMLDivElement>(null);

  // A new set of pages (another template, an edited text) keeps the page the person is on when it still exists.
  useEffect(() => {
    setSim((s) => {
      const page = pageById(pages, s.page);
      return page && page.buttons.some((b) => b.id === s.focus) ? s : startSim(pages);
    });
  }, [pages]);

  const page = pageById(pages, sim.page) ?? pages[0];
  useEffect(() => {
    if (page && sim.focus) {
      onFocus?.(page, sim.focus);
    }
  }, [page, sim.focus, onFocus]);

  const act = useCallback(
    (key: SimKey, from?: SimState) => {
      const result = press(pages, from ?? sim, key);
      setSim(result.state);
      const action: SimAction = result.action;
      setMessage(action.kind === 'page' || action.kind === 'none' ? '' : describeAction(action, filmNames));
    },
    [pages, sim, filmNames],
  );

  if (!page) {
    return <div className={cn('grid aspect-video place-items-center rounded-xl bg-raised text-sm text-muted-foreground', className)}>{t('export.menu.sim.noMenu')}</div>;
  }
  const highlight = theme.colors.highlight;
  return (
    <div className={cn('space-y-3', className)}>
      <div
        ref={box}
        role="application"
        aria-label={t('export.menu.sim.remoteLabel')}
        tabIndex={0}
        onKeyDown={(e) => {
          const key = keyOf(e);
          if (key) {
            e.preventDefault();
            act(key);
          }
        }}
        className="relative aspect-video w-full overflow-hidden rounded-xl bg-black shadow-[0_12px_40px_-12px_rgb(0_0_0/0.6)] outline-none ring-offset-2 ring-offset-surface focus-visible:ring-2 focus-visible:ring-accent"
      >
        <img src={fileUrl(page.png)} alt={t('export.menu.sim.pageAlt', { name: page.name })} className="absolute inset-0 size-full select-none" draggable={false} />
        {page.buttons.map((b) => {
          const on = b.id === sim.focus;
          const rect = percentRect(b);
          return (
            <button
              key={b.id}
              type="button"
              tabIndex={-1}
              aria-label={b.label}
              aria-current={on}
              onClick={() => {
                box.current?.focus();
                const focused = { page: page.id, focus: b.id };
                setSim(focused);
                act('ok', focused);
              }}
              style={rect}
              className="absolute cursor-pointer"
            >
              {/* The drawn button is a thin line: its click area is at least 32 x 32 px so it can be hit (UX-50). */}
              <span aria-hidden className="absolute left-1/2 top-1/2 h-8 w-full min-w-8 -translate-x-1/2 -translate-y-1/2" />
              <span
                aria-hidden
                className={cn('absolute transition-opacity duration-150', on ? 'opacity-100' : 'opacity-0')}
                style={
                  page.shape === 'triangle'
                    ? { inset: 0, background: highlight, clipPath: 'polygon(0 0, 100% 50%, 0 100%)', filter: `drop-shadow(0 0 6px ${highlight})` }
                    : { left: 0, right: 0, top: '50%', height: 'max(3px, 100%)', transform: 'translateY(-50%)', background: highlight, borderRadius: 2, boxShadow: `0 0 10px ${highlight}` }
                }
              />
              <span aria-hidden className="absolute -inset-1 rounded-md opacity-0 ring-1 ring-white/40 transition-opacity hover:opacity-100" />
            </button>
          );
        })}
      </div>
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 text-xs text-muted-foreground">
        <div className="flex flex-wrap items-center gap-1.5" aria-label={t('export.menu.sim.pages')}>
          {pages.map((p) => (
            <button
              key={p.id}
              type="button"
              onClick={() => {
                setSim({ page: p.id, focus: p.defaultButton ?? p.buttons[0]?.id ?? '' });
                setMessage('');
              }}
              className={cn('h-8 rounded-md px-2.5 transition-colors', p.id === page.id ? 'bg-raised text-foreground' : 'hover:text-foreground')}
            >
              {p.name}
            </button>
          ))}
        </div>
        <div className="flex items-center gap-1.5">
          <Kbd>↑</Kbd>
          <Kbd>↓</Kbd>
          <Kbd>←</Kbd>
          <Kbd>→</Kbd>
          <span>{t('export.menu.sim.keyMove')}</span>
          <Kbd>{t('export.menu.sim.keyEnter')}</Kbd>
          <span>{t('export.menu.sim.keyChoose')}</span>
          <Kbd>{t('export.menu.sim.keyEsc')}</Kbd>
          <span>{t('export.menu.sim.keyMenu')}</span>
        </div>
      </div>
      <p className="min-h-5 text-sm text-accent-text" aria-live="polite">
        {message}
      </p>
    </div>
  );
}

function Kbd({ children }: { children: React.ReactNode }): React.JSX.Element {
  return <kbd className="grid h-6 min-w-6 place-items-center rounded-md border border-border bg-raised px-1.5 font-sans text-[11px] text-foreground">{children}</kbd>;
}

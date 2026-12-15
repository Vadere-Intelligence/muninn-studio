import { ChevronDown, Lock, LockOpen, X } from 'lucide-react';
import { Collapsible, Tabs } from 'radix-ui';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Slider } from '@/components/ui/slider';
import { Tip } from '@/components/ui/tooltip';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';
import { useWorkingKind } from '@/lib/working';

/** The one look of a chosen option in a group of options (format, font, shape): 2 px accent border and a soft background. */
export function choiceClass(on: boolean): string {
  return cn('border-2 transition-colors duration-150 motion-reduce:transition-none', on ? 'border-accent bg-accent/10 text-foreground' : 'border-transparent bg-raised/60 text-muted-foreground hover:bg-raised hover:text-foreground');
}

export function Section({ title, hint, children, className }: { title: string; hint?: string; children: React.ReactNode; className?: string }): React.JSX.Element {
  return (
    <section className={cn('space-y-2.5', className)}>
      <div>
        <h3 className="text-sm font-medium">{title}</h3>
        {hint ? <p className="text-xs text-muted-foreground">{hint}</p> : null}
      </div>
      {children}
    </section>
  );
}

/**
 * Seconds control: slider plus a lock. Moving the slider locks the value ("this one stays as I set it");
 * unlocking hands it back to Muninn ("Auto").
 */
export function SecondsLock({
  label,
  value,
  locked,
  min,
  max,
  step = 0.1,
  autoLabel,
  autoValue,
  onCommit,
  onUnlock,
}: {
  label: string;
  value: number;
  locked: boolean;
  min: number;
  max: number;
  step?: number;
  autoLabel?: string;
  /** Show the automatic value next to the word, e.g. «6,0 s · automático» (single scene) instead of just «Auto». */
  autoValue?: boolean;
  onCommit: (seconds: number) => void;
  onUnlock: () => void;
}): React.JSX.Element {
  const { t, f } = useT();
  const [draft, setDraft] = React.useState<number | null>(null);
  // Let go of, the thumb stays where it was left until the film has the new length: the old value came back for a moment and the thumb jumped twice.
  const [sent, setSent] = React.useState(false);
  // with the keys the slider says «committed» before it says «changed»
  const sentValue = React.useRef<number | null>(null);
  const applying = useWorkingKind('edit');
  React.useEffect(() => {
    if (sent && !applying) {
      sentValue.current = null;
      setSent(false);
      setDraft(null);
    }
  }, [sent, applying]);
  const shown = draft ?? value;
  const secs = t('common.seconds_short', { value: f.number(shown, 1) });
  const valueText = locked || draft !== null ? secs : autoValue ? t('inspector.parts.autoValue', { value: secs }) : (autoLabel ?? t('inspector.parts.auto'));
  const valueClass = cn('text-sm tabular', locked || draft !== null ? 'text-foreground' : 'text-muted-foreground');
  return (
    <div className="space-y-1">
      <div className="flex items-center gap-3">
        <Slider
          aria-label={label}
          min={min}
          max={max}
          step={step}
          value={[Math.min(max, Math.max(min, shown))]}
          onValueChange={([v]) => {
            if (v !== undefined && v === sentValue.current) {
              return;
            }
            sentValue.current = null;
            setSent(false);
            setDraft(v ?? null);
          }}
          onValueCommit={([v]) => {
            if (v !== undefined) {
              sentValue.current = v;
              setDraft(v);
              onCommit(v);
              setSent(true);
            }
          }}
          className={cn(!locked && draft === null ? 'opacity-70' : '')}
        />
        {autoValue ? null : <span className={cn(valueClass, 'w-14 shrink-0 text-right')}>{valueText}</span>}
        <Tip label={locked ? t('inspector.parts.lockedTip') : t('inspector.parts.autoTip')}>
          <Button
            variant={locked ? 'primary' : 'secondary'}
            size="icon"
            className="size-10"
            aria-label={locked ? t('inspector.parts.release', { label: label.toLowerCase() }) : t('inspector.parts.fix', { label: label.toLowerCase() })}
            aria-pressed={locked}
            onClick={() => (locked ? onUnlock() : onCommit(value))}
          >
            {locked ? <Lock /> : <LockOpen />}
          </Button>
        </Tip>
      </div>
      {autoValue ? <p className={valueClass}>{valueText}</p> : null}
    </div>
  );
}

function ShellHeader({ title, subtitle, onClose, action }: { title: string; subtitle?: string; onClose: () => void; action?: React.ReactNode }): React.JSX.Element {
  const { t } = useT();
  return (
    <header className="flex h-14 shrink-0 items-center justify-between gap-2 px-5">
      <div className="min-w-0 flex-1">
        <h2 className="truncate font-display text-lg font-semibold tracking-tight">{title}</h2>
        {subtitle ? <p className="-mt-0.5 truncate text-xs text-muted-foreground">{subtitle}</p> : null}
      </div>
      {action}
      <Button variant="ghost" size="icon" className="size-9" onClick={onClose} aria-label={t('inspector.parts.closePanel')}>
        <X />
      </Button>
    </header>
  );
}

function ShellBody({ scrollKey, children }: { scrollKey: string; children: React.ReactNode }): React.JSX.Element {
  const ref = React.useRef<HTMLDivElement>(null);
  // A panel opened for another thing always starts at the top.
  React.useLayoutEffect(() => {
    ref.current?.scrollTo({ top: 0 });
  }, [scrollKey]);
  return (
    <div ref={ref} className="min-h-0 flex-1 space-y-6 overflow-y-auto px-5 pb-6 pt-1" data-inspector-scroll>
      {children}
    </div>
  );
}

/** Header and (optional) action bar stay put; the content scrolls inside. */
export function Shell({ title, subtitle, onClose, children, footer, scrollKey }: { title: string; subtitle?: string; onClose: () => void; children: React.ReactNode; footer?: React.ReactNode; scrollKey?: string }): React.JSX.Element {
  return (
    <aside className="flex h-full w-[348px] shrink-0 flex-col border-l border-border bg-surface/80 backdrop-blur-sm" aria-label={title}>
      <ShellHeader title={title} subtitle={subtitle} onClose={onClose} />
      <ShellBody scrollKey={`${title}|${subtitle ?? ''}|${scrollKey ?? ''}`}>{children}</ShellBody>
      {footer ? <div className="flex shrink-0 items-center gap-2 border-t border-border bg-surface px-5 py-3">{footer}</div> : null}
    </aside>
  );
}

export interface InspectorTab {
  id: string;
  label: string;
  content: React.ReactNode;
}

const tabMemory = new Map<string, string>();

/** The tab chosen last for this kind of panel; kept while moving between scenes. */
export function useRememberedTab(key: string, fallback: string): [string, (v: string) => void] {
  const [tab, setTab] = React.useState(() => tabMemory.get(key) ?? fallback);
  return [
    tab,
    (v) => {
      tabMemory.set(key, v);
      setTab(v);
    },
  ];
}

/** A panel with tabs under the header (Radix Tabs: role tab / tabpanel, arrow keys) and an action bar fixed at the bottom. */
export function TabbedShell({ title, subtitle, onClose, tabs, tab, onTab, footer, action, wide = false }: { title: string; subtitle?: string; onClose: () => void; tabs: InspectorTab[]; tab: string; onTab: (id: string) => void; footer?: React.ReactNode; /** A button next to «Cerrar» (the big photo editor). */ action?: React.ReactNode; /** The wider panel of the big photo editor. */ wide?: boolean }): React.JSX.Element {
  const { t } = useT();
  const value = tabs.some((tb) => tb.id === tab) ? tab : (tabs[0]?.id ?? '');
  return (
    <aside className={cn('flex h-full shrink-0 flex-col border-l border-border bg-surface/80 backdrop-blur-sm', wide ? 'w-[400px]' : 'w-[348px]')} aria-label={title}>
      <ShellHeader title={title} subtitle={subtitle} onClose={onClose} action={action} />
      <Tabs.Root value={value} onValueChange={onTab} className="flex min-h-0 flex-1 flex-col">
        <Tabs.List aria-label={t('inspector.parts.sectionsOf', { title: title.toLowerCase() })} className="mx-5 mb-3 flex h-10 shrink-0 items-center gap-1 rounded-lg bg-raised p-1">
          {tabs.map((tb) => (
            <Tabs.Trigger
              key={tb.id}
              value={tb.id}
              className="h-8 flex-1 rounded-md px-2 text-sm font-medium text-muted-foreground transition-colors hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent data-[state=active]:bg-surface data-[state=active]:text-foreground data-[state=active]:shadow-sm"
            >
              {tb.label}
            </Tabs.Trigger>
          ))}
        </Tabs.List>
        {tabs.map((tb) => (
          <Tabs.Content key={tb.id} value={tb.id} className="min-h-0 flex-1 space-y-6 overflow-y-auto px-5 pb-6 pt-1 focus-visible:outline-none" data-inspector-scroll>
            {tb.content}
          </Tabs.Content>
        ))}
      </Tabs.Root>
      {footer ? <div className="flex shrink-0 items-center gap-2 border-t border-border bg-surface px-5 py-3">{footer}</div> : null}
    </aside>
  );
}

/** A collapsed block with a one-line summary of its current value (film settings). */
export function SummaryFold({ title, summary, children, testId }: { title: string; summary: string; children: React.ReactNode; testId?: string }): React.JSX.Element {
  return (
    <Collapsible.Root className="border-b border-border pb-1" data-testid={testId}>
      <Collapsible.Trigger className="group flex min-h-12 w-full items-center justify-between gap-3 py-1.5 text-left hover:text-accent-text focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
        <span className="min-w-0">
          <span className="block text-sm font-medium">{title}</span>
          <span className="block truncate text-xs text-muted-foreground">{summary}</span>
        </span>
        <ChevronDown className="size-4 shrink-0 text-muted-foreground transition-transform duration-200 group-data-[state=open]:rotate-180 motion-reduce:transition-none" />
      </Collapsible.Trigger>
      <Collapsible.Content className="space-y-4 pb-4 pt-2">{children}</Collapsible.Content>
    </Collapsible.Root>
  );
}


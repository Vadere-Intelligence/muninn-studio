import { Check } from 'lucide-react';
import * as React from 'react';
import { clock } from '@/lib/format';
import { cn } from '@/lib/utils';

/** What the export dialog shows above its content: the dialog title and, inside a disc flow, which step of it this is. */
export interface DialogHeader {
  title: string;
  description?: string;
  /** 1-based position in the disc steps (Disco, Menú, Crear, Grabar); undefined outside a disc flow or on its first step. */
  step?: number;
  /** The flow has no menu step (AVCHD): the steps are numbered without it. */
  noMenu?: boolean;
  /** A final screen: the format tabs are gone, there is nothing left to choose. */
  hideTabs?: boolean;
  /** The step needs the room: the dialog is wider. */
  wide?: boolean;
}

/** Scrolling content with a footer that never moves: the dialog keeps one size on every tab (UX-52). */
export function PanelShell({ children, footer, className }: { children: React.ReactNode; footer?: React.ReactNode; className?: string }): React.JSX.Element {
  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <div className={cn('-ml-1 -mr-3 min-h-0 flex-1 overflow-y-auto pl-1 pr-3', className)}>{children}</div>
      {footer ? <div className="mt-4 flex shrink-0 items-center justify-end gap-2 border-t border-border pt-4">{footer}</div> : null}
    </div>
  );
}

const STEPS = ['Disco', 'Menú', 'Crear', 'Grabar'];

/** «1 Disco · 2 Menú · 3 Crear · 4 Grabar», the current one marked (UX-32). `step` counts the four steps even when the menu one is skipped. */
export function StepIndicator({ step, noMenu }: { step: number; noMenu?: boolean }): React.JSX.Element {
  const labels = noMenu ? STEPS.filter((s) => s !== 'Menú') : STEPS;
  const at = noMenu && step > 1 ? step - 1 : step;
  return (
    <ol aria-label="Pasos para hacer el disco" className="mb-5 flex h-10 items-center gap-1 text-sm">
      {labels.map((label, i) => {
        const n = i + 1;
        const done = n < at;
        const current = n === at;
        return (
          <li key={label} aria-current={current ? 'step' : undefined} className={cn('flex items-center gap-2', current ? 'font-medium text-foreground' : 'text-muted-foreground')}>
            {i > 0 ? <span aria-hidden className="mx-1 h-px w-5 bg-border" /> : null}
            <span aria-hidden className={cn('grid size-6 place-items-center rounded-full text-xs tabular', current ? 'bg-accent text-accent-foreground' : done ? 'bg-raised text-accent-text' : 'bg-raised')}>
              {done ? <Check className="size-3.5" /> : n}
            </span>
            {label}
          </li>
        );
      })}
    </ol>
  );
}

/** «Quedan unos 3 minutos.» from the time spent and the fraction done; null while it is too early to tell. */
export function remainingText(elapsedSeconds: number, fraction: number): string | null {
  if (fraction < 0.03 || elapsedSeconds < 4) {
    return null;
  }
  return remainingFromSeconds((elapsedSeconds * (1 - fraction)) / fraction);
}

export function remainingFromSeconds(left: number): string {
  if (left < 45) {
    return 'Queda menos de un minuto.';
  }
  const minutes = Math.round(left / 60);
  if (minutes < 60) {
    return `Quedan unos ${Math.max(1, minutes)} ${minutes === 1 ? 'minuto' : 'minutos'}.`;
  }
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return `Quedan unas ${hours} h${rest > 0 ? ` ${rest} min` : ''}.`;
}

/** Elapsed time as shown next to a bar. */
export function elapsedText(seconds: number): string {
  return `Lleva ${clock(seconds)}.`;
}

/** The parent folder of a file as a person says it: «Vídeos». */
export function folderOf(path: string): string {
  const parts = path.split(/[\\/]/).filter(Boolean);
  return parts.length >= 2 ? (parts[parts.length - 2] ?? '') : '';
}

export function sizeLabel(bytes: number): string {
  if (bytes >= 1e9) {
    return `${(bytes / 1e9).toFixed(1).replace('.', ',')} GB`;
  }
  return `${Math.max(1, Math.round(bytes / 1e6))} MB`;
}

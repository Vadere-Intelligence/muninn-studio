import { Check } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Progress } from '@/components/ui/progress';
import { Skeleton } from '@/components/ui/skeleton';
import { visibleSeconds } from '@/lib/edit';
import { clock } from '@/lib/format';
import { f, t, useT } from '@/lib/i18n';
import { thumbnail } from '@/lib/media';
import { fileUrl } from '@/lib/rpc';
import type { Film, Project } from '@/lib/types';
import { cn } from '@/lib/utils';
import { beginWorking, type WorkingHandle } from '@/lib/working';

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

const STEPS = ['disc', 'menu', 'create', 'burn'] as const;

/** «1 Disco · 2 Menú · 3 Crear · 4 Grabar», the current one marked (UX-32). `step` counts the four steps even when the menu one is skipped. */
export function StepIndicator({ step, noMenu }: { step: number; noMenu?: boolean }): React.JSX.Element {
  const { t } = useT();
  const labels = noMenu ? STEPS.filter((s) => s !== 'menu') : STEPS;
  const at = noMenu && step > 1 ? step - 1 : step;
  return (
    <ol aria-label={t('export.shell.stepsLabel')} className="mb-5 flex h-10 items-center gap-1 text-sm">
      {labels.map((label, i) => {
        const n = i + 1;
        const done = n < at;
        const current = n === at;
        return (
          <li key={label} aria-current={current ? 'step' : undefined} aria-label={done ? t('export.shell.stepDone', { step: t(`export.shell.step.${label}`) }) : undefined} className={cn('flex items-center gap-2', current ? 'font-medium text-foreground' : 'text-muted-foreground')}>
            {i > 0 ? <span aria-hidden className="mx-1 h-px w-5 bg-border" /> : null}
            <span aria-hidden className={cn('grid size-6 place-items-center rounded-full text-xs tabular', current ? 'bg-accent text-accent-foreground' : done ? 'bg-raised text-accent-text' : 'bg-raised')}>
              {done ? <Check className="size-3.5" /> : n}
            </span>
            {t(`export.shell.step.${label}`)}
          </li>
        );
      })}
    </ol>
  );
}

/** «14 segundos», «12 minutos», «1 h 12 min»: a length of time as a person says it. */
export function durationWords(seconds: number): string {
  const s = Math.max(1, Math.round(seconds));
  if (s < 60) {
    return t('export.shell.duration.seconds', { count: s });
  }
  const minutes = Math.round(s / 60);
  if (minutes < 60) {
    return t('export.shell.duration.minutes', { count: minutes });
  }
  return t('export.shell.duration.hoursMinutes', { hours: Math.floor(minutes / 60), minutes: minutes % 60 });
}

/** What a film render reports (`render.start` progress). */
export interface RenderStatus {
  stage: string;
  done: number;
  total: number;
  fps: number;
}

/** How far a film render is, 0..1: getting the photos and videos ready is the first tenth, drawing the film the rest. */
export function renderFraction(p: RenderStatus): number {
  if (p.stage === 'done') {
    return 1;
  }
  if (p.stage === 'rendering' && p.total > 0) {
    return 0.1 + 0.88 * Math.min(1, p.done / p.total);
  }
  if (p.stage === 'preparing' && p.total > 0) {
    return 0.1 * Math.min(1, p.done / p.total);
  }
  return 0;
}

/**
 * The two lines a person reads while a film is made: «Preparando 8 fotos y vídeos…» then «Creando la película…» with «Va por el minuto 0:09
 * de 0:17» (never frame numbers, which look like thousands of photos). `working` replaces «Creando la película…» (WhatsApp, the TV…).
 */
export function renderLines(p: RenderStatus, filmSeconds: number, working?: string): { title: string; detail: string | null; seconds: number | null } {
  if (p.stage === 'rendering' && p.total > 0) {
    const length = filmSeconds > 0 ? filmSeconds : null;
    const at = length !== null ? (Math.min(1, p.done / p.total) * length) : null;
    return { title: working ?? t('export.mp4.creating'), detail: at !== null && length !== null ? t('export.progress.minuteOf', { at: clock(at), total: clock(length) }) : null, seconds: p.fps > 0 ? (p.total - p.done) / p.fps : null };
  }
  if (p.stage === 'preparing' && p.total > 0) {
    return { title: t('export.progress.preparingCount', { count: p.total }), detail: null, seconds: null };
  }
  return { title: working ?? t('export.mp4.preparing'), detail: null, seconds: null };
}

/** Seconds into the film a render has drawn (null while it is still preparing the photos and videos). */
export function renderAt(p: RenderStatus, filmSeconds: number): number | null {
  return p.stage === 'rendering' && p.total > 0 && filmSeconds > 0 ? Math.min(1, p.done / p.total) * filmSeconds : null;
}

/** A job that does not answer «Cancelar» in this long gives the window back (its screen is still there to try again). */
const STOP_WAIT_MS = 30_000;

/** What is being stopped, for the question before stopping it. */
export type CancelWhat = 'film' | 'disc' | 'burn' | 'file';

/**
 * The screen of a job that is running: what it is doing with its percentage, a bar (moving on its own when there is no figure), where it is
 * and the time left. «Cancelar» asks first once the job has been going for a minute (a burn always asks: a half-burned disc is lost).
 */
export function RunningPanel({ title, fraction, detail, started, secondsLeft, note, onCancel, what, picture, children }: { title: string; /** 0..1, or null when there is no figure: the bar moves on its own. */ fraction: number | null; detail?: string | null; started: number; /** Seconds left when the job knows them; otherwise they are worked out from the fraction. */ secondsLeft?: number | null; note?: string; onCancel: () => void; what: CancelWhat; /** Shown above the bar (the scene being drawn): the screen is centred around it instead of leaving the dialog empty. */ picture?: React.ReactNode; children?: React.ReactNode }): React.JSX.Element {
  const { t } = useT();
  const [, tick] = useState(0);
  useEffect(() => {
    const timer = window.setInterval(() => tick((n) => n + 1), 1000);
    return () => window.clearInterval(timer);
  }, []);
  const [asking, setAsking] = useState(false);
  const askingRef = useRef(false);
  askingRef.current = asking;
  // Escape cannot close the dialog while it works: it asks whether to stop, instead of doing nothing.
  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      if (e.key === 'Escape' && !askingRef.current) {
        window.setTimeout(() => setAsking(true), 0);
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, []);
  // «Cancelar» is answered when the encoder has let go of its files, which can take seconds: the notice says so until this screen goes away
  const stopping = useRef<{ notice: WorkingHandle; timer: number } | null>(null);
  const stop = (): void => {
    if (!stopping.current) {
      const notice = beginWorking({ title: t('misc.working.cancelling') });
      stopping.current = { notice, timer: window.setTimeout(endStop, STOP_WAIT_MS) };
    }
    onCancel();
  };
  const endStop = (): void => {
    if (stopping.current) {
      window.clearTimeout(stopping.current.timer);
      stopping.current.notice.end();
      stopping.current = null;
    }
  };
  useEffect(() => endStop, []);
  const elapsed = (Date.now() - started) / 1000;
  const left = secondsLeft != null && secondsLeft >= 0 && fraction !== null && fraction > 0 ? remainingFromSeconds(secondsLeft) : fraction !== null ? remainingText(elapsed, fraction) : null;
  const cancel = (): void => {
    if (what === 'burn' || elapsed >= 60) {
      setAsking(true);
    } else {
      stop();
    }
  };
  return (
    <PanelShell
      footer={
        <Button variant="ghost" onClick={cancel}>
          {t('common.cancel')}
        </Button>
      }
    >
      <div className={cn('space-y-5', picture ? 'flex min-h-full flex-col justify-center' : undefined)}>
        {picture}
        {children}
        <div>
          <p className="flex items-baseline justify-between gap-3 font-medium" aria-live="polite">
            <span>{title}</span>
            {fraction !== null ? (
              <span className="shrink-0 tabular" data-testid="progress-percent">
                {f.percent(fraction)}
              </span>
            ) : null}
          </p>
          {detail ? <p className="text-sm text-muted-foreground tabular">{detail}</p> : null}
        </div>
        {fraction !== null ? (
          <Progress value={fraction} label={title} />
        ) : (
          <div role="progressbar" aria-label={title} className="relative h-2 w-full overflow-hidden rounded-full bg-raised">
            <div className="breathe h-full w-full rounded-full bg-accent/70" />
          </div>
        )}
        <p className="text-xs text-muted-foreground tabular" data-testid="progress-time">
          {[fraction === null ? t('export.progress.noFigure') : (left ?? t('export.mp4.calculatingTime')), note].filter(Boolean).join(' ')}
        </p>
      </div>
      <Dialog open={asking} onOpenChange={setAsking}>
        <DialogContent role="alertdialog" title={t(`export.progress.cancelAsk.${what}`)} description={what === 'burn' ? t('export.progress.cancelAsk.burnBody', { time: durationWords(elapsed) }) : t('export.progress.cancelAsk.body', { time: durationWords(elapsed) })} closable className="w-[min(460px,calc(100vw-48px))]">
          <div className="flex items-center justify-end gap-2">
            <Button
              variant="ghost"
              onClick={() => {
                setAsking(false);
                stop();
              }}
            >
              {t('export.progress.cancelAsk.stop')}
            </Button>
            <Button variant="primary" autoFocus onClick={() => setAsking(false)}>
              {t('export.progress.cancelAsk.keepGoing')}
            </Button>
          </div>
        </DialogContent>
      </Dialog>
    </PanelShell>
  );
}

/** Which scene of the film is on screen at `at` seconds (the opening slide counts as the first scene); the middle one without a time. */
export function sceneAt(film: Film, at: number | null): number {
  const clips = film.tracks.visual;
  if (at === null) {
    return Math.floor(clips.length / 2);
  }
  let end = 0;
  for (let i = 0; i < clips.length; i++) {
    end += visibleSeconds(film, i);
    if (at < end) {
      return i;
    }
  }
  return clips.length - 1;
}

/** The section on screen at `at` seconds of the whole film, and the seconds into it. */
export function sectionAt(project: Project, at: number | null): [Film | undefined, number | null] {
  const films = project.films.filter((film) => film.tracks.visual.length > 0);
  if (films.length < 2 || at === null) {
    return [films[0] ?? project.films[0], at];
  }
  let start = 0;
  for (const film of films) {
    const seconds = film.tracks.visual.reduce((sum, _, i) => sum + visibleSeconds(film, i), 0);
    if (at < start + seconds) {
      return [film, at - start];
    }
    start += seconds;
  }
  return [films.at(-1), Number.POSITIVE_INFINITY];
}

/**
 * The scene a film render is drawing now (the middle one while the photos are prepared), so the wait shows the film instead of an empty
 * box. A map or a collage keeps the picture before it.
 */
export function RenderPeek({ project, at }: { project: Project; /** Seconds into the film, or null before the drawing starts. */ at: number | null }): React.JSX.Element {
  const { t } = useT();
  const [film, inFilm] = sectionAt(project, at);
  const clip = film ? film.tracks.visual[sceneAt(film, inFilm)] : undefined;
  const source = clip && (clip.kind === 'photo' || clip.kind === 'video') ? clip.source : null;
  const offset = clip?.kind === 'video' ? (clip.in ?? 0) : 0;
  const [url, setUrl] = useState<string | null>(null);
  useEffect(() => {
    if (!source) {
      return;
    }
    let alive = true;
    void thumbnail(source, 480, offset)
      .then((p) => {
        if (alive) {
          setUrl(fileUrl(p));
        }
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [source, offset]);
  const { width, height } = project.output;
  return (
    <div className="mx-auto h-[min(280px,36vh)] max-w-full shrink-0 overflow-hidden rounded-xl bg-raised shadow-[0_12px_40px_-16px_rgb(0_0_0/0.55)]" style={{ aspectRatio: `${width} / ${height}` }} data-testid="render-peek">
      {url ? <img key={url} src={url} alt={t('export.progress.peekAlt')} className="size-full object-cover duration-300 animate-in fade-in-0 motion-reduce:animate-none" /> : source ? <Skeleton className="size-full rounded-none" /> : null}
    </div>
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
    return t('export.shell.remaining.lessThanMinute');
  }
  const minutes = Math.round(left / 60);
  if (minutes < 60) {
    return t('export.shell.remaining.minutes', { count: Math.max(1, minutes) });
  }
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return rest > 0 ? t('export.shell.remaining.hoursMinutes', { hours, minutes: rest }) : t('export.shell.remaining.hours', { hours });
}

/** Elapsed time as shown next to a bar. */
export function elapsedText(seconds: number): string {
  return t('export.shell.elapsed', { time: clock(seconds) });
}

/** The parent folder of a file as a person says it: «Vídeos». */
export function folderOf(path: string): string {
  const parts = path.split(/[\\/]/).filter(Boolean);
  return parts.length >= 2 ? (parts[parts.length - 2] ?? '') : '';
}

/** A size estimate rounded as a person says it («320 MB», never «319,1 MB» for a figure that is a guess); the sentence adds «unos». */
export function roughSize(bytes: number): string {
  if (bytes >= 1e9) {
    return t('export.gigabytes', { value: f.number(bytes / 1e9, 1) });
  }
  const mb = Math.max(1, bytes / 1e6);
  const rounded = mb >= 100 ? Math.round(mb / 10) * 10 : Math.round(mb);
  return t('export.shell.megabytes', { value: f.number(rounded, 0) });
}

export function sizeLabel(bytes: number): string {
  if (bytes >= 1e9) {
    return t('export.gigabytes', { value: f.number(bytes / 1e9, 1) });
  }
  return t('export.shell.megabytes', { value: f.number(Math.max(1, Math.round(bytes / 1e6)), 0) });
}

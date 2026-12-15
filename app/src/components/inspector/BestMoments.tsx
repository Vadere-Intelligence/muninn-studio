import { RotateCcw, Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { Spinner } from '@/components/ui/spinner';
import { clock } from '@/lib/format';
import { canTrimToRanges, findHighlights, heatOf, highlightSettings, isApplied, MAX_TARGET_SECONDS, MIN_TARGET_SECONDS, trimToRanges, type HighlightReply } from '@/lib/highlights';
import { useT } from '@/lib/i18n';
import { errorMessage, isCancelled } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { Clip, Film } from '@/lib/types';
import { cn } from '@/lib/utils';
import { ModelOffer } from '@/components/ModelOffer';

const REASONS = ['faces', 'motion', 'sound', 'picture', 'look'] as const;

/**
 * «Mejores momentos» under the trim handles of a video: a heat strip with how interesting each second is, the range(s) the engine suggests drawn over it,
 * and «Aplicar» / «Deshacer». It only suggests: nothing changes until the person presses apply, and the apply is one edit that one undo takes back.
 */
export function BestMoments({ session, clip, film, sourceDuration }: { session: Session; clip: Clip; film: Film; sourceDuration: number }): React.JSX.Element {
  const { t, f } = useT();
  const defaults = highlightSettings(film);
  const [seconds, setSeconds] = useState(defaults.seconds);
  const [pieces, setPieces] = useState(defaults.pieces);
  const [reply, setReply] = useState<HighlightReply | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [undo, setUndo] = useState<(() => void) | null>(null);
  const run = useRef(0);
  const abort = useRef<AbortController | null>(null);

  const search = (secs: number, count: number): void => {
    const mine = ++run.current;
    // the search that is still running is of no use any more: it is cancelled on the server too
    abort.current?.abort();
    const controller = new AbortController();
    abort.current = controller;
    setBusy(true);
    setError(null);
    findHighlights(clip.source, secs, count, controller.signal)
      .then((r) => {
        if (run.current === mine) {
          setReply(r);
          setBusy(false);
        }
      })
      .catch((e: unknown) => {
        if (run.current === mine && !isCancelled(e)) {
          setError(errorMessage(e));
          setBusy(false);
        }
      });
  };

  // Another length or number of pieces asks again; the measures are cached, so this is instant after the first time.
  const first = useRef(true);
  useEffect(() => {
    if (first.current) {
      first.current = false;
      return;
    }
    if (reply) {
      const id = window.setTimeout(() => search(seconds, pieces), 250);
      return () => window.clearTimeout(id);
    }
    return undefined;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [seconds, pieces]);
  useEffect(
    () => () => {
      ++run.current;
      abort.current?.abort();
    },
    [],
  );
  // another scene or another file: what was found belongs to the previous one
  useEffect(() => {
    abort.current?.abort();
    ++run.current;
    setBusy(false);
  }, [clip.id, clip.source]);

  const apply = (): void => {
    if (!reply || reply.segments.length === 0) {
      return;
    }
    const done = trimToRanges(session.current(), clip.id, reply.segments);
    if (!done) {
      return;
    }
    session.edit((p) => trimToRanges(p, clip.id, reply.segments)?.project ?? p, { kind: 'update', options: { durations: done.durations } });
    setUndo(() => session.undoAction());
  };

  const applied = undo !== null && !!reply && isApplied(clip, reply.segments);
  const trimmable = canTrimToRanges(clip);
  // a global undo (or any other change) took the trim back: the button of this panel has nothing left to undo
  useEffect(() => {
    if (undo !== null && reply && !isApplied(clip, reply.segments)) {
      setUndo(null);
    }
  }, [undo, reply, clip]);
  const total = Math.max(sourceDuration, reply?.duration ?? 0, 0.1);
  const heat = reply ? heatOf(reply.scores) : [];
  const whole = !!reply && reply.segments.length === 1 && reply.segments[0]!.start <= 0.01 && reply.segments[0]!.end >= reply.duration - 0.01;
  const missing = reply && (!reply.signals.look || !reply.signals.faces);
  const why = (codes: string[]): string => codes.filter((c): c is (typeof REASONS)[number] => (REASONS as readonly string[]).includes(c)).map((c) => t(`highlights.why.${c}`)).join(' · ');

  return (
    <div className="space-y-3" data-testid="best-moments">
      <div className="flex flex-wrap items-center gap-2">
        <Button variant="secondary" disabled={busy} onClick={() => search(seconds, pieces)} data-testid="best-moments-find">
          {busy ? <Spinner /> : <Sparkles />} {busy ? t('highlights.searching') : reply ? t('highlights.again') : t('highlights.button')}
        </Button>
        {undo ? (
          <Button
            variant="ghost"
            onClick={() => {
              undo();
              setUndo(null);
            }}
            data-testid="best-moments-undo"
          >
            <RotateCcw /> {t('common.undo')}
          </Button>
        ) : null}
      </div>
      {!reply && !error ? <p className="text-xs text-muted-foreground">{busy ? t('highlights.searchingHint') : t('highlights.hint')}</p> : null}
      {busy && !reply ? <Skeleton className="h-7 rounded-md" /> : null}
      {error ? <p className="text-xs text-destructive" role="alert">{t('highlights.failed', { message: error })}</p> : null}
      {reply ? (
        <>
          <div className="relative h-7 overflow-hidden rounded-md bg-raised ring-1 ring-border" role="img" aria-label={t('highlights.stripLabel')} data-testid="heat-strip">
            <div className="absolute inset-y-0 left-0 flex" style={{ width: `${Math.min(100, (reply.duration / total) * 100)}%` }}>
              {heat.map((v, i) => (
                <div key={i} className="h-full flex-1 bg-accent" style={{ opacity: 0.1 + 0.9 * v }} />
              ))}
            </div>
            {reply.segments.map((s, i) => (
              <div
                key={i}
                className="absolute inset-y-0 flex items-start justify-start rounded-sm border-2 border-foreground"
                style={{ left: `${(s.start / total) * 100}%`, width: `${((s.end - s.start) / total) * 100}%`, minWidth: 6 }}
                data-testid="heat-range"
              >
                {reply.segments.length > 1 ? <span className="m-0.5 rounded bg-foreground px-1 text-[10px] font-semibold leading-4 text-background">{i + 1}</span> : null}
              </div>
            ))}
          </div>
          <div className="flex items-center justify-between text-[11px] text-muted-foreground">
            <span>{t('highlights.low')}</span>
            <span aria-hidden className="mx-2 h-1.5 flex-1 rounded-full bg-gradient-to-r from-accent/10 to-accent" />
            <span>{t('highlights.high')}</span>
          </div>
          {whole ? (
            <p className="text-xs text-muted-foreground">{t('highlights.whole')}</p>
          ) : (
            <ul className="space-y-0.5 text-xs text-muted-foreground tabular" data-testid="best-moments-ranges">
              {reply.segments.map((s, i) => (
                <li key={i}>
                  <span className="text-foreground">{reply.segments.length > 1 ? t('highlights.rangeN', { n: i + 1, from: clock(s.start), to: clock(s.end), length: f.number(s.end - s.start, 1) }) : t('highlights.range', { from: clock(s.start), to: clock(s.end), length: f.number(s.end - s.start, 1) })}</span>
                  {s.reasons.length > 0 ? ` · ${why(s.reasons)}` : ''}
                </li>
              ))}
            </ul>
          )}
          {!whole && applied ? <p className="text-xs text-muted-foreground" data-testid="best-moments-applied">{t('highlights.applied')}</p> : null}
          {!whole && !applied ? (
            <div className="space-y-2.5">
              <div className="space-y-1">
                <div className="flex items-center justify-between text-xs">
                  <span className="font-medium">{t('highlights.length')}</span>
                  <span className="tabular text-muted-foreground">{t('common.seconds_short', { value: f.number(seconds, 0) })}</span>
                </div>
                <Slider aria-label={t('highlights.length')} min={MIN_TARGET_SECONDS} max={MAX_TARGET_SECONDS} step={1} value={[seconds]} onValueChange={([v]) => setSeconds(v ?? seconds)} />
              </div>
              <div className="space-y-1">
                <span className="text-xs font-medium">{t('highlights.pieces')}</span>
                <Segmented
                  label={t('highlights.pieces')}
                  className={cn('w-full [&>button]:flex-1')}
                  value={String(pieces) as '1' | '2' | '3'}
                  onChange={(v) => setPieces(Number(v))}
                  options={[
                    { value: '1', label: t('highlights.pieces1') },
                    { value: '2', label: t('highlights.pieces2') },
                    { value: '3', label: t('highlights.pieces3') },
                  ]}
                />
              </div>
              {trimmable ? null : <p className="text-xs text-muted-foreground">{t('highlights.unavailable')}</p>}
              <div className="sticky bottom-0 -mx-1 bg-surface px-1 pb-1 pt-1.5">
                <Button
                  // a disabled primary button fades to a pale accent with faint text; the plain secondary look reads better until it can be pressed
                  variant={busy || reply.segments.length === 0 || !trimmable ? 'secondary' : 'primary'}
                  className="w-full disabled:text-muted-foreground disabled:opacity-100 disabled:ring-1 disabled:ring-border"
                  onClick={apply}
                  disabled={busy || reply.segments.length === 0 || !trimmable}
                  data-testid="best-moments-apply"
                >
                  {reply.segments.length > 1 ? t('highlights.applyMany') : t('highlights.apply')}
                </Button>
              </div>
            </div>
          ) : null}
          {missing ? (
            <div className="space-y-2">
              {!reply.signals.look ? <ModelOffer pack="photos" note={t('highlights.fewModels')} className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
              {!reply.signals.faces ? <ModelOffer pack="faces" note={reply.signals.look ? t('highlights.fewModels') : undefined} className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
            </div>
          ) : null}
        </>
      ) : null}
    </div>
  );
}

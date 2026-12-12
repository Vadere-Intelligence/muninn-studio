import { Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { useT } from '@/lib/i18n';
import { errorMessage, isCancelled } from '@/lib/rpc';
import { shownSoFar, type SuggestOption } from '@/lib/suggest';
import { ModelOffer } from '@/components/ModelOffer';

export interface Suggestions {
  options: SuggestOption[];
  /** The optional photo-description model is not installed. */
  modelMissing: boolean;
}

/**
 * A «Sugerir» button with the options it finds. Nothing is applied until the person picks one; «Otra sugerencia» asks for more
 * and never repeats what was shown. `load` gets the seed (0 the first time) and the texts already shown.
 */
export function SuggestBox({ label, load, onPick, hint }: { label?: string; load: (seed: number, exclude: string[]) => Promise<Suggestions>; onPick: (text: string) => void; hint?: string }): React.JSX.Element {
  const { t } = useT();
  const shownLabel = label ?? t('text.suggest.label');
  const [options, setOptions] = useState<SuggestOption[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [missing, setMissing] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const seed = useRef(0);
  const shown = useRef<string[]>([]);
  const alive = useRef(true);
  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const ask = async (more: boolean): Promise<void> => {
    setBusy(true);
    setProblem(null);
    if (!more) {
      seed.current = 0;
      shown.current = [];
    } else {
      seed.current += 1;
    }
    try {
      const reply = await load(seed.current, shown.current);
      if (!alive.current) {
        return;
      }
      setMissing(reply.modelMissing);
      if (reply.options.length === 0 && more) {
        setProblem(t('text.suggest.noMore'));
      } else if (reply.options.length === 0) {
        setProblem(t('text.suggest.noData'));
        setOptions(null);
      } else {
        shown.current = shownSoFar(shown.current, reply.options);
        setOptions(reply.options);
      }
    } catch (e) {
      if (alive.current && !isCancelled(e)) {
        setProblem(errorMessage(e));
      }
    } finally {
      if (alive.current) {
        setBusy(false);
      }
    }
  };

  return (
    <div className="space-y-2" data-testid="suggest-box">
      <div className="flex items-center gap-2">
        <Button variant="secondary" className="h-9 gap-1.5" disabled={busy} onClick={() => void ask(false)} aria-label={shownLabel}>
          <Sparkles className="size-4" aria-hidden />
          {busy ? t('text.suggest.thinking') : shownLabel}
        </Button>
        {options ? (
          <Button variant="ghost" className="h-9 text-xs text-accent-text" disabled={busy} onClick={() => void ask(true)}>
            {t('text.suggest.another')}
          </Button>
        ) : null}
      </div>
      {options ? (
        <ul className="flex flex-col gap-1.5" aria-label={t('text.suggest.list')}>
          {options.map((o) => (
            <li key={o.text}>
              <button
                type="button"
                onClick={() => onPick(o.text)}
                className="w-full rounded-lg border border-border bg-raised px-3 py-2 text-left text-sm text-foreground hover:border-accent hover:bg-raised/70"
                title={t('text.suggest.use')}
              >
                {o.text}
              </button>
            </li>
          ))}
        </ul>
      ) : null}
      {options ? <p className="text-xs text-muted-foreground">{hint ?? t('text.suggest.pickOne')}</p> : null}
      {problem ? <p className="text-xs text-muted-foreground" role="status">{problem}</p> : null}
      {missing ? <ModelOffer pack="captions" note={t('text.suggest.modelMissing')} className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
    </div>
  );
}

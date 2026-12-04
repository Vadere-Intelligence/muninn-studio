import { Sparkles } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { errorMessage, isCancelled } from '@/lib/rpc';
import { shownSoFar, type SuggestOption } from '@/lib/suggest';

export interface Suggestions {
  options: SuggestOption[];
  /** The optional photo-description model is not installed. */
  modelMissing: boolean;
}

/**
 * A «Sugerir» button with the options it finds. Nothing is applied until the person picks one; «Otra sugerencia» asks for more
 * and never repeats what was shown. `load` gets the seed (0 the first time) and the texts already shown.
 */
export function SuggestBox({ label = 'Sugerir', load, onPick, hint }: { label?: string; load: (seed: number, exclude: string[]) => Promise<Suggestions>; onPick: (text: string) => void; hint?: string }): React.JSX.Element {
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
        setProblem('No se me ocurren más. Escríbelo tú o cambia las fotos.');
      } else if (reply.options.length === 0) {
        setProblem('Con estas fotos no hay datos de lugar ni de fecha para sugerir nada.');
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
        <Button variant="secondary" className="h-9 gap-1.5" disabled={busy} onClick={() => void ask(false)} aria-label={label}>
          <Sparkles className="size-4" aria-hidden />
          {busy ? 'Pensando…' : label}
        </Button>
        {options ? (
          <Button variant="ghost" className="h-9 text-xs text-accent-text" disabled={busy} onClick={() => void ask(true)}>
            Otra sugerencia
          </Button>
        ) : null}
      </div>
      {options ? (
        <ul className="flex flex-col gap-1.5" aria-label="Sugerencias">
          {options.map((o) => (
            <li key={o.text}>
              <button
                type="button"
                onClick={() => onPick(o.text)}
                className="w-full rounded-lg border border-border bg-raised px-3 py-2 text-left text-sm text-foreground hover:border-accent hover:bg-raised/70"
                title="Usar este texto"
              >
                {o.text}
              </button>
            </li>
          ))}
        </ul>
      ) : null}
      {options ? <p className="text-xs text-muted-foreground">{hint ?? 'Elige una; hasta entonces no se cambia nada.'}</p> : null}
      {problem ? <p className="text-xs text-muted-foreground" role="status">{problem}</p> : null}
      {missing ? <p className="text-xs text-muted-foreground">Las ideas salen solo del lugar, la fecha y las etiquetas. Para que también miren lo que se ve en cada foto, instala el modelo opcional de descripciones (el sistema lo lista como opcional al comprobar el equipo).</p> : null}
    </div>
  );
}

import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Progress } from '@/components/ui/progress';
import { errorMessage } from '@/lib/rpc';

export interface Countdown {
  action: 'shutdown' | 'suspend';
  left: number;
}

const WORDS = {
  shutdown: { title: (s: number) => `El ordenador se apagará en ${String(s)} s`, now: 'Apagar ya', body: 'Todo ha terminado bien. Guarda lo que tengas abierto en otros programas.' },
  suspend: { title: (s: number) => `El ordenador se suspenderá en ${String(s)} s`, now: 'Suspender ya', body: 'Todo ha terminado bien. Se pondrá en reposo y podrás despertarlo con el teclado.' },
};

const TOTAL = 60;

/**
 * The last minute before the computer shuts down or sleeps after a long job went well. «Cancelar» (or Escape) keeps it on; it is never opened
 * when something failed or was cancelled.
 */
export function PowerCountdown({ countdown, setCountdown, onDone }: { countdown: Countdown | null; setCountdown: (c: Countdown | null) => void; onDone: () => void }): React.JSX.Element | null {
  const [asked, setAsked] = useState(false);
  const action = countdown?.action ?? null;
  const left = countdown?.left ?? 0;
  const sent = useRef(false);

  const request = (): void => {
    if (!action || sent.current) {
      return;
    }
    sent.current = true;
    setAsked(true);
    window.muninn.power
      .request(action)
      // When the computer really goes down the app goes with it; if the system only took the request (or this is a test), the box goes away after a moment.
      .then(() => {
        window.setTimeout(onDone, 5000);
      })
      .catch((e: unknown) => {
        toast.error(action === 'shutdown' ? 'No se ha podido apagar el ordenador' : 'No se ha podido suspender el ordenador', { description: errorMessage(e) });
        sent.current = false;
        setAsked(false);
        onDone();
      });
  };

  useEffect(() => {
    if (!action) {
      sent.current = false;
      setAsked(false);
      return;
    }
    if (left <= 0) {
      request();
      return;
    }
    const timer = window.setTimeout(() => setCountdown({ action, left: left - 1 }), 1000);
    return () => window.clearTimeout(timer);
    // `request` only reads what is in this render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [action, left]);

  if (!countdown) {
    return null;
  }
  const words = WORDS[countdown.action];
  return (
    <Dialog open onOpenChange={(open) => (!open && !asked ? onDone() : undefined)}>
      <DialogContent title={asked ? (countdown.action === 'shutdown' ? 'Apagando el ordenador…' : 'Suspendiendo el ordenador…') : words.title(countdown.left)} description={words.body} closable={false} data-testid="power-countdown" onEscapeKeyDown={() => (asked ? undefined : onDone())}>
        <div className="space-y-5">
          <Progress value={1 - countdown.left / TOTAL} label="Tiempo que queda" />
          <div className="flex items-center justify-end gap-2">
            <Button variant="ghost" onClick={onDone} disabled={asked}>
              Cancelar
            </Button>
            <Button variant="primary" onClick={request} disabled={asked}>
              {words.now}
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}

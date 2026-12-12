import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Progress } from '@/components/ui/progress';
import { t, useT } from '@/lib/i18n';
import { errorMessage } from '@/lib/rpc';

export interface Countdown {
  action: 'shutdown' | 'suspend';
  left: number;
}

function wordsFor(action: Countdown['action']): { title: (s: number) => string; now: string; keep: string; body: string; going: string; failed: string } {
  return {
    title: (seconds) => t(`export.power.${action}.title`, { count: seconds }),
    now: t(`export.power.${action}.now`),
    keep: t(`export.power.${action}.keep`),
    body: t(`export.power.${action}.body`),
    going: t(`export.power.${action}.going`),
    failed: t(`export.power.${action}.failed`),
  };
}

const TOTAL = 60;

/**
 * The last minute before the computer shuts down or sleeps after a long job went well. The safe choice, «No apagar», is the highlighted and
 * focused button (Escape does the same): someone who comes back and presses the coloured button keeps the computer on. Never opened when
 * something failed or was cancelled.
 */
export function PowerCountdown({ countdown, setCountdown, onDone }: { countdown: Countdown | null; setCountdown: (c: Countdown | null) => void; onDone: () => void }): React.JSX.Element | null {
  const { t } = useT();
  const [asked, setAsked] = useState(false);
  const action = countdown?.action ?? null;
  const left = countdown?.left ?? 0;
  const sent = useRef(false);
  const keepOn = useRef<HTMLButtonElement>(null);
  // The focus starts on «No apagar», not on the first button.
  useEffect(() => {
    if (action) {
      window.setTimeout(() => keepOn.current?.focus(), 0);
    }
  }, [action]);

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
        toast.error(wordsFor(action).failed, { description: errorMessage(e) });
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
  const words = wordsFor(countdown.action);
  return (
    <Dialog open onOpenChange={(open) => (!open && !asked ? onDone() : undefined)}>
      <DialogContent role="alertdialog" title={asked ? words.going : words.title(countdown.left)} description={words.body} closable={false} data-testid="power-countdown" onEscapeKeyDown={() => (asked ? undefined : onDone())} onOpenAutoFocus={(e) => e.preventDefault()}>
        <div className="space-y-5">
          <Progress value={1 - countdown.left / TOTAL} label={t('export.power.timeLeft')} />
          <div className="flex items-center justify-end gap-2">
            <Button variant="ghost" onClick={request} disabled={asked}>
              {words.now}
            </Button>
            <Button variant="primary" ref={keepOn} onClick={onDone} disabled={asked}>
              {words.keep}
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}

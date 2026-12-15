import { Check as CheckIcon, ChevronDown, CircleAlert, CircleDashed, ClipboardCopy, Download, ExternalLink, RefreshCw } from 'lucide-react';
import { toast } from 'sonner';
import * as React from 'react';
import { Collapsible } from 'radix-ui';
import { useCallback, useEffect, useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { ModelsPrompt } from '@/components/ModelsPanel';
import { missingSentence, packOf, plainDetail, plainLabel, readyLine, shouldShow, sortItems, summary, technicalReport, type CheckItem, type CheckReply } from '@/lib/check';
import { bytesToDownload, useModels, type ModelsController } from '@/lib/models';
import { friendlyError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { rpc } from '@/lib/rpc';
import { cn } from '@/lib/utils';
import { canInstallHere, extrasDocUrl, MANUAL_EXTRAS } from '@shared/extras';

const SEEN_KEY = 'muninn.checked';

function seenBefore(): boolean {
  try {
    return localStorage.getItem(SEEN_KEY) === '1';
  } catch {
    return false;
  }
}

/** Looks at what Muninn needs. Shows itself the first time, and again when something required is missing; otherwise it lets you straight in. */
export function Check({ onContinue }: { onContinue: () => void }): React.JSX.Element | null {
  const { t } = useT();
  const [reply, setReply] = useState<CheckReply | null>(null);
  const [failed, setFailed] = useState<string | null>(null);
  const [slow, setSlow] = useState(false);
  const [quiet, setQuiet] = useState(true);
  // The parent passes a new function on every render: kept in a ref, so a render of the parent does not run the check again.
  const continueRef = useRef(onContinue);
  continueRef.current = onContinue;

  const run = useCallback(async (forced: boolean) => {
    setFailed(null);
    setReply(null);
    try {
      const info = await window.muninn.appInfo();
      const r = await rpc<CheckReply>('system.check', {}).promise;
      if (!shouldShow(r, seenBefore(), forced || info.firstRun)) {
        continueRef.current();
        return;
      }
      setQuiet(false);
      setReply(r);
    } catch (e) {
      setQuiet(false);
      setFailed(friendlyError(e));
    }
  }, []);

  useEffect(() => {
    void run(false);
    const timer = window.setTimeout(() => setSlow(true), 500);
    return () => window.clearTimeout(timer);
  }, [run]);

  const start = (): void => {
    try {
      localStorage.setItem(SEEN_KEY, '1');
    } catch {
      // not saved: the check just shows itself again next time
    }
    onContinue();
  };

  const startButton = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    if (reply?.ok) {
      startButton.current?.focus();
    }
  }, [reply]);

  // After a models download the list is read again in place, so the card with the progress and the outcome stays on screen.
  const refreshItems = useCallback(async () => {
    try {
      setReply(await rpc<CheckReply>('system.check', {}).promise);
    } catch {
      // the list stays as it was
    }
  }, []);

  if (quiet && !slow) {
    return null;
  }

  const missingRequired = reply ? reply.items.filter((i) => i.required && !i.ok) : [];
  const allGood = reply?.ok === true;

  return (
    <div className="screen-in flex h-full justify-center px-6 py-6">
      <div className="my-auto flex max-h-full min-h-0 w-full max-w-[640px] flex-col gap-5">
        <div className="shrink-0">
          {allGood ? (
            <span className="mb-4 grid size-12 place-items-center rounded-full bg-accent/15 text-accent-text" aria-hidden="true">
              <CheckIcon className="size-6" />
            </span>
          ) : null}
          <h1 className="font-display text-[clamp(24px,3vw,34px)] font-semibold leading-tight tracking-tight">
            {allGood ? t('start.check.title.ready') : reply || failed ? t('start.check.title.needs') : t('start.check.title.checking')}
          </h1>
          <p className="mt-2 text-muted-foreground" aria-live="polite">
            {failed ? t('start.check.engineFailed') : reply ? (allGood ? readyLine(reply) : summary(reply)) : t('start.check.moment')}
          </p>
        </div>

        {!reply && !failed ? <span role="status" aria-label={t('start.check.checkingLabel')}><Spinner className="size-5 text-muted-foreground" /></span> : null}
        {failed ? <p className="text-sm text-destructive select-text">{failed}</p> : null}

        {reply && !allGood ? (
          <ul className="shrink-0 space-y-3" aria-label={t('start.check.missingList')}>
            {missingRequired.map((item) => (
              <li key={item.id} className="flex items-start gap-3 rounded-xl border border-border bg-surface p-4">
                <span className="mt-0.5 grid size-6 shrink-0 place-items-center rounded-full bg-destructive/15 text-destructive" aria-hidden="true">
                  <CircleAlert className="size-4" />
                </span>
                <div className="min-w-0 flex-1 space-y-3">
                  <p className="text-sm font-medium">{missingSentence(item)}</p>
                </div>
              </li>
            ))}
          </ul>
        ) : null}

        {reply ? <ModelsPrompt onChanged={() => void refreshItems()} /> : null}

        {reply ? (
          <Collapsible.Root className="flex min-h-0 flex-col">
            <Collapsible.Trigger className="group flex h-10 shrink-0 items-center gap-2 self-start rounded-lg px-1 text-sm text-muted-foreground hover:text-foreground focus-visible:outline-2 focus-visible:outline-accent">
              {allGood ? t('start.check.viewDetails') : t('start.check.details')}
              <ChevronDown className="size-4 transition-transform group-data-[state=open]:rotate-180" />
            </Collapsible.Trigger>
            <Collapsible.Content className="min-h-0 overflow-y-auto pt-2">
              <ItemList reply={reply} onChanged={() => void refreshItems()} />
              <Button
                variant="ghost"
                className="mt-2"
                onClick={() =>
                  void navigator.clipboard
                    .writeText(technicalReport(reply))
                    .then(() => toast.success(t('start.check.reportCopied')))
                    .catch(() => toast.error(t('start.check.reportFailed')))
                }
              >
                <ClipboardCopy /> {t('start.check.copyReport')}
              </Button>
            </Collapsible.Content>
          </Collapsible.Root>
        ) : null}

        <div className="flex shrink-0 justify-end gap-2">
          <Button variant="ghost" onClick={() => void run(true)}>
            <RefreshCw /> {t('start.check.recheck')}
          </Button>
          <Button ref={startButton} variant="primary" disabled={!reply?.ok} onClick={start}>
            {t('start.check.begin')}
          </Button>
        </div>
      </div>
    </div>
  );
}

function ItemList({ reply, onChanged }: { reply: CheckReply; onChanged: () => void }): React.JSX.Element {
  const { t } = useT();
  const models = useModels(onChanged);
  return (
    <ul className="divide-y divide-border rounded-xl border border-border bg-surface" aria-label={t('start.check.itemsList')}>
      {sortItems(reply.items).map((item) => (
        <Row key={item.id} item={item} models={models} />
      ))}
    </ul>
  );
}

/**
 * One thing Muninn uses, in one state: ready, missing (required) or not there (optional). An optional extra that can be downloaded ends in
 * its «Descargar» button; program names, files and paths are only in the technical report.
 */
function Row({ item, models }: { item: CheckItem; models: ModelsController }): React.JSX.Element {
  const { t, f, locale } = useT();
  const pack = item.ok ? null : packOf(item.id);
  const view = pack ? models.views.find((v) => v.pack.id === pack && v.pack.download !== 'none') : undefined;
  const offer = view && view.status !== 'installed' ? view : null;
  const busy = models.active.length > 0;
  const detail = plainDetail(item);
  return (
    <li className="flex items-center gap-3 px-4 py-2.5">
      <span className={cn('grid size-5 shrink-0 place-items-center rounded-full', item.ok ? 'bg-accent/15 text-accent-text' : item.required ? 'bg-destructive/15 text-destructive' : 'bg-raised text-muted-foreground')} aria-hidden="true">
        {item.ok ? <CheckIcon className="size-3.5" /> : item.required ? <CircleAlert className="size-3.5" /> : <CircleDashed className="size-3.5" />}
      </span>
      <span className="min-w-0 flex-1">
        <span className="flex items-baseline gap-2">
          <span className="text-sm font-medium">{plainLabel(item)}</span>
          {!item.required && !item.ok ? <span className="text-xs text-muted-foreground">{t('start.check.optional')}</span> : null}
        </span>
        {detail ? <span className="mt-0.5 block text-xs text-muted-foreground">{detail}</span> : null}
      </span>
      {!item.ok && MANUAL_EXTRAS.includes(item.id) && !canInstallHere(item.id) ? (
        <span className="shrink-0 text-xs text-muted-foreground" data-testid="extras-not-here">
          {t('audio.extras.notHere')}
        </span>
      ) : !item.ok && MANUAL_EXTRAS.includes(item.id) ? (
        <Button variant="ghost" className="shrink-0" onClick={() => window.muninn.openExternal(extrasDocUrl(locale))}>
          <ExternalLink /> {t('start.check.howTo')}
        </Button>
      ) : null}
      {offer ? (
        <Button variant="secondary" className="shrink-0" disabled={busy} onClick={() => void models.start([offer.pack.id])}>
          <Download /> {models.active.includes(offer.pack.id) ? t('models.state.downloading', { percent: f.percent(models.progress && models.progress.overallTotal > 0 ? models.progress.overallDone / models.progress.overallTotal : 0) }) : t('models.download', { size: f.bytes(bytesToDownload([offer.pack.id], models.views)) })}
        </Button>
      ) : null}
      <span className="sr-only">{item.ok ? t('start.check.srReady') : item.required ? t('start.check.srMissing') : t('start.check.srAbsent')}</span>
    </li>
  );
}

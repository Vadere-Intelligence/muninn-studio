import { AlertTriangle, Clock, Minus, Plus, Smartphone, Undo2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { toast } from 'sonner';
import { useThumb } from '@/components/library/bits';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Skeleton } from '@/components/ui/skeleton';
import { Spinner } from '@/components/ui/spinner';
import {
  alignDevices,
  applyClocks,
  clockInputs,
  confidenceLevel,
  formatOffset,
  momentGroups,
  resetClocks,
  shiftOffset,
  shotTime,
  spanText,
  type AlignReply,
  type DeviceAlignment,
  type DeviceSummary,
  type DevicesScope,
  type EvidencePair,
  type MomentGroup,
} from '@/lib/devices';
import { errorMessage, isCancelled, type CallHandle } from '@/lib/rpc';
import { useT } from '@/lib/i18n';
import { cn } from '@/lib/utils';
import { runWorking } from '@/lib/working';

const HOUR = 3600;
const MINUTE = 60;
const SHOWN_GROUPS = 5;

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  scope: DevicesScope;
  /** What the library stored for these devices (so a correction the person typed before comes back as it was). */
  summaries: DeviceSummary[];
  /** The corrections were saved or removed: the library asks for its list again. */
  onChanged: () => void;
}

function Thumb({ path, className, alt = '' }: { path: string | null; className?: string; alt?: string }): React.JSX.Element {
  const url = useThumb(path, 240);
  return url ? <img src={url} alt={alt} draggable={false} className={cn('pop-in size-full object-cover', className)} /> : <Skeleton className="size-full rounded-none" />;
}

/** One side of a pair of matching photos (or a member of a same-moment group): the picture, and when and by whom it was taken. */
function Shot({ path, caption, alt, className }: { path: string | null; caption: string; alt?: string; className?: string }): React.JSX.Element {
  return (
    <figure className={cn('m-0 flex min-w-0 flex-col gap-1', className)}>
      <div className="aspect-[4/3] overflow-hidden rounded-md bg-raised">
        <Thumb path={path} alt={alt} />
      </div>
      <figcaption className="truncate text-[11px] leading-tight text-muted-foreground tabular">{caption}</figcaption>
    </figure>
  );
}

function StepButton({ label, onClick, children, disabled }: { label: string; onClick: () => void; children: React.ReactNode; disabled?: boolean }): React.JSX.Element {
  return (
    <button
      type="button"
      aria-label={label}
      title={label}
      disabled={disabled}
      onClick={onClick}
      className="grid size-8 place-items-center rounded-md text-muted-foreground transition-colors hover:bg-border hover:text-foreground focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:opacity-40"
    >
      {children}
    </button>
  );
}

/** The correction as «+2:00» with a stepper for the hours and one for the minutes. */
export function OffsetStepper({ name, value, estimate = 0, onChange, testId }: { name: string; value: number; estimate?: number; onChange: (seconds: number) => void; testId: string }): React.JSX.Element {
  const { t } = useT();
  return (
    <div role="group" aria-label={t('devices.offset.label', { name })} className="flex items-center gap-1.5">
      <div className="flex h-10 items-center rounded-lg border border-border bg-raised px-0.5">
        <StepButton label={t('devices.offset.hours.down')} onClick={() => onChange(shiftOffset(value, -HOUR, estimate))}>
          <Minus className="size-3.5" />
        </StepButton>
        <span className="px-0.5 text-xs text-muted-foreground">{t('devices.offset.hours')}</span>
        <StepButton label={t('devices.offset.hours.up')} onClick={() => onChange(shiftOffset(value, HOUR, estimate))}>
          <Plus className="size-3.5" />
        </StepButton>
      </div>
      <output data-testid={testId} className={cn('min-w-[4.6rem] text-center font-display text-lg font-semibold tabular', value === 0 ? 'text-muted-foreground' : 'text-foreground')}>
        {formatOffset(value)}
      </output>
      <div className="flex h-10 items-center rounded-lg border border-border bg-raised px-0.5">
        <StepButton label={t('devices.offset.minutes.down')} onClick={() => onChange(shiftOffset(value, -MINUTE, estimate))}>
          <Minus className="size-3.5" />
        </StepButton>
        <span className="px-0.5 text-xs text-muted-foreground">{t('devices.offset.minutes')}</span>
        <StepButton label={t('devices.offset.minutes.up')} onClick={() => onChange(shiftOffset(value, MINUTE, estimate))}>
          <Plus className="size-3.5" />
        </StepButton>
      </div>
    </div>
  );
}

function Evidence({ pairs, device, reference }: { pairs: EvidencePair[]; device: DeviceAlignment; reference: string }): React.JSX.Element | null {
  const { t } = useT();
  const shown = pairs.filter((p) => p.referencePath && p.otherPath).slice(0, 3);
  if (shown.length === 0) {
    return null;
  }
  return (
    <section aria-label={t('devices.evidence.title')} className="mt-3">
      <h4 className="text-xs font-medium text-muted-foreground">{t('devices.evidence.title')}</h4>
      <p className="mb-1.5 mt-0.5 text-xs text-muted-foreground/80">{t('devices.evidence.legend', { reference, name: device.name })}</p>
      <ul className="m-0 flex list-none flex-wrap gap-3 p-0">
        {shown.map((p, i) => (
          <li key={i} data-testid="devices-evidence-pair" className="flex min-w-0 flex-col gap-1">
            <div className="flex gap-1.5">
              <Shot path={p.referencePath} caption={shotTime(p.referenceTaken ?? 0)} alt={t('devices.evidence.photoAlt', { name: reference, time: shotTime(p.referenceTaken ?? 0) })} className="w-[120px]" />
              <Shot path={p.otherPath} caption={shotTime(p.otherTaken ?? 0)} alt={t('devices.evidence.photoAlt', { name: device.name, time: shotTime(p.otherTaken ?? 0) })} className="w-[120px]" />
            </div>
            <span className="text-[11px] text-muted-foreground tabular">
              {t('devices.evidence.delta', { amount: spanText(Math.abs(p.deltaSeconds)) })}
              {p.metres != null ? ` · ${t('devices.evidence.near', { metres: Math.round(p.metres) })}` : ''}
            </span>
          </li>
        ))}
      </ul>
    </section>
  );
}

function Groups({ groups }: { groups: MomentGroup[] }): React.JSX.Element {
  const { t } = useT();
  return (
    <section data-testid="devices-groups" className="mt-6">
      <div className="flex items-baseline justify-between gap-3">
        <h3 className="font-display text-lg font-semibold tracking-tight">{t('devices.groups.title')}</h3>
        <span className="text-sm text-muted-foreground tabular">{t('devices.groups.count', { count: groups.length })}</span>
      </div>
      <p className="mt-1 text-sm text-muted-foreground">{t('devices.groups.hint')}</p>
      {groups.length === 0 ? (
        <p className="mt-3 rounded-lg border border-dashed border-border px-4 py-3 text-sm text-muted-foreground">{t('devices.groups.none')}</p>
      ) : (
        <ul className="m-0 mt-3 flex list-none flex-col gap-2 p-0">
          {groups.slice(0, SHOWN_GROUPS).map((g) => (
            <li key={g.kept} data-testid="devices-group" className="flex flex-wrap gap-3 rounded-lg border border-border bg-background/40 p-2.5">
              {g.members.map((m) => (
                <div key={m.id} className="flex w-[116px] min-w-0 flex-col gap-1">
                  <div className={cn('relative aspect-[4/3] overflow-hidden rounded-md bg-raised ring-2 ring-offset-0', m.kept ? 'ring-accent' : 'opacity-60 ring-transparent')}>
                    <Thumb path={m.path} />
                    <span className={cn('absolute bottom-1 left-1 rounded px-1.5 py-0.5 text-[10px] font-semibold uppercase tracking-wide', m.kept ? 'bg-accent text-accent-foreground' : 'bg-black/65 text-white')}>
                      {m.kept ? t('devices.groups.keep') : t('devices.groups.hide')}
                    </span>
                  </div>
                  <span className="flex min-w-0 flex-col text-[11px] leading-tight text-muted-foreground">
                    <span className="tabular">{shotTime(m.taken)}</span>
                    <span className="truncate">{m.deviceName}</span>
                  </span>
                </div>
              ))}
            </li>
          ))}
        </ul>
      )}
      {groups.length > SHOWN_GROUPS ? <p className="mt-2 text-sm text-muted-foreground">{t('devices.groups.more', { count: groups.length - SHOWN_GROUPS })}</p> : null}
    </section>
  );
}

function DeviceRow({
  device,
  offset,
  referenceName,
  summary,
  onChange,
  onRestore,
}: {
  device: DeviceAlignment;
  offset: number;
  referenceName: string;
  summary: DeviceSummary | undefined;
  onChange: (seconds: number) => void;
  onRestore: () => void;
}): React.JSX.Element {
  const { t } = useT();
  const isReference = device.status === 'reference';
  const edited = !isReference && offset !== device.offsetSeconds;
  const counts = summary
    ? summary.videos > 0
      ? t('library.counts.both', { photos: t('common.photos', { count: summary.photos }), videos: t('common.videos', { count: summary.videos }) })
      : t('common.photos', { count: summary.photos })
    : t('common.photos', { count: device.items });
  const level = device.status === 'aligned' ? confidenceLevel(device.confidence) : null;
  const status = isReference
    ? t('devices.status.reference')
    : device.status === 'aligned'
      ? device.via
        ? t('devices.status.alignedVia', { via: device.viaName ?? device.via })
        : t('devices.status.aligned', { reference: referenceName })
      : t('devices.status.none');
  return (
    <li data-testid="devices-row" data-device={device.key} className="rounded-xl border border-border bg-background/40 p-4">
      <div className="flex flex-wrap items-center justify-between gap-x-6 gap-y-3">
        <div className="flex min-w-0 items-center gap-3">
          <span className="grid size-11 shrink-0 place-items-center rounded-xl bg-raised text-accent-text">
            <Smartphone className="size-5" />
          </span>
          <div className="min-w-0">
            <div className="truncate font-display text-lg font-semibold tracking-tight">{device.name}</div>
            <div className="text-sm text-muted-foreground tabular">{counts}</div>
          </div>
        </div>
        {isReference ? (
          <div className="flex items-center gap-2 text-sm text-muted-foreground">
            <Clock className="size-4" />
            {status}
          </div>
        ) : (
          <div className="flex flex-col items-end gap-1.5">
            <div className="flex items-center gap-2">
              <OffsetStepper name={device.name} value={offset} estimate={device.offsetSeconds} onChange={onChange} testId={`devices-offset-${device.key}`} />
              {edited ? (
                <Button variant="ghost" size="icon" className="size-8" aria-label={t('devices.offset.reset')} title={t('devices.offset.reset')} onClick={onRestore}>
                  <Undo2 />
                </Button>
              ) : null}
            </div>
            <div className="text-xs text-muted-foreground">
              {offset === 0 ? t('devices.offset.none') : offset > 0 ? t('devices.offset.ahead', { amount: spanText(offset) }) : t('devices.offset.behind', { amount: spanText(-offset) })}
            </div>
          </div>
        )}
      </div>
      {!isReference ? (
        <div className="mt-3 flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
          <span data-testid="devices-status" className={cn(device.status === 'aligned' ? 'text-foreground' : 'text-muted-foreground')}>
            {status}
          </span>
          {level ? (
            <span title={t('devices.confidence.tip', { count: device.matches })} className={cn('rounded-full px-2 py-0.5 text-xs font-medium', level === 'high' ? 'bg-accent/15 text-accent-text' : 'bg-raised text-muted-foreground')}>
              {t(level === 'high' ? 'devices.confidence.high' : 'devices.confidence.medium')}
            </span>
          ) : null}
          {device.snapped && !edited ? <span className="text-muted-foreground">{t('devices.zone')}</span> : null}
          {device.driftSecondsPerDay !== 0 && !edited ? <span className="text-muted-foreground">{t('devices.drift', { amount: spanText(Math.abs(device.driftSecondsPerDay)) })}</span> : null}
        </div>
      ) : null}
      {!isReference ? <Evidence pairs={device.evidence} device={device} reference={referenceName} /> : null}
    </li>
  );
}

/**
 * «Fotos de varios móviles»: the review of the clocks of the devices of a selection. Each device has the correction the estimate found (editable, in
 * hours and minutes), a few pairs of photos that prove it and the groups of the same scene at the same moment with the one that stays marked.
 * Nothing is written to the files: «Guardar las horas» stores the corrections in the library, and a film made from these photos carries them.
 */
export function DevicesDialog({ open, onOpenChange, scope, summaries, onChanged }: Props): React.JSX.Element {
  const { t } = useT();
  const [phase, setPhase] = useState<'loading' | 'ready' | 'error'>('loading');
  const [reply, setReply] = useState<AlignReply | null>(null);
  const [offsets, setOffsets] = useState<Record<string, number>>({});
  const [groups, setGroups] = useState<MomentGroup[]>([]);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);
  const scopeKey = useMemo(() => JSON.stringify(scope), [scope]);
  const latest = useRef(0);
  const groupsCall = useRef<CallHandle<{ groups: MomentGroup[] }> | null>(null);

  // the estimate runs when the dialog opens (the clocks are looked for on this computer, from the photos already analysed)
  useEffect(() => {
    if (!open) {
      return;
    }
    let alive = true;
    latest.current++;
    setPhase('loading');
    setError(null);
    const call = alignDevices(scope);
    void call.promise
      .then((r) => {
        if (!alive) {
          return;
        }
        const stored = new Map(summaries.filter((s) => s.clock).map((s) => [s.key, s.clock!]));
        setReply(r);
        setOffsets(Object.fromEntries(r.devices.map((d) => [d.key, d.status === 'reference' ? 0 : (stored.get(d.key)?.offsetSeconds ?? d.offsetSeconds)])));
        setGroups(r.groups);
        setPhase('ready');
      })
      .catch((e) => {
        if (alive) {
          // a call cancelled from the outside must not leave the dialog loading for ever either
          setError(isCancelled(e) ? t('devices.error.cancelled') : errorMessage(e));
          setPhase('error');
        }
      });
    return () => {
      alive = false;
      call.cancel();
      groupsCall.current?.cancel();
      latest.current++;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, scopeKey, attempt]);

  const devices = reply?.devices ?? [];
  const referenceKey = reply?.reference ?? null;
  const referenceName = devices.find((d) => d.key === referenceKey)?.name ?? '';
  const changed = useMemo(() => devices.some((d) => d.status !== 'reference' && offsets[d.key] !== d.offsetSeconds), [devices, offsets]);

  // the groups follow the corrections the person types
  useEffect(() => {
    if (phase !== 'ready' || !reply) {
      return;
    }
    // whatever is in flight no longer describes what is on screen
    const mine = ++latest.current;
    groupsCall.current?.cancel();
    if (!changed) {
      setGroups(reply.groups);
      return;
    }
    const id = window.setTimeout(() => {
      const call = momentGroups(scope, clockInputs(reply.devices.map((alignment) => ({ alignment, offsetSeconds: offsets[alignment.key] ?? 0 })), referenceKey));
      groupsCall.current = call;
      void call.promise.then((r) => mine === latest.current && setGroups(r.groups)).catch(() => undefined);
    }, 450);
    return () => window.clearTimeout(id);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [offsets, changed, phase]);

  const save = async (): Promise<void> => {
    if (!reply) {
      return;
    }
    setSaving(true);
    try {
      const inputs = clockInputs(reply.devices.map((alignment) => ({ alignment, offsetSeconds: offsets[alignment.key] ?? 0 })), referenceKey);
      await runWorking({ title: t('library.working.saving') }, () => applyClocks(scope, inputs));
      toast(t('devices.saved'), { description: t('devices.saved.hint', { count: reply.devices.length }) });
      onChanged();
      onOpenChange(false);
    } catch (e) {
      toast.error(t('devices.error.apply'), { description: errorMessage(e) });
    } finally {
      setSaving(false);
    }
  };

  const clear = async (): Promise<void> => {
    setSaving(true);
    try {
      await runWorking({ title: t('library.working.saving') }, () => resetClocks(devices.map((d) => d.key)));
      toast(t('devices.cleared'));
      onChanged();
      onOpenChange(false);
    } catch (e) {
      toast.error(t('devices.error.reset'), { description: errorMessage(e) });
    } finally {
      setSaving(false);
    }
  };

  const nothingToCompare = phase === 'ready' && (reply?.embedded ?? 0) === 0;
  const anyStored = summaries.some((s) => !!s.clock);

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent
        title={t('devices.title')}
        description={t('devices.subtitle')}
        className="flex max-h-[calc(100vh-48px)] w-[min(940px,calc(100vw-48px))] flex-col"
        bodyClassName="mt-4 flex min-h-0 flex-1 flex-col"
        data-testid="devices-dialog"
      >
        <div className="-mx-2 min-h-0 flex-1 overflow-y-auto px-2 pb-2" data-testid="devices-body">
          {phase === 'loading' ? (
            <div className="flex items-center gap-3 py-10 text-muted-foreground" role="status">
              <Spinner className="size-5" />
              {t('devices.searching')}
            </div>
          ) : null}
          {phase === 'error' ? (
            <div className="flex flex-col items-start gap-3 py-10" role="alert" data-testid="devices-error">
              <div className="flex items-center gap-3 text-sm">
                <AlertTriangle className="size-5 shrink-0 text-destructive" />
                <span>
                  <span className="block font-medium">{t('devices.error.load')}</span>
                  {error ? <span className="block text-muted-foreground">{error}</span> : null}
                </span>
              </div>
              <Button variant="secondary" onClick={() => setAttempt((n) => n + 1)} data-testid="devices-retry">
                {t('devices.error.retry')}
              </Button>
            </div>
          ) : null}
          {phase === 'ready' && reply ? (
            <>
              {nothingToCompare ? <p className="mb-4 rounded-lg border border-border bg-raised px-4 py-3 text-sm text-muted-foreground">{t('devices.noAnalysis')}</p> : null}
              <ul className="m-0 flex list-none flex-col gap-3 p-0">
                {devices.map((d) => (
                  <DeviceRow
                    key={d.key}
                    device={d}
                    offset={offsets[d.key] ?? 0}
                    referenceName={referenceName}
                    summary={summaries.find((s) => s.key === d.key)}
                    onChange={(seconds) => setOffsets((o) => ({ ...o, [d.key]: seconds }))}
                    onRestore={() => setOffsets((o) => ({ ...o, [d.key]: d.offsetSeconds }))}
                  />
                ))}
              </ul>
              {nothingToCompare ? null : <Groups groups={groups} />}
            </>
          ) : null}
        </div>
        <div className="mt-4 flex items-center justify-between gap-3 border-t border-border pt-4">
          <div>
            {anyStored ? (
              <Button variant="ghost" disabled={saving} onClick={() => void clear()}>
                {t('devices.reset')}
              </Button>
            ) : null}
          </div>
          <div className="flex items-center gap-2">
            <Button variant="outline" onClick={() => onOpenChange(false)}>
              {t('common.cancel')}
            </Button>
            <Button variant="primary" disabled={phase !== 'ready' || saving} onClick={() => void save()} data-testid="devices-save">
              {t('devices.apply')}
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}

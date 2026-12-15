import { Check, Download, FolderOpen, Trash2, X } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { Skeleton } from '@/components/ui/skeleton';
import { Spinner } from '@/components/ui/spinner';
import { bytesToDownload, missingFreeIds, useModels, type ModelsController, type PackView } from '@/lib/models';
import { useT } from '@/lib/i18n';
import { MODELS_DOC_URL, packBytes } from '@shared/models';
import { useSlow } from '@/lib/slow';
import { cn } from '@/lib/utils';

/** The extras in three groups, by what they are for. A pack the list does not name goes to the last group. */
const GROUPS: { id: 'film' | 'photos' | 'search'; packs: string[] }[] = [
  { id: 'film', packs: ['photos', 'beats', 'speech', 'faces', 'slow-motion'] },
  { id: 'photos', packs: ['erase', 'erase-select', 'erase-hq', 'restore', 'colorize', 'upscale', 'style', 'depth'] },
  { id: 'search', packs: ['search', 'captions', 'sound-separation'] },
];

function groupsOf(views: PackView[]): { id: string; views: PackView[] }[] {
  const named = new Set(GROUPS.flatMap((g) => g.packs));
  return GROUPS.map((g, i) => ({
    id: g.id,
    views: [...g.packs.map((id) => views.find((v) => v.pack.id === id)).filter((v): v is PackView => v !== undefined), ...(i === GROUPS.length - 1 ? views.filter((v) => !named.has(v.pack.id)) : [])],
  })).filter((g) => g.views.length > 0);
}

/** The bar and the figures of the download running now. */
function ProgressLine({ models }: { models: ModelsController }): React.JSX.Element | null {
  const { t, f } = useT();
  const p = models.progress;
  const fraction = p && p.overallTotal > 0 ? p.overallDone / p.overallTotal : 0;
  return (
    <div className="space-y-1.5">
      <Progress value={fraction} label={t('models.progress')} />
      <p className="text-xs text-muted-foreground tabular" aria-live="polite">
        {p ? `${t('models.overall', { done: f.bytes(p.overallDone), total: f.bytes(p.overallTotal) })} · ${f.percent(fraction)}` : t('models.state.queued')}
      </p>
    </div>
  );
}

/** What the last download left to say: only a failure or a stop (a finished pack shows its tick). */
function Message({ models }: { models: ModelsController & { doneText: string } }): React.JSX.Element | null {
  if (models.active.length > 0 || !models.message || models.message.text === '' || (!models.message.failed && models.message.text === models.doneText)) {
    return null;
  }
  return (
    <p className={cn('text-xs', models.message.failed ? 'text-destructive' : 'text-muted-foreground')} role={models.message.failed ? 'alert' : 'status'}>
      {models.message.text}
    </p>
  );
}

function CancelButton({ models }: { models: ModelsController }): React.JSX.Element {
  const { t } = useT();
  return (
    <Button variant="secondary" disabled={models.cancelling} onClick={models.cancel}>
      <X /> {models.cancelling ? t('models.cancelling') : t('models.cancel')}
    </Button>
  );
}

function PackRow({ view, models, removing, onRemove }: { view: PackView; models: ModelsController & { doneText: string }; /** The pack being deleted now. */ removing: string | null; onRemove: (id: string, name: string) => void }): React.JSX.Element {
  const { t, f } = useT();
  const { pack } = view;
  const busy = models.active.length > 0 || removing !== null;
  const going = useSlow(removing === pack.id);
  const own = models.active.includes(pack.id);
  const left = Math.max(0, packBytes(pack) - view.bytesOnDisk);
  const needs = (pack.requires ?? []).filter((id) => models.views.find((v) => v.pack.id === id)?.status !== 'installed').map((id) => t(`models.pack.${id}.name` as 'models.pack.faces.name'));
  const installed = view.status === 'installed';
  const downloadable = pack.download !== 'none' && !installed;
  const name = t(`models.pack.${pack.id}.name` as 'models.pack.faces.name');
  const state = own ? (models.progress?.packId === pack.id && models.progress.packTotal > 0 ? t('models.state.downloading', { percent: f.percent(models.progress.packDone / models.progress.packTotal) }) : t('models.state.queued')) : installed ? t('models.state.installed') : view.status === 'partial' ? t('models.state.partial') : pack.download === 'none' ? t('models.state.notAvailable') : null;
  return (
    <li className="space-y-2 py-3" data-testid={`model-pack-${pack.id}`}>
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <div className="flex items-center gap-2 text-sm font-medium">
            {installed ? <Check className="size-4 shrink-0 text-accent-text" aria-hidden /> : null}
            {name}
          </div>
          <p className="text-xs text-muted-foreground">{t(`models.pack.${pack.id}.enables` as 'models.pack.faces.enables')}</p>
          <p className="mt-0.5 text-xs text-muted-foreground tabular">{[f.bytes(packBytes(pack)), state, pack.download === 'separate' && !installed ? t('models.separate') : null].filter(Boolean).join(' · ')}</p>
          {downloadable && needs.length > 0 ? <p className="text-xs text-muted-foreground">{t('models.needs', { names: f.list(needs) })}</p> : null}
        </div>
        {installed ? (
          <Button variant="ghost" className="shrink-0" disabled={busy} aria-label={t('models.removeLabel', { name })} onClick={() => onRemove(pack.id, name)}>
            {going ? <Spinner /> : <Trash2 />} {going ? t('models.removing') : t('models.remove')}
          </Button>
        ) : downloadable && !own ? (
          <Button variant="secondary" className="shrink-0" disabled={busy} aria-label={`${name}: ${view.status === 'partial' ? t('models.resume', { size: f.bytes(left) }) : t('models.download', { size: f.bytes(left) })}`} onClick={() => void models.start([pack.id])}>
            <Download /> {view.status === 'partial' ? t('models.resume', { size: f.bytes(left) }) : t('models.download', { size: f.bytes(left) })}
          </Button>
        ) : null}
      </div>
      {own ? <ProgressLine models={models} /> : null}
    </li>
  );
}

/** The extras (packs of AI models) for «Ajustes de Muninn»: what each one adds, its size, download and remove, and where they are kept. */
export function ModelsSection(): React.JSX.Element {
  const { t, f } = useT();
  const models = useModels();
  const free = missingFreeIds(models.views);
  const busy = models.active.length > 0;
  const [freeBytes, setFreeBytes] = useState<number | null>(null);
  const [removing, setRemoving] = useState<string | null>(null);
  const reading = !models.snapshot && !models.message;
  const slowRead = useSlow(reading);
  const readFree = useCallback(() => {
    void window.muninn.models
      .freeSpace()
      .then(setFreeBytes)
      .catch(() => setFreeBytes(null));
  }, []);
  useEffect(() => {
    if (!busy) {
      readFree();
    }
  }, [busy, models.snapshot, readFree]);
  const installedBytes = models.views.filter((v) => v.status === 'installed').reduce((n, v) => n + packBytes(v.pack), 0);
  const choose = async (): Promise<void> => {
    if (await window.muninn.pickModelsFolder()) {
      await models.refresh();
    }
  };
  const remove = async (id: string, name: string): Promise<void> => {
    // a pack can be GB in many files: the disk takes its time
    setRemoving(id);
    const r = await window.muninn.models.remove(id).catch(() => ({ ok: false, freed: 0, code: 'write' as const }));
    await models.refresh();
    setRemoving(null);
    readFree();
    if (r.ok) {
      toast.success(t('models.removed', { name }), { description: t('models.removedFreed', { size: f.bytes(r.freed) }) });
    } else {
      toast.error(t('models.removeFailed', { name }), { description: r.code === 'busy' ? t('models.error.busy') : undefined });
    }
  };
  if (reading) {
    // what is installed is not known yet: buttons to download what may be there already would be a lie
    return (
      <div className="space-y-4" data-testid="models-section" role="status" aria-busy="true">
        <p className="text-sm">{t('models.intro')}</p>
        <span className="sr-only">{t('models.loading')}</span>
        {slowRead
          ? Array.from({ length: 6 }, (_, i) => (
              <div key={i} className="flex items-start justify-between gap-3 py-3">
                <div className="flex-1 space-y-2">
                  <Skeleton className="h-4 w-40" />
                  <Skeleton className="h-3 w-3/4" />
                </div>
                <Skeleton className="h-10 w-32" />
              </div>
            ))
          : null}
      </div>
    );
  }
  const dir = models.snapshot?.dir ?? '';
  const folderName = dir.split(/[\\/]/).filter(Boolean).pop() ?? dir;
  const withDone = { ...models, doneText: t('models.done') };
  return (
    <div className="space-y-4" data-testid="models-section">
      <div className="space-y-1">
        <p className="text-sm">{t('models.intro')}</p>
        <p className="text-xs text-muted-foreground tabular" data-testid="models-space">
          {[installedBytes > 0 ? t('models.installedSize', { size: f.bytes(installedBytes) }) : t('models.noneInstalled'), freeBytes !== null ? t('models.freeSize', { size: f.bytes(freeBytes) }) : null].filter(Boolean).join(' · ')}
        </p>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        {busy ? (
          <CancelButton models={models} />
        ) : free.length > 0 ? (
          <Button variant="primary" onClick={() => void models.start(free)}>
            <Download /> {t('models.downloadAllSize', { size: f.bytes(bytesToDownload(free, models.views)) })}
          </Button>
        ) : models.snapshot ? (
          <p className="flex h-10 items-center gap-2 text-sm text-accent-text">
            <Check className="size-4" aria-hidden /> {t('models.allInstalled')}
          </p>
        ) : null}
      </div>
      <Message models={withDone} />
      {groupsOf(models.views).map((g) => (
        <section key={g.id} aria-labelledby={`models-group-${g.id}`}>
          <h3 id={`models-group-${g.id}`} className="border-b border-border pb-1.5 text-xs font-semibold uppercase tracking-wide text-muted-foreground">
            {t(`models.group.${g.id}` as 'models.group.film')}
          </h3>
          <ul className="divide-y divide-border">
            {g.views.map((view) => (
              <PackRow key={view.pack.id} view={view} models={withDone} removing={removing} onRemove={(id, name) => void remove(id, name)} />
            ))}
          </ul>
        </section>
      ))}
      <div className="space-y-2 border-t border-border pt-4">
        <p className="text-sm">{t('models.folderPlain', { name: folderName })}</p>
        <div className="flex flex-wrap gap-2">
          <Button variant="secondary" disabled={!dir} onClick={() => void window.muninn.openPath(dir)}>
            <FolderOpen /> {t('models.openFolder')}
          </Button>
          <Button variant="secondary" disabled={busy} onClick={() => void choose()}>
            {t('models.changeFolder')}
          </Button>
        </div>
        <details className="text-xs text-muted-foreground">
          <summary className="flex h-8 cursor-pointer items-center">{t('models.details')}</summary>
          <p className="break-all select-text">{t('models.folder', { dir })}</p>
          <button type="button" className="mt-1 underline underline-offset-2 hover:text-foreground" onClick={() => window.muninn.openExternal(MODELS_DOC_URL)}>
            {t('models.moreInfo')}
          </button>
        </details>
      </div>
    </div>
  );
}

/** The short card on the first-run check: one button for every extra that can be downloaded, and the way to point at a folder that has them. */
export function ModelsPrompt({ onChanged }: { onChanged: () => void }): React.JSX.Element | null {
  const { t, f } = useT();
  const models = useModels(onChanged);
  const free = missingFreeIds(models.views);
  const busy = models.active.length > 0;
  if (!models.snapshot || (free.length === 0 && !busy && !models.message)) {
    return null;
  }
  const choose = async (): Promise<void> => {
    if (await window.muninn.pickModelsFolder()) {
      await models.refresh();
      onChanged();
    }
  };
  return (
    <section className="shrink-0 space-y-3 rounded-xl border border-border bg-surface p-4" aria-labelledby="models-prompt-title" data-testid="models-prompt">
      <div>
        <h2 id="models-prompt-title" className="text-sm font-medium">
          {t('models.check.title')}
        </h2>
        <p className="mt-1 text-sm text-muted-foreground">{t('models.check.text')}</p>
      </div>
      <div className="flex flex-wrap gap-2">
        {busy ? (
          <CancelButton models={models} />
        ) : free.length > 0 ? (
          <Button variant="primary" onClick={() => void models.start(free)}>
            <Download /> {t('models.check.size', { size: f.bytes(bytesToDownload(free, models.views)) })}
          </Button>
        ) : null}
        {!busy ? (
          <Button variant="secondary" onClick={() => void choose()}>
            <FolderOpen /> {t('models.check.haveThem')}
          </Button>
        ) : null}
      </div>
      {busy ? <ProgressLine models={models} /> : <Message models={{ ...models, doneText: '' }} />}
    </section>
  );
}

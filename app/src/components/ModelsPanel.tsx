import { Download, FolderOpen, X } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Progress } from '@/components/ui/progress';
import { bytesToDownload, missingFreeIds, useModels, type ModelsController, type PackView } from '@/lib/models';
import { useT } from '@/lib/i18n';
import { MODELS_DOC_URL, packBytes } from '@shared/models';
import { cn } from '@/lib/utils';

/** The one line that says how far a download is, read out politely by screen readers. */
function ProgressLine({ models }: { models: ModelsController }): React.JSX.Element | null {
  const { t, f } = useT();
  if (models.active.length === 0) {
    return models.message ? (
      <p className={cn('text-xs', models.message.failed ? 'text-destructive' : 'text-muted-foreground')} role={models.message.failed ? 'alert' : 'status'}>
        {models.message.text}
      </p>
    ) : null;
  }
  const p = models.progress;
  const fraction = p && p.overallTotal > 0 ? p.overallDone / p.overallTotal : 0;
  return (
    <div className="space-y-1.5">
      <Progress value={fraction} label={t('models.progress')} />
      <p className="text-xs text-muted-foreground" aria-live="polite">
        {p ? `${t('models.overall', { done: f.bytes(p.overallDone), total: f.bytes(p.overallTotal) })} · ${f.percent(fraction)}` : t('models.state.queued')}
      </p>
    </div>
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

function stateText(view: PackView, models: ModelsController, t: ReturnType<typeof useT>['t'], percent: (v: number) => string): string {
  const { pack } = view;
  if (models.active.includes(pack.id)) {
    const p = models.progress;
    return p?.packId === pack.id && p.packTotal > 0 ? t('models.state.downloading', { percent: percent(p.packDone / p.packTotal) }) : t('models.state.queued');
  }
  if (pack.download === 'none' && view.status !== 'installed') {
    return t('models.state.notAvailable');
  }
  return t(`models.state.${view.status}`);
}

function PackRow({ view, models }: { view: PackView; models: ModelsController }): React.JSX.Element {
  const { t, f } = useT();
  const { pack } = view;
  const busy = models.active.length > 0;
  const own = models.active.includes(pack.id);
  const left = Math.max(0, packBytes(pack) - view.bytesOnDisk);
  const needs = (pack.requires ?? []).filter((id) => models.views.find((v) => v.pack.id === id)?.status !== 'installed').map((id) => t(`models.pack.${id}.name` as 'models.pack.faces.name'));
  const downloadable = pack.download !== 'none' && view.status !== 'installed';
  const name = t(`models.pack.${pack.id}.name` as 'models.pack.faces.name');
  return (
    <li className="space-y-1.5 py-3" data-testid={`model-pack-${pack.id}`}>
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <div className="text-sm font-medium">{name}</div>
          <p className="text-xs text-muted-foreground">{t(`models.pack.${pack.id}.enables` as 'models.pack.faces.enables')}</p>
        </div>
        <span className={cn('shrink-0 text-xs', view.status === 'installed' ? 'text-accent-text' : 'text-muted-foreground')}>{stateText(view, models, t, (v) => f.percent(v))}</span>
      </div>
      <p className="text-xs text-muted-foreground">
        {[f.bytes(packBytes(pack)), t('models.licence', { licence: pack.licence }), pack.download === 'separate' ? t('models.separate') : null].filter(Boolean).join(' · ')}
      </p>
      {downloadable && needs.length > 0 ? <p className="text-xs text-muted-foreground">{t('models.needs', { names: f.list(needs) })}</p> : null}
      {pack.download === 'none' && view.status !== 'installed' ? <p className="text-xs text-muted-foreground">{t('models.notAvailable.why')}</p> : null}
      {downloadable && !own ? (
        <Button variant="secondary" className="h-9" disabled={busy} aria-label={`${name}: ${view.status === 'partial' ? t('models.resume', { size: f.bytes(left) }) : t('models.download', { size: f.bytes(left) })}`} onClick={() => void models.start([pack.id])}>
          <Download /> {view.status === 'partial' ? t('models.resume', { size: f.bytes(left) }) : t('models.download', { size: f.bytes(left) })}
        </Button>
      ) : null}
    </li>
  );
}

/** The full list of model packs, for Settings. */
export function ModelsSection(): React.JSX.Element {
  const { t, f } = useT();
  const models = useModels();
  const free = missingFreeIds(models.views);
  const busy = models.active.length > 0;
  const choose = async (): Promise<void> => {
    if (await window.muninn.pickModelsFolder()) {
      await models.refresh();
    }
  };
  return (
    <div className="space-y-3" data-testid="models-section">
      <p className="text-xs text-muted-foreground">{t('models.intro')}</p>
      {models.snapshot ? <p className="break-all text-xs text-muted-foreground select-text">{t('models.folder', { dir: models.snapshot.dir })}</p> : null}
      <div className="flex flex-wrap gap-2">
        {busy ? (
          <CancelButton models={models} />
        ) : (
          <>
            <Button variant="primary" disabled={free.length === 0} onClick={() => void models.start(free)}>
              <Download /> {free.length > 0 ? t('models.downloadAllSize', { size: f.bytes(bytesToDownload(free, models.views)) }) : t('models.downloadAll')}
            </Button>
            <Button variant="secondary" onClick={() => void choose()}>
              <FolderOpen /> {t('models.chooseFolder')}
            </Button>
          </>
        )}
      </div>
      <ProgressLine models={models} />
      <ul className="divide-y divide-border" aria-label={t('models.title')}>
        {models.views.map((view) => (
          <PackRow key={view.pack.id} view={view} models={models} />
        ))}
      </ul>
      <button type="button" className="text-xs underline underline-offset-2 text-muted-foreground hover:text-foreground" onClick={() => window.muninn.openExternal(MODELS_DOC_URL)}>
        {t('models.moreInfo')}
      </button>
    </div>
  );
}

/** The short card on the first-run check: one button for everything that can be downloaded, and the way to pick a folder. */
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
            <FolderOpen /> {t('start.check.chooseModels')}
          </Button>
        ) : null}
      </div>
      <ProgressLine models={models} />
    </section>
  );
}


import { Check, ImageOff } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { loadStylePreviews, styleInfo, type StyleChoice, type StyleInfo } from '@/lib/artStyle';
import { useT } from '@/lib/i18n';
import { fileUrl } from '@/lib/rpc';
import { cn } from '@/lib/utils';
import { ModelOffer } from '@/components/ModelOffer';
import { useModelsRevision } from '@/lib/modelFeatures';

export interface StylePanelProps {
  /** Path of the photo the styles are painted on. */
  source: string;
  /** Small picture of the photo as it is (the first card). */
  thumb: string | null;
  style: string | null;
  amount: number;
  onStyle: (id: string | null) => void;
  onAmount: (amount: number) => void;
}

function Card({ label, selected, onClick, picture, state, testId }: { label: string; selected: boolean; onClick: () => void; picture: string | null; state: 'loading' | 'ready' | 'failed'; testId: string }): React.JSX.Element {
  const { t } = useT();
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={selected}
      aria-busy={state === 'loading'}
      data-testid={testId}
      data-state={state}
      className={cn(
        'group flex min-w-0 flex-col gap-1.5 rounded-xl p-1 text-left outline-none transition-colors focus-visible:ring-2 focus-visible:ring-accent',
        selected ? 'bg-accent/15' : 'hover:bg-raised',
      )}
    >
      <span className={cn('relative block aspect-[4/3] w-full overflow-hidden rounded-lg bg-raised ring-1', selected ? 'ring-2 ring-accent' : 'ring-border')}>
        {state === 'loading' ? <Skeleton className="absolute inset-0" /> : null}
        {state === 'failed' ? (
          <span className="absolute inset-0 flex items-center justify-center text-muted-foreground">
            <ImageOff className="size-5" aria-label={t('tools.style.failedTile')} />
          </span>
        ) : null}
        {picture && state === 'ready' ? <img src={fileUrl(picture)} alt="" draggable={false} className="absolute inset-0 size-full object-cover transition-transform duration-200 group-hover:scale-[1.03]" /> : null}
        {selected ? (
          <span className="absolute right-1.5 top-1.5 flex size-5 items-center justify-center rounded-full bg-accent text-accent-foreground shadow">
            <Check className="size-3.5" />
          </span>
        ) : null}
      </span>
      <span className={cn('truncate px-0.5 text-xs', selected ? 'font-medium text-foreground' : 'text-muted-foreground')}>{label || <Skeleton className="my-0.5 h-3 w-2/3 rounded" />}</span>
    </button>
  );
}

/** "Estilo artístico": each style shown on the user's own photo, a strength slider and "Quitar". Only for photos; the server paints it when the photo is prepared, so the preview and the export agree. */
export function StylePanel({ source, thumb, style, amount, onStyle, onAmount }: StylePanelProps): React.JSX.Element {
  const { t } = useT();
  const [info, setInfo] = useState<StyleInfo | null>(null);
  const [infoFailed, setInfoFailed] = useState(false);
  const [pictures, setPictures] = useState<Record<string, string | null>>({});
  const [live, setLive] = useState(amount);
  useEffect(() => setLive(amount), [amount]);

  const models = useModelsRevision();
  useEffect(() => {
    let alive = true;
    // asked again after a download: the styles may have just arrived
    void styleInfo(models > 0)
      .then((i) => {
        if (alive) {
          setInfoFailed(false);
          setInfo(i);
        }
      })
      .catch(() => alive && setInfoFailed(true));
    return () => {
      alive = false;
    };
  }, [models]);

  useEffect(() => {
    setPictures({});
    if (!info?.available) {
      return;
    }
    let alive = true;
    const ids = info.styles.filter((s) => s.available).map((s) => s.id);
    // the chosen style first, so what the photo already has shows up at once
    const ordered = style && ids.includes(style) ? [style, ...ids.filter((i) => i !== style)] : ids;
    void loadStylePreviews(source, ordered, (id, path) => alive && setPictures((p) => ({ ...p, [id]: path })), () => alive);
    return () => {
      alive = false;
    };
    // The pictures depend on the photo and on which styles exist, not on the one chosen.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [source, info]);

  if (infoFailed || (info && !info.available)) {
    return (
      <ModelOffer pack="style" className="space-y-2 rounded-lg bg-raised p-2.5" testId="style-missing" />
    );
  }

  const styles: StyleChoice[] = info?.styles.filter((s) => s.available) ?? [];
  const stateOf = (id: string): 'loading' | 'ready' | 'failed' => (id in pictures ? (pictures[id] ? 'ready' : 'failed') : 'loading');
  return (
    <div className="space-y-3" data-testid="style-panel">
      <div className="grid grid-cols-2 gap-1" role="group" aria-label={t('tools.style.styles')}>
        <Card label={t('tools.style.none')} selected={!style} onClick={() => onStyle(null)} picture={thumb} state={thumb ? 'ready' : 'loading'} testId="style-card-none" />
        {info
          ? styles.map((s) => <Card key={s.id} label={s.label} selected={style === s.id} onClick={() => onStyle(s.id)} picture={pictures[s.id] ?? null} state={stateOf(s.id)} testId={`style-card-${s.id}`} />)
          : [0, 1, 2, 3].map((i) => <Card key={i} label="" selected={false} onClick={() => undefined} picture={null} state="loading" testId={`style-card-wait-${i}`} />)}
      </div>
      {style ? (
        <>
          <div className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
            <span className="text-sm text-muted-foreground">{t('tools.style.strength')}</span>
            <Slider aria-label={t('tools.style.strengthLabel')} min={0.1} max={1} step={0.05} value={[live]} onValueChange={([v]) => v !== undefined && setLive(v)} onValueCommit={([v]) => v !== undefined && onAmount(v)} />
            <span className="text-right text-xs tabular" data-testid="style-amount">
              {Math.round(live * 100)}
            </span>
          </div>
          <div className="flex items-center justify-between gap-2">
            <p className="min-w-0 text-xs text-muted-foreground">{t('tools.style.previewDelay', { hint: styles.find((s) => s.id === style)?.hint ?? '' })}</p>
            <Button variant="ghost" className="h-9 shrink-0" onClick={() => onStyle(null)} data-testid="style-remove">
              {t('tools.style.remove')}
            </Button>
          </div>
        </>
      ) : (
        <p className="text-xs text-muted-foreground">{t('tools.style.intro')}</p>
      )}
    </div>
  );
}

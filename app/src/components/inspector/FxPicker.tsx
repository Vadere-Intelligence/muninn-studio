import { FileUp, Trash2 } from 'lucide-react';
import { FX_BY_ID, FX_FAMILIES, FX_LIST, type FxDef, type Look } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Slider } from '@/components/ui/slider';
import type { LookPreviewer } from '@/lib/lookPreview';
import { importShader, removeShader, useUserShaders } from '@/lib/shaders';
import { cn } from '@/lib/utils';
import { useT } from '@/lib/i18n';
import { dataLabel } from '@/lib/dataLabels';

const MINE = '__mine'; // internal id of the family of imported effects (its name comes from the catalogue)

function FxTile({ label, look, previewer, selected, onPick, testId }: { label: string; look: Look | null; previewer: LookPreviewer; selected: boolean; onPick: () => void; testId?: string }): React.JSX.Element {
  const canvas = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const ctx = canvas.current?.getContext('2d');
    if (ctx) {
      void previewer.draw(look, ctx);
    }
  }, [previewer, look]);
  return (
    <button
      type="button"
      onClick={onPick}
      aria-pressed={selected}
      aria-label={label}
      data-testid={testId}
      className={cn('group relative block overflow-hidden rounded-lg bg-raised outline-offset-2 transition-shadow', selected ? 'shadow-[0_0_0_2px_var(--accent)]' : 'hover:shadow-[0_0_0_1.5px_var(--muted-foreground)]')}
    >
      <canvas ref={canvas} width={168} height={94} className="block aspect-video w-full" />
      <span className="absolute inset-x-0 bottom-0 truncate bg-gradient-to-t from-black/80 via-black/45 to-transparent px-1.5 pb-1 pt-4 text-left text-[11px] leading-tight text-white">{label}</span>
    </button>
  );
}

/** "Efectos de imagen": a family row and a grid of live thumbnails of the current photo, one amount slider, and the imported effects ("Mis efectos"). */
export function FxPicker({ look, scope, previewer, onCommit, onLive }: { look: Look | null; scope: 'clip' | 'film'; previewer: LookPreviewer | null; onCommit: (patch: Partial<Look>) => void; onLive: (patch: Partial<Look>) => void }): React.JSX.Element {
  const { t } = useT();
  const mine = useUserShaders('effect');
  const current = look?.fx && look.fx !== 'none' ? look.fx : null;
  const currentDef: FxDef | undefined = current ? FX_BY_ID.get(current) : undefined;
  const [family, setFamily] = useState<string>(() => currentDef?.family ?? 'Color');
  const families = [...FX_FAMILIES, MINE];
  const familyName = (id: string): string => (id === MINE ? t('inspector.fx.mine') : dataLabel('effectFamily', id, id));
  const items: { id: string; label: string; amount: number }[] = family === MINE ? mine.map((m) => ({ id: m.id, label: m.label, amount: 1 })) : FX_LIST.filter((fx) => fx.family === family).map((fx) => ({ id: fx.id, label: dataLabel('effect', fx.id, fx.label), amount: fx.amount }));
  const amount = look?.fxAmount ?? currentDef?.amount ?? 1;
  const mineCurrent = current ? mine.find((m) => m.id === current) : undefined;

  const importOne = (): void => {
    void importShader()
      .then((shader) => {
        if (shader) {
          setFamily(shader.kind === 'effect' ? MINE : family);
          toast.success(shader.kind === 'effect' ? t('inspector.fx.imported') : t('inspector.fx.transitionImported'), { description: shader.kind === 'effect' ? t('inspector.fx.inMine', { name: shader.label }) : t('inspector.fx.inTransitions', { name: shader.label }) });
        }
      })
      .catch((e: unknown) => toast.error(t('inspector.fx.importFailed'), { description: e instanceof Error ? e.message : String(e) }));
  };

  return (
    <div className="space-y-3" data-testid="fx-picker">
      <div className="flex flex-wrap gap-1.5" role="tablist" aria-label={t('inspector.fx.families')}>
        {families.map((fam) => (
          <button
            key={fam}
            type="button"
            role="tab"
            aria-selected={family === fam}
            onClick={() => setFamily(fam)}
            className={cn('h-8 rounded-full px-3 text-xs font-medium transition-colors', family === fam ? 'bg-accent text-accent-foreground' : 'bg-raised text-muted-foreground hover:text-foreground')}
          >
            {familyName(fam)}
          </button>
        ))}
      </div>
      {previewer ? (
        <div className="grid grid-cols-3 gap-1.5" role="group" aria-label={t('inspector.fx.effectsOf', { family: familyName(family) })}>
          {family !== MINE || mine.length > 0 ? <FxTile label={t('inspector.fx.none')} look={null} previewer={previewer} selected={!current} onPick={() => onCommit({ fx: scope === 'clip' ? 'none' : null, fxAmount: null })} /> : null}
          {items.map((it) => (
            <FxTile key={it.id} label={it.label} look={{ fx: it.id, fxAmount: it.amount }} previewer={previewer} selected={current === it.id} onPick={() => onCommit({ fx: it.id, fxAmount: it.amount })} testId={`fx-${it.id}`} />
          ))}
        </div>
      ) : null}
      {family === MINE && mine.length === 0 ? <p className="rounded-lg bg-raised/60 p-3 text-xs text-muted-foreground">{t('inspector.fx.mineEmpty')}</p> : null}
      {current ? (
        <div className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
          <span className="text-sm text-muted-foreground">{t('inspector.fx.amount')}</span>
          <Slider aria-label={t('inspector.fx.amountOfEffect')} min={0} max={1} step={0.02} value={[amount]} onValueChange={([v]) => v !== undefined && onLive({ fxAmount: v })} onValueCommit={([v]) => v !== undefined && onCommit({ fxAmount: v })} />
          <span className="text-right text-xs tabular">{Math.round(amount * 100)}</span>
        </div>
      ) : null}
      <div className="flex items-center gap-2">
        <Button variant="secondary" className="h-9" onClick={importOne} data-testid="import-effect">
          <FileUp /> {t('inspector.fx.import')}
        </Button>
        {mineCurrent ? (
          <Button
            variant="ghost"
            className="h-9"
            onClick={() => {
              void removeShader(mineCurrent.id).then(() => onCommit({ fx: scope === 'clip' ? 'none' : null, fxAmount: null }));
            }}
          >
            <Trash2 /> {t('inspector.fx.removeFromMine')}
          </Button>
        ) : null}
      </div>
    </div>
  );
}

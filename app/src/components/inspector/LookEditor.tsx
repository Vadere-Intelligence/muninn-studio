import { Blend, ChevronDown, Columns2, Eye, EyeOff, Frame, ImagePlus, Palette, RotateCcw, RotateCw, Sparkles, Wand2, X } from 'lucide-react';
import { Collapsible } from 'radix-ui';
import { FRAMES, LEAKS, PRESETS, type Look, type LookFrameStyle, type PlanLut, type RedEyeSpot, type RestoreMode } from 'muninn-renderer';
import * as React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { CurveEditor } from '@/components/inspector/CurveEditor';
import { GradingPanel } from '@/components/inspector/GradingPanel';
import { HslPanel } from '@/components/inspector/HslPanel';
import { BackdropPanel } from '@/components/inspector/BackdropPanel';
import { MaskPanel } from '@/components/inspector/MaskPanel';
import { PerspectivePanel } from '@/components/inspector/PerspectivePanel';
import { StylePanel } from '@/components/inspector/StylePanel';
import { DEFAULT_STYLE_AMOUNT, chooseStyle, styleAmountPatch } from '@/lib/artStyle';
import { ColorizePanel, type ColorInfo } from '@/components/inspector/ColorizePanel';
import { FxPicker } from '@/components/inspector/FxPicker';
import { Section } from '@/components/inspector/parts';
import { EraseEditor } from '@/components/inspector/EraseEditor';
import { HistogramPanel } from '@/components/inspector/HistogramPanel';
import { RetouchPanel } from '@/components/inspector/RetouchPanel';
import { RedEyeEditor, type EyeCandidate } from '@/components/inspector/RedEyeEditor';
import { RestorePanel, type RestorePair } from '@/components/inspector/RestorePanel';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Tip } from '@/components/ui/tooltip';
import { developState } from '@/lib/develop';
import { baseName } from '@/lib/format';
import { EFFECT_SLIDERS, FINE_SLIDERS, hasLook, patchLook, sliderText, tidyLook, type LookSliderDef } from '@/lib/look';
import { LookPreviewer } from '@/lib/lookPreview';
import { setCompareStep, useCompareStep, useSplitView } from '@/lib/splitView';
import type { Rect } from '@/lib/types';
import { cn } from '@/lib/utils';
import { dataLabel } from '@/lib/dataLabels';
import { t, useT } from '@/lib/i18n';
import { ModelOffer } from '@/components/ModelOffer';

export interface LookEditorProps {
  scope: 'clip' | 'film';
  /** Which group of tools to show (the photo panel splits them over tabs). `all` is the whole editor, as film settings and multi-selection use it. */
  part?: 'all' | 'aspect' | 'crop' | 'more';
  /** A video clip: only the colour tools that make sense on moving pictures. */
  video?: boolean;
  /** "Igualar tonos": evens out light and colour between neighbouring photos (shown when given). */
  onMatch?: () => void;
  /** The committed look. */
  look: Look | null;
  thumb: string | null;
  luts: Record<string, PlanLut> | null | undefined;
  /** The picture's pixel aspect (width / height) before rotating; used by the crop editor. */
  aspect?: number;
  onCommit: (next: Look | null) => void;
  /** While a slider is being dragged. */
  onLive: (next: Look | null) => void;
  onCompare: (on: boolean) => void;
  /** Editor-only view helpers: red overlay over a local mask (its id) and the before / after divider (0..1, null = off). */
  onView?: (v: { maskOverlay?: string | null; split?: number | null }) => void;
  onAuto: () => void;
  onImportLut: () => void;
  /** Clip only: the photo is smaller than the film's frame needs. */
  smallPhoto?: { width: number; height: number; available: boolean } | null;
  /** Clip only: the film-wide look the photo is drawn under (the histogram measures the picture as the film shows it). */
  filmLook?: Look | null;
  /** Clip only: the film's picture size (the retouching preview is made at the size the export uses for it). */
  output?: { width: number; height: number };
  /** Clip only: path of the photo (for the red-eye editor) and what the server found in it (faces, eyes, red pupils). */
  source?: string;
  faces?: FaceInfo | null;
  /** Clip only: before / after of the restoration of this photo. */
  onRestorePreview?: (mode: RestoreMode, amount: number) => Promise<RestorePair>;
  /** Clip only: is the photo black and white or sepia (so "Colorear" is suggested), and is the model installed. */
  colorInfo?: ColorInfo | null;
  /** Clip only: before / after of the colour (restoration included) at a strength. */
  onColorPreview?: (amount: number) => Promise<RestorePair>;
}

export interface FaceInfo {
  available: boolean;
  faces: number;
  eyes: EyeCandidate[];
  spots: RedEyeSpot[];
}

function Fold({ title, hint, open, onOpenChange, badge, children }: { title: string; hint?: string; open?: boolean; onOpenChange?: (o: boolean) => void; badge?: boolean; children: React.ReactNode }): React.JSX.Element {
  const { t } = useT();
  return (
    <Collapsible.Root open={open} onOpenChange={onOpenChange} className="border-t border-border pt-1">
      <Collapsible.Trigger className="group flex h-10 w-full items-center justify-between gap-2 text-sm font-medium hover:text-accent-text">
        <span className="flex items-center gap-2">
          {title}
          {badge ? <span className="size-1.5 rounded-full bg-accent" aria-label={t('inspector.look.changed')} /> : null}
        </span>
        <ChevronDown className="size-4 text-muted-foreground transition-transform group-data-[state=open]:rotate-180" />
      </Collapsible.Trigger>
      <Collapsible.Content className="space-y-3 pb-3 pt-1">
        {hint ? <p className="-mt-1 text-xs text-muted-foreground">{hint}</p> : null}
        {children}
      </Collapsible.Content>
    </Collapsible.Root>
  );
}

function Tweak({ def, value, onLive, onCommit }: { def: LookSliderDef; value: number; onLive: (v: number) => void; onCommit: (v: number) => void }): React.JSX.Element {
  const { t } = useT();
  const zero = def.min < 0 ? 0 : 0;
  return (
    <div className="grid grid-cols-[6.5rem_1fr_2.5rem] items-center gap-2">
      <button type="button" className="truncate text-left text-sm text-muted-foreground hover:text-foreground" onDoubleClick={() => onCommit(zero)} title={t('inspector.develop.resetHint')}>
        {def.label}
      </button>
      <Slider aria-label={def.label} min={def.min} max={def.max} step={def.step} value={[value]} onValueChange={([v]) => v !== undefined && onLive(v)} onValueCommit={([v]) => v !== undefined && onCommit(v)} />
      <span className={cn('text-right text-xs tabular', value === 0 ? 'text-muted-foreground' : 'text-foreground')}>{sliderText(def, value)}</span>
    </div>
  );
}

function Chip({ active, onClick, children, label }: { active: boolean; onClick: () => void; children: React.ReactNode; label?: string }): React.JSX.Element {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={active}
      aria-label={label}
      className={cn('h-8 rounded-full px-3 text-xs font-medium transition-colors', active ? 'bg-accent text-accent-foreground' : 'bg-raised text-muted-foreground hover:text-foreground')}
    >
      {children}
    </button>
  );
}

function PresetTile({ label, look, previewer, selected, onPick }: { label: string; look: Look | null; previewer: LookPreviewer; selected: boolean; onPick: () => void }): React.JSX.Element {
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
      className={cn('group relative block overflow-hidden rounded-lg bg-raised outline-offset-2 transition-shadow', selected ? 'shadow-[0_0_0_2px_var(--accent)]' : 'hover:shadow-[0_0_0_1.5px_var(--muted-foreground)]')}
    >
      <canvas ref={canvas} width={168} height={94} className="block aspect-video w-full" />
      <span className="absolute inset-x-0 bottom-0 truncate bg-gradient-to-t from-black/80 via-black/45 to-transparent px-1.5 pb-1 pt-4 text-left text-[11px] leading-tight text-white">{label}</span>
    </button>
  );
}

// ---- crop and straighten ----

type Handle = 'move' | 'nw' | 'ne' | 'sw' | 'se';
const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));
const FULL: Rect = { x: 0, y: 0, w: 1, h: 1 };

function dragRect(start: Rect, handle: Handle, dx: number, dy: number): Rect {
  const MIN = 0.08;
  if (handle === 'move') {
    return { ...start, x: clamp(start.x + dx, 0, 1 - start.w), y: clamp(start.y + dy, 0, 1 - start.h) };
  }
  let { x, y, w, h } = start;
  if (handle === 'nw' || handle === 'sw') {
    const nx = clamp(x + dx, 0, x + w - MIN);
    w += x - nx;
    x = nx;
  } else {
    w = clamp(w + dx, MIN, 1 - x);
  }
  if (handle === 'nw' || handle === 'ne') {
    const ny = clamp(y + dy, 0, y + h - MIN);
    h += y - ny;
    y = ny;
  } else {
    h = clamp(h + dy, MIN, 1 - y);
  }
  return { x, y, w, h };
}

/** The biggest centred crop with a picture aspect `target`, in a frame of aspect `frame` (both width / height). */
export function aspectCrop(target: number, frame: number): Rect {
  const w = Math.min(1, target / frame);
  const h = Math.min(1, frame / target);
  return { x: (1 - w) / 2, y: (1 - h) / 2, w, h };
}

function CropEditor({ thumb, luts, frameAspect, look, onChange }: { thumb: string; luts: LookEditorProps['luts']; frameAspect: number; look: Look | null; onChange: (crop: Rect | null) => void }): React.JSX.Element {
  const { t } = useT();
  const box = useRef<HTMLDivElement>(null);
  const canvas = useRef<HTMLCanvasElement>(null);
  const [draft, setDraft] = useState<Rect | null>(null);
  const crop = draft ?? look?.crop ?? FULL;
  const act = useRef<{ handle: Handle; x: number; y: number; start: Rect } | null>(null);
  const geometry = useMemo<Look>(() => ({ rotate: look?.rotate ?? 0, straighten: look?.straighten ?? 0, perspective: look?.perspective ?? null }), [look?.rotate, look?.straighten, look?.perspective]);
  const previewer = useMemo(() => new LookPreviewer(thumb, luts, 312, Math.round(312 / frameAspect)), [thumb, luts, frameAspect]);
  useEffect(() => () => previewer.dispose(), [previewer]);
  useEffect(() => {
    const ctx = canvas.current?.getContext('2d');
    if (ctx) {
      void previewer.draw(geometry, ctx);
    }
  }, [previewer, geometry]);

  const begin = (handle: Handle) => (e: React.PointerEvent): void => {
    e.stopPropagation();
    e.currentTarget.setPointerCapture(e.pointerId);
    act.current = { handle, x: e.clientX, y: e.clientY, start: crop };
  };
  const move = (e: React.PointerEvent): void => {
    const a = act.current;
    const r = box.current?.getBoundingClientRect();
    if (a && r) {
      setDraft(dragRect(a.start, a.handle, (e.clientX - a.x) / r.width, (e.clientY - a.y) / r.height));
    }
  };
  const end = (): void => {
    if (act.current && draft) {
      onChange(draft.w > 0.97 && draft.h > 0.97 ? null : draft);
    }
    act.current = null;
    setDraft(null);
  };
  const pct = (r: Rect): React.CSSProperties => ({ left: `${r.x * 100}%`, top: `${r.y * 100}%`, width: `${r.w * 100}%`, height: `${r.h * 100}%` });
  const corner = 'absolute size-3.5 rounded-sm border-2 border-accent bg-background';
  const ratios: { label: string; value: number }[] = [
    { label: '16:9', value: 16 / 9 },
    { label: '4:3', value: 4 / 3 },
    { label: '3:2', value: 3 / 2 },
    { label: '1:1', value: 1 },
    { label: '9:16', value: 9 / 16 },
  ];
  return (
    <div className="space-y-2.5">
      <div ref={box} className="relative w-full touch-none select-none overflow-hidden rounded-xl bg-black ring-1 ring-border" style={{ aspectRatio: String(frameAspect) }} onPointerMove={move} onPointerUp={end} onPointerCancel={end}>
        <canvas ref={canvas} width={312} height={Math.round(312 / frameAspect)} className="absolute inset-0 size-full" />
        <div className="pointer-events-none absolute inset-0 bg-black/55" style={{ clipPath: `polygon(0 0, 100% 0, 100% 100%, 0 100%, 0 0, ${crop.x * 100}% ${crop.y * 100}%, ${crop.x * 100}% ${(crop.y + crop.h) * 100}%, ${(crop.x + crop.w) * 100}% ${(crop.y + crop.h) * 100}%, ${(crop.x + crop.w) * 100}% ${crop.y * 100}%, ${crop.x * 100}% ${crop.y * 100}%)` }} />
        <div className="absolute cursor-move rounded-sm border-2 border-accent" style={pct(crop)} onPointerDown={begin('move')} role="presentation">
          <span className={cn(corner, '-left-2 -top-2 cursor-nwse-resize')} onPointerDown={begin('nw')} />
          <span className={cn(corner, '-right-2 -top-2 cursor-nesw-resize')} onPointerDown={begin('ne')} />
          <span className={cn(corner, '-bottom-2 -left-2 cursor-nesw-resize')} onPointerDown={begin('sw')} />
          <span className={cn(corner, '-bottom-2 -right-2 cursor-nwse-resize')} onPointerDown={begin('se')} />
        </div>
      </div>
      <div className="flex flex-wrap gap-1.5">
        <Chip active={!look?.crop} onClick={() => onChange(null)}>
          {t('inspector.look.cropWhole')}
        </Chip>
        {ratios.map((r) => (
          <Chip key={r.label} active={false} onClick={() => onChange(aspectCrop(r.value, frameAspect))}>
            {r.label}
          </Chip>
        ))}
      </div>
    </div>
  );
}

const mattes = (): { label: string; color: string | null }[] => [
  { label: t('inspector.look.matte.white'), color: null },
  { label: t('inspector.look.matte.cream'), color: '#f1e8d4' },
  { label: t('inspector.look.matte.grey'), color: '#9aa1b3' },
  { label: t('inspector.look.matte.black'), color: '#111111' },
];

/** The whole "Aspecto" editor: filters as thumbnails first, everything else behind folds. Used for one photo, several photos and the whole film. */
export function LookEditor({ scope, part = 'all', video = false, onMatch, look, thumb, luts, aspect = 4 / 3, onCommit, onLive, onCompare, onView, onAuto, onImportLut, smallPhoto, output, filmLook, source, faces, onRestorePreview, colorInfo, onColorPreview }: LookEditorProps): React.JSX.Element {
  const { t } = useT();
  const [draft, setDraft] = useState<Look | null>(look);
  useEffect(() => setDraft(look), [look]);
  const previewer = useMemo(() => (thumb ? new LookPreviewer(thumb, luts) : null), [thumb, luts]);
  useEffect(() => () => previewer?.dispose(), [previewer]);
  const [fold, setFold] = useState<Record<string, boolean>>({});
  const toggleFold = (k: string) => (o: boolean) => setFold((prev) => ({ ...prev, [k]: o }));
  const [marking, setMarking] = useState(false);
  const [allFilters, setAllFilters] = useState(false);
  // the divider is shared with the handle drawn over the picture (preview and big editor), so both move the same line
  const [split, setSplit] = useSplitView();
  // a step of the history compared with the divider: «Antes / después» (the whole look) is not on then
  const comparingStep = useCompareStep() !== null;
  const wholeSplit = comparingStep ? null : split;
  const ownsSplit = part === 'aspect' || part === 'all';
  const viewRef = useRef<{ maskOverlay?: string | null; split?: number | null }>({});
  const setView = useCallback(
    (patch: { maskOverlay?: string | null; split?: number | null }) => {
      viewRef.current = { ...viewRef.current, ...patch };
      onView?.(viewRef.current);
    },
    [onView],
  );
  const setOverlay = useCallback((id: string | null) => setView({ maskOverlay: id }), [setView]);
  useEffect(() => {
    if (ownsSplit) {
      setView({ split });
    }
  }, [split, setView, ownsSplit]);
  useEffect(
    () => () => {
      viewRef.current = {};
      onView?.({ maskOverlay: null, split: null });
      if (ownsSplit) {
        setSplit(null);
      }
    },
    [onView, ownsSplit, setSplit],
  );
  // Hold the backslash key to see the photo as it was (the same as holding "Antes").
  useEffect(() => {
    if (part !== 'aspect' && part !== 'all') {
      return;
    }
    const isBackslash = (e: KeyboardEvent): boolean => e.key === '\\' && !(e.target instanceof HTMLInputElement) && !(e.target instanceof HTMLTextAreaElement);
    const down = (e: KeyboardEvent): void => {
      if (isBackslash(e) && !e.repeat) {
        onCompare(false);
      }
    };
    const up = (e: KeyboardEvent): void => {
      if (isBackslash(e)) {
        onCompare(true);
      }
    };
    window.addEventListener('keydown', down);
    window.addEventListener('keyup', up);
    return () => {
      window.removeEventListener('keydown', down);
      window.removeEventListener('keyup', up);
    };
  }, [part, onCompare]);
  const showAspect = part === 'all' || part === 'aspect';
  const showCrop = part === 'all' || part === 'crop';
  const showMore = part === 'all' || part === 'more';

  const commit = (patch: Partial<Look>): void => {
    const next = patchLook(draft, patch);
    setDraft(next);
    onCommit(next);
  };
  const live = (patch: Partial<Look>): void => {
    const next = patchLook(draft, patch);
    setDraft(next);
    onLive(next);
  };
  const num = (k: keyof Look): number => (typeof draft?.[k] === 'number' ? (draft[k] as number) : 0);
  const preset = draft?.preset && draft.preset !== 'none' ? draft.preset : null;
  const frame = draft?.frame ?? null;
  const dev = developState(draft);
  const pictureAspect = aspect > 0 ? aspect : 4 / 3;
  const fineChanged = FINE_SLIDERS.some((s) => num(s.key) !== 0);
  const effectsChanged = EFFECT_SLIDERS.some((s) => num(s.key) !== 0) || !!draft?.leak;
  const rotate = (draft?.rotate ?? 0) % 360;
  const odd = (rotate / 90) % 2 !== 0;
  const frameAspect = odd ? 1 / aspect : aspect;
  // The film-wide editor starts with a short row of filters (the chosen one always among them); the full list is one click away.
  const collapsedFilters = scope === 'film' && !allFilters && PRESETS.length > 5;
  const firstFive = PRESETS.slice(0, 5);
  const picked = preset ? PRESETS.find((q) => q.id === preset) : undefined;
  const shownPresets = collapsedFilters ? (picked && !firstFive.includes(picked) ? [...firstFive.slice(0, 4), picked] : firstFive) : PRESETS;
  const lutName = draft?.lut ? baseName(draft.lut) : null;

  return (
    <div className="space-y-3" data-testid="look-editor">
      {showAspect ? (
      <div className="flex flex-wrap items-center gap-2">
        <h3 className="mr-auto text-sm font-medium">{part === 'aspect' ? t('inspector.look.filtersAndLight') : scope === 'film' ? t('inspector.look.wholeFilm') : t('inspector.look.title')}</h3>
        {video ? null : (
        <Tip label={t('inspector.look.autoTip')}>
          <Button variant="secondary" className="h-9 px-3" onClick={onAuto} data-testid="look-auto">
            <Wand2 /> {t('inspector.look.auto')}
          </Button>
        </Tip>
        )}
        <Tip label={t('inspector.look.beforeTip')}>
          <Button
            variant="secondary"
            className="h-9 px-3"
            data-testid="look-compare"
            onPointerDown={(e) => {
              e.currentTarget.setPointerCapture(e.pointerId);
              onCompare(false);
            }}
            onPointerUp={() => onCompare(true)}
            onPointerCancel={() => onCompare(true)}
            onKeyDown={(e) => (e.key === ' ' || e.key === 'Enter') && onCompare(false)}
            onKeyUp={() => onCompare(true)}
          >
            <Eye /> {t('inspector.look.before')}
          </Button>
        </Tip>
        <Tip label={t('inspector.look.splitTip')}>
          <Button
            variant={wholeSplit === null ? 'secondary' : 'primary'}
            className="h-9 px-3"
            aria-pressed={wholeSplit !== null}
            onClick={() => {
              if (wholeSplit === null) {
                // from a step comparison to the whole look: the step comparison ends, the line stays where it was
                setCompareStep(null);
                setSplit((s) => s ?? 0.5);
              } else {
                setSplit(null);
              }
            }}
            data-testid="look-split"
          >
            <Columns2 /> {t('inspector.look.split')}
          </Button>
        </Tip>
      </div>
      ) : null}
      {showAspect && wholeSplit !== null && split !== null ? <Tweak def={{ key: 'intensity', label: t('inspector.look.divider'), min: 0.02, max: 1, step: 0.01 }} value={split} onLive={setSplit} onCommit={setSplit} /> : null}

      {showAspect && onMatch && !video ? (
        <div className="flex items-center gap-3 rounded-lg bg-raised/60 p-2.5" data-testid="look-match-row">
          <p className="min-w-0 flex-1 text-xs text-muted-foreground">{scope === 'film' ? t('inspector.look.matchFilm') : t('inspector.look.matchGroup')}</p>
          <Tip label={t('inspector.look.matchTip')}>
            <Button variant="secondary" className="h-9 px-3" onClick={onMatch} data-testid="look-match">
              <Blend /> {t('inspector.look.match')}
            </Button>
          </Tip>
        </div>
      ) : null}

      {showAspect && scope === 'clip' && faces && faces.spots.length > 0 && (draft?.redEye?.length ?? 0) === 0 ? (
        <div className="flex items-center gap-2 rounded-lg bg-accent/10 p-2.5" data-testid="redeye-suggestion">
          <EyeOff className="size-4 shrink-0 text-accent-text" />
          <p className="min-w-0 flex-1 text-xs text-foreground">{t('inspector.look.redEyeSeen')}</p>
          <Button className="h-8 px-3 text-xs" onClick={() => commit({ redEye: faces.spots })} data-testid="redeye-auto">
            {t('inspector.look.removeRedEye')}
          </Button>
        </div>
      ) : null}

      {showAspect && scope === 'clip' && colorInfo?.available && colorInfo.info.suggest && !draft?.colorize ? (
        <div className="flex items-center gap-2 rounded-lg bg-accent/10 p-2.5" data-testid="colorize-suggestion">
          <Palette className="size-4 shrink-0 text-accent-text" />
          <p className="min-w-0 flex-1 text-xs text-foreground">{colorInfo.info.kind === 'tinted' ? t('inspector.look.looksSepia') : t('inspector.look.looksBw')}</p>
          <Button className="h-8 px-3 text-xs" onClick={() => commit({ colorize: true })} data-testid="colorize-auto">
            {t('inspector.look.colourise')}
          </Button>
        </div>
      ) : null}

      {showAspect && previewer ? (
        <div className="space-y-2">
          <div className="grid grid-cols-3 gap-1.5" role="group" aria-label={t('inspector.look.filters')}>
            <PresetTile label={t('inspector.look.original')} look={null} previewer={previewer} selected={!preset} onPick={() => commit({ preset: scope === 'clip' ? 'none' : null, intensity: null })} />
            {shownPresets.map((p) => (
              <PresetTile key={p.id} label={dataLabel('preset', p.id, p.label)} look={{ preset: p.id }} previewer={previewer} selected={preset === p.id} onPick={() => commit({ preset: p.id, intensity: draft?.intensity ?? null })} />
            ))}
          </div>
          {collapsedFilters ? (
            <Button variant="ghost" className="h-9 w-full" onClick={() => setAllFilters(true)} data-testid="look-all-filters">
              {t('inspector.look.allFilters')}
            </Button>
          ) : null}
        </div>
      ) : null}
      {showAspect && preset ? (
        <Tweak def={{ key: 'intensity', label: t('inspector.look.intensity'), min: 0, max: 1, step: 0.02 }} value={draft?.intensity ?? 1} onLive={(v) => live({ intensity: v })} onCommit={(v) => commit({ intensity: v })} />
      ) : null}

      {showAspect ? (
      <>
      {scope === 'clip' && !video && thumb ? (
        <Fold title={t('inspector.look.histogram')} hint={t('inspector.look.histogramHint')} open={fold.histogram} onOpenChange={toggleFold('histogram')}>
          {fold.histogram ? <HistogramPanel thumb={thumb} luts={luts} look={draft} filmLook={filmLook} aspect={pictureAspect} /> : null}
        </Fold>
      ) : null}
      <Fold title={t('inspector.look.fine')} hint={t('inspector.look.fineHint')} open={fold.fine} onOpenChange={toggleFold('fine')} badge={fineChanged}>
        {FINE_SLIDERS.map((s) => (
          <Tweak key={s.key} def={s} value={num(s.key)} onLive={(v) => live({ [s.key]: v })} onCommit={(v) => commit({ [s.key]: v })} />
        ))}
        <Button variant="ghost" className="h-9" disabled={!fineChanged} onClick={() => commit(Object.fromEntries(FINE_SLIDERS.map((s) => [s.key, null])))}>
          {t('inspector.look.resetFine')}
        </Button>
      </Fold>

      <Fold title={t('inspector.look.curve')} hint={t('inspector.look.curveHint')} open={fold.curve} onOpenChange={toggleFold('curve')} badge={dev.curve}>
        <CurveEditor curve={draft?.curve} onLive={(c) => live({ curve: c })} onCommit={(c) => commit({ curve: c })} />
        <Button variant="ghost" className="h-9" disabled={!dev.curve} onClick={() => commit({ curve: null })}>
          {t('inspector.look.resetCurve')}
        </Button>
      </Fold>

      <Fold title={t('inspector.look.colour')} hint={t('inspector.look.colourHint')} open={fold.color} onOpenChange={toggleFold('color')} badge={dev.color}>
        <Section title={t('inspector.look.mixer')}>
          <HslPanel hsl={draft?.hsl} onLive={(h) => live({ hsl: h })} onCommit={(h) => commit({ hsl: h })} thumb={thumb} luts={luts} look={draft} aspect={pictureAspect} />
          <Button variant="ghost" className="h-9" disabled={!draft?.hsl} onClick={() => commit({ hsl: null })}>
            {t('inspector.look.resetMixer')}
          </Button>
        </Section>
        <Section title={t('inspector.look.wheels')}>
          <GradingPanel grading={draft?.grading} onLive={(g) => live({ grading: g })} onCommit={(g) => commit({ grading: g })} />
          <Button variant="ghost" className="h-9" disabled={!draft?.grading} onClick={() => commit({ grading: null })}>
            {t('inspector.look.resetWheels')}
          </Button>
        </Section>
      </Fold>

      {scope === 'clip' && !video && thumb ? (
        <Fold title={t('inspector.look.local')} hint={t('inspector.look.localHint')} open={fold.local} onOpenChange={toggleFold('local')} badge={dev.masks}>
          <MaskPanel masks={draft?.masks} onLive={(m) => live({ masks: m })} onCommit={(m) => commit({ masks: m })} thumb={thumb} luts={luts} look={draft} aspect={pictureAspect} onOverlay={setOverlay} source={scope === 'clip' && !video ? source : undefined} />
          <Button variant="ghost" className="h-9" disabled={!dev.masks} onClick={() => commit({ masks: null })}>
            {t('inspector.look.removeLocal')}
          </Button>
        </Fold>
      ) : null}

      <Fold title={t('inspector.look.effects')} hint={t('inspector.look.effectsHint')} open={fold.fx} onOpenChange={toggleFold('fx')} badge={effectsChanged}>
        {EFFECT_SLIDERS.map((s) => (
          <Tweak key={s.key} def={s} value={num(s.key)} onLive={(v) => live({ [s.key]: v })} onCommit={(v) => commit({ [s.key]: v })} />
        ))}
        <Section title={t('inspector.look.flares')}>
          <div className="flex flex-wrap gap-1.5">
            <Chip active={!draft?.leak || draft.leak === 'none'} onClick={() => commit({ leak: scope === 'clip' ? 'none' : null })}>
              {t('inspector.look.none')}
            </Chip>
            {LEAKS.map((l) => (
              <Chip key={l.id} active={draft?.leak === l.id} onClick={() => commit({ leak: l.id, leakAmount: draft?.leakAmount ?? 0.6 })}>
                {dataLabel('flare', l.id, l.label)}
              </Chip>
            ))}
          </div>
          {draft?.leak && draft.leak !== 'none' ? <Tweak def={{ key: 'leakAmount', label: t('inspector.look.amount'), min: 0, max: 1, step: 0.02 }} value={draft.leakAmount ?? 0.6} onLive={(v) => live({ leakAmount: v })} onCommit={(v) => commit({ leakAmount: v })} /> : null}
        </Section>
      </Fold>

      <Fold title={t('inspector.look.imageEffects')} hint={t('inspector.look.imageEffectsHint')} open={fold.fximg} onOpenChange={toggleFold('fximg')} badge={!!draft?.fx && draft.fx !== 'none'}>
        <FxPicker look={draft} scope={scope} previewer={previewer} onCommit={commit} onLive={live} />
      </Fold>

      <Fold title={t('inspector.look.frame')} hint={t('inspector.look.frameHint')} open={fold.frame} onOpenChange={toggleFold('frame')} badge={!!frame && frame.style !== 'none'}>
        <div className="flex flex-wrap gap-1.5">
          {FRAMES.map((fr) => (
            <Chip key={fr.id} active={(frame?.style ?? 'none') === fr.id} onClick={() => commit({ frame: fr.id === 'none' ? null : { style: fr.id as LookFrameStyle, color: frame?.color ?? null, size: frame?.size ?? null } })}>
              {dataLabel('frame', fr.id, fr.label)}
            </Chip>
          ))}
        </div>
        {frame && ['thin', 'white', 'polaroid'].includes(frame.style) ? (
          <div className="flex items-center gap-2" role="group" aria-label={t('inspector.look.frameColour')}>
            {mattes().map((m) => (
              <button
                key={m.label}
                type="button"
                title={m.label}
                aria-label={m.label}
                aria-pressed={(frame.color ?? null) === m.color}
                onClick={() => commit({ frame: { ...frame, color: m.color } })}
                className={cn('size-7 rounded-full ring-1 ring-border transition-shadow', (frame.color ?? null) === m.color ? 'shadow-[0_0_0_2px_var(--accent)]' : '')}
                style={{ background: m.color ?? '#f7f7f7' }}
              />
            ))}
          </div>
        ) : null}
        {frame && frame.style !== 'none' ? (
          <Tweak def={{ key: 'intensity', label: t('inspector.look.width'), min: 0, max: 1, step: 0.02 }} value={frame.size ?? 0.4} onLive={(v) => live({ frame: { ...frame, size: v } })} onCommit={(v) => commit({ frame: { ...frame, size: v } })} />
        ) : null}
      </Fold>
      </>
      ) : null}

      {showMore ? (
      <Fold title={t('inspector.look.lut')} hint={t('inspector.look.lutHint')} open={fold.lut} onOpenChange={toggleFold('lut')} badge={!!draft?.lut}>
        <div className="flex items-center gap-2">
          <Button variant="secondary" className="h-9" onClick={onImportLut}>
            <ImagePlus /> {t('inspector.look.import')}
          </Button>
          {draft?.lut ? (
            <>
              <span className="min-w-0 flex-1 truncate text-sm" title={draft.lut}>
                {lutName}
              </span>
              <Button variant="ghost" size="icon" className="size-9" aria-label={t('inspector.look.removeLut')} onClick={() => commit({ lut: scope === 'clip' ? '' : null, lutIntensity: null })}>
                <X />
              </Button>
            </>
          ) : (
            <span className="text-xs text-muted-foreground">{t('inspector.look.none')}</span>
          )}
        </div>
        {draft?.lut ? <Tweak def={{ key: 'intensity', label: t('inspector.look.intensity'), min: 0, max: 1, step: 0.02 }} value={draft.lutIntensity ?? 1} onLive={(v) => live({ lutIntensity: v })} onCommit={(v) => commit({ lutIntensity: v })} /> : null}
      </Fold>
      ) : null}

      {showCrop && !video && scope === 'clip' && thumb ? (
        <Fold title={t('inspector.look.crop')} hint={t('inspector.look.cropHint')} open={fold.crop} onOpenChange={toggleFold('crop')} badge={!!draft?.crop || !!draft?.rotate || !!draft?.straighten || !!draft?.perspective}>
          <div className="flex items-center gap-2">
            <Tip label={t('inspector.look.rotateLeft')}>
              <Button variant="secondary" size="icon" className="size-9" aria-label={t('inspector.look.rotateLeft')} onClick={() => commit({ rotate: (rotate + 270) % 360, crop: null })}>
                <RotateCcw />
              </Button>
            </Tip>
            <Tip label={t('inspector.look.rotateRight')}>
              <Button variant="secondary" size="icon" className="size-9" aria-label={t('inspector.look.rotateRight')} onClick={() => commit({ rotate: (rotate + 90) % 360, crop: null })}>
                <RotateCw />
              </Button>
            </Tip>
            <div className="min-w-0 flex-1">
              <Tweak def={{ key: 'straighten', label: t('inspector.look.straighten'), min: -15, max: 15, step: 0.1 }} value={draft?.straighten ?? 0} onLive={(v) => live({ straighten: v })} onCommit={(v) => commit({ straighten: v })} />
            </div>
          </div>
          <PerspectivePanel source={source} look={draft} onLive={live} onCommit={commit} />
          <CropEditor thumb={thumb} luts={luts} frameAspect={frameAspect} look={draft} onChange={(crop) => commit({ crop })} />
          {draft?.crop || draft?.rotate || draft?.straighten || draft?.perspective ? (
            <Button variant="ghost" className="h-9" onClick={() => commit({ crop: null, rotate: null, straighten: null, perspective: null })}>
              {t('inspector.look.removeCrop')}
            </Button>
          ) : null}
        </Fold>
      ) : null}

      {showMore && !video && scope === 'clip' && source ? (
        <Fold title={t('inspector.look.redEye')} hint={t('inspector.look.redEyeHint')} open={fold.redeye} onOpenChange={toggleFold('redeye')} badge={(draft?.redEye?.length ?? 0) > 0}>
          <p className="text-xs text-muted-foreground" data-testid="redeye-state">
            {(draft?.redEye?.length ?? 0) > 0 ? t('inspector.look.marks', { count: draft?.redEye?.length ?? 0 }) : faces && faces.spots.length > 0 ? t('inspector.look.redEyeDetected') : faces?.available === false ? t('inspector.look.noFaceModel') : faces && faces.faces > 0 ? t('inspector.look.noRedEyes') : t('inspector.look.noFaces')}
          </p>
          {faces?.available === false ? <ModelOffer pack="faces" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
          <div className="flex flex-wrap gap-2">
            <Button variant="secondary" className="h-9" disabled={!faces || faces.spots.length === 0} onClick={() => faces && commit({ redEye: faces.spots })}>
              {t('inspector.look.removeRedEye')}
            </Button>
            <Button variant="secondary" className="h-9" onClick={() => setMarking(true)} data-testid="redeye-manual">
              {t('inspector.look.markByHand')}
            </Button>
            {(draft?.redEye?.length ?? 0) > 0 ? (
              <Button variant="ghost" className="h-9" onClick={() => commit({ redEye: null })}>
                {t('inspector.look.removeMarks')}
              </Button>
            ) : null}
          </div>
          <RedEyeEditor open={marking} onOpenChange={setMarking} source={source} spots={draft?.redEye ?? []} eyes={faces?.eyes ?? []} onDone={(spots) => commit({ redEye: spots.length > 0 ? spots : null })} />
        </Fold>
      ) : null}

      {showMore && !video && scope === 'clip' && source ? (
        <Fold title={t('inspector.look.erase')} hint={t('inspector.look.eraseHint')} open={fold.erase} onOpenChange={toggleFold('erase')} badge={(draft?.erase?.length ?? 0) > 0}>
          <EraseEditor source={source} ops={draft?.erase ?? []} onChange={(erase) => commit({ erase })} />
        </Fold>
      ) : null}

      {showMore && !video && scope === 'clip' && source ? (
        <Fold title={t('inspector.look.retouch')} hint={t('inspector.look.retouchHint')} open={fold.retouch} onOpenChange={toggleFold('retouch')} badge={(draft?.spots?.length ?? 0) > 0 || draft?.portrait?.enabled === true}>
          <RetouchPanel source={source} output={output} spots={draft?.spots ?? []} portrait={draft?.portrait ?? null} erase={draft?.erase ?? []} onSpots={(spots) => commit({ spots })} onPortrait={(portrait) => commit({ portrait })} />
        </Fold>
      ) : null}

      {showMore && !video && scope === 'clip' && source ? (
        <Fold title={t('inspector.look.backdrop')} hint={t('inspector.look.backdropHint')} open={fold.backdrop} onOpenChange={toggleFold('backdrop')} badge={draft?.backgroundBlur?.enabled === true}>
          <BackdropPanel source={source} blur={draft?.backgroundBlur ?? null} masks={draft?.masks ?? null} onLive={(blur) => live({ backgroundBlur: blur })} onCommit={(blur) => commit({ backgroundBlur: blur })} />
        </Fold>
      ) : null}

      {showMore && !video && scope === 'clip' && onRestorePreview ? (
        <Fold title={t('inspector.look.restore')} hint={t('inspector.look.restoreHint')} open={fold.restore} onOpenChange={toggleFold('restore')} badge={!!draft?.restore && draft.restore !== 'off'}>
          <RestorePanel
            mode={(draft?.restore ?? 'off') as RestoreMode}
            amount={draft?.restoreAmount ?? 1}
            faceModel={faces?.available ?? true}
            faces={faces ? faces.faces : null}
            onMode={(m) => commit({ restore: m === 'off' ? null : m, restoreAmount: m === 'off' ? null : draft?.restoreAmount ?? null })}
            onAmount={(a) => commit({ restoreAmount: a === 1 ? null : a })}
            preview={onRestorePreview}
          />
        </Fold>
      ) : null}

      {showMore && !video && scope === 'clip' && onColorPreview ? (
        <Fold title={t('inspector.look.colourisePhoto')} hint={t('inspector.look.colourisePhotoHint')} open={fold.color} onOpenChange={toggleFold('color')} badge={!!draft?.colorize}>
          <ColorizePanel
            on={!!draft?.colorize}
            amount={draft?.colorizeAmount ?? 0.8}
            colorInfo={colorInfo ?? null}
            onOn={(on) => commit({ colorize: on ? true : null, colorizeAmount: on ? draft?.colorizeAmount ?? null : null })}
            onAmount={(a) => commit({ colorizeAmount: a === 0.8 ? null : a })}
            preview={onColorPreview}
          />
        </Fold>
      ) : null}

      {showMore && !video && scope === 'clip' && source ? (
        <Fold title={t('inspector.look.artStyle')} hint={t('inspector.look.artStyleHint')} open={fold.style} onOpenChange={toggleFold('style')} badge={!!draft?.artStyle}>
          <StylePanel
            source={source}
            thumb={thumb}
            style={draft?.artStyle ?? null}
            amount={draft?.artStyleAmount ?? DEFAULT_STYLE_AMOUNT}
            onStyle={(id) => commit(chooseStyle(id))}
            onAmount={(a) => commit(styleAmountPatch(a))}
          />
        </Fold>
      ) : null}

      {showMore && !video && scope === 'clip' ? (
        <Fold title={t('inspector.look.upscale')} hint={t('inspector.look.upscaleHint')} open={fold.ai} onOpenChange={toggleFold('ai')} badge={draft?.upscale === 'on' || !!smallPhoto}>
          {smallPhoto ? (
            <p className="flex items-start gap-2 rounded-lg bg-accent/10 p-2.5 text-xs text-foreground">
              <Sparkles className="mt-0.5 size-4 shrink-0 text-accent-text" />
              <span>
                {t(smallPhoto.available ? 'inspector.look.smallPhotoAuto' : 'inspector.look.smallPhotoMissing', { width: smallPhoto.width, height: smallPhoto.height })}
              </span>
            </p>
          ) : null}
          {smallPhoto && !smallPhoto.available ? <ModelOffer pack="upscale" className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
          <Segmented
            label={t('inspector.look.upscale')}
            className="w-full [&>button]:flex-1 [&>button]:px-2"
            value={(draft?.upscale ?? 'auto') as 'auto' | 'on' | 'off'}
            onChange={(v) => commit({ upscale: v === 'auto' ? null : v })}
            options={[
              { value: 'auto', label: t('inspector.look.auto') },
              { value: 'on', label: t('inspector.look.always') },
              { value: 'off', label: t('inspector.look.never') },
            ]}
          />
        </Fold>
      ) : null}

      {showAspect && hasLook(draft) ? (
        <Button variant="ghost" className="h-9 w-full" onClick={() => commit(Object.fromEntries(Object.keys(draft ?? {}).map((k) => [k, null])))} data-testid="look-reset">
          <Frame /> {t('inspector.look.removeAll')}
        </Button>
      ) : null}
    </div>
  );
}

export { tidyLook };

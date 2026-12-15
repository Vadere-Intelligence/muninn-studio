import { AlertTriangle, ArrowLeft, FolderOpen, RefreshCw, SlidersHorizontal, Sparkles, X } from 'lucide-react';
import { Dialog as D } from 'radix-ui';
import * as React from 'react';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { useSlow } from '@/components/ui/loading';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Segmented } from '@/components/ui/segmented';
import { Select } from '@/components/ui/select';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { Spinner } from '@/components/ui/spinner';
import { Switch } from '@/components/ui/switch';
import { friendlyError } from '@/lib/errors';
import {
  COVER_FORMAT_IDS,
  closeDecision,
  exportPlan,
  formatKey,
  isDirty,
  resolveSaved,
  sidecarPath,
  styleAvailable,
  styleKey,
  uniquePalettes,
  withCrop,
  withHero,
  type CoverBasics,
  type CoverDesign,
  type CoverFormatId,
  type CoverFormatInfo,
  type CoverImage,
  type CoverLoadReply,
  type CoverPalette,
  type CoverProposal,
  type CoverStyleInfo,
  type SavedNotice,
} from '@/lib/covers';
import { useT } from '@/lib/i18n';
import { thumbnail } from '@/lib/media';
import { fileUrl, rpc, type CallHandle } from '@/lib/rpc';
import type { Project } from '@/lib/types';
import { cn } from '@/lib/utils';
import { useCoverPreview, type CoverMeasures } from './useCoverPreview';

interface Loaded {
  proposals: CoverProposal[];
  candidates: CoverImage[];
  basics: CoverBasics;
  mapAvailable: boolean;
  formats: CoverFormatInfo[];
  styles: CoverStyleInfo[];
  fonts: { id: string; name: string }[];
  saved: CoverDesign | null;
  /** Why the saved design is not offered (or was trimmed), if so. */
  notice: SavedNotice;
}

/** What the shell needs to know to decide whether the dialog may close. */
interface Status {
  busy: boolean;
  unsaved: boolean;
}

type SaveState = 'idle' | 'failed';

const SAVE_DELAY_MS = 700;

type Phase = { name: 'loading' } | { name: 'error'; message: string } | { name: 'ready' };

const DEFAULT_MEASURES: CoverMeasures = { bluraySpineMm: 11, discInnerMm: 24 };

/** «Carátulas»: proposals from the film's own pictures, then an editor with every format side by side (docs/APP_API.md, `covers.*`). */
export function CoversDialog({ open, onOpenChange, project, projectPath, menuTemplate = null, disc = null }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project; projectPath: string | null; /** The disc menu template the person chose: the covers take its colours. */ menuTemplate?: string | null; /** The disc just made: only its case and its label are ticked, and the disc type line names it. */ disc?: 'bd' | 'dvd' | null }): React.JSX.Element {
  const { t } = useT();
  const status = useRef<Status>({ busy: false, unsaved: false });
  // Outside clicks, Esc and the ✕ all come here: never while exporting, and ask when the design could not be saved.
  const request = (next: boolean): void => {
    if (next) {
      onOpenChange(true);
      return;
    }
    const decision = closeDecision(status.current);
    if (decision === 'block') {
      return;
    }
    if (decision === 'ask' && !window.confirm(t('covers.close.confirm'))) {
      return;
    }
    onOpenChange(false);
  };
  return (
    <D.Root open={open} onOpenChange={request}>
      <D.Portal>
        <D.Overlay className="fixed inset-0 z-40 bg-black/60 backdrop-blur-sm data-[state=open]:animate-in data-[state=open]:fade-in-0" />
        <D.Content
          data-testid="covers-dialog"
          className="fixed left-1/2 top-1/2 z-50 flex h-[min(900px,calc(100vh-32px))] w-[min(1360px,calc(100vw-32px))] -translate-x-1/2 -translate-y-1/2 flex-col rounded-xl border border-border bg-surface p-6 shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:fade-in-0 data-[state=open]:zoom-in-95"
        >
          <div className="mb-4 flex shrink-0 items-start justify-between gap-4">
            <div className="min-w-0">
              <D.Title className="font-display text-2xl font-semibold tracking-tight">{t('covers.title')}</D.Title>
              <D.Description className="mt-1 text-sm text-muted-foreground">{t('covers.description')}</D.Description>
            </div>
            <D.Close className="grid size-9 shrink-0 place-items-center rounded-lg text-muted-foreground hover:bg-raised hover:text-foreground" aria-label={t('covers.close')}>
              <X className="size-4" />
            </D.Close>
          </div>
          {open ? <Workspace project={project} projectPath={projectPath} menuTemplate={menuTemplate} disc={disc} status={status} /> : null}
        </D.Content>
      </D.Portal>
    </D.Root>
  );
}

function Workspace({ project, projectPath, menuTemplate, disc, status }: { project: Project; projectPath: string | null; menuTemplate: string | null; disc: 'bd' | 'dvd' | null; status: React.MutableRefObject<Status> }): React.JSX.Element {
  const { t } = useT();
  const [phase, setPhase] = useState<Phase>({ name: 'loading' });
  const [data, setData] = useState<Loaded | null>(null);
  const [design, setDesign] = useState<CoverDesign | null>(null);
  const [saveState, setSaveState] = useState<SaveState>('idle');
  const side = sidecarPath(projectPath);
  // The long calls of this opening (the analysis of the videos runs on the server): cancelled when it closes or is asked again.
  const calls = useRef<CallHandle<unknown>[]>([]);
  const loadToken = useRef(0);
  // The design as last written to the sidecar (or, without a project file, as chosen).
  const lastSaved = useRef<CoverDesign | null>(null);
  // The design as it was when chosen: looking at a proposal does not replace the saved design, editing it does.
  const picked = useRef<CoverDesign | null>(null);
  const designRef = useRef<CoverDesign | null>(null);
  designRef.current = design;

  const cancelCalls = useCallback((): void => {
    for (const c of calls.current) {
      c.cancel();
    }
    calls.current = [];
  }, []);

  const track = useCallback(<T,>(h: CallHandle<T>): Promise<T> => {
    calls.current.push(h as CallHandle<unknown>);
    return h.promise;
  }, []);

  const load = useCallback(
    async (seed?: number): Promise<void> => {
      cancelCalls();
      const mine = ++loadToken.current;
      setPhase({ name: 'loading' });
      try {
        const [formats, proposed, saved] = await Promise.all([
          track(rpc<{ formats: CoverFormatInfo[]; styles: CoverStyleInfo[]; fonts: { id: string; name: string }[] }>('covers.formats', {})),
          track(rpc<{ proposals: CoverProposal[]; candidates: CoverImage[]; basics: CoverBasics; mapAvailable: boolean }>('covers.propose', { project, seed, menuTemplate })),
          side ? track(rpc<CoverLoadReply>('covers.load', { path: side })).catch((): CoverLoadReply => ({ design: null })) : Promise.resolve<CoverLoadReply>({ design: null }),
        ]);
        if (mine !== loadToken.current) {
          return;
        }
        const resolved = resolveSaved(saved);
        lastSaved.current = resolved.design;
        // Made from a DVD: the proposals say DVD, not Blu-ray.
        const proposals = disc === 'dvd' ? proposed.proposals.map((p) => (p.design.tech === proposed.basics.tech ? { ...p, design: { ...p.design, tech: proposed.basics.techDvd } } : p)) : proposed.proposals;
        setData({ ...proposed, proposals, ...formats, saved: resolved.design, notice: resolved.notice });
        setPhase({ name: 'ready' });
      } catch (e) {
        if (mine === loadToken.current) {
          setPhase({ name: 'error', message: friendlyError(e) });
        }
      }
    },
    [project, side, menuTemplate, disc, cancelCalls, track],
  );

  useEffect(() => {
    void load();
    return () => {
      // Closing: stop the analysis and write the design if a change is still waiting for its turn.
      loadToken.current++;
      cancelCalls();
      status.current = { busy: false, unsaved: false };
      const pending = designRef.current;
      if (side && pending && isDirty(pending, picked.current) && isDirty(pending, lastSaved.current)) {
        void rpc('covers.save', { design: pending, path: side }).promise.catch(() => undefined);
      }
    };
    // the film is read once per opening
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Saving as you go: the design reaches the sidecar shortly after each change, and a failure is shown, not swallowed.
  useEffect(() => {
    if (!design || !side || !isDirty(design, picked.current) || !isDirty(design, lastSaved.current)) {
      return;
    }
    const timer = window.setTimeout(() => {
      rpc('covers.save', { design, path: side })
        .promise.then(() => {
          lastSaved.current = design;
          setSaveState('idle');
        })
        .catch(() => setSaveState('failed'));
    }, SAVE_DELAY_MS);
    return () => window.clearTimeout(timer);
  }, [design, side]);

  useEffect(() => {
    // Without a project file there is nowhere to save: the chosen design is the baseline and edits on top of it count as unsaved.
    status.current.unsaved = design !== null && (saveState === 'failed' || (!side && isDirty(design, lastSaved.current)));
  }, [design, side, saveState, status]);

  const pick = (d: CoverDesign): void => {
    picked.current = d;
    if (!side) {
      lastSaved.current = d;
    }
    setDesign(d);
  };

  const back = (): void => {
    // The design in hand stays reachable from the proposals as «Tu diseño».
    const edited = design !== null && isDirty(design, picked.current);
    setData((cur) => (cur && design && edited ? { ...cur, saved: design } : cur));
    setDesign(null);
  };

  if (phase.name === 'loading') {
    return (
      <div className="flex min-h-0 flex-1 flex-col" role="status" aria-busy="true" data-testid="covers-loading">
        <p className="mb-4 flex h-12 shrink-0 items-center gap-3 text-muted-foreground">
          <Spinner className="size-5" /> {t('covers.loading')}
        </p>
        <div className="grid min-h-0 flex-1 auto-rows-min gap-4 overflow-hidden pr-2 sm:grid-cols-2 xl:grid-cols-3">
          {[0, 1, 2, 3, 4, 5].map((i) => (
            <div key={i} className="flex flex-col gap-2 rounded-xl border border-border bg-raised p-3">
              <Skeleton className="aspect-[269/148] w-full rounded-md" />
              <Skeleton className="mx-1 h-5 w-28" />
            </div>
          ))}
        </div>
      </div>
    );
  }
  if (phase.name === 'error' || !data) {
    return (
      <div className="grid min-h-0 flex-1 place-items-center">
        <div className="max-w-md space-y-3 text-center">
          <p className="font-medium">{t('covers.failed')}</p>
          <p className="text-sm text-muted-foreground select-text">{phase.name === 'error' ? phase.message : ''}</p>
          <Button variant="secondary" onClick={() => void load()}>
            <RefreshCw /> {t('covers.retry')}
          </Button>
        </div>
      </div>
    );
  }
  if (!design) {
    return <Gallery data={data} onPick={pick} onAnother={() => void load(Math.floor(Math.random() * 9000) + 1)} />;
  }
  return <Editor data={data} design={design} setDesign={setDesign} onBack={back} hasSidecar={side !== null} saveState={saveState} status={status} disc={disc} />;
}

// ---------------- gallery ----------------

function Gallery({ data, onPick, onAnother }: { data: Loaded; onPick: (d: CoverDesign) => void; onAnother: () => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <div className="flex min-h-0 flex-1 flex-col">
      <div className="mb-4 flex shrink-0 flex-wrap items-center gap-3">
        <div className="mr-auto">
          <h3 className="text-lg font-medium">{t('covers.gallery.heading')}</h3>
          <p className="text-sm text-muted-foreground">{t('covers.gallery.hint')}</p>
        </div>
        <Button variant="ghost" onClick={onAnother}>
          <RefreshCw /> {t('covers.gallery.another')}
        </Button>
      </div>
      {data.notice ? (
        <p className="mb-4 flex shrink-0 items-start gap-2 rounded-lg bg-raised p-3 text-sm text-accent-text" role="status" data-testid="covers-notice">
          <AlertTriangle className="mt-0.5 size-4 shrink-0" /> {t(data.notice === 'heroMissing' ? 'covers.saved.heroMissing' : 'covers.saved.picturesMissing')}
        </p>
      ) : null}
      <div className="grid min-h-0 flex-1 auto-rows-min gap-4 overflow-y-auto pr-2 sm:grid-cols-2 xl:grid-cols-3" data-testid="covers-gallery">
        {data.saved ? <ProposalCard design={data.saved} label={t('covers.gallery.saved')} testId="covers-saved" onPick={() => onPick(data.saved as CoverDesign)} /> : null}
        {data.proposals.map((p) => (
          <ProposalCard key={p.id} design={p.design} label={t(styleKey(p.design.style))} alt={t('covers.gallery.alt', { style: t(styleKey(p.design.style)) })} onPick={() => onPick(p.design)} />
        ))}
      </div>
    </div>
  );
}

function ProposalCard({ design, label, alt, testId = 'cover-proposal', onPick }: { design: CoverDesign; label: string; alt?: string; testId?: string; onPick: () => void }): React.JSX.Element {
  const { t } = useT();
  const preview = useCoverPreview(design, 'bluray-case', DEFAULT_MEASURES, 720);
  return (
    <div className="relative">
      <button
        type="button"
        onClick={onPick}
        data-testid={testId}
        className="group flex w-full flex-col gap-2 rounded-xl border border-border bg-raised p-3 text-left transition-colors hover:border-accent focus-visible:border-accent focus-visible:outline-none"
      >
        <div className="relative aspect-[269/148] w-full overflow-hidden rounded-md bg-background">
          {preview.png ? <img src={fileUrl(preview.png)} alt={alt ?? label} className="size-full object-contain" draggable={false} /> : preview.failed ? null : <Skeleton className="size-full rounded-none" />}
        </div>
        <div className="flex items-center justify-between gap-2 px-1">
          <span className="font-medium">{label}</span>
          <span className="text-xs text-accent-text opacity-0 transition-opacity group-hover:opacity-100 group-focus-visible:opacity-100">{t('covers.gallery.pick')}</span>
        </div>
      </button>
      {preview.failed && !preview.png ? <PreviewFailed onRetry={preview.retry} className="absolute inset-x-3 top-3 aspect-[269/148]" /> : null}
    </div>
  );
}

// ---------------- editor ----------------

function PreviewFailed({ onRetry, className }: { onRetry: () => void; className?: string }): React.JSX.Element {
  const { t } = useT();
  return (
    <div className={cn('flex flex-col items-center justify-center gap-1 p-2 text-center', className)} role="alert" data-testid="cover-preview-failed">
      <span className="text-sm text-muted-foreground">{t('covers.preview.failed')}</span>
      <Button variant="ghost" className="h-8 text-xs" onClick={onRetry}>
        <RefreshCw /> {t('covers.retry')}
      </Button>
    </div>
  );
}

function Field({ label, children, hint }: { label: string; children: React.ReactNode; hint?: string }): React.JSX.Element {
  return (
    <label className="block space-y-1.5">
      <span className="block text-xs font-medium text-muted-foreground">{label}</span>
      {children}
      {hint ? <span className="block text-xs text-muted-foreground">{hint}</span> : null}
    </label>
  );
}

const FIELD = 'w-full rounded-lg border border-border bg-raised px-3 text-sm text-foreground placeholder:text-muted-foreground select-text';

function Editor({ data, design, setDesign, onBack, hasSidecar, saveState, status, disc }: { data: Loaded; design: CoverDesign; setDesign: (d: CoverDesign) => void; onBack: () => void; hasSidecar: boolean; saveState: SaveState; status: React.MutableRefObject<Status>; disc: 'bd' | 'dvd' | null }): React.JSX.Element {
  const { t } = useT();
  const [measures, setMeasures] = useState<CoverMeasures>(DEFAULT_MEASURES);
  // Opened for a disc just made: its case and the printable disc; otherwise every sheet.
  const [selected, setSelected] = useState<Set<CoverFormatId>>(new Set(disc ? [disc === 'dvd' ? 'dvd-case' : 'bluray-case', 'disc-print'] : COVER_FORMAT_IDS));
  const [pdf, setPdf] = useState(true);
  const [png, setPng] = useState(true);
  const [marks, setMarks] = useState(true);
  const [thumb, setThumb] = useState<'jpg' | 'png'>('jpg');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    status.current.busy = busy;
    return () => {
      status.current.busy = false;
    };
  }, [busy, status]);
  const [guides, setGuides] = useState(false);
  const [palettes, setPalettes] = useState<CoverPalette[]>([]);
  const [warnings, setWarnings] = useState<Record<string, string[]>>({});

  const heroPath = design.hero?.path ?? '';
  useEffect(() => {
    let alive = true;
    void rpc<{ palettes: CoverPalette[] }>('covers.palettes', { path: heroPath })
      .promise.then((r) => alive && setPalettes(r.palettes))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [heroPath]);
  const swatches = useMemo(() => uniquePalettes([design.palette, ...palettes, ...data.proposals.map((p) => p.design.palette)]).slice(0, 8), [design.palette, palettes, data.proposals]);

  const patch = (p: Partial<CoverDesign>): void => setDesign({ ...design, ...p });
  const reportWarnings = useCallback((id: string, w: string[]) => {
    setWarnings((cur) => (JSON.stringify(cur[id] ?? []) === JSON.stringify(w) ? cur : { ...cur, [id]: w }));
  }, []);
  const allWarnings = useMemo(() => Array.from(new Set(Object.values(warnings).flat())), [warnings]);

  const styleOptions = data.styles.map((s) => ({ value: s.id, label: t(styleKey(s.id)), disabled: !styleAvailable(s.id, design, data.mapAvailable), hint: !styleAvailable(s.id, design, data.mapAvailable) && s.id === 'map' ? t('covers.style.mapNeedsPlaces') : undefined }));

  const toggle = (id: CoverFormatId): void => {
    const next = new Set(selected);
    if (next.has(id)) {
      next.delete(id);
    } else {
      next.add(id);
    }
    setSelected(next);
  };

  const plan = exportPlan(selected, pdf, png);
  const planHint = plan === 'noOutput' ? t('covers.export.noOutput') : plan === 'thumbnailOnly' ? t('covers.export.thumbnailOnly') : null;

  const exportAll = async (): Promise<void> => {
    if (plan === 'noFormat') {
      toast(t('covers.export.none'));
      return;
    }
    if (plan === 'noOutput') {
      toast(t('covers.export.noOutput'));
      return;
    }
    const folder = await window.muninn.pickOutputFolder();
    if (!folder) {
      return;
    }
    setBusy(true);
    try {
      const request = {
        design,
        outDir: folder,
        formats: COVER_FORMAT_IDS.filter((id) => selected.has(id)),
        pdf,
        png,
        marks,
        thumbnailFormat: thumb,
        options: measures,
      };
      type Reply = { files: { path: string }[]; warnings: string[]; existing?: string[] };
      let r = await rpc<Reply>('covers.export', { ...request, overwrite: false }).promise;
      if (r.existing && r.existing.length > 0) {
        if (!window.confirm(t('covers.export.overwrite', { count: r.existing.length }))) {
          return;
        }
        r = await rpc<Reply>('covers.export', { ...request, overwrite: true }).promise;
      }
      toast.success(t('covers.export.done'), { description: t('covers.export.doneHint', { count: r.files.length }) });
      if (r.files[0]) {
        window.muninn.showInFolder(r.files[0].path);
      }
    } catch (e) {
      toast.error(t('covers.export.failed'), { description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };

  const hero = design.hero;
  return (
    <div className="flex min-h-0 flex-1 gap-6" data-testid="covers-editor">
      <aside className="flex w-[340px] shrink-0 flex-col gap-5 overflow-y-auto pr-2" aria-label={t('covers.title')}>
        <Button variant="ghost" className="-ml-2 self-start" onClick={onBack}>
          <ArrowLeft /> {t('covers.editor.back')}
        </Button>

        <Field label={t('covers.editor.style')}>
          <Select value={design.style} onChange={(v) => patch({ style: v })} label={t('covers.editor.style')} options={styleOptions} className="w-full" />
        </Field>

        <section className="space-y-3">
          <div>
            <p className="text-xs font-medium text-muted-foreground">{t('covers.editor.picture')}</p>
            <p className="text-xs text-muted-foreground">{t('covers.editor.pictureHint')}</p>
          </div>
          <div className="grid grid-cols-5 gap-1.5" data-testid="covers-candidates">
            {data.candidates.slice(0, 15).map((c, i) => (
              <CandidateThumb key={c.path} image={c} n={i + 1} active={c.path === heroPath} onPick={() => setDesign(withHero(design, c))} />
            ))}
          </div>
          {hero ? (
            <div className="space-y-1">
              <Field label={t('covers.editor.zoom')}>
                <Slider min={1} max={3} step={0.05} value={[hero.crop.zoom]} onValueChange={([v]) => setDesign(withCrop(design, { zoom: v ?? 1 }))} aria-label={t('covers.editor.zoom')} />
              </Field>
              <Field label={t('covers.editor.moveX')}>
                <Slider min={0} max={1} step={0.01} value={[hero.crop.x]} onValueChange={([v]) => setDesign(withCrop(design, { x: v ?? 0.5 }))} aria-label={t('covers.editor.moveX')} />
              </Field>
              <Field label={t('covers.editor.moveY')}>
                <Slider min={0} max={1} step={0.01} value={[hero.crop.y]} onValueChange={([v]) => setDesign(withCrop(design, { y: v ?? 0.5 }))} aria-label={t('covers.editor.moveY')} />
              </Field>
            </div>
          ) : null}
        </section>

        <section className="space-y-3" aria-label={t('covers.editor.text')}>
          <Field label={t('covers.editor.titleLabel')}>
            <input className={cn(FIELD, 'h-10')} value={design.title} onChange={(e) => patch({ title: e.target.value })} data-testid="covers-title" />
          </Field>
          <Field label={t('covers.editor.subtitleLabel')}>
            <input className={cn(FIELD, 'h-10')} value={design.subtitle} onChange={(e) => patch({ subtitle: e.target.value })} />
          </Field>
          <Field label={t('covers.editor.synopsisLabel')}>
            <textarea className={cn(FIELD, 'min-h-24 resize-y py-2 leading-relaxed')} value={design.synopsis} onChange={(e) => patch({ synopsis: e.target.value })} />
          </Field>
          <Button variant="ghost" size="default" className="-ml-2 h-8 text-xs" onClick={() => patch({ synopsis: data.basics.synopsis })}>
            <Sparkles /> {t('covers.editor.synopsisAuto')}
          </Button>
          <Field label={t('covers.editor.techLabel')}>
            <input className={cn(FIELD, 'h-10')} value={design.tech} onChange={(e) => patch({ tech: e.target.value })} />
          </Field>
          <div className="space-y-1.5">
            <span className="text-xs font-medium text-muted-foreground">{t('covers.editor.backLabel')}</span>
            <Segmented
              fill
              value={design.backMode}
              onChange={(v) => patch({ backMode: v })}
              label={t('covers.editor.backLabel')}
              options={[
                { value: 'chapters', label: t('covers.editor.back.chapters') },
                { value: 'grid', label: t('covers.editor.back.grid') },
                { value: 'none', label: t('covers.editor.back.none') },
              ]}
            />
          </div>
        </section>

        <section className="space-y-3">
          <p className="text-xs font-medium text-muted-foreground">{t('covers.editor.look')}</p>
          <div className="flex flex-wrap gap-2" role="group" aria-label={t('covers.editor.look')}>
            {swatches.map((p, i) => {
              const active = p.bg === design.palette.bg && p.accent === design.palette.accent;
              return (
                <button
                  key={`${p.bg}${p.accent}${p.paper}`}
                  type="button"
                  aria-pressed={active}
                  aria-label={t('covers.editor.palette', { n: i + 1 })}
                  onClick={() => patch({ palette: p })}
                  className={cn('flex h-9 w-14 overflow-hidden rounded-lg border-2 transition-colors', active ? 'border-accent' : 'border-border hover:border-muted-foreground')}
                >
                  <span className="h-full flex-1" style={{ background: p.bg }} />
                  <span className="h-full w-4" style={{ background: p.accent }} />
                  <span className="h-full w-3" style={{ background: p.paper }} />
                </button>
              );
            })}
          </div>
          <Field label={t('covers.editor.accent')}>
            <input type="color" value={design.palette.accent} onChange={(e) => patch({ palette: { ...design.palette, accent: e.target.value } })} className="h-10 w-full cursor-pointer rounded-lg border border-border bg-raised p-1" />
          </Field>
          <Field label={t('covers.editor.font')}>
            <Select value={design.font} onChange={(v) => patch({ font: v })} label={t('covers.editor.font')} className="w-full" options={[{ value: 'auto', label: t('covers.editor.fontAuto') }, ...data.fonts.map((f) => ({ value: f.id, label: f.name }))]} />
          </Field>
        </section>

        <section className="space-y-3">
          <p className="text-xs font-medium text-muted-foreground">{t('covers.editor.measures')}</p>
          <Field label={`${t('covers.editor.spine')} · ${t('covers.editor.mm', { value: measures.bluraySpineMm })}`}>
            <Slider min={11} max={14} step={1} value={[measures.bluraySpineMm]} onValueChange={([v]) => setMeasures({ ...measures, bluraySpineMm: v ?? 11 })} aria-label={t('covers.editor.spine')} />
          </Field>
          <Field label={`${t('covers.editor.discInner')} · ${t('covers.editor.mm', { value: measures.discInnerMm })}`} hint={t('covers.editor.discInnerHint')}>
            <Slider min={15} max={45} step={1} value={[measures.discInnerMm]} onValueChange={([v]) => setMeasures({ ...measures, discInnerMm: v ?? 24 })} aria-label={t('covers.editor.discInner')} />
          </Field>
        </section>
      </aside>

      <div className="flex min-h-0 min-w-0 flex-1 flex-col">
        <div className="mb-3 flex shrink-0 items-center gap-3">
          <h3 className="text-lg font-medium">{t('covers.preview.title')}</h3>
          <span className="mr-auto min-w-0 text-xs" data-testid="covers-save-state">
            {saveState === 'failed' ? (
              <span className="flex items-center gap-1.5 text-accent-text" role="alert">
                <AlertTriangle className="size-3.5 shrink-0" /> {t('covers.save.failed')}
              </span>
            ) : !hasSidecar ? (
              <span className="text-muted-foreground">{t('covers.save.noProject')}</span>
            ) : null}
          </span>
          <label className="flex items-center gap-2 text-sm text-muted-foreground">
            <Switch checked={guides} onCheckedChange={setGuides} aria-label={t('covers.preview.guides')} /> {t('covers.preview.guides')}
          </label>
        </div>
        {allWarnings.length > 0 ? (
          <div className="mb-3 shrink-0 space-y-1 rounded-lg bg-raised p-3 text-sm text-accent-text" role="status" data-testid="covers-warnings">
            {allWarnings.map((w) => (
              <p key={w} className="flex items-start gap-2">
                <AlertTriangle className="mt-0.5 size-4 shrink-0" /> {w}
              </p>
            ))}
          </div>
        ) : null}
        <div className="@container min-h-0 flex-1 overflow-y-auto pr-2">
          <div className="grid grid-cols-1 gap-4 @[720px]:grid-cols-2" data-testid="covers-previews">
            {data.formats.map((fmt) => (
              <FormatTile key={fmt.id} info={fmt} design={design} measures={measures} guides={guides} included={selected.has(fmt.id)} onToggle={() => toggle(fmt.id)} onWarnings={reportWarnings} />
            ))}
          </div>
        </div>
        <div className="mt-4 flex shrink-0 items-center gap-4 border-t border-border pt-4">
          <Popover>
            <PopoverTrigger asChild>
              <Button variant="secondary" data-testid="covers-export-options">
                <SlidersHorizontal /> {t('covers.export.options')}
              </Button>
            </PopoverTrigger>
            <PopoverContent align="start" className="w-80 space-y-3 p-4">
              <label className="flex items-center gap-2 text-sm">
                <Switch checked={pdf} onCheckedChange={setPdf} aria-label={t('covers.export.pdf')} /> {t('covers.export.pdf')}
              </label>
              <label className="flex items-center gap-2 text-sm">
                <Switch checked={png} onCheckedChange={setPng} aria-label={t('covers.export.png')} /> {t('covers.export.png')}
              </label>
              <label className="flex items-center gap-2 text-sm" title={t('covers.export.marksHint')}>
                <Switch checked={marks} onCheckedChange={setMarks} aria-label={t('covers.export.marks')} disabled={!pdf} /> {t('covers.export.marks')}
              </label>
              <p className="text-xs text-muted-foreground">{t('covers.export.marksHint')}</p>
            </PopoverContent>
          </Popover>
          <div className="flex items-center gap-2 text-sm">
            <span className="text-muted-foreground">{t('covers.export.thumbnail')}</span>
            <Segmented value={thumb} onChange={setThumb} label={t('covers.export.thumbnail')} options={[{ value: 'jpg', label: t('covers.export.jpg') }, { value: 'png', label: t('covers.export.png') }]} />
          </div>
          <p className="min-w-0 flex-1 truncate text-xs text-accent-text" title={planHint ?? undefined} role="status" data-testid="covers-export-hint">
            {planHint}
          </p>
          <Button variant="primary" disabled={busy || plan === 'noFormat' || plan === 'noOutput'} onClick={() => void exportAll()} data-testid="covers-export">
            {busy ? <Spinner /> : <FolderOpen />} {busy ? t('covers.export.working') : t('covers.export.button')}
          </Button>
        </div>
      </div>
    </div>
  );
}

function CandidateThumb({ image, n, active, onPick }: { image: CoverImage; n: number; active: boolean; onPick: () => void }): React.JSX.Element {
  const { t } = useT();
  const [src, setSrc] = useState<string | null>(null);
  useEffect(() => {
    let alive = true;
    void thumbnail(image.path, 160)
      .then((p) => alive && setSrc(p))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [image.path]);
  return (
    <button type="button" onClick={onPick} aria-pressed={active} aria-label={t(active ? 'covers.picture.optionActive' : 'covers.picture.option', { n })} className={cn('relative aspect-square overflow-hidden rounded-md border-2 bg-raised transition-colors', active ? 'border-accent' : 'border-transparent hover:border-muted-foreground')}>
      {src ? <img src={fileUrl(src)} alt="" className="size-full object-cover" draggable={false} /> : <Skeleton className="size-full rounded-none" />}
    </button>
  );
}

function FormatTile({ info, design, measures, guides, included, onToggle, onWarnings }: { info: CoverFormatInfo; design: CoverDesign; measures: CoverMeasures; guides: boolean; included: boolean; onToggle: () => void; onWarnings: (id: string, w: string[]) => void }): React.JSX.Element {
  const { t } = useT();
  const wide = info.trimW / info.trimH;
  const compact = info.screen || info.trimW * info.trimH < 30000;
  const preview = useCoverPreview(design, info.id, measures, wide > 1.6 ? 900 : 640, guides);
  const redrawing = useSlow(preview.loading && preview.png !== null);
  useEffect(() => {
    onWarnings(info.id, included ? preview.warnings : []);
  }, [info.id, included, preview.warnings, onWarnings]);
  const name = t(formatKey(info.id));
  return (
    <figure className={cn('flex flex-col gap-2 rounded-xl border p-3 transition-colors', included ? 'border-border bg-raised' : 'border-border/50 bg-transparent opacity-60')} data-testid="cover-format">
      <div className="flex items-center gap-3">
        <label className="flex min-w-0 flex-1 items-center gap-2 text-sm font-medium">
          <input type="checkbox" checked={included} onChange={onToggle} aria-label={t('covers.preview.include', { format: name })} className="size-4 accent-[var(--accent)]" />
          <span className="truncate">{name}</span>
        </label>
        <span className="shrink-0 text-xs text-muted-foreground tabular">{info.screen ? t('covers.preview.sizePx', { w: info.trimW, h: info.trimH }) : t('covers.preview.size', { w: info.trimW.toFixed(info.trimW % 1 === 0 ? 0 : 1), h: info.trimH })}</span>
      </div>
      <div className={cn('relative flex items-center justify-center rounded-lg bg-[repeating-conic-gradient(var(--border)_0%_25%,transparent_0%_50%)] bg-[length:16px_16px] p-3', compact ? 'min-h-24' : 'min-h-40')}>
        {preview.png ? (
          <img src={fileUrl(preview.png)} alt={name} className={cn('max-w-full object-contain shadow-[0_8px_24px_-10px_rgb(0_0_0/0.55)]', compact ? 'max-h-[190px]' : 'max-h-[300px]')} draggable={false} />
        ) : !design.hero ? (
          <span className="text-sm text-muted-foreground">{t('covers.preview.noPicture')}</span>
        ) : preview.failed ? null : (
          <div className="w-full" role="status" aria-label={t('covers.preview.loading')}>
            <Skeleton className={cn('mx-auto max-w-full rounded-none', compact ? 'h-[110px]' : 'h-[180px]')} style={{ aspectRatio: wide }} />
          </div>
        )}
        {redrawing ? (
          <span role="status" aria-label={t('covers.preview.loading')} className="absolute right-2 top-2 text-muted-foreground">
            <Spinner />
          </span>
        ) : null}
      </div>
      {preview.failed ? <PreviewFailed onRetry={preview.retry} className="flex-row justify-center" /> : null}
      {info.id === 'disc-label' || info.id === 'disc-print' ? <p className="text-xs text-muted-foreground">{t(info.id === 'disc-label' ? 'covers.preview.testLabel' : 'covers.preview.testDisc')}</p> : null}
      {preview.warnings.length > 0 ? (
        <p className="flex items-center gap-1.5 text-xs text-accent-text" title={preview.warnings.join('\n')}>
          <AlertTriangle className="size-3.5" /> {t('covers.preview.hasWarnings')}
        </p>
      ) : null}
    </figure>
  );
}

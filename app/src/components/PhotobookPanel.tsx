import { ArrowLeftRight, BookOpen, CheckCircle2, FolderOpen, Shuffle, X } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { PanelShell, type DialogHeader } from '@/components/ExportShell';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Select } from '@/components/ui/select';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { fileName } from '@/lib/disc';
import { friendlyError } from '@/lib/errors';
import { f, t, useT } from '@/lib/i18n';
import {
  BOOK_FORMATS,
  DEFAULT_PAGES,
  changeablePages,
  dpiProblems,
  familyOf,
  normalisePages,
  pageStep,
  slotBox,
  spreadLabel,
  type BookEditOp,
  type BookFamily,
  type BookFormatInfo,
  type BookLayout,
  type BookOptions,
  type BookPlan,
} from '@/lib/photobook';
import { sidecarPath } from '@/lib/covers';
import { fileUrl, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project } from '@/lib/types';
import { cn } from '@/lib/utils';

type Phase =
  | { name: 'config' }
  | { name: 'planning'; stage: string; fraction: number }
  | { name: 'preview' }
  | { name: 'saving'; fraction: number }
  | { name: 'done'; path: string; bytes: number; pages: number }
  | { name: 'error'; message: string };


function Row({ label, hint, children }: { label: string; hint?: string; children: React.ReactNode }): React.JSX.Element {
  return (
    <div className="space-y-1.5">
      <div className="text-sm font-medium">{label}</div>
      {children}
      {hint ? <p className="text-xs text-muted-foreground">{hint}</p> : null}
    </div>
  );
}

function PageInput({ value, onChange, label, family }: { value: number; onChange: (n: number) => void; label: string; family: BookFamily }): React.JSX.Element {
  return <Input type="number" aria-label={label} className="w-24" min={4} max={400} step={pageStep(family)} value={value} onChange={(e) => onChange(Number(e.target.value))} onBlur={() => onChange(value)} />;
}

/** One spread: the picture the server drew, with a button over every photo to select it (swap) or take it out. */
function SpreadCard({ layout, spread, image, busy, selected, onSelect, onRemove, onAnother }: { layout: BookLayout; spread: number[]; image: string | undefined; busy: boolean; selected: { page: number; slot: number } | null; onSelect: (page: number, slot: number) => void; onRemove: (photoId: string) => void; onAnother: () => void }): React.JSX.Element {
  const label = spreadLabel(spread);
  const name = label.kind === 'cover' ? t('photobook.spread.cover') : label.kind === 'back' ? (layout.family === 'booklet' ? t('photobook.spread.backPage') : t('photobook.spread.back')) : t('photobook.spread.pages', { from: label.from, to: label.to });
  const canChange = changeablePages(layout, spread).length > 0;
  return (
    <figure className="space-y-2" data-testid="photobook-spread">
      <div className="flex h-8 items-center justify-between gap-2">
        <figcaption className="text-sm font-medium">{name}</figcaption>
        {canChange ? (
          <Button variant="ghost" disabled={busy} aria-label={t('photobook.spread.anotherAria', { name })} onClick={onAnother}>
            <Shuffle /> {t('photobook.spread.another')}
          </Button>
        ) : null}
      </div>
      <div className={cn('relative overflow-hidden rounded-lg bg-raised shadow-sm ring-1 ring-border', spread.length === 1 && 'w-1/2')} style={{ aspectRatio: `${layout.widthMm * spread.length} / ${layout.heightMm}` }}>
        {image ? <img src={fileUrl(image)} alt="" className="absolute inset-0 size-full object-contain" draggable={false} /> : <div className="absolute inset-0 grid place-items-center text-xs text-muted-foreground">{t('photobook.loading')}</div>}
        {spread.map((n, position) =>
          (layout.pages[n - 1]?.slots ?? []).map((slot, i) => {
            const on = selected?.page === n && selected.slot === i;
            return (
              <div key={`${n}-${i}`} className="group absolute" style={slotBox(slot, layout, position, spread.length)}>
                <button
                  type="button"
                  disabled={busy}
                  aria-pressed={on}
                  aria-label={on ? t('photobook.photo.selected', { page: n }) : t('photobook.photo.select', { page: n })}
                  onClick={() => onSelect(n, i)}
                  className={cn('absolute inset-0 rounded-[2px] outline-none transition-shadow focus-visible:ring-2 focus-visible:ring-accent', on ? 'bg-accent/20 shadow-[inset_0_0_0_3px_var(--accent)]' : 'hover:bg-foreground/10')}
                />
                <button type="button" disabled={busy} aria-label={t('photobook.photo.remove')} onClick={() => onRemove(slot.photoId)} className="absolute right-1 top-1 grid size-7 place-items-center rounded-md bg-background/90 text-foreground opacity-0 shadow transition-opacity hover:text-destructive focus-visible:opacity-100 group-hover:opacity-100">
                  <X className="size-4" />
                </button>
              </div>
            );
          }),
        )}
      </div>
    </figure>
  );
}

export function PhotobookPanel({ project, projectPath, onClose, setBusy, setHeader }: { project: Project; projectPath?: string | null; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void }): React.JSX.Element {
  const { t } = useT();
  const [kind, setKind] = useState<BookFamily>('photobook');
  const [bookFormat, setBookFormat] = useState<string>('a4-landscape');
  const [caseFormat, setCaseFormat] = useState<string>('booklet-cd');
  const [pages, setPages] = useState(DEFAULT_PAGES.photobook);
  const [density, setDensity] = useState(0.5);
  const [title, setTitle] = useState('');
  const [saved, setSaved] = useState<{ title: string; subtitle: string } | null>(null);
  const [marks, setMarks] = useState(false);
  const [imposed, setImposed] = useState(false);
  const [formats, setFormats] = useState<BookFormatInfo[]>([]);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [plan, setPlan] = useState<BookPlan | null>(null);
  const [images, setImages] = useState<Record<string, string>>({});
  const [editing, setEditing] = useState(false);
  const [selected, setSelected] = useState<{ page: number; slot: number } | null>(null);
  const call = useRef<{ cancel: () => void } | null>(null);
  const revision = useRef(0);
  const format = kind === 'booklet' ? caseFormat : bookFormat;

  useEffect(() => {
    void rpc<{ formats: BookFormatInfo[] }>('photobook.formats', {}).promise.then((r) => setFormats(r.formats)).catch(() => undefined);
  }, []);
  useEffect(() => {
    // The booklet picks up the title of the cover design saved beside the project, so the case and the booklet match.
    const side = sidecarPath(projectPath);
    if (!side) {
      return;
    }
    void rpc<{ design: { title?: string; subtitle?: string } | null }>('covers.load', { path: side })
      .promise.then((r) => setSaved(r.design?.title?.trim() ? { title: r.design.title.trim(), subtitle: r.design.subtitle?.trim() ?? '' } : null))
      .catch(() => undefined);
  }, [projectPath]);
  useEffect(() => setBusy(phase.name === 'planning' || phase.name === 'saving'), [phase.name, setBusy]);
  useEffect(() => () => call.current?.cancel(), []);
  useEffect(() => {
    setHeader(phase.name === 'preview' ? { title: t('photobook.title'), wide: true, hideTabs: true } : phase.name === 'done' ? { title: kind === 'booklet' ? t('photobook.done.booklet') : t('photobook.done.book'), hideTabs: true } : null);
  }, [phase.name, kind, setHeader, t]);

  const changeKind = (next: BookFamily): void => {
    setKind(next);
    setPages(DEFAULT_PAGES[next]);
    setImposed(false);
  };

  const options = (): BookOptions => {
    const range = normalisePages(pages.min, pages.max, kind);
    return { format, minPages: range.min, maxPages: range.max, density, title: title.trim() || (kind === 'booklet' ? saved?.title : undefined) || undefined, subtitle: !title.trim() && kind === 'booklet' ? saved?.subtitle || undefined : undefined, cropMarks: marks, imposed: kind === 'booklet' && imposed };
  };

  const stageText = (stage: string): string => {
    const key = `photobook.stage.${stage}`;
    return ['stills', 'faces', 'subjects', 'layout', 'pages'].includes(stage) ? t(key as 'photobook.stage.layout') : t('photobook.stage.layout');
  };

  // The pictures of the spreads are drawn by the server; they are asked for in turn and kept until the layout changes.
  const drawSpreads = useCallback(async (layout: BookLayout, spreads: number[][], mine: number): Promise<void> => {
    for (const spread of spreads) {
      if (mine !== revision.current) {
        return;
      }
      try {
        const r = await rpc<{ path: string }>('photobook.preview', { layout, pages: spread, width: spread.length === 1 ? 520 : 1000 }).promise;
        if (mine !== revision.current) {
          return;
        }
        setImages((prev) => ({ ...prev, [spread.join('-')]: r.path }));
      } catch {
        // a spread that fails to draw stays as the loading box; the PDF is still made
      }
    }
  }, []);

  const show = useCallback(
    (next: BookPlan): void => {
      revision.current += 1;
      setPlan(next);
      setSelected(null);
      void drawSpreads(next.layout, next.spreads, revision.current);
    },
    [drawSpreads],
  );

  const start = async (): Promise<void> => {
    setPhase({ name: 'planning', stage: 'layout', fraction: 0.02 });
    try {
      const handle = rpc<BookPlan>('photobook.plan', { project, options: options() }, (p: ProgressEvent) => setPhase({ name: 'planning', stage: p.stage, fraction: p.total > 0 ? Math.min(0.98, p.done / p.total) : 0.05 }));
      call.current = handle;
      const next = await handle.promise;
      setImages({});
      show(next);
      setPhase({ name: 'preview' });
    } catch (e) {
      setPhase(isCancelled(e) ? { name: 'config' } : { name: 'error', message: friendlyError(e) });
    }
  };

  const edit = async (op: BookEditOp): Promise<void> => {
    if (!plan || editing) {
      return;
    }
    setEditing(true);
    try {
      const r = await rpc<{ layout: BookLayout; spreads: number[][] }>('photobook.edit', { layout: plan.layout, op }).promise;
      show({ ...plan, layout: r.layout, spreads: r.spreads });
    } catch (e) {
      setPhase({ name: 'error', message: friendlyError(e) });
    } finally {
      setEditing(false);
    }
  };

  const anotherLayout = async (spread: number[]): Promise<void> => {
    if (!plan || editing) {
      return;
    }
    setEditing(true);
    try {
      let layout = plan.layout;
      let spreads = plan.spreads;
      for (const page of changeablePages(plan.layout, spread)) {
        const r = await rpc<{ layout: BookLayout; spreads: number[][] }>('photobook.edit', { layout, op: { kind: 'template', page } satisfies BookEditOp }).promise;
        layout = r.layout;
        spreads = r.spreads;
      }
      show({ ...plan, layout, spreads });
    } catch (e) {
      setPhase({ name: 'error', message: friendlyError(e) });
    } finally {
      setEditing(false);
    }
  };

  const pick = (page: number, slot: number): void => {
    if (!selected) {
      setSelected({ page, slot });
    } else if (selected.page === page && selected.slot === slot) {
      setSelected(null);
    } else {
      void edit({ kind: 'swap', page: selected.page, slot: selected.slot, page2: page, slot2: slot });
    }
  };

  const save = async (): Promise<void> => {
    if (!plan) {
      return;
    }
    const base = (title.trim() || project.name || t('photobook.title')).replace(/[\\/:*?"<>|]+/g, ' ').trim();
    const out = await window.muninn.pickSaveAs(base, 'pdf', t('photobook.title'));
    if (!out) {
      return;
    }
    setPhase({ name: 'saving', fraction: 0.02 });
    try {
      const handle = rpc<{ path: string; bytes: number; pages: number }>('photobook.export', { layout: plan.layout, out }, (p: ProgressEvent) => setPhase({ name: 'saving', fraction: p.total > 0 ? Math.min(0.98, p.done / p.total) : 0.05 }));
      call.current = handle;
      const r = await handle.promise;
      setPhase({ name: 'done', path: r.path, bytes: r.bytes, pages: r.pages });
    } catch (e) {
      setPhase(isCancelled(e) ? { name: 'preview' } : { name: 'error', message: friendlyError(e) });
    }
  };

  if (phase.name === 'planning' || phase.name === 'saving') {
    const label = phase.name === 'planning' ? stageText(phase.stage) : t('photobook.saving');
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            {t('photobook.cancel')}
          </Button>
        }
      >
        <div className="space-y-5">
          <p className="font-medium" aria-live="polite">
            {label}
          </p>
          <Progress value={phase.fraction} label={label} />
        </div>
      </PanelShell>
    );
  }

  if (phase.name === 'error') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="ghost" onClick={onClose}>
              {t('photobook.close')}
            </Button>
            <Button variant="secondary" onClick={() => setPhase(plan ? { name: 'preview' } : { name: 'config' })}>
              {t('photobook.retry')}
            </Button>
          </>
        }
      >
        <p className="text-sm text-destructive select-text">{t('photobook.failed', { message: phase.message })}</p>
      </PanelShell>
    );
  }

  if (phase.name === 'done') {
    return (
      <PanelShell
        footer={
          <>
            <Button
              variant="ghost"
              onClick={() => {
                setPhase({ name: 'config' });
                setPlan(null);
              }}
            >
              {t('photobook.another')}
            </Button>
            <Button variant="ghost" onClick={onClose}>
              {t('photobook.close')}
            </Button>
            <Button variant="primary" onClick={() => window.muninn.showInFolder(phase.path)}>
              <FolderOpen /> {t('photobook.openFolder')}
            </Button>
          </>
        }
      >
        <div className="flex items-start gap-3">
          <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
          <div className="min-w-0 space-y-1">
            <p className="break-words text-sm select-text" title={phase.path}>
              {fileName(phase.path)}
            </p>
            <p className="text-sm text-muted-foreground tabular">{t('photobook.done.line', { pages: t('photobook.pageCount', { count: phase.pages }), size: f.bytes(phase.bytes) })}</p>
            <p className="text-xs text-muted-foreground">{t('photobook.done.print')}</p>
          </div>
        </div>
      </PanelShell>
    );
  }

  if (phase.name === 'preview' && plan) {
    const { layout } = plan;
    const problems = dpiProblems(layout);
    const dropped = layout.dropped.length;
    const few = layout.warnings.find((w) => w.kind === 'few-pages');
    const notes: string[] = [];
    if (problems.length > 0) {
      notes.push(t('photobook.warn.dpi', { count: problems.length, dpi: layout.dpi }));
    }
    if (dropped > 0) {
      notes.push(t('photobook.warn.dropped', { count: dropped }));
    }
    if (few) {
      notes.push(t('photobook.warn.fewPages', { pages: few.value, min: few.count }));
    }
    if (plan.skipped > 0) {
      notes.push(t('photobook.warn.skipped', { count: plan.skipped }));
    }
    return (
      <PanelShell
        className="pt-0.5"
        footer={
          <>
            <Button variant="ghost" onClick={() => setPhase({ name: 'config' })}>
              {t('photobook.back')}
            </Button>
            <Button variant="primary" disabled={editing} onClick={() => void save()}>
              {t('photobook.save')}
            </Button>
          </>
        }
      >
        <div className="space-y-4">
          <div className="flex flex-wrap items-center justify-between gap-2 text-sm">
            <p className="text-muted-foreground tabular">
              {t('photobook.pageCount', { count: layout.pages.length })} · {t('photobook.spreadCount', { count: plan.spreads.length })}
            </p>
            <p className="flex items-center gap-1.5 text-xs text-muted-foreground">
              <ArrowLeftRight className="size-3.5" /> {t('photobook.help')}
            </p>
          </div>
          {notes.length > 0 ? (
            <div className="space-y-1 rounded-lg border border-border px-3 py-2 text-xs text-accent-text" aria-live="polite">
              {notes.map((n) => (
                <p key={n}>{n}</p>
              ))}
              {problems.length > 0 ? (
                <details className="text-muted-foreground">
                  <summary className="flex h-7 cursor-pointer items-center">{t('photobook.warn.details')}</summary>
                  <ul className="mt-1 grid grid-cols-2 gap-x-4 sm:grid-cols-4">
                    {problems.map((p) => (
                      <li key={`${p.page}-${p.photoId}`} className="tabular">
                        {t('photobook.warn.dpiItem', { page: p.page, value: Math.round(p.dpi) })}
                      </li>
                    ))}
                  </ul>
                </details>
              ) : null}
            </div>
          ) : null}
          <div className="grid gap-x-6 gap-y-5 sm:grid-cols-2">
            {plan.spreads.map((spread) => (
              <SpreadCard key={spread.join('-')} layout={layout} spread={spread} image={images[spread.join('-')]} busy={editing} selected={selected} onSelect={pick} onRemove={(id) => void edit({ kind: 'remove', photoId: id })} onAnother={() => void anotherLayout(spread)} />
            ))}
          </div>
        </div>
      </PanelShell>
    );
  }

  const family = kind;
  const formatOptions = BOOK_FORMATS.map((id) => ({ value: id as string, label: formats.find((x) => x.id === id)?.name ?? id }));
  return (
    <PanelShell
      footer={
        <Button variant="primary" onClick={() => void start()}>
          <BookOpen /> {t('photobook.create')}
        </Button>
      }
    >
      <div className="space-y-5">
        <div>
          <h3 className="font-display text-lg font-semibold tracking-tight">{t('photobook.title')}</h3>
          <p className="text-xs text-muted-foreground">{t('photobook.intro')}</p>
        </div>
        <Row label={t('photobook.kind.label')}>
          <Segmented label={t('photobook.kind.label')} value={kind} onChange={changeKind} options={[{ value: 'photobook', label: t('photobook.kind.book') }, { value: 'booklet', label: t('photobook.kind.booklet') }]} />
        </Row>
        {kind === 'photobook' ? (
          <Row label={t('photobook.format.label')}>
            <Select label={t('photobook.format.label')} value={bookFormat} onChange={setBookFormat} options={formatOptions} />
          </Row>
        ) : (
          <Row label={t('photobook.booklet.case')} hint={t('photobook.booklet.hint')}>
            <Segmented label={t('photobook.booklet.case')} value={caseFormat} onChange={setCaseFormat} options={[{ value: 'booklet-cd', label: t('photobook.case.cd') }, { value: 'booklet-dvd', label: t('photobook.case.dvd') }, { value: 'booklet-bluray', label: t('photobook.case.bluray') }]} />
          </Row>
        )}
        <Row label={t('photobook.pages.label')} hint={family === 'booklet' ? t('photobook.pages.hint.booklet') : t('photobook.pages.hint.book')}>
          <div className="flex items-center gap-2 text-sm text-muted-foreground">
            {t('photobook.pages.from')}
            <PageInput label={t('photobook.pages.from')} family={family} value={pages.min} onChange={(n) => setPages(normalisePages(n, Math.max(n, pages.max), family))} />
            {t('photobook.pages.to')}
            <PageInput label={t('photobook.pages.to')} family={family} value={pages.max} onChange={(n) => setPages(normalisePages(Math.min(pages.min, n), n, family))} />
          </div>
        </Row>
        <Row label={t('photobook.density.label')} hint={t('photobook.density.hint')}>
          <div className="flex items-center gap-3 text-xs text-muted-foreground">
            <span className="w-24 shrink-0 text-right">{t('photobook.density.airy')}</span>
            <Slider value={[density]} min={0} max={1} step={0.05} onValueChange={(v) => setDensity(v[0] ?? 0.5)} aria-label={t('photobook.density.label')} />
            <span className="w-24 shrink-0">{t('photobook.density.full')}</span>
          </div>
        </Row>
        <Row label={t('photobook.coverTitle.label')}>
          <Input aria-label={t('photobook.coverTitle.label')} value={title} placeholder={t('photobook.coverTitle.placeholder')} onChange={(e) => setTitle(e.target.value)} />
        </Row>
        <div className="space-y-1">
          <label className="flex h-10 items-center justify-between gap-4 text-sm">
            {t('photobook.marks.label')}
            <Switch checked={marks} onCheckedChange={setMarks} aria-label={t('photobook.marks.label')} />
          </label>
          <p className="text-xs text-muted-foreground">{t('photobook.marks.hint')}</p>
        </div>
        {kind === 'booklet' ? (
          <div className="space-y-1">
            <label className="flex h-10 items-center justify-between gap-4 text-sm">
              {t('photobook.imposed.label')}
              <Switch checked={imposed} onCheckedChange={setImposed} aria-label={t('photobook.imposed.label')} />
            </label>
            <p className="text-xs text-muted-foreground">{t('photobook.imposed.hint')}</p>
          </div>
        ) : null}
      </div>
    </PanelShell>
  );
}

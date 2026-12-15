import { ArrowLeftRight, BookOpen, CheckCircle2, FolderOpen, Shuffle, Undo2, X } from 'lucide-react';
import * as React from 'react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { PanelShell, type DialogHeader } from '@/components/ExportShell';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Select } from '@/components/ui/select';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { fileName } from '@/lib/disc';
import { friendlyError } from '@/lib/errors';
import { f, t, useT } from '@/lib/i18n';
import {
  BOOK_FORMATS,
  DEFAULT_PAGES,
  MAX_PAGES,
  changeablePages,
  commitPageText,
  defaultFileName,
  impositionPairs,
  popUndo,
  pushUndo,
  spreadSignature,
  dpiProblems,
  familyOf,
  normalisePages,
  overallProgress,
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

/** A page-count field: the typed text is kept as typed and only turned into a number on blur or Enter. */
function PageInput({ value, onCommit, label, family }: { value: number; onCommit: (text: string) => void; label: string; family: BookFamily }): React.JSX.Element {
  const [text, setText] = useState(String(value));
  useEffect(() => setText(String(value)), [value]);
  const commit = (): void => {
    onCommit(text);
    setText(String(value));
  };
  return <Input type="number" inputMode="numeric" aria-label={label} className="w-24" min={4} max={MAX_PAGES} step={pageStep(family)} value={text} onChange={(e) => setText(e.target.value)} onBlur={commit} onKeyDown={(e) => (e.key === 'Enter' ? commit() : undefined)} />;
}

/** One spread: the picture the server drew, with a button over every photo to select it (swap) or take it out. */
function SpreadCard({ layout, spread, image, busy, selected, onSelect, onRemove, onAnother }: { layout: BookLayout; spread: number[]; image: string | undefined; busy: boolean; selected: { page: number; slot: number } | null; onSelect: (page: number, slot: number) => void; onRemove: (photoId: string) => void; onAnother: () => void }): React.JSX.Element {
  const label = spreadLabel(spread);
  const name = label.kind === 'cover' ? t('photobook.spread.cover') : label.kind === 'back' ? (layout.family === 'booklet' ? t('photobook.spread.backPage') : t('photobook.spread.back')) : t('photobook.spread.pages', { from: label.from, to: label.to });
  const canChange = changeablePages(layout, spread).length > 0;
  const slotLabel = (on: boolean, page: number, slot: number, count: number): string => {
    if (count > 1) {
      return t(on ? 'photobook.photo.selectedOf' : 'photobook.photo.selectOf', { slot, count, page });
    }
    return t(on ? 'photobook.photo.selected' : 'photobook.photo.select', { page });
  };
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
        {image ? <img src={fileUrl(image)} alt="" className="absolute inset-0 size-full object-contain" draggable={false} /> : <div className="absolute inset-0 grid place-items-center text-xs text-muted-foreground" role="status"><Skeleton className="absolute inset-0 rounded-none" /><span className="relative">{t('photobook.loading')}</span></div>}
        {spread.map((n, position) =>
          (layout.pages[n - 1]?.slots ?? []).map((slot, i, all) => {
            const on = selected?.page === n && selected.slot === i;
            return (
              <div key={`${n}-${i}`} className="group absolute" style={slotBox(slot, layout, position, spread.length)}>
                <button
                  type="button"
                  disabled={busy || !image}
                  aria-pressed={on}
                  aria-label={slotLabel(on, n, i + 1, all.length)}
                  onClick={() => onSelect(n, i)}
                  className={cn('absolute inset-0 rounded-[2px] outline-none transition-shadow focus-visible:ring-2 focus-visible:ring-accent', on ? 'bg-accent/20 shadow-[inset_0_0_0_3px_var(--accent)]' : 'hover:bg-foreground/10')}
                />
                <button type="button" disabled={busy || !image} aria-label={all.length > 1 ? t('photobook.photo.removeOf', { slot: i + 1, count: all.length, page: n }) : t('photobook.photo.remove')} onClick={() => onRemove(slot.photoId)} className="absolute right-1 top-1 grid size-7 place-items-center rounded-md bg-background/90 text-foreground opacity-0 shadow transition-opacity hover:text-destructive focus-visible:opacity-100 group-focus-within:opacity-100 group-hover:opacity-100 [@media(hover:none)]:opacity-100">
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

export function PhotobookPanel({ project, projectPath, onBack, onClose, setBusy, setHeader, guardRef }: { project: Project; projectPath?: string | null; /** «Atrás» on the first step: the list it was chosen from. */ onBack?: () => void; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void; /** The dialog asks this before it closes or switches tab; false keeps the preview open. */ guardRef?: React.MutableRefObject<(() => boolean) | null> }): React.JSX.Element {
  const { t } = useT();
  const [kind, setKind] = useState<BookFamily>('photobook');
  const [bookFormat, setBookFormat] = useState<string>('a4-landscape');
  const [caseFormat, setCaseFormat] = useState<string>('booklet-cd');
  const [pages, setPages] = useState(DEFAULT_PAGES.photobook);
  const [density, setDensity] = useState(0.5);
  const [title, setTitle] = useState('');
  const [saved, setSaved] = useState<{ title: string; subtitle: string } | null>(null);
  const [coverPath, setCoverPath] = useState<string | null>(null);
  const [rangeTouched, setRangeTouched] = useState(false);
  const [marks, setMarks] = useState(false);
  const [imposed, setImposed] = useState(false);
  const [formats, setFormats] = useState<BookFormatInfo[]>([]);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [plan, setPlan] = useState<BookPlan | null>(null);
  const [images, setImages] = useState<Record<string, string>>({});
  const [editing, setEditing] = useState(false);
  const [selected, setSelected] = useState<{ page: number; slot: number } | null>(null);
  const [history, setHistory] = useState<BookPlan[]>([]);
  const [announce, setAnnounce] = useState('');
  const drawn = useRef<Record<string, string>>({});
  const previewCall = useRef<{ cancel: () => void } | null>(null);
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
      setCoverPath(null);
      return;
    }
    void rpc<{ design: { title?: string; subtitle?: string } | null }>('covers.load', { path: side })
      .promise.then((r) => {
        setSaved(r.design?.title?.trim() ? { title: r.design.title.trim(), subtitle: r.design.subtitle?.trim() ?? '' } : null);
        setCoverPath(r.design ? side : null);
      })
      .catch(() => undefined);
  }, [projectPath]);
  useEffect(() => setBusy(phase.name === 'planning' || phase.name === 'saving'), [phase.name, setBusy]);
  useEffect(
    () => () => {
      // Closing the dialog stops the planning or export call and the loop of preview calls.
      revision.current += 1;
      call.current?.cancel();
      previewCall.current?.cancel();
    },
    [],
  );
  useEffect(() => {
    const title = kind === 'booklet' ? t('photobook.titleBooklet') : t('photobook.title');
    setHeader(phase.name === 'preview' ? { title, wide: true, hideTabs: true } : phase.name === 'done' ? { title: kind === 'booklet' ? t('photobook.done.booklet') : t('photobook.done.book'), hideTabs: true } : { title: t('photobook.tab'), description: t('photobook.dialog.description') });
  }, [phase.name, kind, setHeader, t]);
  useEffect(() => () => setHeader(null), [setHeader]);
  const dirty = phase.name === 'preview' && history.length > 0;
  useEffect(() => {
    if (!guardRef) {
      return;
    }
    guardRef.current = () => !dirty || window.confirm(t('photobook.leave.confirm'));
    return () => {
      guardRef.current = null;
    };
  }, [guardRef, dirty, t]);

  const changeKind = (next: BookFamily): void => {
    setKind(next);
    setPages(DEFAULT_PAGES[next]);
    setRangeTouched(false);
    setImposed(false);
  };

  const commitPages = (which: 'min' | 'max', text: string): void => {
    const next = commitPageText(which, text, pages, kind);
    if (next.min !== pages.min || next.max !== pages.max) {
      setRangeTouched(true);
      setPages(next);
    }
  };

  const options = (): BookOptions => {
    const range = normalisePages(pages.min, pages.max, kind);
    return { format, minPages: range.min, maxPages: range.max, density, title: title.trim() || (kind === 'booklet' ? saved?.title : undefined) || undefined, subtitle: !title.trim() && kind === 'booklet' ? saved?.subtitle || undefined : undefined, cropMarks: marks, imposed: kind === 'booklet' && imposed, coverPath: kind === 'booklet' && coverPath ? coverPath : undefined };
  };

  const stageText = (stage: string): string => {
    const key = `photobook.stage.${stage}`;
    return ['stills', 'faces', 'subjects', 'layout', 'pages'].includes(stage) ? t(key as 'photobook.stage.layout') : t('photobook.stage.layout');
  };

  // The pictures of the spreads are drawn by the server; they are asked for in turn and kept (by what is drawn on them) until it changes.
  const drawSpreads = useCallback(async (layout: BookLayout, spreads: number[][], mine: number): Promise<void> => {
    for (const spread of spreads) {
      if (mine !== revision.current) {
        return;
      }
      const key = spreadSignature(layout, spread);
      if (drawn.current[key]) {
        continue;
      }
      try {
        const handle = rpc<{ path: string }>('photobook.preview', { layout, pages: spread, width: spread.length === 1 ? 520 : 1000 });
        previewCall.current = handle;
        const r = await handle.promise;
        if (mine !== revision.current) {
          return;
        }
        drawn.current[key] = r.path;
        setImages((prev) => ({ ...prev, [key]: r.path }));
      } catch {
        // a spread that fails to draw stays as the loading box; the PDF is still made
      }
    }
  }, []);

  const show = useCallback(
    (next: BookPlan): void => {
      previewCall.current?.cancel();
      revision.current += 1;
      setPlan(next);
      setSelected(null);
      void drawSpreads(next.layout, next.spreads, revision.current);
    },
    [drawSpreads],
  );

  /** Puts a new plan on screen, keeping the one it replaces so «Deshacer» can bring it back. */
  const replacePlan = (next: BookPlan, message: string): void => {
    if (plan) {
      setHistory((h) => pushUndo(h, plan));
    }
    setAnnounce(message);
    show(next);
  };

  const undo = (): void => {
    if (editing) {
      return;
    }
    const top = popUndo(history);
    if (!top) {
      return;
    }
    setHistory(top.rest);
    setAnnounce(t('photobook.announce.undone'));
    show(top.plan);
  };

  useEffect(() => {
    if (phase.name !== 'preview') {
      return;
    }
    const onKey = (e: KeyboardEvent): void => {
      const target = e.target as HTMLElement | null;
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'z' && !(target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA'))) {
        e.preventDefault();
        undo();
      }
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  });

  const start = async (): Promise<void> => {
    setPhase({ name: 'planning', stage: 'layout', fraction: 0.02 });
    try {
      const handle = rpc<BookPlan>('photobook.plan', { project, options: options(), projectPath: projectPath ?? undefined }, (p: ProgressEvent) => setPhase((prev) => ({ name: 'planning', stage: p.stage, fraction: overallProgress(p.stage, p.done, p.total, prev.name === 'planning' ? prev.fraction : 0) })));
      call.current = handle;
      const next = await handle.promise;
      setImages({});
      drawn.current = {};
      setHistory([]);
      setPlan(null);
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
      replacePlan({ ...plan, layout: r.layout, spreads: r.spreads }, op.kind === 'swap' ? t('photobook.announce.swapped') : t('photobook.announce.removed'));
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
      replacePlan({ ...plan, layout, spreads }, t('photobook.announce.layout'));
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
    const heading = kind === 'booklet' ? t('photobook.titleBooklet') : t('photobook.title');
    const out = await window.muninn.pickSaveAs(defaultFileName(title, project.name ?? '', kind === 'booklet' ? t('photobook.kind.booklet') : t('photobook.kind.book')), 'pdf', heading);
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
        <p className="text-sm text-destructive select-text">{t(kind === 'booklet' ? 'photobook.failedBooklet' : 'photobook.failed', { message: phase.message })}</p>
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
              className="mr-auto"
              onClick={() => {
                setPhase({ name: 'config' });
                setPlan(null);
              }}
            >
              {t('photobook.another')}
            </Button>
            <Button variant="secondary" onClick={() => window.muninn.showInFolder(phase.path)}>
              <FolderOpen /> {t('photobook.openFolder')}
            </Button>
            <Button variant="primary" onClick={() => void window.muninn.openPath(phase.path)}>
              <BookOpen /> {t('photobook.openPdf')}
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
      notes.push(rangeTouched ? t('photobook.warn.fewPages', { pages: few.value, min: few.count }) : t('photobook.warn.fewPagesDefault', { pages: few.value }));
    }
    if (plan.skipped > 0) {
      notes.push(t('photobook.warn.skipped', { count: plan.skipped }));
    }
    if (layout.warnings.some((w) => w.kind === 'glyphs')) {
      notes.push(t('photobook.warn.glyphs'));
    }
    if (layout.warnings.some((w) => w.kind === 'shaping')) {
      notes.push(t('photobook.warn.shaping'));
    }
    return (
      <PanelShell
        className="pt-0.5"
        footer={
          <>
            <Button variant="ghost" onClick={() => (!dirty || window.confirm(t('photobook.leave.confirm'))) && setPhase({ name: 'config' })}>
              {t('photobook.back')}
            </Button>
            <Button variant="ghost" disabled={editing || history.length === 0} onClick={undo}>
              <Undo2 /> {t('photobook.undo')}
            </Button>
            <Button variant="primary" disabled={editing} onClick={() => void save()}>
              {t('photobook.save')}
            </Button>
          </>
        }
      >
        <div className="space-y-4">
          <div className="flex flex-wrap items-center justify-between gap-2 text-sm">
            <p className="text-muted-foreground tabular">{t('photobook.pageCount', { count: layout.pages.length })}</p>
            <p className="flex items-center gap-1.5 text-xs text-muted-foreground">
              <ArrowLeftRight className="size-3.5" /> {t('photobook.help')}
            </p>
          </div>
          <p className="sr-only" aria-live="polite">
            {announce}
          </p>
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
              <SpreadCard key={spread.join('-')} layout={layout} spread={spread} image={images[spreadSignature(layout, spread)]} busy={editing} selected={selected} onSelect={pick} onRemove={(id) => void edit({ kind: 'remove', photoId: id })} onAnother={() => void anotherLayout(spread)} />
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
        <>
          {onBack ? (
            <Button variant="ghost" onClick={onBack}>
              {t('common.back')}
            </Button>
          ) : null}
          <Button variant="primary" onClick={() => void start()}>
            <BookOpen /> {t('photobook.create')}
          </Button>
        </>
      }
    >
      <div className="space-y-5">
        <div>
          <h3 className="font-display text-lg font-semibold tracking-tight">{kind === 'booklet' ? t('photobook.titleBooklet') : t('photobook.title')}</h3>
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
            <PageInput label={t('photobook.pages.from')} family={family} value={pages.min} onCommit={(text) => commitPages('min', text)} />
            {t('photobook.pages.to')}
            <PageInput label={t('photobook.pages.to')} family={family} value={pages.max} onCommit={(text) => commitPages('max', text)} />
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
          <Input aria-label={t('photobook.coverTitle.label')} className="w-full" value={title} placeholder={t('photobook.coverTitle.placeholder')} onChange={(e) => setTitle(e.target.value)} />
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
            <p className="text-xs text-muted-foreground">{t('photobook.imposed.hint', { pages: normalisePages(pages.min, pages.max, 'booklet').min, pairs: impositionPairs(normalisePages(pages.min, pages.max, 'booklet').min) })}</p>
          </div>
        ) : null}
      </div>
    </PanelShell>
  );
}

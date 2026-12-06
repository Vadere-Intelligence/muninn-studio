import { ArrowDown, ArrowUp, CheckCircle2, Disc3, ListPlus, Plus, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Progress } from '@/components/ui/progress';
import { Select } from '@/components/ui/select';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { fileSize } from '@/lib/edit';
import { timeText } from '@/lib/estimate';
import { discInput, filmInput } from '@/lib/exportEstimate';
import { useJobs, useKeepAwake } from '@/lib/jobs';
import { PowerOption } from '@/components/PowerOption';
import { sizeRangeText, useSizeRanges } from '@/lib/exportSize';
import { DEFAULT_CUSTOM, FORMATS, KEEPS_VIDEO, PROFILES, extensionOf, formatHint, profileHint, profileTitle, isVertical, settingsFor, suffixFor, type CustomChoice, type FormatId, type FpsChoice, type ProfileId, type QualityChoice, type SizeChoice } from '@/lib/exportProfiles';
import { BurnPanel } from '@/components/BurnPanel';
import { ExportFinished } from '@/components/ExportFinished';
import { elapsedText, PanelShell, remainingFromSeconds, remainingText, StepIndicator, type DialogHeader } from '@/components/ExportShell';
import { ExtrasPanel } from '@/components/ExtrasPanel';
import { MenuEditor } from '@/components/MenuEditor';
import { PhotobookPanel } from '@/components/PhotobookPanel';
import { cleanMenu, DEFAULT_MENU, type MenuCustomization } from '@/lib/disc';
import { t, tDynamic, useT } from '@/lib/i18n';
import { useThemes } from '@/lib/themes';
import { baseName, clock, songTitle } from '@/lib/format';
import { errorDetails, errorLogFile, friendlyError, isCancelledError, openErrorLog } from '@/lib/errors';
import { errorMessage, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project, ProjectReply, ReframeMode } from '@/lib/types';
import { markBusy } from '@/lib/busy';
import { cn } from '@/lib/utils';

type Phase = { name: 'config' } | { name: 'running'; stage: string; done: number; total: number; fps: number; started: number; film?: number; films?: number } | { name: 'done'; path: string; seconds: number; extra?: string[] } | { name: 'error'; message: string; error?: unknown };

interface Estimate {
  films: { name: string; seconds: number; bytes: number }[];
  bytes: number;
  media: { key: string; name: string; usableBytes: number } | null;
  fits: boolean;
  reduced?: boolean;
  suggestedMedia?: { key: string; name: string; usableBytes: number } | null;
  warnings: string[];
}

interface OtherFilm {
  path: string;
  name: string;
  seconds: number;
}

const DISC_STEPS: { id: 'render' | 'encode' | 'menus' | 'authoring' | 'verify'; weight: number }[] = [
  { id: 'render', weight: 0.35 },
  { id: 'encode', weight: 0.35 },
  { id: 'menus', weight: 0.05 },
  { id: 'authoring', weight: 0.15 },
  { id: 'verify', weight: 0.1 },
];

const SAVE_ELSEWHERE_CODES = ['cannot-write', 'name-too-long', 'disk-full'];

function Failed({ message, error, onClose, onRetry, onElsewhere }: { message: string; error?: unknown; onClose: () => void; onRetry: () => void; onElsewhere?: () => void }): React.JSX.Element {
  const { t } = useT();
  const details = error ? errorDetails(error) : '';
  const log = error ? errorLogFile(error) : null;
  const code = typeof error === 'object' && error !== null ? (error as { errorCode?: string }).errorCode : undefined;
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            {t('common.close')}
          </Button>
          {onElsewhere && code && SAVE_ELSEWHERE_CODES.includes(code) ? (
            <Button variant="secondary" onClick={onElsewhere}>
              {t('export.failed.saveElsewhere')}
            </Button>
          ) : null}
          <Button variant="secondary" onClick={onRetry}>
            {t('export.failed.tryAgain')}
          </Button>
        </>
      }
    >
      <div className="space-y-3">
        <p className="text-sm text-destructive select-text">{t('export.failed.message', { message })}</p>
        {details ? (
          <details className="text-xs text-muted-foreground">
            <summary className="flex h-8 cursor-pointer items-center">{t('export.failed.details')}</summary>
            <pre className="max-h-40 overflow-y-auto whitespace-pre-wrap break-words rounded-lg bg-raised p-2 font-mono select-text">{details}</pre>
          </details>
        ) : null}
        {log ? (
          <Button variant="ghost" onClick={() => openErrorLog(log)}>
            {t('export.failed.openLog')}
          </Button>
        ) : null}
      </div>
    </PanelShell>
  );
}

// ---- MP4 ----

function Mp4Panel({ project, onClose, setBusy, setHeader, onBurn, onUseCanvas }: { project: Project; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void; onBurn: () => void; onUseCanvas?: (aspect: string, reframe: ReframeMode) => Promise<void> }): React.JSX.Element {
  const { t, f } = useT();
  const [profile, setProfile] = useState<ProfileId>('hq');
  const [custom, setCustom] = useState<CustomChoice>(DEFAULT_CUSTOM);
  const settings = settingsFor(profile, custom);
  // The film is cut for the shape of the export: a vertical export of a wide film follows the people, the centre, or keeps the bars.
  const [reframe, setReframe] = useState<ReframeMode>(project.reframe ?? 'smart');
  const shapeChanges = isVertical(settings.resolution) !== project.output.height > project.output.width;
  const reframeBlock = useRef<HTMLDivElement>(null);
  // The list of profiles scrolls: bring the choice into view when it appears.
  useEffect(() => {
    if (shapeChanges) {
      reframeBlock.current?.scrollIntoView({ block: 'nearest' });
    }
  }, [shapeChanges]);
  // The size every choice would give, under its name; «Personalizado» follows the settings live.
  const allSettings = React.useMemo(() => Object.fromEntries(PROFILES.map((p) => [p.id, settingsFor(p.id, custom)])), [custom]);
  const sizes = useSizeRanges(project, allSettings);
  const jobs = useJobs();
  const [hardware, setHardware] = useState(false);
  useEffect(() => {
    void window.muninn.appInfo().then((info) => setHardware(info.hw !== null));
  }, []);
  const timeOf = (id: ProfileId): string | null => {
    const seconds = sizes[id]?.seconds;
    return seconds && seconds > 0 ? timeText(jobs.estimate(filmInput(project, allSettings[id]!, seconds, hardware))) : null;
  };
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [unavailable, setUnavailable] = useState<string[]>([]);
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  // Leaving while it runs (the editor closes) stops the work on the server instead of leaving it running unseen.
  useEffect(() => () => call.current?.cancel(), []);
  useEffect(() => {
    setHeader(phase.name === 'done' ? { title: t('export.mp4.ready'), hideTabs: true } : null);
  }, [phase.name, setHeader]);
  useEffect(() => () => setHeader(null), [setHeader]);
  useEffect(() => {
    let alive = true;
    void rpc<{ formats: { id: string; available: boolean }[] }>('export.formats', {})
      .promise.then((r) => alive && setUnavailable(r.formats.filter((f) => !f.available).map((f) => f.id)))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);

  // 8K and HDR10 are checked against this machine (memory, encoder) as soon as they are chosen, not half an hour into the export.
  const [limits, setLimits] = useState<{ ok: boolean; problems: string[]; warnings: string[] } | null>(null);
  const heavy = settings.resolution === '4320p' || settings.hdr === true;
  useEffect(() => {
    if (!heavy) {
      setLimits(null);
      return;
    }
    let alive = true;
    void window.muninn.appInfo().then((info) =>
      rpc<{ ok: boolean; problems: string[]; warnings: string[] }>('render.limits', { project, resolution: settings.resolution, codec: settings.codec, hw: info.hw, hdr: settings.hdr === true, format: settings.format })
        .promise.then((r) => alive && setLimits(r))
        .catch(() => undefined),
    );
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [heavy, settings.resolution, settings.codec, settings.hdr, settings.format]);

  const renderParams = (out: string, hw: 'auto' | null): Record<string, unknown> => ({ project, out, resolution: settings.resolution, hw, codec: settings.codec, crf: settings.crf, fps: settings.fps, loudness: settings.loudness, format: settings.format, hdr: settings.hdr === true, reframe: shapeChanges ? reframe : undefined, smoothFps: settings.smoothFps === true });

  /** Puts the export in the queue with the settings as they are now; the film can be edited meanwhile. */
  const enqueue = async (): Promise<void> => {
    if (limits && !limits.ok) {
      toast.error(t('export.mp4.cannotExport'), { description: limits.problems.join(' ') });
      return;
    }
    const out = await window.muninn.pickExportPath((project.name || t('export.defaultFilmName')) + suffixFor(profile), extensionOf(settings.format));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const seconds = sizes[profile]?.seconds ?? 0;
    jobs.enqueue({ kind: 'film', title: profileTitle(profile), detail: `${project.name || t('export.defaultFilmName')} · ${baseName(out)}`, method: 'render.start', params: renderParams(out, info.hw), allow: [out], input: filmInput(project, settings, seconds, info.hw !== null) });
    toast.success(t('export.mp4.addedToQueue'), { action: { label: t('export.mp4.viewQueue'), onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  const start = async (): Promise<void> => {
    if (limits && !limits.ok) {
      toast.error(t('export.mp4.cannotExport'), { description: limits.problems.join(' ') });
      return;
    }
    if (jobs.running) {
      toast(t('export.mp4.queueBusy'), { description: t('export.mp4.queueBusyHint') });
      return;
    }
    const out = await window.muninn.pickExportPath((project.name || t('export.defaultFilmName')) + suffixFor(profile), extensionOf(settings.format));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const started = Date.now();
    setPhase({ name: 'running', stage: 'preparing', done: 0, total: 0, fps: 0, started });
    const handle = rpc<{ videoPath: string; seconds: number }>('render.start', renderParams(out, info.hw), (p: ProgressEvent) => {
      setPhase({ name: 'running', stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0, started });
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      const took = (Date.now() - started) / 1000;
      jobs.record(filmInput(project, settings, r.seconds, info.hw !== null), took);
      setPhase({ name: 'done', path: r.videoPath, seconds: took });
      jobs.afterDirect(true);
    } catch (e) {
      if (isCancelled(e) || isCancelledError(e)) {
        setPhase({ name: 'config' });
        toast(t('export.mp4.cancelled'));
      } else {
        setPhase({ name: 'error', message: friendlyError(e), error: e });
      }
    }
  };

  if (phase.name === 'running') {
    const fraction = phase.stage === 'rendering' && phase.total > 0 ? 0.1 + 0.88 * (phase.done / phase.total) : phase.stage === 'preparing' && phase.total > 0 ? 0.1 * (phase.done / phase.total) : phase.stage === 'done' ? 1 : 0.02;
    const eta = phase.stage === 'rendering' && phase.fps > 0 ? (phase.total - phase.done) / phase.fps : null;
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            {t('common.cancel')}
          </Button>
        }
      >
        <div className="space-y-5">
          <div>
            <p className="font-medium" aria-live="polite">
              {phase.stage === 'rendering' ? t('export.mp4.creating') : t('export.mp4.preparing')}
            </p>
            <p className="text-sm text-muted-foreground tabular">{phase.stage === 'rendering' ? t('export.mp4.frameOf', { done: f.number(phase.done, 0), total: f.number(phase.total, 0) }) : phase.total > 0 ? t('export.mp4.progressOf', { done: f.number(phase.done, 0), total: f.number(phase.total, 0) }) : t('export.mp4.moment')}</p>
          </div>
          <Progress value={fraction} label={t('export.mp4.progressLabel')} />
          <p className="text-xs text-muted-foreground tabular">{(eta !== null ? remainingFromSeconds(eta) : remainingText((Date.now() - phase.started) / 1000, fraction)) ?? t('export.mp4.calculatingTime')}</p>
        </div>
      </PanelShell>
    );
  }
  if (phase.name === 'done') {
    return <ExportFinished project={project} kind="film" path={phase.path} seconds={phase.seconds} onClose={onClose} onBurn={onBurn} />;
  }
  if (phase.name === 'error') {
    return <Failed message={phase.message} error={phase.error} onClose={onClose} onRetry={() => setPhase({ name: 'config' })} onElsewhere={() => void start()} />;
  }
  const set = <K extends keyof CustomChoice>(key: K, value: CustomChoice[K]): void => setCustom((c) => ({ ...c, [key]: value }));
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            {t('common.cancel')}
          </Button>
          <Button variant="secondary" onClick={() => void enqueue()}>
            <ListPlus /> {t('export.burn.addToQueue')}
          </Button>
          <Button variant="primary" onClick={() => void start()}>
            {t('export.mp4.save')}
          </Button>
        </>
      }
    >
    <div className="space-y-5">
      <div role="radiogroup" aria-label={t('export.mp4.purposeLabel')} className="space-y-1.5">
        {PROFILES.map((p) => {
          const on = p.id === profile;
          return (
            <button
              key={p.id}
              type="button"
              role="radio"
              aria-checked={on}
              onClick={() => setProfile(p.id)}
              className={cn('flex w-full items-start gap-3 rounded-lg px-3 py-2 text-left transition-colors', on ? 'bg-raised shadow-[0_0_0_1.5px_var(--accent)]' : 'hover:bg-raised/60')}
            >
              <span aria-hidden className={cn('mt-1 size-4 shrink-0 rounded-full border-2', on ? 'border-accent bg-accent shadow-[inset_0_0_0_3px_var(--raised)]' : 'border-border')} />
              <span className="min-w-0">
                <span className="block text-sm font-medium">{profileTitle(p.id)}</span>
                <span className="block text-xs text-muted-foreground">{profileHint(p.id)}</span>
                {sizes[p.id] ? (
                  <span className="flex flex-wrap gap-x-2 text-xs tabular text-muted-foreground">
                    <span data-testid={`size-${p.id}`}>{sizeRangeText(sizes[p.id]!)}</span>
                    {timeOf(p.id) ? <span data-testid={`time-${p.id}`}>· {timeOf(p.id)}</span> : null}
                  </span>
                ) : null}
              </span>
            </button>
          );
        })}
      </div>
      {profile === 'custom' ? (
        <div className="space-y-3 rounded-lg border border-border p-3">
          <div className="space-y-1.5">
            <div className="text-sm font-medium">{t('export.mp4.size')}</div>
            <Segmented<SizeChoice> label={t('export.mp4.size')} value={custom.size} onChange={(v) => setCustom((c) => ({ ...c, size: v, ...(v === '4320p' ? { codec: 'hevc' as const, format: KEEPS_VIDEO.includes(c.format) ? c.format : ('mp4' as const) } : {}) }))} options={[{ value: '720p', label: 'HD' }, { value: '1080p', label: 'Full HD' }, { value: '2160p', label: '4K' }, { value: '4320p', label: '8K' }, ...(project.output.height >= project.output.width ? [] : [{ value: '1080x1920' as const, label: t('export.mp4.sizeVertical') }])]} />
          </div>
          <div className="space-y-1.5">
            <div className="text-sm font-medium">{t('export.mp4.fps')}</div>
            <Segmented<FpsChoice> label={t('export.mp4.fps')} value={custom.fps} onChange={(v) => set('fps', v)} options={[{ value: 'same', label: t('export.mp4.fpsSame') }, { value: '24', label: '24' }, { value: '30', label: '30' }, { value: '60', label: '60' }]} />
          </div>
          {custom.fps !== 'same' ? (
            <label className="flex items-center justify-between gap-4" data-testid="smooth-row">
              <span>
                <span className="block text-sm font-medium">{t('export.mp4.smooth')}</span>
                <span className="block text-xs text-muted-foreground">{t('export.mp4.smoothHint')}</span>
              </span>
              <Switch checked={custom.smooth === true} onCheckedChange={(on) => set('smooth', on)} aria-label={t('export.mp4.smooth')} />
            </label>
          ) : null}
          <div className="space-y-1.5">
            <div className="text-sm font-medium">{t('export.mp4.quality')}</div>
            <Segmented<QualityChoice> label={t('export.mp4.quality')} value={custom.quality} onChange={(v) => set('quality', v)} options={[{ value: 'light', label: t('export.mp4.qualityLight') }, { value: 'good', label: t('export.mp4.qualityGood') }, { value: 'max', label: t('export.mp4.qualityMax') }]} />
          </div>
          <div className="space-y-1.5">
            <div className="text-sm font-medium">{t('export.mp4.fileType')}</div>
            <Select<FormatId> label={t('export.mp4.fileType')} value={custom.format} onChange={(v) => set('format', v)} className="w-full" options={FORMATS.filter((f) => !unavailable.includes(f.id)).map((f) => ({ value: f.id, label: `${f.label} (.${f.extension})` }))} />
            <p className="text-xs text-muted-foreground">{formatHint(custom.format)}</p>
          </div>
          {KEEPS_VIDEO.includes(custom.format) ? (
            <div className="space-y-1.5">
              <div className="text-sm font-medium">{t('export.mp4.videoFormat')}</div>
              <Segmented<'h264' | 'hevc'> label={t('export.mp4.videoFormat')} value={custom.codec} onChange={(v) => set('codec', v)} options={[{ value: 'h264', label: t('export.mp4.codecCompatible') }, { value: 'hevc', label: t('export.mp4.codecSmaller') }]} />
            </div>
          ) : null}
          {KEEPS_VIDEO.includes(custom.format) && custom.codec === 'hevc' ? (
            <label className="flex items-center justify-between gap-4" data-testid="hdr-row">
              <span>
                <span className="block text-sm font-medium">HDR10</span>
                <span className="block text-xs text-muted-foreground">{t('export.mp4.hdrHint')}</span>
              </span>
              <Switch checked={custom.hdr} onCheckedChange={(on) => set('hdr', on)} aria-label="HDR10" />
            </label>
          ) : null}
          {limits && (limits.problems.length > 0 || limits.warnings.length > 0) ? (
            <ul className="space-y-1 text-xs" data-testid="export-limits">
              {limits.problems.map((m) => (
                <li key={m} className="text-destructive">
                  {m}
                </li>
              ))}
              {limits.warnings.map((m) => (
                <li key={m} className="text-muted-foreground">
                  {m}
                </li>
              ))}
            </ul>
          ) : null}
        </div>
      ) : null}
      {shapeChanges ? (
        <div ref={reframeBlock} className="space-y-2" data-testid="export-reframe">
          <p className="text-sm font-medium">{t('export.mp4.reframeTitle')}</p>
          <Segmented<ReframeMode>
            label={t('export.mp4.reframeLabel')}
            className="w-full [&>button]:flex-1 [&>button]:px-1 [&>button]:text-xs"
            value={reframe}
            onChange={setReframe}
            options={[
              { value: 'smart', label: t('export.mp4.reframeSmart') },
              { value: 'centre', label: t('export.mp4.reframeCentre') },
              { value: 'bands', label: t('export.mp4.reframeBands') },
            ]}
          />
          <p className="text-xs text-muted-foreground">
            {reframe === 'smart' ? t('export.mp4.reframeSmartHint') : reframe === 'centre' ? t('export.mp4.reframeCentreHint') : t('export.mp4.reframeBandsHint')}
          </p>
          {onUseCanvas ? (
            <Button
              variant="ghost"
              data-testid="export-preview-shape"
              onClick={() => {
                const toastId = toast.loading(t('export.mp4.preparingPreview'));
                onUseCanvas(isVertical(settings.resolution) ? '9:16' : '16:9', reframe)
                  .then(() => toast.success(t('export.mp4.previewReshaped'), { id: toastId, description: t('export.mp4.previewReshapedHint') }))
                  .catch((e: unknown) => toast.error(t('export.mp4.previewFailed'), { id: toastId, description: friendlyError(e) }));
              }}
            >
              {t('export.mp4.seePreview')}
            </Button>
          ) : null}
        </div>
      ) : null}
      <PowerOption className="border-t border-border pt-4" />
    </div>
    </PanelShell>
  );
}

// ---- Discs (Blu-ray, DVD, AVCHD) ----

type DiscKind = 'bluray' | 'dvd';
type DiscFormatId = 'bd' | 'uhd' | 'dvd' | 'avchd';

interface DiscEntry {
  key: string;
  name: string;
  seconds: number;
  /** The film being edited travels as a project object; the others as files. */
  path?: string;
}

/** Song file -> the title the film's own lane shows (never the file name). */
function songTitlesOf(project: Project): Record<string, string> {
  const titles: Record<string, string> = {};
  for (const song of project.films.flatMap((f) => f.tracks.audio.flatMap((t) => t.songs))) {
    titles[song.file] = song.title?.trim() || songTitle(song.file);
  }
  return titles;
}

/** What a disc size is called to a person: not «BD-25» but the disc they buy. */
function mediaName(media: { key: string; name: string }): string {
  return tDynamic(`export.disc.media.${media.key}`, media.name);
}

function songsOf(project: Project): string[] {
  return [...new Set(project.films.flatMap((f) => f.tracks.audio.flatMap((t) => t.songs.map((s) => s.file))))];
}

function DiscPanel({ kind, project, onClose, setBusy, setHeader, onCovers }: { kind: DiscKind; project: Project; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void; /** Opens «Carátulas» (the dialog closes first) with the disc menu's template, so the covers match it. */ onCovers?: (menuTemplate?: string) => void }): React.JSX.Element {
  const { t, f } = useT();
  const [format, setFormat] = useState<DiscFormatId>(kind === 'bluray' ? 'bd' : 'dvd');
  const [title, setTitle] = useState(project.name || t('export.defaultFilmName'));
  const [entries, setEntries] = useState<DiscEntry[]>([{ key: 'current', name: project.name, seconds: 0 }]);
  const [menu, setMenu] = useState<MenuCustomization>({ ...DEFAULT_MENU, animated: kind === 'bluray' });
  const themes = useThemes();
  const themeMenu = themes.find((th) => th.id === project.films[0]?.theme)?.menuTemplate;
  const menuTouched = useRef(false);
  // The film's theme picks the menu template to start with, until the user chooses one.
  useEffect(() => {
    if (themeMenu && !menuTouched.current) {
      setMenu((m) => (m.template === themeMenu ? m : { ...m, template: themeMenu }));
    }
  }, [themeMenu]);
  const [step, setStep] = useState<'config' | 'menu'>('config');
  const [estimate, setEstimate] = useState<Estimate | null>(null);
  const [estimating, setEstimating] = useState(false);
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [burning, setBurning] = useState(false);
  const [existingIso, setExistingIso] = useState<string | null>(null);
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  // Leaving while it runs (the editor closes) stops the work on the server instead of leaving it running unseen.
  useEffect(() => () => call.current?.cancel(), []);
  const hasMenu = format !== 'avchd';
  // Which of the steps «Disco · Menú · Crear · Grabar» the screen is, for the dialog's title and indicator.
  useEffect(() => {
    const burnScreen = existingIso !== null || (phase.name === 'done' && burning);
    if (burnScreen) {
      setHeader({ title: t('export.disc.stepBurn'), step: 4, noMenu: !hasMenu });
    } else if (phase.name === 'running') {
      setHeader({ title: t('export.disc.stepCreating'), step: 3, noMenu: !hasMenu });
    } else if (phase.name === 'done') {
      setHeader({ title: t('export.disc.stepReady'), step: 3, noMenu: !hasMenu });
    } else if (phase.name === 'config' && step === 'menu' && hasMenu) {
      setHeader({ title: t('export.disc.stepMenu'), description: t('export.disc.stepMenuDescription'), step: 2, wide: true });
    } else {
      setHeader(null);
    }
  }, [existingIso, phase.name, burning, step, hasMenu, setHeader]);
  useEffect(() => () => setHeader(null), [setHeader]);

  const jobs = useJobs();
  const [hardware, setHardware] = useState(false);
  useEffect(() => {
    void window.muninn.appInfo().then((info) => setHardware(info.hw !== null));
  }, []);
  const filmsParam = React.useMemo(() => entries.map((e) => (e.path ? { path: e.path } : { project })), [project, entries]);
  const discSeconds = estimate ? estimate.films.reduce((n, f) => n + f.seconds, 0) : 0;
  const discTime = discSeconds > 0 ? timeText(jobs.estimate(discInput(project, format, discSeconds, hardware))) : null;
  const filmNames = entries.map((e) => (e.key === 'current' ? project.name : e.name));

  useEffect(() => {
    let alive = true;
    setEstimating(true);
    const timer = window.setTimeout(() => {
      rpc<Estimate>('disc.estimate', { films: filmsParam, format })
        .promise.then((r) => alive && setEstimate(r))
        .catch(() => alive && setEstimate(null))
        .finally(() => alive && setEstimating(false));
    }, 250);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, [filmsParam, format]);

  const addOther = async (): Promise<void> => {
    const path = await window.muninn.pickProject();
    if (!path || entries.some((o) => o.path === path)) {
      return;
    }
    try {
      const r = await rpc<ProjectReply>('project.open', { path }).promise;
      setEntries((prev) => [...prev, { key: path, path, name: r.project.name, seconds: r.plan.duration }]);
    } catch (e) {
      toast.error(t('export.disc.openFailed'), { description: friendlyError(e) });
    }
  };
  const move = (i: number, delta: number): void =>
    setEntries((prev) => {
      const next = [...prev];
      const j = i + delta;
      if (j < 0 || j >= next.length) {
        return prev;
      }
      [next[i], next[j]] = [next[j]!, next[i]!];
      return next;
    });

  const discParams = (out: string, hw: 'auto' | null): Record<string, unknown> => ({ films: filmsParam, out, title, format, hw, menu: hasMenu ? cleanMenu({ ...menu, animated: !!menu.animated && format === 'bd' }) : undefined });

  /** Puts the disc in the queue as it is now (project and menu are copied), so the film can be edited while it waits. */
  const enqueue = async (): Promise<void> => {
    const out = await window.muninn.pickIsoPath(title || t('export.defaultFilmName'));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    jobs.enqueue({ kind: 'disc', title: t(`export.disc.name.${format}`), detail: `${title || t('export.defaultFilmName')} · ${baseName(out)}`, method: 'disc.start', params: discParams(out, info.hw), allow: [out], input: discInput(project, format, discSeconds, info.hw !== null) });
    toast.success(t('export.mp4.addedToQueue'), { action: { label: t('export.mp4.viewQueue'), onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  const start = async (): Promise<void> => {
    if (jobs.running) {
      toast(t('export.burn.queueBusy'), { description: t('export.disc.queueBusyHint') });
      return;
    }
    const out = await window.muninn.pickIsoPath(title || t('export.defaultFilmName'));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const started = Date.now();
    setPhase({ name: 'running', stage: 'render', done: 0, total: 0, fps: 0, started });
    const handle = rpc<{ isoPath: string; problems: string[]; warnings: string[] }>('disc.start', discParams(out, info.hw), (p: ProgressEvent & { film?: number; films?: number }) => {
      setPhase({ name: 'running', stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0, started, film: p.film, films: p.films });
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      if (r.problems.length > 0) {
        setPhase({ name: 'error', message: t('export.disc.createdWithProblems', { problems: r.problems.join(' · ') }) });
      } else {
        const took = (Date.now() - started) / 1000;
        jobs.record(discInput(project, format, discSeconds, info.hw !== null), took);
        setPhase({ name: 'done', path: r.isoPath, seconds: took, extra: r.warnings });
        jobs.afterDirect(true);
      }
    } catch (e) {
      if (isCancelled(e) || isCancelledError(e)) {
        setPhase({ name: 'config' });
        setStep('config');
        toast(t('export.disc.cancelled'));
      } else {
        setPhase({ name: 'error', message: friendlyError(e), error: e });
      }
    }
  };

  const printArtwork = async (isoPath: string): Promise<void> => {
    const outDir = isoPath.replace(/[\\/][^\\/]*$/, '');
    try {
      const r = await rpc<{ files: string[] }>('disc.artwork', { project, outDir, what: 'both', template: menu.template, title, case: kind === 'dvd' ? 'dvd' : 'bd' }).promise;
      toast.success(t('export.disc.artworkSaved'), { description: t('export.disc.artworkSavedHint') });
      window.muninn.showInFolder(r.files[0] ?? isoPath);
    } catch (e) {
      toast.error(t('export.disc.artworkFailed'), { description: friendlyError(e) });
    }
  };

  if (phase.name === 'running') {
    const at = Math.max(0, DISC_STEPS.findIndex((x) => x.id === phase.stage));
    const within = phase.total > 0 ? Math.min(1, phase.done / phase.total) : 0;
    const base = DISC_STEPS.slice(0, at).reduce((s, x) => s + x.weight, 0);
    const fraction = phase.stage === 'done' ? 1 : base + (DISC_STEPS[at]?.weight ?? 0) * within;
    const left = remainingText((Date.now() - phase.started) / 1000, fraction);
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            {t('common.cancel')}
          </Button>
        }
      >
        <div className="space-y-5">
          <ol className="space-y-2" aria-live="polite">
            {DISC_STEPS.map((step, i) => (
              <li key={step.id} className={cn('flex items-center gap-3 text-sm', i < at ? 'text-muted-foreground' : i === at ? 'font-medium text-foreground' : 'text-muted-foreground/60')}>
                {i < at ? <CheckCircle2 className="size-4 text-accent-text" /> : <span className={cn('size-4 rounded-full border-2', i === at ? 'breathe border-accent' : 'border-border')} />}
                {t(`export.disc.step.${step.id}`)}
                {i === at && phase.stage === 'render' && phase.total > 0 ? <span className="ml-auto text-xs text-muted-foreground tabular">{f.percent(within)}</span> : null}
                {i === at && phase.films && phase.films > 1 ? <span className="ml-auto text-xs text-muted-foreground tabular">{t('export.disc.filmOf', { n: (phase.film ?? 0) + 1, total: phase.films })}</span> : null}
              </li>
            ))}
          </ol>
          <Progress value={fraction} label={t('export.disc.progressLabel')} />
          <p className="text-xs text-muted-foreground tabular">{t('export.disc.keepWorking', { status: left ?? t('export.mp4.calculatingTime') })}</p>
        </div>
      </PanelShell>
    );
  }
  if (existingIso) {
    return <BurnPanel iso={existingIso} onClose={onClose} onBack={() => setExistingIso(null)} setBusy={setBusy} />;
  }
  if (phase.name === 'done' && burning) {
    return <BurnPanel iso={phase.path} onClose={onClose} onBack={() => setBurning(false)} setBusy={setBusy} />;
  }
  if (phase.name === 'done') {
    return <ExportFinished project={project} kind="disc" path={phase.path} seconds={phase.seconds} extra={phase.extra} onClose={onClose} onBurn={() => setBurning(true)} onPrint={onCovers ? () => onCovers(menu.template) : () => void printArtwork(phase.path)} />;
  }
  if (phase.name === 'error') {
    return <Failed message={phase.message} error={phase.error} onClose={onClose} onRetry={() => setPhase({ name: 'config' })} onElsewhere={() => void start()} />;
  }

  if (step === 'menu' && hasMenu) {
    return (
      <PanelShell
        footer={
          <>
            <span className="mr-auto text-xs text-muted-foreground">{estimate && estimate.fits && estimate.media ? (discTime ? t('export.disc.footerSizeTime', { size: fileSize(estimate.bytes), media: mediaName(estimate.media), time: discTime }) : t('export.disc.footerSize', { size: fileSize(estimate.bytes), media: mediaName(estimate.media) })) : ''}</span>
            <Button variant="ghost" onClick={() => setStep('config')}>
              {t('common.back')}
            </Button>
            <Button variant="secondary" disabled={!!estimate && !estimate.fits} onClick={() => void enqueue()}>
              <ListPlus /> {t('export.burn.addToQueue')}
            </Button>
            <Button variant="primary" disabled={!!estimate && !estimate.fits} onClick={() => void start()}>
              {t('export.disc.create')}
            </Button>
          </>
        }
      >
        <MenuEditor films={filmsParam} title={title} value={menu} onChange={(m) => { menuTouched.current = true; setMenu(m); }} format={format === 'bd' ? 'bd' : format === 'uhd' ? 'uhd' : 'dvd'} songs={songsOf(project)} songTitles={songTitlesOf(project)} filmNames={filmNames} />
      </PanelShell>
    );
  }

  const formats: { value: DiscFormatId; label: string }[] = kind === 'bluray' ? [{ value: 'bd', label: t('export.disc.formatBd') }, { value: 'uhd', label: t('export.disc.formatUhd') }] : [{ value: 'dvd', label: t('export.disc.formatDvd') }, { value: 'avchd', label: t('export.disc.formatAvchd') }];
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            {t('common.cancel')}
          </Button>
          {hasMenu ? (
            <Button variant="primary" disabled={!!estimate && !estimate.fits} onClick={() => setStep('menu')}>
              {t('export.disc.nextMenu')}
            </Button>
          ) : (
            <>
              <Button variant="secondary" disabled={!!estimate && !estimate.fits} onClick={() => void enqueue()}>
                <ListPlus /> {t('export.burn.addToQueue')}
              </Button>
              <Button variant="primary" disabled={!!estimate && !estimate.fits} onClick={() => void start()}>
                {t('export.disc.create')}
              </Button>
            </>
          )}
        </>
      }
    >
      <div className="space-y-5">
        <div className="space-y-2">
          <div className="text-sm font-medium">{kind === 'bluray' ? t('export.disc.quality') : t('export.disc.type')}</div>
          <Segmented label={t('export.disc.type')} value={format} onChange={setFormat} options={formats} />
          <p className="text-xs text-muted-foreground">{t(`export.disc.hint.${format}`)}</p>
        </div>
        <div className="space-y-2">
          <label className="text-sm font-medium" htmlFor="disc-title">
            {t('export.disc.titleLabel')}
          </label>
          <Input id="disc-title" className="w-full" value={title} onChange={(e) => setTitle(e.target.value)} placeholder={t('export.defaultFilmName')} />
        </div>
        <div className="space-y-2">
          <div className="text-sm font-medium">{t('export.disc.films')}</div>
          <ul className="space-y-1.5">
            {entries.map((o, i) => (
              <li key={o.key} className="flex h-10 items-center gap-2 rounded-lg bg-raised px-3 text-sm">
                <Disc3 className={cn('size-4', o.key === 'current' ? 'text-accent-text' : 'text-muted-foreground')} />
                <span className="min-w-0 flex-1 truncate">{filmNames[i]}</span>
                {o.key === 'current' ? <span className="text-xs text-muted-foreground">{t('export.disc.thisFilm')}</span> : <span className="text-xs text-muted-foreground tabular">{clock(o.seconds)}</span>}
                {entries.length > 1 ? (
                  <>
                    <button type="button" aria-label={t('export.queue.moveUp', { title: filmNames[i] ?? '' })} disabled={i === 0} onClick={() => move(i, -1)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
                      <ArrowUp className="size-3.5" />
                    </button>
                    <button type="button" aria-label={t('export.queue.moveDown', { title: filmNames[i] ?? '' })} disabled={i === entries.length - 1} onClick={() => move(i, 1)} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-foreground disabled:opacity-30">
                      <ArrowDown className="size-3.5" />
                    </button>
                  </>
                ) : null}
                {o.key !== 'current' ? (
                  <button type="button" aria-label={t('export.queue.removeJob', { title: o.name })} onClick={() => setEntries((prev) => prev.filter((x) => x.key !== o.key))} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-destructive">
                    <X className="size-3.5" />
                  </button>
                ) : null}
              </li>
            ))}
          </ul>
          <Button variant="ghost" onClick={() => void addOther()}>
            <Plus /> {t('export.disc.addOther')}
          </Button>
        </div>
        <div className={cn('rounded-lg border px-3 py-2.5 text-sm', estimate && !estimate.fits ? 'border-destructive/50' : 'border-border')} aria-live="polite">
          {estimating && !estimate ? (
            <span className="text-muted-foreground">{t('export.disc.calculating')}</span>
          ) : estimate ? (
            <>
              <p>{estimate.fits && estimate.media ? t('export.disc.sizeFits', { size: fileSize(estimate.bytes), media: mediaName(estimate.media) }) : t('export.disc.sizeNoFit', { size: fileSize(estimate.bytes) })}</p>
              {discTime ? (
                <p className="mt-1 text-xs text-muted-foreground tabular" data-testid="disc-time">
                  {discTime}.
                </p>
              ) : null}
              {estimate.warnings.map((w) => (
                <p key={w} className="mt-1 text-xs text-accent-text">
                  {w}
                </p>
              ))}
            </>
          ) : (
            <span className="text-muted-foreground">{t('export.disc.sizeFailed')}</span>
          )}
        </div>
        <PowerOption className="border-t border-border pt-4" />
        {kind === 'bluray' ? (
          <Button variant="ghost" onClick={() => void window.muninn.pickIsoFile().then((p) => p && setExistingIso(p))}>
            <Disc3 /> {t('export.disc.burnExisting')}
          </Button>
        ) : null}
      </div>
    </PanelShell>
  );
}

export function ExportDialog({ open, onOpenChange, project, projectPath, playhead, onUseCanvas, onCovers }: { open: boolean; onOpenChange: (open: boolean) => void; project: Project; /** The project file, to find the saved cover design beside it. */ projectPath?: string | null; playhead?: number; /** Opens «Carátulas» after a disc is made. */ onCovers?: (menuTemplate?: string) => void; /** Puts the film in another shape in the editor (so the preview shows it). */ onUseCanvas?: (aspect: string, reframe: ReframeMode) => Promise<void> }): React.JSX.Element {
  const { t } = useT();
  const [tab, setTab] = useState<'mp4' | 'bluray' | 'dvd' | 'photobook' | 'more'>('mp4');
  const tabs: { value: 'mp4' | 'bluray' | 'dvd' | 'photobook' | 'more'; label: string }[] = [
    { value: 'mp4', label: t('export.dialog.tabMp4') },
    { value: 'bluray', label: 'Blu-ray' },
    { value: 'dvd', label: 'DVD' },
    { value: 'photobook', label: t('photobook.tab') },
    { value: 'more', label: t('common.more') },
  ];
  const [busy, setBusy] = useState(false);
  const [header, setHeader] = useState<DialogHeader | null>(null);
  // A panel with unsaved edits (the photobook preview) registers a guard that asks before the dialog closes or changes tab.
  const guard = useRef<(() => boolean) | null>(null);
  const allowed = (): boolean => guard.current === null || guard.current();
  const close = (): void => {
    if (allowed()) {
      onOpenChange(false);
    }
  };
  const wide = header?.wide === true;
  const inFlow = (header?.step ?? 1) > 1 || header?.hideTabs === true;
  useKeepAwake('export', busy);
  useEffect(() => {
    markBusy('export', busy ? t('export.dialog.busy') : null);
    return () => markBusy('export', null);
  }, [busy]);
  return (
    <Dialog open={open} onOpenChange={(o) => (busy || (!o && !allowed()) ? undefined : onOpenChange(o))}>
      <DialogContent
        title={header?.title ?? t('export.dialog.title')}
        description={busy || header ? header?.description : t('export.dialog.description')}
        closable={!busy}
        onEscapeKeyDown={(e) => (document.activeElement?.getAttribute('role') === 'application' ? e.preventDefault() : undefined)}
        bodyClassName="flex min-h-0 flex-1 flex-col"
        className={cn('flex flex-col transition-[width] duration-200 motion-reduce:transition-none', wide ? 'h-[min(820px,calc(100vh-48px))] w-[min(1080px,calc(100vw-48px))]' : 'h-[min(640px,calc(100vh-48px))] w-[min(580px,calc(100vw-48px))]')}
      >
        {!busy && !inFlow ? <Segmented label={t('export.dialog.formatLabel')} className="mb-6 w-full shrink-0 [&>button]:flex-1 [&>button]:px-2" value={tab} onChange={(next) => (allowed() ? setTab(next) : undefined)} options={tabs} /> : null}
        {header?.step && header.step > 1 ? <StepIndicator step={header.step} noMenu={header.noMenu} /> : null}
        {open && tab === 'mp4' ? <Mp4Panel key="mp4" project={project} onClose={close} setBusy={setBusy} setHeader={setHeader} onBurn={() => setTab('bluray')} onUseCanvas={onUseCanvas} /> : null}
        {open && tab === 'photobook' ? <PhotobookPanel key="photobook" project={project} projectPath={projectPath} onClose={close} setBusy={setBusy} setHeader={setHeader} guardRef={guard} /> : null}
        {open && tab === 'bluray' ? <DiscPanel key="bd" kind="bluray" project={project} onClose={close} setBusy={setBusy} setHeader={setHeader} onCovers={onCovers} /> : null}
        {open && tab === 'dvd' ? <DiscPanel key="dvd" kind="dvd" project={project} onClose={close} setBusy={setBusy} setHeader={setHeader} onCovers={onCovers} /> : null}
        {open && tab === 'more' ? <ExtrasPanel key="more" project={project} onClose={close} setBusy={setBusy} playhead={playhead} /> : null}
      </DialogContent>
    </Dialog>
  );
}

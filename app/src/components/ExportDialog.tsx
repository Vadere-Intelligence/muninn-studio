import { AlertTriangle, ArrowDown, ArrowUp, AudioLines, BookImage, CheckCircle2, ChevronRight, Disc3, Ellipsis, Image as ImageIcon, Images, ListPlus, ListTodo, MessageCircle, Monitor, Plus, Printer, Send, Share2, SlidersHorizontal, Smartphone, Sparkles, Tv, Usb, X } from 'lucide-react';
import { RadioGroup } from 'radix-ui';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Select } from '@/components/ui/select';
import { Skeleton } from '@/components/ui/skeleton';
import { WorkingNote } from '@/components/WorkingNote';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { timeText } from '@/lib/estimate';
import { discInput, filmInput } from '@/lib/exportEstimate';
import { useJobs, useKeepAwake } from '@/lib/jobs';
import { PowerOption } from '@/components/PowerOption';
import { QueueButtons, QueueEntry, QueueList, QueueSummary } from '@/components/QueuePanel';
import { ModelOffer } from '@/components/ModelOffer';
import { sizeRangeText, useSizeRanges } from '@/lib/exportSize';
import { DEFAULT_CUSTOM, FORMATS, KEEPS_VIDEO, PROFILES, extensionOf, formatHint, profileHint, profileTitle, isVertical, settingsFor, suffixFor, type CustomChoice, type FormatId, type FpsChoice, type ProfileId, type QualityChoice, type SizeChoice } from '@/lib/exportProfiles';
import { BurnPanel } from '@/components/BurnPanel';
import { CoversDialog } from '@/components/covers/CoversDialog';
import { ExportScopePicker, scopedProject, type ExportScope } from '@/components/ExportScope';
import { sectionLengths } from '@/lib/sectionInfo';
import { filledViews } from '@/lib/sections';
import { ExportFinished } from '@/components/ExportFinished';
import { PanelShell, renderAt, renderFraction, renderLines, RenderPeek, roughSize, RunningPanel, StepIndicator, type DialogHeader } from '@/components/ExportShell';
import { ExtrasPanel, filmSeconds, YOUTUBE_UPLOAD_URL, type ExtraView } from '@/components/ExtrasPanel';
import { MenuEditor } from '@/components/MenuEditor';
import { PhotobookPanel } from '@/components/PhotobookPanel';
import type { DiscImageKind } from '@/lib/burn';
import { cleanMenu, DEFAULT_MENU, type MenuCustomization } from '@/lib/disc';
import { t, tDynamic, useT } from '@/lib/i18n';
import { useModelFeature } from '@/lib/modelFeatures';
import { plainWarnings } from '@/lib/serverInfo';
import { useThemes } from '@/lib/themes';
import { baseName, clock, songTitle } from '@/lib/format';
import { errorDetails, errorLogFile, friendlyError, isCancelledError, openErrorLog } from '@/lib/errors';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project, ProjectReply, ReframeMode } from '@/lib/types';
import { markBusy } from '@/lib/busy';
import { useSlow } from '@/lib/slow';
import { cn } from '@/lib/utils';
import { runWorking } from '@/lib/working';

type Phase = { name: 'config' } | { name: 'running'; stage: string; done: number; total: number; fps: number; started: number; film?: number; films?: number } | { name: 'done'; path: string; seconds: number; extra?: string[] } | { name: 'error'; message: string; error?: unknown };

interface Estimate {
  films: { name: string; seconds: number; bytes: number }[];
  bytes: number;
  media: { key: string; name: string; usableBytes: number } | null;
  fits: boolean;
  reduced?: boolean;
  suggestedMedia?: { key: string; name: string; usableBytes: number } | null;
  /** A film has selectable subtitles, which a disc cannot carry: they only reach it painted on the picture. */
  softSubtitles?: boolean;
  warnings: string[];
}

const DISC_STEPS: { id: 'render' | 'encode' | 'menus' | 'authoring' | 'verify'; weight: number }[] = [
  { id: 'render', weight: 0.35 },
  { id: 'encode', weight: 0.35 },
  { id: 'menus', weight: 0.05 },
  { id: 'authoring', weight: 0.15 },
  { id: 'verify', weight: 0.1 },
];

const SAVE_ELSEWHERE_CODES = ['cannot-write', 'name-too-long', 'disk-full'];

/** What failed: the heading of the error screen names it. */
type FailedWhat = 'film' | 'disc';

function Failed({ what, message, error, onClose, onRetry, onElsewhere }: { what: FailedWhat; message: string; error?: unknown; onClose: () => void; onRetry: () => void; onElsewhere?: () => void }): React.JSX.Element {
  const { t } = useT();
  const details = error ? errorDetails(error) : '';
  const log = error ? errorLogFile(error) : null;
  const code = typeof error === 'object' && error !== null ? (error as { errorCode?: string }).errorCode : undefined;
  const elsewhere = onElsewhere && code && SAVE_ELSEWHERE_CODES.includes(code);
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            {t('common.close')}
          </Button>
          <Button variant={elsewhere ? 'secondary' : 'primary'} onClick={onRetry}>
            {t('export.failed.tryAgain')}
          </Button>
          {elsewhere ? (
            <Button variant="primary" onClick={onElsewhere}>
              {t('export.failed.saveElsewhere')}
            </Button>
          ) : null}
        </>
      }
    >
      <div className="space-y-3" role="alert">
        <h3 className="flex items-center gap-2 font-display text-lg font-semibold tracking-tight">
          <AlertTriangle className="size-5 shrink-0 text-destructive" aria-hidden />
          {what === 'disc' ? t('export.failed.titleDisc') : t('export.failed.titleFilm')}
        </h3>
        <p className="text-sm select-text">{message}</p>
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

// ---- Film (MP4 and the other video files) ----

/** One choice of the film's file: its name, what it is for, and how big and how long. */
function ProfileText({ id, size, time, sizing }: { id: ProfileId; size: string | null; time: string | null; /** The size is being worked out: its place is kept in grey. */ sizing: boolean }): React.JSX.Element {
  return (
    <span className="min-w-0">
      <span className="block text-sm font-medium">{profileTitle(id)}</span>
      <span className="block text-xs text-muted-foreground">{profileHint(id)}</span>
      {size ? (
        <span className="flex flex-wrap gap-x-2 text-xs tabular text-muted-foreground">
          <span data-testid={`size-${id}`}>{size}</span>
          {time ? <span data-testid={`time-${id}`}>· {time}</span> : null}
        </span>
      ) : sizing ? (
        <Skeleton className="my-0.5 h-3 w-44" />
      ) : null}
    </span>
  );
}

function Mp4Panel({ whole, section, profiles, onBack, onClose, setBusy, setHeader, onDisc, onUseCanvas }: { /** The film with all its sections. */ whole: Project; /** The one on screen. */ section: Project; /** The choices this destination offers; the first one is chosen. */ profiles: ProfileId[]; onBack: () => void; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void; /** «Hacer un disco» on the finished screen. */ onDisc: () => void; onUseCanvas?: (aspect: string, reframe: ReframeMode) => Promise<void> }): React.JSX.Element {
  const { t } = useT();
  const [profile, setProfile] = useState<ProfileId>(profiles[0] ?? 'hq');
  const [custom, setCustom] = useState<CustomChoice>(DEFAULT_CUSTOM);
  const settings = settingsFor(profile, custom);
  const [scope, setScope] = useState<ExportScope>('all');
  const project = scopedProject(whole, section, scope);
  // The film is cut for the shape of the export: a vertical export of a wide film follows the people, the centre, or keeps the bars.
  const [reframe, setReframe] = useState<ReframeMode>(project.reframe ?? 'smart');
  const shapeChanges = isVertical(settings.resolution) !== project.output.height > project.output.width;
  // The size every choice would give, under its name; «Formato a medida» follows the settings live.
  const allSettings = React.useMemo(() => Object.fromEntries(PROFILES.filter((p) => profiles.includes(p.id)).map((p) => [p.id, settingsFor(p.id, custom)])), [custom, profiles]);
  const { ranges: sizes, pending: sizing } = useSizeRanges(project, allSettings);
  const jobs = useJobs();
  const [hardware, setHardware] = useState(false);
  useEffect(() => {
    void window.muninn.appInfo().then((info) => setHardware(info.hw !== null));
  }, []);
  // «Suavizar movimiento» draws the missing frames with the «Cámara lenta» extra: without it the switch is off and the extra is offered.
  const smoothAvailable = useModelFeature('slow-motion');
  const [smoothInstalled, setSmoothInstalled] = useState(false);
  const canSmooth = smoothAvailable !== false || smoothInstalled;
  const timeOf = (id: ProfileId): string | null => {
    const seconds = sizes[id]?.seconds;
    return seconds && seconds > 0 ? timeText(jobs.estimate(filmInput(project, allSettings[id]!, seconds, hardware))) : null;
  };
  const [phase, setPhase] = useState<Phase>({ name: 'config' });
  const [unavailable, setUnavailable] = useState<string[]>([]);
  const [otherFormats, setOtherFormats] = useState(false);
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  // Leaving while it runs (the editor closes) stops the work on the server instead of leaving it running unseen.
  useEffect(() => () => call.current?.cancel(), []);
  useEffect(() => {
    setHeader(phase.name === 'done' ? { title: t('export.mp4.ready'), hideTabs: true } : phase.name === 'error' ? { title: t('export.failed.headerTitle'), hideTabs: true } : null);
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
  const [checking, setChecking] = useState(false);
  const slowCheck = useSlow(checking);
  useEffect(() => {
    if (!heavy) {
      setLimits(null);
      return;
    }
    let alive = true;
    setChecking(true);
    void window.muninn.appInfo().then((info) =>
      rpc<{ ok: boolean; problems: string[]; warnings: string[] }>('render.limits', { project, resolution: settings.resolution, codec: settings.codec, hw: info.hw, hdr: settings.hdr === true, format: settings.format })
        .promise.then((r) => alive && setLimits(r))
        .catch(() => undefined)
        .finally(() => alive && setChecking(false)),
    );
    return () => {
      alive = false;
      setChecking(false);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [heavy, settings.resolution, settings.codec, settings.hdr, settings.format]);

  const renderParams = (out: string, hw: 'auto' | null, film = project): Record<string, unknown> => ({ project: film, out, resolution: settings.resolution, hw, codec: settings.codec, crf: settings.crf, fps: settings.fps, loudness: settings.loudness, format: settings.format, hdr: settings.hdr === true, reframe: shapeChanges ? reframe : undefined, smoothFps: settings.smoothFps === true && canSmooth });
  const fileBase = (): string => (project.name || t('export.defaultFilmName')) + suffixFor(profile);

  /** «Un vídeo por sección»: one job each, in the folder the person picks. A video that is already there is never written over. */
  const enqueueEach = async (): Promise<void> => {
    const views = filledViews(whole);
    // numbered, so they sort in the order of the film
    const outs = await window.muninn.pickOutputFiles(views.map((v, i) => `${whole.name || t('export.defaultFilmName')} - ${i + 1} ${v.name}${suffixFor(profile)}`), extensionOf(settings.format));
    if (!outs) {
      return;
    }
    const info = await window.muninn.appInfo();
    views.forEach((film, i) => {
      const out = outs[i]!;
      jobs.enqueue({ kind: 'film', title: `${film.name} · ${profileTitle(profile)}`, detail: baseName(out), method: 'render.start', params: renderParams(out, info.hw, film), allow: [out], input: filmInput(film, settings, filmSeconds(film), info.hw !== null) });
    });
    toast.success(t('sections.export.queued', { count: views.length }));
    jobs.setPanelOpen(true);
    onClose();
  };

  /** Puts the export in the queue with the settings as they are now; the film can be edited meanwhile. */
  const enqueue = async (): Promise<void> => {
    if (limits && !limits.ok) {
      toast.error(t('export.mp4.cannotExport'), { description: limits.problems.join(' ') });
      return;
    }
    if (scope === 'each') {
      await enqueueEach();
      return;
    }
    const out = await window.muninn.pickExportPath(fileBase(), extensionOf(settings.format));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const seconds = sizes[profile]?.seconds ?? 0;
    jobs.enqueue({ kind: 'film', title: `${project.name || t('export.defaultFilmName')} · ${profileTitle(profile)}`, detail: baseName(out), method: 'render.start', params: renderParams(out, info.hw), allow: [out], input: filmInput(project, settings, seconds, info.hw !== null) });
    toast.success(t('export.mp4.addedToQueue'), { action: { label: t('export.mp4.viewQueue'), onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  const start = async (): Promise<void> => {
    if (limits && !limits.ok) {
      toast.error(t('export.mp4.cannotExport'), { description: limits.problems.join(' ') });
      return;
    }
    if (scope === 'each') {
      await enqueueEach();
      return;
    }
    if (jobs.running) {
      // Another job is running: offer the queue instead of refusing.
      toast(t('export.mp4.queueBusy'), { description: t('export.mp4.queueBusyHint'), action: { label: t('export.mp4.queueBusyAction'), onClick: () => void enqueue() } });
      return;
    }
    const out = await window.muninn.pickExportPath(fileBase(), extensionOf(settings.format));
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const started = Date.now();
    setPhase({ name: 'running', stage: 'preparing', done: 0, total: 0, fps: 0, started });
    const handle = rpc<{ videoPath: string; seconds: number; warnings?: string[] }>('render.start', renderParams(out, info.hw), (p: ProgressEvent) => {
      setPhase({ name: 'running', stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0, started });
    });
    call.current = handle;
    try {
      const r = await handle.promise;
      const took = (Date.now() - started) / 1000;
      jobs.record(filmInput(project, settings, r.seconds, info.hw !== null), took);
      if (profile === 'youtube') {
        window.muninn.openExternal(YOUTUBE_UPLOAD_URL);
      }
      setPhase({ name: 'done', path: r.videoPath, seconds: took, extra: [...plainWarnings(r.warnings), ...(profile === 'youtube' ? [t('music.extras.youtubeNote')] : [])] });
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
    const length = sizes[profile]?.seconds ?? filmSeconds(project);
    const lines = renderLines(phase, length);
    return <RunningPanel title={lines.title} fraction={renderFraction(phase)} detail={lines.detail} secondsLeft={lines.seconds} started={phase.started} onCancel={() => call.current?.cancel()} what="film" picture={<RenderPeek project={project} at={renderAt(phase, length)} />} />;
  }
  if (phase.name === 'done') {
    return <ExportFinished project={project} kind="film" path={phase.path} seconds={phase.seconds} extra={phase.extra} onDisc={onDisc} />;
  }
  if (phase.name === 'error') {
    return <Failed what="film" message={phase.message} error={phase.error} onClose={onClose} onRetry={() => setPhase({ name: 'config' })} onElsewhere={() => void start()} />;
  }
  const set = <K extends keyof CustomChoice>(key: K, value: CustomChoice[K]): void => setCustom((c) => ({ ...c, [key]: value }));
  const mainFormats: FormatId[] = ['mp4', 'mov', 'mkv'];
  const showAllFormats = otherFormats || !mainFormats.includes(custom.format);
  const formatOptions = FORMATS.filter((f) => !unavailable.includes(f.id) && (showAllFormats || mainFormats.includes(f.id)));
  const sizeOf = (id: ProfileId): string | null => (sizes[id] ? sizeRangeText(sizes[id]!) : null);
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onBack}>
            {t('common.back')}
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
      <ExportScopePicker whole={whole} section={section} value={scope} onChange={setScope} each />
      {profiles.length > 1 ? (
        // One Tab stop; the arrows move and choose, as in any group of radio buttons.
        <RadioGroup.Root value={profile} onValueChange={(v) => setProfile(v as ProfileId)} aria-label={t('export.mp4.purposeLabel')} className="space-y-1.5">
          {profiles.map((id) => {
            const on = id === profile;
            return (
              <RadioGroup.Item key={id} value={id} onFocus={() => setProfile(id)} className={cn('flex w-full items-start gap-3 rounded-lg px-3 py-2 text-left transition-colors', on ? 'bg-raised' : 'hover:bg-raised/60')}>
                <span aria-hidden className={cn('mt-1 size-4 shrink-0 rounded-full border-2', on ? 'border-accent bg-accent shadow-[inset_0_0_0_3px_var(--raised)]' : 'border-muted-foreground/60')} />
                <ProfileText id={id} size={sizeOf(id)} time={timeOf(id)} sizing={sizing.has(id)} />
              </RadioGroup.Item>
            );
          })}
        </RadioGroup.Root>
      ) : (
        <p className="flex min-h-5 flex-wrap gap-x-2 text-sm tabular text-muted-foreground">
          {sizeOf(profile) ? <span data-testid={`size-${profile}`}>{sizeOf(profile)}</span> : sizing.has(profile) ? <Skeleton className="my-0.5 h-4 w-52" /> : null}
          {sizeOf(profile) && timeOf(profile) ? <span data-testid={`time-${profile}`}>· {timeOf(profile)}</span> : null}
        </p>
      )}
      {profile === 'custom' ? (
        <div className="space-y-4">
          <div className="space-y-1.5">
            <div className="text-sm font-medium">{t('export.mp4.size')}</div>
            <Segmented<SizeChoice> label={t('export.mp4.size')} value={custom.size} onChange={(v) => setCustom((c) => ({ ...c, size: v, ...(v === '4320p' ? { codec: 'hevc' as const, format: KEEPS_VIDEO.includes(c.format) ? c.format : ('mp4' as const) } : {}) }))} options={[{ value: '720p', label: 'HD' }, { value: '1080p', label: 'Full HD' }, { value: '2160p', label: '4K' }, { value: '4320p', label: '8K' }, ...(project.output.height >= project.output.width ? [] : [{ value: '1080x1920' as const, label: t('export.mp4.sizeVertical') }])]} />
          </div>
          <div className="space-y-1.5">
            <div className="text-sm font-medium">{t('export.mp4.fps')}</div>
            <Segmented<FpsChoice> label={t('export.mp4.fps')} value={custom.fps} onChange={(v) => set('fps', v)} options={[{ value: 'same', label: t('export.mp4.fpsSame') }, { value: '24', label: '24' }, { value: '30', label: '30' }, { value: '60', label: '60' }]} />
          </div>
          {custom.fps !== 'same' ? (
            <div className="space-y-2" data-testid="smooth-row">
              <label className="flex items-center justify-between gap-4">
                <span>
                  <span className="block text-sm font-medium">{t('export.mp4.smooth')}</span>
                  <span className="block text-xs text-muted-foreground">{t('export.mp4.smoothHint')}</span>
                </span>
                <Switch checked={custom.smooth === true && canSmooth} disabled={!canSmooth} onCheckedChange={(on) => set('smooth', on)} aria-label={t('export.mp4.smooth')} />
              </label>
              {!canSmooth ? <ModelOffer pack="slow-motion" onInstalled={() => setSmoothInstalled(true)} /> : null}
            </div>
          ) : null}
          <div className="space-y-1.5">
            <div className="text-sm font-medium">{t('export.mp4.quality')}</div>
            <Segmented<QualityChoice> label={t('export.mp4.quality')} value={custom.quality} onChange={(v) => set('quality', v)} options={[{ value: 'light', label: t('export.mp4.qualityLight') }, { value: 'good', label: t('export.mp4.qualityGood') }, { value: 'max', label: t('export.mp4.qualityMax') }]} />
          </div>
          <div className="space-y-1.5">
            <div className="text-sm font-medium">{t('export.mp4.fileType')}</div>
            <Select<FormatId> label={t('export.mp4.fileType')} value={custom.format} onChange={(v) => set('format', v)} className="w-full" options={formatOptions.map((f) => ({ value: f.id, label: `${f.label} (.${f.extension})` }))} />
            <p className="text-xs text-muted-foreground">{formatHint(custom.format)}</p>
            {!showAllFormats ? (
              <Button variant="ghost" className="-ml-2 h-8 px-2 text-xs" onClick={() => setOtherFormats(true)}>
                {t('export.mp4.otherFormats')}
              </Button>
            ) : null}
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
                <span className="block text-sm font-medium">{t('export.mp4.hdr')}</span>
                <span className="block text-xs text-muted-foreground">{t('export.mp4.hdrHint')}</span>
              </span>
              <Switch checked={custom.hdr} onCheckedChange={(on) => set('hdr', on)} aria-label={t('export.mp4.hdr')} />
            </label>
          ) : null}
          {slowCheck ? <WorkingNote text={t('export.mp4.checkingLimits')} /> : null}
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
        <div className="space-y-2" data-testid="export-reframe">
          <p className="text-sm font-medium">{t(isVertical(settings.resolution) ? 'export.mp4.reframeTitle' : 'export.mp4.reframeTitleTall')}</p>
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
                onUseCanvas(isVertical(settings.resolution) ? '9:16' : '16:9', reframe)
                  .then(() => toast.success(t('export.mp4.previewReshaped'), { description: t('export.mp4.previewReshapedHint') }))
                  .catch((e: unknown) => !isCancelled(e) && toast.error(t('export.mp4.previewFailed'), { description: friendlyError(e) }));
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
  /** One section of the film being edited, as a project of its own. */
  section?: Project;
}

/** What the film being edited puts on the disc: itself, or each of its sections (they are in the menu one by one). */
function ownEntries(project: Project): DiscEntry[] {
  const views = project.films.length > 1 ? filledViews(project) : [];
  return views.length > 1 ? views.map((section, i) => ({ key: `section:${project.films.find((f) => f.id === section.films[0]!.id)?.id ?? i}`, name: section.name, seconds: filmSeconds(section), section })) : [{ key: 'current', name: project.name, seconds: 0 }];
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

/** Which blank disc a format needs. */
function imageKindOf(format: DiscFormatId): DiscImageKind {
  return format === 'dvd' ? 'dvd' : format === 'avchd' ? 'avchd' : 'bluray';
}

function DiscPanel({ kind, project, projectPath, onBack, onClose, setBusy, setHeader }: { kind: DiscKind; project: Project; projectPath?: string | null; onBack: () => void; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void }): React.JSX.Element {
  const { t, f } = useT();
  const [format, setFormat] = useState<DiscFormatId>(kind === 'bluray' ? 'bd' : 'dvd');
  const [title, setTitle] = useState(project.name || t('export.defaultFilmName'));
  // An empty title falls back to the film's name, in the menu and in the file name alike.
  const discTitle = title.trim() || project.name || t('export.defaultFilmName');
  const [entries, setEntries] = useState<DiscEntry[]>(() => ownEntries(project));
  const sections = entries.filter((e) => e.section).length;
  // A Blu-ray menu moves and plays the film's first song, as the film itself would.
  const [menu, setMenu] = useState<MenuCustomization>({ ...DEFAULT_MENU, animated: kind === 'bluray', musicFile: kind === 'bluray' ? (songsOf(project)[0] ?? null) : null });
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
  const [burned, setBurned] = useState<{ dryRun: boolean } | null>(null);
  const [existingIso, setExistingIso] = useState<string | null>(null);
  const [coversOpen, setCoversOpen] = useState(false);
  // Selectable subtitles cannot go on a disc: «Poner los subtítulos en la imagen» paints them on its picture (the project is not changed).
  const [burnSubtitles, setBurnSubtitles] = useState(false);
  const slowEstimate = useSlow(estimating);
  const call = useRef<{ cancel: () => void } | null>(null);
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  // Leaving while it runs (the editor closes) stops the work on the server instead of leaving it running unseen.
  useEffect(() => () => call.current?.cancel(), []);
  const hasMenu = format !== 'avchd';
  // Which of the steps «Disco · Menú · Crear · Grabar» the screen is, for the dialog's title and indicator. Step 5 means all four are done.
  useEffect(() => {
    const burnScreen = existingIso !== null || (phase.name === 'done' && burning);
    if (burnScreen && burned) {
      setHeader({ title: burned.dryRun ? t('export.burn.doneTitleDryRun') : t('export.burn.doneTitle'), step: 5, noMenu: !hasMenu });
    } else if (burnScreen) {
      setHeader({ title: t('export.disc.stepBurn'), step: 4, noMenu: !hasMenu });
    } else if (phase.name === 'running') {
      setHeader({ title: t('export.disc.stepCreating'), step: 3, noMenu: !hasMenu });
    } else if (phase.name === 'done') {
      setHeader({ title: t('export.disc.stepReady'), description: t('export.disc.stepReadyDescription'), step: 4, noMenu: !hasMenu });
    } else if (phase.name === 'error') {
      setHeader({ title: t('export.failed.headerTitle'), hideTabs: true });
    } else if (phase.name === 'config' && step === 'menu' && hasMenu) {
      setHeader({ title: t('export.disc.stepMenu'), description: t('export.disc.stepMenuDescription'), step: 2, wide: true });
    } else {
      setHeader(null);
    }
  }, [existingIso, phase.name, burning, burned, step, hasMenu, setHeader]);
  useEffect(() => () => setHeader(null), [setHeader]);

  const jobs = useJobs();
  const [hardware, setHardware] = useState(false);
  useEffect(() => {
    void window.muninn.appInfo().then((info) => setHardware(info.hw !== null));
  }, []);
  const filmsParam = React.useMemo(() => entries.map((e) => (e.path ? { path: e.path } : { project: e.section ?? project })), [project, entries]);
  const discSeconds = estimate ? estimate.films.reduce((n, f) => n + f.seconds, 0) : 0;
  const discTime = discSeconds > 0 ? timeText(jobs.estimate(discInput(project, format, discSeconds, hardware))) : null;
  const filmNames = entries.map((e) => (e.key === 'current' ? project.name : e.name));

  useEffect(() => {
    let alive = true;
    setEstimating(true);
    const timer = window.setTimeout(() => {
      rpc<Estimate>('disc.estimate', { films: filmsParam, format, burnSubtitles: burnSubtitles || undefined })
        .promise.then((r) => alive && setEstimate(r))
        .catch(() => alive && setEstimate(null))
        .finally(() => alive && setEstimating(false));
    }, 250);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
  }, [filmsParam, format, burnSubtitles]);

  const addOther = async (): Promise<void> => {
    const path = await window.muninn.pickProject();
    if (!path || entries.some((o) => o.path === path)) {
      return;
    }
    try {
      const r = await runWorking({ title: t('export.disc.openingOther'), detail: baseName(path) }, () => rpc<ProjectReply>('project.open', { path }).promise);
      // a film with sections goes on the disc with all of them
      const lengths = r.project.films.length > 1 ? await sectionLengths(r.project).catch(() => null) : null;
      setEntries((prev) => [...prev, { key: path, path, name: r.project.name, seconds: lengths ? [...lengths.values()].reduce((sum, x) => sum + x, 0) : r.plan.duration }]);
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

  const discParams = (out: string, hw: 'auto' | null): Record<string, unknown> => ({ films: filmsParam, out, title: discTitle, format, hw, menu: hasMenu ? cleanMenu({ ...menu, animated: !!menu.animated && format === 'bd' }) : undefined, burnSubtitles: burnSubtitles || undefined });

  /** Puts the disc in the queue as it is now (project and menu are copied), so the film can be edited while it waits. */
  const enqueue = async (): Promise<void> => {
    const out = await window.muninn.pickIsoPath(discTitle);
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    jobs.enqueue({ kind: 'disc', title: `${discTitle} · ${t(`export.disc.name.${format}`)}`, detail: baseName(out), method: 'disc.start', params: discParams(out, info.hw), allow: [out], input: discInput(project, format, discSeconds, info.hw !== null) });
    toast.success(t('export.mp4.addedToQueue'), { action: { label: t('export.mp4.viewQueue'), onClick: () => jobs.setPanelOpen(true) } });
    onClose();
  };

  const start = async (): Promise<void> => {
    if (jobs.running) {
      toast(t('export.burn.queueBusy'), { description: t('export.disc.queueBusyHint'), action: { label: t('export.mp4.queueBusyAction'), onClick: () => void enqueue() } });
      return;
    }
    const out = await window.muninn.pickIsoPath(discTitle);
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
        setPhase({ name: 'done', path: r.isoPath, seconds: took, extra: plainWarnings(r.warnings) });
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

  const covers = <CoversDialog open={coversOpen} onOpenChange={setCoversOpen} project={project} projectPath={projectPath ?? null} menuTemplate={menu.template} disc={kind === 'dvd' ? 'dvd' : 'bd'} />;

  if (phase.name === 'running') {
    const at = Math.max(0, DISC_STEPS.findIndex((x) => x.id === phase.stage));
    const within = phase.total > 0 ? Math.min(1, phase.done / phase.total) : 0;
    const base = DISC_STEPS.slice(0, at).reduce((s, x) => s + x.weight, 0);
    const fraction = phase.stage === 'done' ? 1 : base + (DISC_STEPS[at]?.weight ?? 0) * within;
    const current = DISC_STEPS[at]?.id ?? 'render';
    return (
      <RunningPanel title={t(`export.disc.step.${current}`)} fraction={fraction} detail={phase.films && phase.films > 1 ? t('export.disc.filmOf', { n: (phase.film ?? 0) + 1, total: phase.films }) : null} started={phase.started} note={t('export.disc.keepWorking')} onCancel={() => call.current?.cancel()} what="disc">
        <ol className="space-y-2">
          {DISC_STEPS.map((step, i) => (
            <li key={step.id} aria-label={i < at ? t('export.shell.stepDone', { step: t(`export.disc.step.${step.id}`) }) : undefined} className={cn('flex items-center gap-3 text-sm', i === at ? 'font-medium text-foreground' : 'text-muted-foreground')}>
              {i < at ? <CheckCircle2 className="size-4 text-accent-text" /> : i === at ? <span className="breathe size-4 rounded-full border-2 border-accent" /> : <span className="size-4 rounded-full border-2 border-dashed border-muted-foreground" />}
              {t(`export.disc.step.${step.id}`)}
              {i === at && phase.stage === 'render' && phase.total > 0 ? <span className="ml-auto text-xs text-muted-foreground tabular">{f.percent(within)}</span> : null}
            </li>
          ))}
        </ol>
      </RunningPanel>
    );
  }
  if (existingIso) {
    return (
      <>
        <BurnPanel iso={existingIso} kind={imageKindOf(format)} onClose={onClose} onBack={() => setExistingIso(null)} setBusy={setBusy} onDone={(done) => setBurned(done)} onCovers={() => setCoversOpen(true)} />
        {covers}
      </>
    );
  }
  if (phase.name === 'done' && burning) {
    return (
      <>
        <BurnPanel iso={phase.path} kind={imageKindOf(format)} format={format} onClose={onClose} onBack={() => setBurning(false)} setBusy={setBusy} onDone={(done) => setBurned(done)} onCovers={() => setCoversOpen(true)} />
        {covers}
      </>
    );
  }
  if (phase.name === 'done') {
    return (
      <>
        <ExportFinished project={project} kind="disc" path={phase.path} seconds={phase.seconds} extra={phase.extra} onBurn={() => setBurning(true)} onPrint={() => setCoversOpen(true)} />
        {covers}
      </>
    );
  }
  if (phase.name === 'error') {
    return <Failed what="disc" message={phase.message} error={phase.error} onClose={onClose} onRetry={() => setPhase({ name: 'config' })} onElsewhere={() => void start()} />;
  }

  const sizeLine = estimate && estimate.fits && estimate.media ? (discTime ? t('export.disc.footerSizeTime', { size: roughSize(estimate.bytes), media: mediaName(estimate.media), time: discTime }) : t('export.disc.footerSize', { size: roughSize(estimate.bytes), media: mediaName(estimate.media) })) : '';

  if (step === 'menu' && hasMenu) {
    return (
      <PanelShell
        className="flex flex-col"
        footer={
          <>
            <span className="mr-auto text-xs text-muted-foreground" data-testid="disc-footer-size">
              {sizeLine}
            </span>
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
        <MenuEditor films={filmsParam} title={discTitle} value={menu} onChange={(m) => { menuTouched.current = true; setMenu(m); }} format={format === 'bd' ? 'bd' : format === 'uhd' ? 'uhd' : 'dvd'} songs={songsOf(project)} songTitles={songTitlesOf(project)} filmNames={filmNames} />
      </PanelShell>
    );
  }

  const formats: { value: DiscFormatId; label: string }[] = kind === 'bluray' ? [{ value: 'bd', label: t('export.disc.formatBd') }, { value: 'uhd', label: t('export.disc.formatUhd') }] : [{ value: 'dvd', label: t('export.disc.formatDvd') }, { value: 'avchd', label: t('export.disc.formatAvchd') }];
  const formatLabel = kind === 'bluray' ? t('export.disc.quality') : t('export.disc.type');
  return (
    <PanelShell
      footer={
        <>
          <span className="mr-auto text-xs text-muted-foreground" data-testid="disc-footer-size" aria-live="polite">
            {slowEstimate ? <WorkingNote text={t('export.disc.calculating')} /> : estimating && !estimate ? null : estimate && !estimate.fits ? <span className="text-destructive">{t('export.disc.sizeNoFit', { size: roughSize(estimate.bytes) })}</span> : estimate ? sizeLine : t('export.disc.sizeFailed')}
          </span>
          <Button variant="ghost" onClick={onBack}>
            {t('common.back')}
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
          <div className="text-sm font-medium">{formatLabel}</div>
          <Segmented label={formatLabel} value={format} onChange={setFormat} options={formats} />
          <p className="text-xs text-muted-foreground">{t(`export.disc.hint.${format}`)}</p>
        </div>
        <div className="space-y-2">
          <label className="text-sm font-medium" htmlFor="disc-title">
            {t('export.disc.titleLabel')}
          </label>
          <Input id="disc-title" className="w-full" value={title} onChange={(e) => setTitle(e.target.value)} placeholder={project.name || t('export.defaultFilmName')} />
        </div>
        <div className="space-y-2">
          <div className="text-sm font-medium">{t('export.disc.films')}</div>
          <ul className="space-y-1.5">
            {entries.map((o, i) => (
              <li key={o.key} className="flex h-10 items-center gap-2 rounded-lg bg-raised px-3 text-sm">
                <Disc3 className={cn('size-4', o.key === 'current' || o.section ? 'text-accent-text' : 'text-muted-foreground')} />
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
                {o.key !== 'current' && entries.length > 1 ? (
                  <button type="button" aria-label={t('export.queue.removeJob', { title: o.name })} onClick={() => setEntries((prev) => prev.filter((x) => x.key !== o.key))} className="grid size-8 place-items-center rounded text-muted-foreground hover:text-destructive">
                    <X className="size-3.5" />
                  </button>
                ) : null}
              </li>
            ))}
          </ul>
          {sections > 1 ? <p className="text-xs text-muted-foreground">{t('sections.disc.hint')}</p> : null}
          <Button variant="ghost" onClick={() => void addOther()}>
            <Plus /> {t('export.disc.addOther')}
          </Button>
        </div>
        <div className="rounded-lg border border-border px-3 py-2.5 text-sm text-muted-foreground">
          <p>{t('export.disc.copyFirst')}</p>
          {estimate?.warnings.map((w) => (
            <p key={w} className="mt-1 text-xs text-accent-text">
              {w}
            </p>
          ))}
          {estimate?.softSubtitles || burnSubtitles ? (
            <label className="mt-2 flex min-h-8 cursor-pointer items-center gap-2.5 text-sm text-foreground">
              <input type="checkbox" data-testid="disc-burn-subtitles" checked={burnSubtitles} onChange={(e) => setBurnSubtitles(e.target.checked)} className="size-4 shrink-0 accent-[var(--accent)]" />
              {t('export.disc.burnSubtitles')}
            </label>
          ) : null}
        </div>
        <PowerOption className="border-t border-border pt-4" />
        <Button variant="ghost" onClick={() => void window.muninn.pickIsoFile().then((p) => p && setExistingIso(p))}>
          <Disc3 /> {t('export.disc.burnExisting')}
        </Button>
      </div>
    </PanelShell>
  );
}

// ---- Where the film goes ----

/** The lists of the first screen and its groups. */
type Menu = 'home' | 'phone' | 'tv' | 'print' | 'more';
/** The places a film can go: each opens its own screen. */
type Leaf = 'computer' | 'vertical' | 'youtube' | 'custom' | 'bluray' | 'dvd' | 'photobook' | 'covers' | 'queue' | ExtraView;
type Dest = Menu | Leaf;

const MENUS: Record<Menu, Exclude<Dest, 'home'>[]> = {
  home: ['computer', 'phone', 'tv', 'youtube', 'print', 'more'],
  phone: ['whatsapp', 'telegram', 'vertical'],
  tv: ['usb', 'bluray', 'dvd'],
  print: ['photobook', 'covers'],
  more: ['gif', 'frame', 'audio', 'frames', 'custom'],
};

function isMenu(d: Dest): d is Menu {
  return d in MENUS;
}

/** The list a destination is chosen from («Atrás» goes there). */
function parentOf(d: Dest): Menu {
  for (const [menu, items] of Object.entries(MENUS) as [Menu, Dest[]][]) {
    if (items.includes(d)) {
      return menu;
    }
  }
  return 'home';
}

const ICONS: Record<Exclude<Dest, 'home'>, React.ReactNode> = {
  computer: <Monitor />,
  phone: <Smartphone />,
  tv: <Tv />,
  youtube: <Share2 />,
  print: <Printer />,
  more: <Ellipsis />,
  whatsapp: <MessageCircle />,
  telegram: <Send />,
  vertical: <Smartphone />,
  usb: <Usb />,
  bluray: <Disc3 />,
  dvd: <Disc3 />,
  photobook: <BookImage />,
  covers: <Printer />,
  queue: <ListTodo />,
  gif: <Sparkles />,
  frame: <ImageIcon />,
  frames: <Images />,
  audio: <AudioLines />,
  custom: <SlidersHorizontal />,
};

function destTitle(d: Dest): string {
  return t(`export.dest.${d}.title`);
}

function destHint(d: Dest): string {
  return t(`export.dest.${d}.hint`);
}

/** A list of big rows, one per place the film can go; a row that opens a group ends in an arrow. Real buttons in a real list. */
function DestinationList({ menu, onPick, onBack, extra }: { menu: Menu; onPick: (d: Dest) => void; onBack?: () => void; /** Below the list (the queue on the first screen). */ extra?: React.ReactNode }): React.JSX.Element {
  const { t } = useT();
  return (
    <PanelShell
      footer={
        onBack ? (
          <Button variant="ghost" className="mr-auto" onClick={onBack}>
            {t('common.back')}
          </Button>
        ) : undefined
      }
    >
      <ul className="space-y-2" aria-label={destTitle(menu)} data-testid={`export-menu-${menu}`}>
        {MENUS[menu].map((d) => (
          <li key={d}>
            <button type="button" onClick={() => onPick(d)} aria-labelledby={`export-dest-${d}-title`} aria-describedby={`export-dest-${d}`} data-testid={`export-dest-${d}`} className="flex min-h-16 w-full items-center gap-4 rounded-xl border border-border px-4 py-3 text-left transition-colors hover:bg-raised">
              <span aria-hidden className="grid size-10 shrink-0 place-items-center rounded-lg bg-raised text-accent-text [&_svg]:size-5">
                {ICONS[d]}
              </span>
              <span className="min-w-0 flex-1">
                <span id={`export-dest-${d}-title`} className="block text-sm font-medium">
                  {destTitle(d)}
                </span>
                <span id={`export-dest-${d}`} className="block text-xs text-muted-foreground">
                  {destHint(d)}
                </span>
              </span>
              {isMenu(d) ? <ChevronRight aria-hidden className="size-4 shrink-0 text-muted-foreground" /> : null}
            </button>
          </li>
        ))}
      </ul>
      {extra ? <div className="mt-4 border-t border-border pt-4">{extra}</div> : null}
    </PanelShell>
  );
}

/** The queue inside «Exportar»: the same list as the queue dialog, with «Atrás» to the first screen. */
function QueueScreen({ onBack }: { onBack: () => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" className="mr-auto" onClick={onBack}>
            {t('common.back')}
          </Button>
          <QueueButtons />
        </>
      }
    >
      <div className="flex min-h-full flex-col gap-4">
        <div className="flex-1">
          <QueueList />
        </div>
        <div className="space-y-3 border-t border-border pt-4">
          <QueueSummary />
        </div>
      </div>
    </PanelShell>
  );
}

export function ExportDialog({ open, onOpenChange, project, whole, projectPath, playhead, onUseCanvas }: { open: boolean; onOpenChange: (open: boolean) => void; /** The section on screen (the film itself when it has only one). */ project: Project; /** The film with all its sections. */ whole: Project; /** The project file, to find the saved cover design beside it. */ projectPath?: string | null; playhead?: number; /** Puts the film in another shape in the editor (so the preview shows it). */ onUseCanvas?: (aspect: string, reframe: ReframeMode) => Promise<void> }): React.JSX.Element {
  const { t } = useT();
  const [dest, setDest] = useState<Dest>('home');
  const [coversOpen, setCoversOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [header, setHeader] = useState<DialogHeader | null>(null);
  // A panel with unsaved edits (the photobook preview) registers a guard that asks before the dialog closes or changes screen.
  const guard = useRef<(() => boolean) | null>(null);
  const allowed = (): boolean => guard.current === null || guard.current();
  const close = (): void => {
    if (allowed()) {
      onOpenChange(false);
    }
  };
  const go = (next: Dest): void => {
    if (!allowed()) {
      return;
    }
    if (next === 'covers') {
      setCoversOpen(true);
      return;
    }
    setHeader(null);
    setDest(next);
  };
  // Every opening starts at «¿Dónde la vas a ver?»; focus goes back to whatever opened the dialog when it closes.
  const opener = useRef<HTMLElement | null>(null);
  const wasOpen = useRef(false);
  if (open && !wasOpen.current && typeof document !== 'undefined') {
    opener.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
  }
  wasOpen.current = open;
  useEffect(() => {
    if (open) {
      setDest('home');
      setHeader(null);
    }
  }, [open]);
  const wide = header?.wide === true;
  useKeepAwake('export', busy);
  useEffect(() => {
    markBusy('export', busy ? t('export.dialog.busy') : null);
    return () => markBusy('export', null);
  }, [busy]);
  const back = (): void => go(parentOf(dest));
  const panel = (): React.ReactNode => {
    if (!open) {
      return null;
    }
    if (isMenu(dest)) {
      return <DestinationList key={dest} menu={dest} onPick={go} onBack={dest === 'home' ? undefined : back} extra={dest === 'home' ? <QueueEntry onOpen={() => go('queue')} /> : undefined} />;
    }
    switch (dest) {
      case 'computer':
        return <Mp4Panel key="computer" whole={whole} section={project} profiles={['hq', 'small']} onBack={back} onClose={close} setBusy={setBusy} setHeader={setHeader} onDisc={() => go('tv')} onUseCanvas={onUseCanvas} />;
      case 'vertical':
        return <Mp4Panel key="vertical" whole={whole} section={project} profiles={['mobile']} onBack={back} onClose={close} setBusy={setBusy} setHeader={setHeader} onDisc={() => go('tv')} onUseCanvas={onUseCanvas} />;
      case 'youtube':
        return <Mp4Panel key="youtube" whole={whole} section={project} profiles={['youtube']} onBack={back} onClose={close} setBusy={setBusy} setHeader={setHeader} onDisc={() => go('tv')} onUseCanvas={onUseCanvas} />;
      case 'custom':
        return <Mp4Panel key="custom" whole={whole} section={project} profiles={['custom']} onBack={back} onClose={close} setBusy={setBusy} setHeader={setHeader} onDisc={() => go('tv')} onUseCanvas={onUseCanvas} />;
      case 'bluray':
        return <DiscPanel key="bd" kind="bluray" project={whole} projectPath={projectPath} onBack={back} onClose={close} setBusy={setBusy} setHeader={setHeader} />;
      case 'dvd':
        return <DiscPanel key="dvd" kind="dvd" project={whole} projectPath={projectPath} onBack={back} onClose={close} setBusy={setBusy} setHeader={setHeader} />;
      case 'photobook':
        return <PhotobookPanel key="photobook" project={project} projectPath={projectPath} onBack={back} onClose={close} setBusy={setBusy} setHeader={setHeader} guardRef={guard} />;
      case 'covers':
        return null;
      case 'queue':
        return <QueueScreen key="queue" onBack={back} />;
      default:
        return <ExtrasPanel key={dest} view={dest} project={project} whole={whole} onBack={back} onHome={() => go('home')} onClose={close} setBusy={setBusy} setHeader={setHeader} playhead={playhead} />;
    }
  };
  return (
    <Dialog open={open} onOpenChange={(o) => (busy || (!o && !allowed()) ? undefined : onOpenChange(o))}>
      <DialogContent
        title={header?.title ?? destTitle(dest)}
        description={busy ? undefined : header ? header.description : destHint(dest)}
        closable={!busy}
        onEscapeKeyDown={(e) => (document.activeElement?.getAttribute('role') === 'application' ? e.preventDefault() : undefined)}
        onCloseAutoFocus={(e) => {
          if (opener.current && document.contains(opener.current)) {
            e.preventDefault();
            opener.current.focus();
          }
        }}
        bodyClassName="flex min-h-0 flex-1 flex-col"
        className={cn('flex flex-col transition-[width] duration-200 motion-reduce:transition-none', wide ? 'h-[min(880px,calc(100vh-32px))] w-[min(1180px,calc(100vw-32px))]' : 'h-[min(880px,calc(100vh-48px))] w-[min(640px,calc(100vw-48px))]')}
      >
        {header?.step && header.step > 1 ? <StepIndicator step={header.step} noMenu={header.noMenu} /> : null}
        {panel()}
        <CoversDialog open={coversOpen} onOpenChange={setCoversOpen} project={whole} projectPath={projectPath ?? null} />
      </DialogContent>
    </Dialog>
  );
}

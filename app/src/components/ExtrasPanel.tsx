import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Slider as RadixSlider } from 'radix-ui';
import { toast } from 'sonner';
import { ExportFinished } from '@/components/ExportFinished';
import { PanelShell, renderAt, renderFraction, renderLines, RenderPeek, RunningPanel, type DialogHeader, type RenderStatus } from '@/components/ExportShell';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { Spinner } from '@/components/ui/spinner';
import { clock } from '@/lib/format';
import { friendlyError } from '@/lib/errors';
import { f, t, useT } from '@/lib/i18n';
import { fileUrl, isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project } from '@/lib/types';
import { plainWarnings } from '@/lib/serverInfo';
import { filledViews } from '@/lib/sections';
import { ExportScopePicker, scopedProject, type ExportScope } from '@/components/ExportScope';
import { cn } from '@/lib/utils';

/** The places of «Exportar» that this panel makes: the share presets and the small extras. */
export type ExtraView = 'whatsapp' | 'telegram' | 'usb' | 'gif' | 'frame' | 'frames' | 'audio';

type Phase = { name: 'idle' } | { name: 'running'; label: string; status: RenderStatus | null; started: number } | { name: 'done'; path: string; note?: string; warnings?: string[]; seconds: number } | { name: 'error'; message: string };

export const YOUTUBE_UPLOAD_URL = 'https://www.youtube.com/upload';

/** The one-click destinations that the server plans and encodes itself (`share.plan`, `render.start` with `preset`). */
export type SharePreset = 'whatsapp' | 'telegram' | 'tv';

function presetOf(view: ExtraView): SharePreset | null {
  return view === 'whatsapp' ? 'whatsapp' : view === 'telegram' ? 'telegram' : view === 'usb' ? 'tv' : null;
}

/** The answer of `share.plan`: what the file will be and what to tell the person before exporting. */
export interface SharePlanInfo {
  preset: SharePreset;
  resolution: string;
  width: number;
  height: number;
  fps: number;
  estimatedBytes: number;
  limitBytes: number;
  blocked: boolean;
  warnings: { code: string; values: Record<string, string> }[];
  suggestedName: string;
}

/** The sentence of one warning of a share plan, in the active language. */
export function shareWarningText(w: { code: string; values: Record<string, string> }): string {
  switch (w.code) {
    case 'whatsapp.steppedDown':
      return t('music.extras.share.whatsapp.steppedDown', w.values);
    case 'whatsapp.tooLong':
      return t('music.extras.share.whatsapp.tooLong', w.values);
    case 'telegram.steppedDown':
      return t('music.extras.share.telegram.steppedDown', w.values);
    case 'telegram.tooLong':
      return t('music.extras.share.telegram.tooLong', w.values);
    case 'tv.steppedDown':
      return t('music.extras.share.tv.steppedDown', w.values);
    case 'tv.tooLong':
      return t('music.extras.share.tv.tooLong', w.values);
    default:
      return w.code;
  }
}

/** Seconds the film lasts, from its clips (a transition overlaps its neighbours, so this is a little long: only used to bound sliders). */
export function filmSeconds(project: Project): number {
  const [film] = project.films;
  if (!film) {
    return 0;
  }
  if (project.films.length > 1) {
    return filledViews(project).reduce((sum, section) => sum + filmSeconds(section), 0);
  }
  const total = film.tracks.visual.reduce((s, c) => s + c.duration, 0);
  const overlap = film.tracks.visual.reduce((s, c) => s + (c.transition?.duration ?? 0), 0);
  return Math.max(1, Math.round((total - overlap) * 10) / 10);
}

function Row({ label, children, hint }: { label: string; children: React.ReactNode; hint?: string }): React.JSX.Element {
  return (
    <div className="space-y-1.5">
      <div className="text-sm font-medium">{label}</div>
      {children}
      {hint ? <p className="text-xs text-muted-foreground">{hint}</p> : null}
    </div>
  );
}

let frameTurn: Promise<unknown> = Promise.resolve();

/** One moment at a time: the server draws the film for one caller only, and the GIF asks for its first and last pictures together (the second was refused and never came). */
export function inFrameTurn<T>(draw: () => Promise<T>): Promise<T> {
  const mine = frameTurn.then(draw, draw);
  frameTurn = mine.catch(() => undefined);
  return mine;
}

/** A picture of the film at a moment (the renderer draws it into the cache), redrawn a little after the moment stops changing. */
function useFrameAt(project: Project, at: number, enabled: boolean): { url: string | null; loading: boolean } {
  const [url, setUrl] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    if (!enabled) {
      return;
    }
    let alive = true;
    let call: CallHandle<unknown> | null = null;
    const timer = window.setTimeout(() => {
      void (async () => {
        try {
          const info = await window.muninn.appInfo();
          const out = `${info.cache}/moments/at-${Math.round(at * 10)}-${Date.now()}.jpg`;
          await inFrameTurn(async () => {
            if (alive) {
              call = rpc('export.frame', { project, at, out, background: true });
              await call.promise;
            }
          });
          if (alive) {
            setFailed(false);
            setUrl(fileUrl(out));
          }
        } catch {
          // No picture: the slider still works.
          if (alive) {
            setFailed(true);
          }
        }
      })();
    }, 400);
    return () => {
      alive = false;
      window.clearTimeout(timer);
      // the slider moved on: that picture (the renderer starts for each one) is not wanted any more
      call?.cancel();
    };
    // The film is read when the moment changes: it does not follow every edit.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [at, enabled]);
  return { url, loading: !failed };
}

function MomentPicture({ url, loading, label }: { url: string | null; loading: boolean; label: string }): React.JSX.Element {
  return (
    <div className="relative aspect-video w-full overflow-hidden rounded-lg bg-raised" data-testid="moment-picture">
      {url ? <img src={url} alt={label} className="size-full object-contain" /> : loading ? <Skeleton className="absolute inset-0 rounded-none" /> : null}
    </div>
  );
}

/** A bar with two handles: the piece of the film a GIF is cut from (at most `maxLength` seconds long). */
function RangeStrip({ total, start, length, maxLength, onChange }: { total: number; start: number; length: number; maxLength: number; onChange: (start: number, length: number) => void }): React.JSX.Element {
  const { t } = useT();
  const end = Math.min(total, start + length);
  return (
    <div className="space-y-1">
      <RadixSlider.Root
        value={[start, end]}
        min={0}
        max={Math.max(1, total)}
        step={0.5}
        minStepsBetweenThumbs={2}
        onValueChange={(v) => {
          let [a = 0, b = 1] = v;
          if (b - a > maxLength) {
            // The handle that was not moved gives way: the piece never gets longer than the maximum.
            if (a !== start) {
              b = a + maxLength;
            } else {
              a = b - maxLength;
            }
          }
          onChange(Math.max(0, a), Math.max(1, b - a));
        }}
        className="relative flex h-10 w-full touch-none items-center select-none"
      >
        <RadixSlider.Track className="relative h-3 grow overflow-hidden rounded-md bg-raised">
          <RadixSlider.Range className="absolute h-full bg-accent/70" />
        </RadixSlider.Track>
        <RadixSlider.Thumb aria-label={t('music.extras.rangeStart')} className="block h-6 w-3 rounded-md border-2 border-accent bg-background shadow focus-visible:ring-2 focus-visible:ring-accent" />
        <RadixSlider.Thumb aria-label={t('music.extras.rangeEnd')} className="block h-6 w-3 rounded-md border-2 border-accent bg-background shadow focus-visible:ring-2 focus-visible:ring-accent" />
      </RadixSlider.Root>
      <p className="text-xs text-muted-foreground tabular">
        {t('music.extras.range', { from: clock(start), to: clock(end), length: t('common.seconds_short', { value: f.number(end - start, 1) }) })}
      </p>
    </div>
  );
}

function NumberInput({ value, onChange, min, max, step = 1, label, suffix }: { value: number; onChange: (n: number) => void; min: number; max: number; step?: number; label: string; suffix?: string }): React.JSX.Element {
  return (
    <div className="flex items-center gap-2">
      <Input type="number" aria-label={label} className="w-24" min={min} max={max} step={step} value={Number.isFinite(value) ? value : ''} onChange={(e) => onChange(Math.min(max, Math.max(min, Number(e.target.value))))} />
      {suffix ? <span className="text-sm text-muted-foreground">{suffix}</span> : null}
    </div>
  );
}

/** The title of the finished screen: what was made. */
function readyTitle(view: ExtraView): string {
  switch (view) {
    case 'gif':
      return t('music.extras.ready.gif');
    case 'frame':
      return t('music.extras.ready.frame');
    case 'frames':
      return t('music.extras.ready.frames');
    case 'audio':
      return t('music.extras.ready.audio');
    default:
      return t('export.mp4.ready');
  }
}

/**
 * One of the small destinations of «Exportar»: WhatsApp, Telegram, the TV pendrive, a GIF, a photo of a moment, the frames or only the sound.
 * Progress, the finished screen and errors look like the film's.
 */
export function ExtrasPanel({ view, project: section, whole, onBack, onHome, onClose, setBusy, setHeader, playhead = 0 }: { view: ExtraView; /** The section on screen: a GIF, a photo or the sound are of it. */ project: Project; /** The film with all its sections: what is sent to somebody. */ whole: Project; /** «Atrás»: the list this place was chosen from. */ onBack: () => void; /** «Hacer otra cosa»: the first list. */ onHome: () => void; onClose: () => void; setBusy: (b: boolean) => void; setHeader: (h: DialogHeader | null) => void; /** Where the editor's playhead is, in seconds: the GIF and the photo start there. */ playhead?: number }): React.JSX.Element {
  useT();
  const [phase, setPhase] = useState<Phase>({ name: 'idle' });
  const preset = presetOf(view);
  const [scope, setScope] = useState<ExportScope>('all');
  const project = preset ? scopedProject(whole, section, scope) : section;
  const call = useRef<{ cancel: () => void } | null>(null);
  const total = filmSeconds(project);
  const name = project.name || t('music.extras.defaultName');
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  useEffect(() => () => call.current?.cancel(), []);
  useEffect(() => {
    setHeader(phase.name === 'done' ? { title: readyTitle(view), hideTabs: true } : phase.name === 'error' ? { title: t('export.failed.headerTitle'), hideTabs: true } : null);
  }, [phase.name, view, setHeader]);
  useEffect(() => () => setHeader(null), [setHeader]);

  // settings of each tool
  const startAt = Math.min(Math.max(0, Math.round(playhead * 2) / 2), Math.max(0, total - 2));
  const [gifStart, setGifStart] = useState(startAt);
  const [gifLength, setGifLength] = useState(Math.min(8, Math.max(2, Math.floor(total - startAt))));
  const [gifWidth, setGifWidth] = useState<'320' | '480' | '720'>('480');
  const [perSecond, setPerSecond] = useState(1);
  const [pictureFormat, setPictureFormat] = useState<'jpg' | 'png'>('jpg');
  const [audioFormat, setAudioFormat] = useState<'mp3' | 'flac' | 'm4a' | 'wav'>('mp3');
  const [at, setAt] = useState(Math.min(Math.max(0, playhead), Math.max(1, total)));
  const [stillFormat, setStillFormat] = useState<'jpg' | 'png'>('jpg');
  const [share, setShare] = useState<{ plan: SharePlanInfo | null; error?: string } | null>(null);
  const idle = phase.name === 'idle';
  const momentPicture = useFrameAt(project, at, idle && view === 'frame');
  const gifFirst = useFrameAt(project, gifStart, idle && view === 'gif');
  const gifLast = useFrameAt(project, Math.max(0, Math.min(total, gifStart + gifLength) - 0.1), idle && view === 'gif');
  useEffect(() => {
    if (!preset) {
      setShare(null);
      return;
    }
    let alive = true;
    setShare({ plan: null });
    rpc<SharePlanInfo>('share.plan', { project, preset }).promise.then(
      (plan) => alive && setShare({ plan }),
      (e: unknown) => alive && setShare({ plan: null, error: friendlyError(e) }),
    );
    return () => {
      alive = false;
    };
    // The plan is made when the destination opens: it does not follow every edit.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [preset, scope]);

  const run = async (label: string, renders: boolean, work: (progress: (p: ProgressEvent) => void) => Promise<{ path: string; note?: string; warnings?: string[] }>): Promise<void> => {
    const started = Date.now();
    setPhase({ name: 'running', label, status: renders ? { stage: 'preparing', done: 0, total: 0, fps: 0 } : null, started });
    try {
      const r = await work((p) => {
        if (renders) {
          setPhase({ name: 'running', label, status: { stage: p.stage, done: p.done, total: p.total, fps: p.fps ?? 0 }, started });
        }
      });
      setPhase({ name: 'done', path: r.path, note: r.note, warnings: r.warnings, seconds: (Date.now() - started) / 1000 });
    } catch (e) {
      if (isCancelled(e)) {
        setPhase({ name: 'idle' });
        toast(t('music.extras.cancelled'));
      } else {
        setPhase({ name: 'error', message: friendlyError(e) });
      }
    }
  };
  const tracked = <T,>(method: Parameters<typeof rpc>[0], params: unknown, onProgress: (p: ProgressEvent) => void): Promise<T> => {
    const handle = rpc<T>(method, params, onProgress);
    call.current = handle;
    return handle.promise;
  };

  const shareTo = async (target: SharePreset): Promise<void> => {
    const plan = share?.plan ?? null;
    if (!plan || plan.blocked) {
      return;
    }
    const label = target === 'whatsapp' ? 'WhatsApp' : target === 'telegram' ? 'Telegram' : 'TV';
    const out = await window.muninn.pickExportPath(`${plan.suggestedName} (${label})`);
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const working = target === 'whatsapp' ? t('music.extras.whatsappWorking') : target === 'telegram' ? t('music.extras.telegramWorking') : t('music.extras.tvWorking');
    const note = target === 'whatsapp' ? t('music.extras.whatsappNote') : target === 'telegram' ? t('music.extras.telegramNote') : t('music.extras.tvNote');
    await run(working, true, async (progress) => {
      // The server takes size, frame rate, codec and rates from the preset; no web page is opened: the finished file is shown in its folder.
      const r = await tracked<{ videoPath: string; warnings?: string[] }>('render.start', { project, out, preset: target, hw: info.hw, loudness: 'file' }, progress);
      return { path: r.videoPath, note, warnings: r.warnings };
    });
  };
  const gif = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(`${name}`, 'gif', t('music.extras.gif.title'));
    if (!out) {
      return;
    }
    await run(t('music.extras.gifWorking'), true, async (progress) => {
      const r = await tracked<{ path: string; bytes: number }>('export.extra', { kind: 'gif', project, out, start: gifStart, seconds: gifLength, width: Number(gifWidth), fps: 12 }, progress);
      return { path: r.path, note: t('music.extras.gifNote', { size: f.bytes(r.bytes) }) };
    });
  };
  const frames = async (): Promise<void> => {
    const parent = await window.muninn.pickOutputFolder();
    if (!parent) {
      return;
    }
    const out = `${parent}/${name.replace(/[\\/:*?"<>|]+/g, ' ').trim()} ${t('music.extras.framesSuffix')}`;
    await run(t('music.extras.framesWorking'), true, async (progress) => {
      const r = await tracked<{ path: string; files: number }>('export.extra', { kind: 'frames', project, out, perSecond, format: pictureFormat }, progress);
      return { path: r.path, note: t('music.extras.framesNote', { count: r.files }) };
    });
  };
  const audio = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(name, audioFormat, t('music.extras.audioDialog'));
    if (!out) {
      return;
    }
    await run(t('music.extras.audioWorking'), true, async (progress) => {
      const r = await tracked<{ path: string }>('export.extra', { kind: 'audio', project, out, format: audioFormat }, progress);
      return { path: r.path };
    });
  };
  const frame = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(`${name} ${t('music.extras.frameSuffix')}`, stillFormat, t('music.extras.frameDialog'));
    if (!out) {
      return;
    }
    await run(t('music.extras.frameWorking'), false, async () => {
      const r = await tracked<{ path: string }>('export.frame', { project, at, out }, () => undefined);
      return { path: r.path };
    });
  };

  if (phase.name === 'running') {
    if (!phase.status) {
      return <RunningPanel title={phase.label} fraction={null} started={phase.started} onCancel={() => call.current?.cancel()} what="file" />;
    }
    const lines = renderLines(phase.status, total, phase.label);
    return <RunningPanel title={lines.title} fraction={renderFraction(phase.status)} detail={lines.detail} secondsLeft={lines.seconds} started={phase.started} onCancel={() => call.current?.cancel()} what={preset ? 'film' : 'file'} picture={preset ? <RenderPeek project={project} at={renderAt(phase.status, total)} /> : undefined} />;
  }
  if (phase.name === 'done') {
    return <ExportFinished project={project} kind={preset ? 'film' : view === 'frames' ? 'folder' : 'file'} path={phase.path} seconds={phase.seconds} extra={[...plainWarnings(phase.warnings), ...(phase.note ? [phase.note] : [])]} onAnother={onHome} />;
  }
  if (phase.name === 'error') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="ghost" onClick={onClose}>
              {t('common.close')}
            </Button>
            <Button variant="primary" onClick={() => setPhase({ name: 'idle' })}>
              {t('music.extras.retry')}
            </Button>
          </>
        }
      >
        <div className="space-y-3" role="alert">
          <h3 className="font-display text-lg font-semibold tracking-tight">{t('music.extras.failedTitle')}</h3>
          <p className="text-sm select-text">{phase.message}</p>
        </div>
      </PanelShell>
    );
  }

  const go = preset ? () => shareTo(preset) : view === 'gif' ? gif : view === 'frames' ? frames : view === 'audio' ? audio : frame;
  const plan = share?.plan ?? null;
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={onBack}>
            {t('music.extras.back')}
          </Button>
          <Button variant="primary" disabled={preset !== null && (!plan || plan.blocked)} onClick={() => void go()}>
            {view === 'frames' ? t('music.extras.chooseFolder') : t('music.extras.chooseWhere')}
          </Button>
        </>
      }
    >
    <div className="space-y-5">
      {preset ? <ExportScopePicker whole={whole} section={section} value={scope} onChange={setScope} /> : null}
      {preset ? (
        <div className="space-y-2 text-sm" aria-live="polite" data-testid="share-plan">
          {plan ? (
            <>
              <p>{t('music.extras.share.summaryShort', { size: f.bytes(Math.min(plan.estimatedBytes, plan.limitBytes)) })}</p>
              <p className="text-muted-foreground">{t(`music.extras.share.quality.${preset}`)}</p>
              {plan.warnings.map((w) => (
                <p key={w.code} className={cn(w.code.endsWith('tooLong') ? 'text-destructive' : 'text-muted-foreground')}>
                  {shareWarningText(w)}
                </p>
              ))}
              <p className="text-xs text-muted-foreground">{t(`music.extras.share.after.${preset}`)}</p>
            </>
          ) : share?.error ? (
            <p className="text-destructive">{t('music.extras.share.failed', { message: share.error })}</p>
          ) : (
            <p className="flex items-center gap-2 text-muted-foreground" role="status">
              <Spinner /> {t('music.extras.share.working')}
            </p>
          )}
        </div>
      ) : null}

      {view === 'gif' ? (
        <>
          <div className="grid grid-cols-2 gap-2">
            <MomentPicture {...gifFirst} label={t('music.extras.gifFirstAlt')} />
            <MomentPicture {...gifLast} label={t('music.extras.gifLastAlt')} />
          </div>
          <Row label={t('music.extras.gifPiece')} hint={t('music.extras.gifPieceHint')}>
            <RangeStrip total={total} start={gifStart} length={gifLength} maxLength={20} onChange={(a, len) => { setGifStart(a); setGifLength(len); }} />
          </Row>
          <Row label={t('music.extras.gifSize')}>
            <Segmented label={t('music.extras.gifSizeAria')} value={gifWidth} onChange={setGifWidth} options={[{ value: '320', label: t('music.extras.gifSmall') }, { value: '480', label: t('music.extras.gifNormal') }, { value: '720', label: t('music.extras.gifLarge') }]} />
          </Row>
        </>
      ) : null}

      {view === 'frames' ? (
        <>
          <Row label={t('music.extras.perSecond')} hint={t('music.extras.perSecondHint')}>
            <NumberInput label={t('music.extras.perSecondAria')} value={perSecond} min={0.1} max={25} step={0.5} onChange={setPerSecond} suffix={t('music.extras.perSecondSuffix')} />
          </Row>
          <Row label={t('music.extras.format')}>
            <Segmented label={t('music.extras.imageFormatAria')} value={pictureFormat} onChange={setPictureFormat} options={[{ value: 'jpg', label: t('music.extras.jpegLight') }, { value: 'png', label: t('music.extras.pngLossless') }]} />
          </Row>
        </>
      ) : null}

      {view === 'audio' ? (
        <Row label={t('music.extras.format')}>
          <Segmented label={t('music.extras.audioFormatAria')} value={audioFormat} onChange={setAudioFormat} options={[{ value: 'mp3', label: 'MP3' }, { value: 'm4a', label: 'M4A' }, { value: 'flac', label: 'FLAC' }, { value: 'wav', label: 'WAV' }]} />
        </Row>
      ) : null}

      {view === 'frame' ? (
        <>
          <MomentPicture {...momentPicture} label={t('music.extras.momentAlt')} />
          <Row label={t('music.extras.pickMoment')}>
            <Slider value={[at]} min={0} max={Math.max(1, total)} step={0.1} onValueChange={(v) => setAt(v[0] ?? 0)} aria-label={t('music.extras.momentAria')} />
            <p className="text-xs text-muted-foreground tabular">{t('music.extras.atMinute', { time: clock(at) })}</p>
          </Row>
          <Row label={t('music.extras.format')}>
            <Segmented label={t('music.extras.photoFormatAria')} value={stillFormat} onChange={setStillFormat} options={[{ value: 'jpg', label: 'JPEG' }, { value: 'png', label: 'PNG' }]} />
          </Row>
        </>
      ) : null}
    </div>
    </PanelShell>
  );
}

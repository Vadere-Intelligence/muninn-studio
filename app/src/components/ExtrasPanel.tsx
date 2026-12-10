import { AudioLines, CheckCircle2, FolderOpen, Image as ImageIcon, Images, MessageCircle, Printer, Send, Share2, Sparkles, Tv } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { Slider as RadixSlider } from 'radix-ui';
import { toast } from 'sonner';
import { folderOf, PanelShell } from '@/components/ExportShell';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Progress } from '@/components/ui/progress';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { fileName, loadThemes, type MenuTheme } from '@/lib/disc';
import { settingsFor, DEFAULT_CUSTOM } from '@/lib/exportProfiles';
import { clock } from '@/lib/format';
import { useJobs } from '@/lib/jobs';
import { friendlyError } from '@/lib/errors';
import { f, t, useT } from '@/lib/i18n';
import { errorMessage, fileUrl, isCancelled, rpc } from '@/lib/rpc';
import type { Progress as ProgressEvent, Project } from '@/lib/types';
import { cn } from '@/lib/utils';

type View = 'home' | 'youtube' | 'whatsapp' | 'telegram' | 'tv' | 'gif' | 'frames' | 'audio' | 'frame' | 'print';
type Phase = { name: 'idle' } | { name: 'running'; label: string; fraction: number } | { name: 'done'; path: string; note?: string; seconds: number } | { name: 'error'; message: string };

export const YOUTUBE_UPLOAD_URL = 'https://www.youtube.com/upload';

/** The one-click destinations that the server plans and encodes itself (`share.plan`, `render.start` with `preset`). */
export type SharePreset = 'whatsapp' | 'telegram' | 'tv';
const SHARE_PRESETS: readonly View[] = ['whatsapp', 'telegram', 'tv'];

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
  const film = project.films[0];
  if (!film) {
    return 0;
  }
  const total = film.tracks.visual.reduce((s, c) => s + c.duration, 0);
  const overlap = film.tracks.visual.reduce((s, c) => s + (c.transition?.duration ?? 0), 0);
  return Math.max(1, Math.round((total - overlap) * 10) / 10);
}

type CardView = Exclude<View, 'home'>;
const CARDS: { view: CardView; icon: React.ReactNode }[] = [
  { view: 'youtube', icon: <Share2 /> },
  { view: 'whatsapp', icon: <MessageCircle /> },
  { view: 'telegram', icon: <Send /> },
  { view: 'tv', icon: <Tv /> },
  { view: 'gif', icon: <Sparkles /> },
  { view: 'frame', icon: <ImageIcon /> },
  { view: 'frames', icon: <Images /> },
  { view: 'audio', icon: <AudioLines /> },
  { view: 'print', icon: <Printer /> },
];

/** The name and the one-line description of a tool, in the active language. */
function cardText(view: CardView): { title: string; hint: string } {
  return { title: t(`music.extras.${view}.title` as const), hint: t(`music.extras.${view}.hint` as const) };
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

export function ExtrasPanel({ project, onClose, setBusy, playhead = 0 }: { project: Project; onClose: () => void; setBusy: (b: boolean) => void; /** Where the editor's playhead is, in seconds: the GIF and the photo start there. */ playhead?: number }): React.JSX.Element {
  useT();
  const jobs = useJobs();
  const [view, setView] = useState<View>('home');
  const [phase, setPhase] = useState<Phase>({ name: 'idle' });
  const call = useRef<{ cancel: () => void } | null>(null);
  const total = filmSeconds(project);
  const name = project.name || t('music.extras.defaultName');
  useEffect(() => setBusy(phase.name === 'running'), [phase.name, setBusy]);
  useEffect(() => () => call.current?.cancel(), []);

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
  const [kind, setKind] = useState<'bd' | 'dvd'>('bd');
  const [what, setWhat] = useState<'both' | 'label' | 'cover'>('both');
  const [bleed, setBleed] = useState(false);
  const [themes, setThemes] = useState<MenuTheme[]>([]);
  const [template, setTemplate] = useState('cine');
  const [artwork, setArtwork] = useState<{ label?: string; cover?: string } | null>(null);
  const [share, setShare] = useState<{ preset: View; plan: SharePlanInfo | null; error?: string } | null>(null);
  useEffect(() => {
    if (!SHARE_PRESETS.includes(view)) {
      setShare(null);
      return;
    }
    let alive = true;
    setShare({ preset: view, plan: null });
    rpc<SharePlanInfo>('share.plan', { project, preset: view }).promise.then(
      (plan) => alive && setShare({ preset: view, plan }),
      (e: unknown) => alive && setShare({ preset: view, plan: null, error: friendlyError(e) }),
    );
    return () => {
      alive = false;
    };
    // The plan is made when the destination opens: it does not follow every edit.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [view]);
  useEffect(() => {
    if (view === 'print') {
      void loadThemes(() => rpc<{ themes: MenuTheme[] }>('disc.themes', {}).promise).then(setThemes);
    }
  }, [view]);

  // A small picture of what would be printed, redrawn when a choice changes (the server draws the same artwork it will print).
  useEffect(() => {
    if (view !== 'print') {
      return;
    }
    let alive = true;
    const timer = window.setTimeout(() => {
      void (async () => {
        try {
          const info = await window.muninn.appInfo();
          const outDir = `${info.cache}/artwork-preview/${what}-${kind}-${template}-${bleed ? 'b' : 'n'}`;
          const r = await rpc<{ files: string[] }>('disc.artwork', { project, outDir, what, template, case: kind, bleed, preview: true }).promise;
          if (alive) {
            setArtwork({ label: r.files.find((f) => f.endsWith('-etiqueta.png')), cover: r.files.find((f) => f.endsWith('-caratula.png')) });
          }
        } catch {
          if (alive) {
            setArtwork(null);
          }
        }
      })();
    }, 350);
    return () => {
      alive = false;
      window.clearTimeout(timer);
    };
    // The project only matters when the dialog opens: the picture does not follow every edit.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [view, what, kind, template, bleed]);

  const run = async (label: string, work: (progress: (p: ProgressEvent) => void) => Promise<{ path: string; note?: string }>): Promise<void> => {
    const started = Date.now();
    setPhase({ name: 'running', label, fraction: 0.02 });
    try {
      const r = await work((p) => setPhase({ name: 'running', label, fraction: p.stage === 'rendering' && p.total > 0 ? 0.05 + 0.9 * (p.done / p.total) : 0.03 }));
      setPhase({ name: 'done', path: r.path, note: r.note, seconds: (Date.now() - started) / 1000 });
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

  const youtube = async (): Promise<void> => {
    const out = await window.muninn.pickExportPath(`${name} (YouTube)`);
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const s = settingsFor('youtube', DEFAULT_CUSTOM);
    await run(t('music.extras.youtubeWorking'), async (progress) => {
      const r = await tracked<{ videoPath: string }>('render.start', { project, out, resolution: s.resolution, hw: info.hw, codec: s.codec, crf: s.crf, fps: s.fps, loudness: s.loudness }, progress);
      window.muninn.openExternal(YOUTUBE_UPLOAD_URL);
      return { path: r.videoPath, note: t('music.extras.youtubeNote') };
    });
  };
  const shareTo = async (preset: SharePreset): Promise<void> => {
    const plan = share?.preset === preset ? share.plan : null;
    if (!plan || plan.blocked) {
      return;
    }
    const label = preset === 'whatsapp' ? 'WhatsApp' : preset === 'telegram' ? 'Telegram' : 'TV';
    const out = await window.muninn.pickExportPath(`${plan.suggestedName} (${label})`);
    if (!out) {
      return;
    }
    const info = await window.muninn.appInfo();
    const working = preset === 'whatsapp' ? t('music.extras.whatsappWorking') : preset === 'telegram' ? t('music.extras.telegramWorking') : t('music.extras.tvWorking');
    const note = preset === 'whatsapp' ? t('music.extras.whatsappNote') : preset === 'telegram' ? t('music.extras.telegramNote') : t('music.extras.tvNote');
    await run(working, async (progress) => {
      // The server takes size, frame rate, codec and rates from the preset; no web page is opened: the finished file is shown in its folder.
      const r = await tracked<{ videoPath: string }>('render.start', { project, out, preset, hw: info.hw, loudness: 'file' }, progress);
      return { path: r.videoPath, note };
    });
  };
  const gif = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(`${name}`, 'gif', t('music.extras.gif.title'));
    if (!out) {
      return;
    }
    await run(t('music.extras.gifWorking'), async (progress) => {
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
    await run(t('music.extras.framesWorking'), async (progress) => {
      const r = await tracked<{ path: string; files: number }>('export.extra', { kind: 'frames', project, out, perSecond, format: pictureFormat }, progress);
      return { path: r.path, note: t('music.extras.framesNote', { count: r.files }) };
    });
  };
  const audio = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(name, audioFormat, t('music.extras.audioDialog'));
    if (!out) {
      return;
    }
    await run(t('music.extras.audioWorking'), async (progress) => {
      const r = await tracked<{ path: string }>('export.extra', { kind: 'audio', project, out, format: audioFormat }, progress);
      return { path: r.path };
    });
  };
  const frame = async (): Promise<void> => {
    const out = await window.muninn.pickSaveAs(`${name} ${t('music.extras.frameSuffix')}`, stillFormat, t('music.extras.frameDialog'));
    if (!out) {
      return;
    }
    await run(t('music.extras.frameWorking'), async () => {
      const r = await tracked<{ path: string }>('export.frame', { project, at, out }, () => undefined);
      return { path: r.path };
    });
  };
  const print = async (): Promise<void> => {
    const outDir = await window.muninn.pickOutputFolder();
    if (!outDir) {
      return;
    }
    await run(t('music.extras.printWorking'), async () => {
      const r = await tracked<{ files: string[] }>('disc.artwork', { project, outDir, what, template, case: kind, bleed }, () => undefined);
      return { path: r.files[0] ?? outDir, note: t('music.extras.printNote') };
    });
  };

  if (phase.name === 'running') {
    return (
      <PanelShell
        footer={
          <Button variant="ghost" onClick={() => call.current?.cancel()}>
            {t('common.cancel')}
          </Button>
        }
      >
        <div className="space-y-5">
          <p className="font-medium" aria-live="polite">
            {phase.label}
          </p>
          <Progress value={phase.fraction} label={t('music.extras.progress')} />
        </div>
      </PanelShell>
    );
  }
  if (phase.name === 'done') {
    return (
      <PanelShell
        footer={
          <>
            <Button variant="ghost" onClick={() => { setPhase({ name: 'idle' }); setView('home'); }}>
              {t('music.extras.another')}
            </Button>
            <Button variant="ghost" onClick={onClose}>
              {t('common.close')}
            </Button>
            <Button variant="primary" onClick={() => window.muninn.showInFolder(phase.path)}>
              <FolderOpen /> {t('music.extras.openFolder')}
            </Button>
          </>
        }
      >
        <div className="space-y-6">
          <h3 className="font-display text-xl font-semibold tracking-tight">{t('music.extras.done')}</h3>
          <div className="flex items-start gap-3">
            <CheckCircle2 className="mt-0.5 size-5 shrink-0 text-accent-text" />
            <div className="min-w-0">
              <p className="break-words text-sm select-text" title={phase.path}>
                {folderOf(phase.path) ? t('music.extras.doneLine', { name: fileName(phase.path), folder: folderOf(phase.path) }) : fileName(phase.path)}
              </p>
              {phase.note ? <p className="mt-1 text-sm text-accent-text">{phase.note}</p> : null}
              <p className="text-sm text-muted-foreground">{t('music.extras.tookTime', { duration: clock(phase.seconds) })}</p>
            </div>
          </div>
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
              {t('common.close')}
            </Button>
            <Button variant="secondary" onClick={() => setPhase({ name: 'idle' })}>
              {t('music.extras.retry')}
            </Button>
          </>
        }
      >
        <p className="text-sm text-destructive select-text">{t('music.extras.failed', { message: phase.message })}</p>
      </PanelShell>
    );
  }

  if (view === 'home') {
    return (
      <PanelShell>
      <div className="grid gap-2 sm:grid-cols-2" role="list">
        {CARDS.map((c) => {
          const text = cardText(c.view);
          return (
          <button key={c.view} type="button" role="listitem" onClick={() => setView(c.view)} className="flex items-start gap-3 rounded-xl border border-border p-3.5 text-left transition-colors hover:bg-raised">
            <span className="mt-0.5 grid size-9 shrink-0 place-items-center rounded-lg bg-raised text-accent-text [&_svg]:size-4.5">{c.icon}</span>
            <span className="min-w-0">
              <span className="block text-sm font-medium">{text.title}</span>
              <span className="block text-xs text-muted-foreground">{text.hint}</span>
            </span>
          </button>
          );
        })}
        <button type="button" role="listitem" onClick={() => { onClose(); jobs.setCleanOpen(true); }} className="flex items-start gap-3 rounded-xl border border-border p-3.5 text-left transition-colors hover:bg-raised" data-testid="open-clean">
          <span className="mt-0.5 grid size-9 shrink-0 place-items-center rounded-lg bg-raised text-accent-text [&_svg]:size-4.5">
            <Sparkles />
          </span>
          <span className="min-w-0">
            <span className="block text-sm font-medium">{t('music.extras.clean.title')}</span>
            <span className="block text-xs text-muted-foreground">{t('music.extras.clean.hint')}</span>
          </span>
        </button>
      </div>
      </PanelShell>
    );
  }

  const card = cardText(view as CardView);
  const sharePlan = share && share.preset === view ? share : null;
  const go = view === 'whatsapp' || view === 'telegram' || view === 'tv' ? () => shareTo(view) : view === 'youtube' ? youtube : view === 'gif' ? gif : view === 'frames' ? frames : view === 'audio' ? audio : view === 'frame' ? frame : print;
  return (
    <PanelShell
      footer={
        <>
          <Button variant="ghost" onClick={() => setView('home')}>
            {t('music.extras.back')}
          </Button>
          <Button variant="primary" disabled={SHARE_PRESETS.includes(view) && (!sharePlan?.plan || sharePlan.plan.blocked)} onClick={() => void go()}>
            {view === 'frames' ? t('music.extras.chooseFolder') : t('music.extras.chooseWhere')}
          </Button>
        </>
      }
    >
    <div className="space-y-5">
      <div>
        <h3 className="font-display text-lg font-semibold tracking-tight">{card.title}</h3>
        <p className="text-xs text-muted-foreground">{card.hint}</p>
      </div>

      {view === 'youtube' ? <p className="text-sm text-muted-foreground">{t('music.extras.youtubeInfo')}</p> : null}

      {SHARE_PRESETS.includes(view) ? (
        <div className="space-y-2 text-sm" aria-live="polite" data-testid="share-plan">
          {sharePlan?.plan ? (
            <>
              <p className="text-muted-foreground">
                {t('music.extras.share.summary', { resolution: `${sharePlan.plan.width} × ${sharePlan.plan.height}`, fps: f.number(sharePlan.plan.fps, 2), size: f.bytes(Math.min(sharePlan.plan.estimatedBytes, sharePlan.plan.limitBytes)) })}
              </p>
              {sharePlan.plan.warnings.map((w) => (
                <p key={w.code} className={cn(w.code.endsWith('tooLong') ? 'text-destructive' : 'text-muted-foreground')}>
                  {shareWarningText(w)}
                </p>
              ))}
              {view === 'tv' ? <p className="text-xs text-muted-foreground">{t('music.extras.share.fileName', { name: `${sharePlan.plan.suggestedName} (TV).mp4` })}</p> : null}
            </>
          ) : sharePlan?.error ? (
            <p className="text-destructive">{t('music.extras.share.failed', { message: sharePlan.error })}</p>
          ) : (
            <p className="text-muted-foreground">{t('music.extras.share.working')}</p>
          )}
        </div>
      ) : null}

      {view === 'gif' ? (
        <>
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
          <Row label={t('music.extras.atSecond', { second: f.number(at, 1) })}>
            <Slider value={[at]} min={0} max={Math.max(1, total)} step={0.1} onValueChange={(v) => setAt(v[0] ?? 0)} aria-label={t('music.extras.momentAria')} />
          </Row>
          <Row label={t('music.extras.format')}>
            <Segmented label={t('music.extras.photoFormatAria')} value={stillFormat} onChange={setStillFormat} options={[{ value: 'jpg', label: 'JPEG' }, { value: 'png', label: 'PNG' }]} />
          </Row>
        </>
      ) : null}

      {view === 'print' ? (
        <>
          <div className="flex min-h-[148px] items-center justify-center gap-4 rounded-xl bg-raised p-3" data-testid="artwork-preview" aria-label={t('music.extras.previewAria')}>
            {artwork?.label && what !== 'cover' ? <img src={fileUrl(artwork.label)} alt={t('music.extras.labelAlt')} className="size-32 rounded-full object-cover shadow-md" /> : null}
            {artwork?.cover && what !== 'label' ? <img src={fileUrl(artwork.cover)} alt={t('music.extras.coverAlt')} className="max-h-32 max-w-[70%] rounded-md object-contain shadow-md" /> : null}
            {!artwork ? <span className="text-sm text-muted-foreground">{t('music.extras.drawingPreview')}</span> : null}
          </div>
          <Row label={t('music.extras.whatToPrint')}>
            <Segmented label={t('music.extras.whatToPrintAria')} value={what} onChange={setWhat} options={[{ value: 'both', label: t('music.extras.both') }, { value: 'label', label: t('music.extras.label') }, { value: 'cover', label: t('music.extras.cover') }]} />
          </Row>
          {what !== 'label' ? (
            <Row label={t('music.extras.caseType')}>
              <Segmented label={t('music.extras.caseType')} value={kind} onChange={setKind} options={[{ value: 'bd', label: 'Blu-ray' }, { value: 'dvd', label: 'DVD' }]} />
            </Row>
          ) : null}
          <Row label={t('music.extras.colours')} hint={t('music.extras.coloursHint')}>
            <div className="flex flex-wrap gap-1.5" role="radiogroup" aria-label={t('music.extras.templateAria')}>
              {themes.map((th) => (
                <button key={th.id} type="button" role="radio" aria-checked={th.id === template} onClick={() => setTemplate(th.id)} className={cn('flex h-10 items-center gap-2 rounded-lg px-3 text-sm transition-colors', th.id === template ? 'bg-raised shadow-[0_0_0_1.5px_var(--accent)]' : 'hover:bg-raised/60')}>
                  <span className="size-4 rounded-full" style={{ background: `linear-gradient(135deg, ${th.colors.top}, ${th.colors.accent})` }} />
                  {th.name}
                </button>
              ))}
            </div>
          </Row>
          {what !== 'label' ? (
            <label className="flex h-10 items-center justify-between gap-4 text-sm">
              {t('music.extras.bleed')}
              <Switch checked={bleed} onCheckedChange={setBleed} aria-label={t('music.extras.bleed')} />
            </label>
          ) : null}
        </>
      ) : null}
    </div>
    </PanelShell>
  );
}

import { ExtrasLink } from './ExtrasLink';
import { FileAudio, Mic, Square, Wand2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { CommitSlider, Field, type Transport } from '@/components/audio/shared';
import { useAudioTools } from '@/components/audio/useVoices';
import { Button } from '@/components/ui/button';
import { Spinner } from '@/components/ui/spinner';
import { Switch } from '@/components/ui/switch';
import { addClip, nextClipId, updateClip } from '@/lib/audio';
import { clock } from '@/lib/format';
import { toastError } from '@/lib/errors';
import { f, t, useT } from '@/lib/i18n';
import { useRecorder } from '@/lib/recorder';
import { isCancelled, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { AudioClip } from '@/lib/types';
import { cn } from '@/lib/utils';
import { callWorking } from '@/lib/workingCall';

const NEW_VOICE: Partial<AudioClip> = { fadeIn: 0.03, fadeOut: 0.12 };

function LevelMeter({ levelRef, active }: { levelRef: React.RefObject<number>; active: boolean }): React.JSX.Element {
  const bar = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!active) {
      return;
    }
    let raf = 0;
    const loop = (): void => {
      if (bar.current) {
        bar.current.style.transform = `scaleX(${levelRef.current ?? 0})`;
      }
      raf = requestAnimationFrame(loop);
    };
    loop();
    return () => cancelAnimationFrame(raf);
  }, [active, levelRef]);
  return (
    <div className="h-2.5 overflow-hidden rounded-full bg-background/70 ring-1 ring-border" role="meter" aria-label={t('audio.voice.meterAria')} aria-valuemin={0} aria-valuemax={100}>
      <div ref={bar} className="h-full origin-left rounded-full" style={{ transform: 'scaleX(0)', background: 'linear-gradient(90deg, #7fd3a7 0%, #7fd3a7 55%, var(--accent) 80%, #ff6b5e 100%)', width: '100%' }} />
    </div>
  );
}

export function VoiceTab({ session, transport, replace, onDone, onSelect }: { session: Session; transport: Transport; replace: AudioClip | null; onDone: () => void; onSelect: (id: string) => void }): React.JSX.Element {
  useT();
  const tools = useAudioTools();
  const [listen, setListen] = useState(true);
  const [text, setText] = useState('');
  const [voice, setVoice] = useState<string>('');
  const [speed, setSpeed] = useState(1);
  const [speaking, setSpeaking] = useState(false);
  const sessionRef = useRef(session);
  sessionRef.current = session;
  const listenRef = useRef(listen);
  listenRef.current = listen;
  const replaceRef = useRef(replace);
  replaceRef.current = replace;

  const voices = tools?.speech.voices ?? [];
  useEffect(() => {
    if (!voice && voices[0]) {
      setVoice(voices[0].id);
    }
  }, [voices, voice]);

  const place = (file: string, duration: number, extra: Partial<AudioClip>, at: number): void => {
    const s = sessionRef.current;
    const film = s.project.films[0]!;
    const id = nextClipId(film, 'v');
    s.edit((p) => addClip(p, 'voice', { id, file, start: Math.round(Math.max(0, at) * 100) / 100, duration, volume: 1, ...NEW_VOICE, ...extra }), { kind: 'none' });
    onSelect(id);
  };

  const recorder = useRecorder({
    onStart: () => {
      const start = replaceRef.current?.start ?? transport.time();
      if (listenRef.current) {
        transport.seek(start);
        transport.play();
      }
      return start;
    },
    onStop: () => transport.pause(),
    onSaved: async (file, start, seconds) => {
      try {
        const r = await callWorking(t('audio.voice.saving'), () => rpc<{ file: string; duration: number }>('audio.fromRecording', { path: file }));
        const target = replaceRef.current;
        if (target) {
          sessionRef.current.edit((p) => updateClip(p, target.id, { file: r.file, duration: r.duration, in: 0, start }), { kind: 'none' });
          onDone();
          onSelect(target.id);
          toast.success(t('audio.voice.replaced'));
        } else {
          place(r.file, r.duration, { origin: 'recording', label: t('audio.lanes.myVoice') }, start);
          toast.success(t('audio.voice.recorded', { duration: clock(seconds) }));
        }
      } catch (e) {
        toastError(t('audio.voice.saveFailed'), e);
      }
    },
  });

  const recording = recorder.state === 'recording';
  const counting = recorder.state === 'counting';
  const busy = recorder.state !== 'idle';

  const speak = async (): Promise<void> => {
    setSpeaking(true);
    try {
      const r = await callWorking(t('audio.voice.creating'), () => rpc<{ file: string; duration: number; voice: string; credit?: string | null }>('tts.speak', { text, voice: voice || undefined, speed }), { cancel: true });
      place(r.file, r.duration, { origin: 'speech', text, voice: r.voice, label: t('audio.lanes.voiceOver'), credit: r.credit ?? undefined }, transport.time());
      toast.success(t('audio.voice.voiceReady'));
    } catch (e) {
      if (!isCancelled(e)) {
        toastError(t('audio.clip.speakFailed'), e);
      }
    } finally {
      setSpeaking(false);
    }
  };

  const importFiles = async (): Promise<void> => {
    const files = await window.muninn.pickSongs();
    if (files.length === 0) {
      return;
    }
    try {
      const { items } = await callWorking(t('audio.voice.adding'), () => rpc<{ items: { file: string; title: string; duration: number }[] }>('audio.import', { files }));
      let at = transport.time();
      for (const item of items) {
        place(item.file, item.duration, { origin: 'import', label: item.title }, at);
        at += item.duration + 0.5;
      }
    } catch (e) {
      toastError(t('audio.voice.addFailed'), e);
    }
  };

  return (
    <div className="space-y-6">
      <section className="space-y-3">
        <div>
          <h3 className="text-sm font-medium">{replace ? t('audio.voice.recordAgain') : t('audio.voice.recordTitle')}</h3>
          <p className="text-xs text-muted-foreground">{replace ? t('audio.voice.replaceHint') : t('audio.voice.recordHint')}</p>
        </div>
        <div className="flex items-center gap-4 rounded-2xl bg-raised p-4">
          <button
            type="button"
            disabled={recorder.state === 'saving'}
            onClick={() => (recording ? recorder.stop() : counting ? recorder.cancel() : void recorder.start())}
            aria-label={recording ? t('audio.voice.stopRecording') : counting ? t('common.cancel') : t('audio.voice.startRecording')}
            className={cn(
              'relative grid size-16 shrink-0 place-items-center rounded-full text-white transition-transform active:scale-95 disabled:opacity-50',
              recording ? 'bg-destructive' : 'bg-[#e5484d] hover:brightness-110',
            )}
          >
            {recording ? <span className="absolute -inset-1 animate-pulse rounded-full border-2 border-destructive/60" /> : null}
            {counting ? <span className="font-display text-2xl font-bold tabular">{recorder.count}</span> : recording ? <Square className="relative size-6 fill-current" /> : recorder.state === 'saving' ? <Spinner className="size-6" /> : <Mic className="size-7" />}
          </button>
          <div className="min-w-0 flex-1 space-y-2">
            <div className="flex items-baseline justify-between text-sm">
              <span className="font-medium">{counting ? t('audio.voice.getReady') : recording ? t('audio.voice.recording') : recorder.state === 'saving' ? t('audio.voice.saving') : t('audio.voice.pressToRecord')}</span>
              <span className="tabular text-muted-foreground" aria-live="off">
                {recording ? clock(recorder.seconds) : ''}
              </span>
            </div>
            <LevelMeter levelRef={recorder.levelRef} active={busy} />
          </div>
        </div>
        {recorder.error ? (
          <p role="alert" className="rounded-lg bg-destructive/15 px-3 py-2 text-xs text-destructive">
            {recorder.error}
          </p>
        ) : null}
        <label className="flex items-center justify-between gap-4">
          <span className="text-sm">{t('audio.voice.watchWhile')}</span>
          <Switch checked={listen} onCheckedChange={setListen} aria-label={t('audio.voice.watchWhile')} />
        </label>
      </section>

      {replace ? (
        <Button variant="ghost" className="w-full" onClick={onDone}>
          {t('audio.voice.keepOld')}
        </Button>
      ) : (
        <>
          <section className="space-y-3">
            <div>
              <h3 className="text-sm font-medium">{t('audio.voice.typeIt')}</h3>
              <p className="text-xs text-muted-foreground">{t('audio.voice.offline')}</p>
            </div>
            {tools && !tools.speech.available ? (
              <p className="rounded-lg bg-raised px-3 py-2 text-xs text-muted-foreground">
                {t('audio.voice.voicesMissing')} <ExtrasLink extra="piper" />
              </p>
            ) : (
              <>
                <textarea
                  value={text}
                  onChange={(e) => setText(e.target.value)}
                  rows={4}
                  aria-label={t('audio.voice.textAria')}
                  placeholder={t('audio.voice.placeholder')}
                  className="w-full select-text resize-y rounded-lg border border-border bg-raised px-3 py-2 text-sm leading-relaxed placeholder:text-muted-foreground/70 focus-visible:border-accent focus-visible:outline-none"
                />
                <div className="flex flex-wrap gap-2" role="radiogroup" aria-label={t('audio.clip.voice')}>
                  {voices.map((v) => (
                    <button
                      key={v.id}
                      type="button"
                      role="radio"
                      aria-checked={voice === v.id}
                      onClick={() => setVoice(v.id)}
                      className={cn('h-10 rounded-lg border px-3 text-sm transition-colors', voice === v.id ? 'border-accent bg-accent/15 text-accent-text' : 'border-border text-muted-foreground hover:text-foreground')}
                    >
                      {v.name} <span className="text-xs opacity-70">{v.gender}</span>
                    </button>
                  ))}
                </div>
                <CommitSlider label={t('common.speed')} value={speed} min={0.7} max={1.4} step={0.05} onCommit={setSpeed} format={(v) => (v === 1 ? t('audio.voice.speedNormal') : f.percent(v))} />
                <Button variant="primary" className="w-full" disabled={speaking || !text.trim() || voices.length === 0} onClick={() => void speak()}>
                  {speaking ? <Spinner /> : <Wand2 />} {t('audio.voice.create')}
                </Button>
              </>
            )}
          </section>

          <section className="space-y-2">
            <Field label={t('audio.voice.haveAudio')}>
              <Button variant="outline" className="w-full" onClick={() => void importFiles()}>
                <FileAudio /> {t('audio.voice.addAudio')}
              </Button>
            </Field>
          </section>
        </>
      )}
    </div>
  );
}

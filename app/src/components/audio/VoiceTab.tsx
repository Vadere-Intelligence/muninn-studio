import { FileAudio, Loader2, Mic, Square, Wand2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { CommitSlider, Field, type Transport } from '@/components/audio/shared';
import { useAudioTools } from '@/components/audio/useVoices';
import { Button } from '@/components/ui/button';
import { Switch } from '@/components/ui/switch';
import { addClip, nextClipId, updateClip } from '@/lib/audio';
import { clock } from '@/lib/format';
import { useRecorder } from '@/lib/recorder';
import { errorMessage, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { AudioClip } from '@/lib/types';
import { cn } from '@/lib/utils';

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
    <div className="h-2.5 overflow-hidden rounded-full bg-background/70 ring-1 ring-border" role="meter" aria-label="Nivel del micrófono" aria-valuemin={0} aria-valuemax={100}>
      <div ref={bar} className="h-full origin-left rounded-full" style={{ transform: 'scaleX(0)', background: 'linear-gradient(90deg, #7fd3a7 0%, #7fd3a7 55%, var(--accent) 80%, #ff6b5e 100%)', width: '100%' }} />
    </div>
  );
}

export function VoiceTab({ session, transport, replace, onDone, onSelect }: { session: Session; transport: Transport; replace: AudioClip | null; onDone: () => void; onSelect: (id: string) => void }): React.JSX.Element {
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
        const r = await rpc<{ file: string; duration: number }>('audio.fromRecording', { path: file }).promise;
        const target = replaceRef.current;
        if (target) {
          sessionRef.current.edit((p) => updateClip(p, target.id, { file: r.file, duration: r.duration, in: 0, start }), { kind: 'none' });
          onDone();
          onSelect(target.id);
          toast.success('Grabación cambiada');
        } else {
          place(r.file, r.duration, { origin: 'recording', label: 'Mi voz' }, start);
          toast.success(`Grabado ${clock(seconds)}. Ya está en la película.`);
        }
      } catch (e) {
        toast.error('No se ha podido guardar la grabación', { description: errorMessage(e) });
      }
    },
  });

  const recording = recorder.state === 'recording';
  const counting = recorder.state === 'counting';
  const busy = recorder.state !== 'idle';

  const speak = async (): Promise<void> => {
    setSpeaking(true);
    try {
      const r = await rpc<{ file: string; duration: number; voice: string; credit?: string | null }>('tts.speak', { text, voice: voice || undefined, speed }).promise;
      place(r.file, r.duration, { origin: 'speech', text, voice: r.voice, label: 'Voz en off', credit: r.credit ?? undefined }, transport.time());
      toast.success('La voz ya está en la película');
    } catch (e) {
      toast.error('No se ha podido crear la voz', { description: errorMessage(e) });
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
      const { items } = await rpc<{ items: { file: string; title: string; duration: number }[] }>('audio.import', { files }).promise;
      let at = transport.time();
      for (const item of items) {
        place(item.file, item.duration, { origin: 'import', label: item.title }, at);
        at += item.duration + 0.5;
      }
    } catch (e) {
      toast.error('No se ha podido añadir el audio', { description: errorMessage(e) });
    }
  };

  return (
    <div className="space-y-6">
      <section className="space-y-3">
        <div>
          <h3 className="text-sm font-medium">{replace ? 'Grabar otra vez' : 'Grábate'}</h3>
          <p className="text-xs text-muted-foreground">{replace ? 'La nueva grabación sustituye a la anterior, en el mismo sitio.' : 'Empieza donde está la película ahora. Mejor con auriculares.'}</p>
        </div>
        <div className="flex items-center gap-4 rounded-2xl bg-raised p-4">
          <button
            type="button"
            disabled={recorder.state === 'saving'}
            onClick={() => (recording ? recorder.stop() : counting ? recorder.cancel() : void recorder.start())}
            aria-label={recording ? 'Parar la grabación' : counting ? 'Cancelar' : 'Empezar a grabar'}
            className={cn(
              'relative grid size-16 shrink-0 place-items-center rounded-full text-white transition-transform active:scale-95 disabled:opacity-50',
              recording ? 'bg-destructive' : 'bg-[#e5484d] hover:brightness-110',
            )}
          >
            {recording ? <span className="absolute -inset-1 animate-pulse rounded-full border-2 border-destructive/60" /> : null}
            {counting ? <span className="font-display text-2xl font-bold tabular">{recorder.count}</span> : recording ? <Square className="relative size-6 fill-current" /> : recorder.state === 'saving' ? <Loader2 className="size-6 animate-spin" /> : <Mic className="size-7" />}
          </button>
          <div className="min-w-0 flex-1 space-y-2">
            <div className="flex items-baseline justify-between text-sm">
              <span className="font-medium">{counting ? 'Prepárate…' : recording ? 'Grabando' : recorder.state === 'saving' ? 'Guardando…' : 'Pulsa para grabar'}</span>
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
          <span className="text-sm">Ver la película mientras grabo</span>
          <Switch checked={listen} onCheckedChange={setListen} aria-label="Ver la película mientras grabo" />
        </label>
      </section>

      {replace ? (
        <Button variant="ghost" className="w-full" onClick={onDone}>
          Dejar la grabación como estaba
        </Button>
      ) : (
        <>
          <section className="space-y-3">
            <div>
              <h3 className="text-sm font-medium">O escríbelo y que lo diga una voz</h3>
              <p className="text-xs text-muted-foreground">Sin conexión y sin límite de texto.</p>
            </div>
            {tools && !tools.speech.available ? (
              <p className="rounded-lg bg-raised px-3 py-2 text-xs text-muted-foreground">Falta instalar las voces. Ejecuta tools/setup-audio.sh y vuelve a abrir Muninn.</p>
            ) : (
              <>
                <textarea
                  value={text}
                  onChange={(e) => setText(e.target.value)}
                  rows={4}
                  aria-label="Texto para la voz"
                  placeholder="Aquel verano empezó con una caminata hasta la playa…"
                  className="w-full select-text resize-y rounded-lg border border-border bg-raised px-3 py-2 text-sm leading-relaxed placeholder:text-muted-foreground/70 focus-visible:border-accent focus-visible:outline-none"
                />
                <div className="flex flex-wrap gap-2" role="radiogroup" aria-label="Voz">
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
                <CommitSlider label="Velocidad" value={speed} min={0.7} max={1.4} step={0.05} onCommit={setSpeed} format={(v) => (v === 1 ? 'normal' : `${Math.round(v * 100)} %`)} />
                <Button variant="primary" className="w-full" disabled={speaking || !text.trim() || voices.length === 0} onClick={() => void speak()}>
                  {speaking ? <Loader2 className="animate-spin" /> : <Wand2 />} Crear la voz
                </Button>
              </>
            )}
          </section>

          <section className="space-y-2">
            <Field label="¿Ya tienes el audio grabado?">
              <Button variant="outline" className="w-full" onClick={() => void importFiles()}>
                <FileAudio /> Añadir un audio…
              </Button>
            </Field>
          </section>
        </>
      )}
    </div>
  );
}

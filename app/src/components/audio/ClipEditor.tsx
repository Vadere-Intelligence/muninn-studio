import { ArrowLeft, Loader2, Mic, Trash2, Wand2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { toast } from 'sonner';
import { CommitSlider, Field, percent, secs } from '@/components/audio/shared';
import { EnvelopeEditor } from '@/components/audio/EnvelopeEditor';
import { EqEditor } from '@/components/audio/EqEditor';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { allClips, removeClip, updateClip } from '@/lib/audio';
import { errorMessage, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { AudioClip } from '@/lib/types';
import { useVoices } from '@/components/audio/useVoices';

/** Everything about one piece of sound: level, fades, curve, cleaning, and what made it. */
export function ClipEditor({ session, clipId, onBack, onRerecord }: { session: Session; clipId: string; onBack: () => void; onRerecord: (clip: AudioClip) => void }): React.JSX.Element {
  const film = session.project.films[0]!;
  const clip = allClips(film).find((c) => c.id === clipId);
  const voices = useVoices();
  const [text, setText] = useState(clip?.text ?? '');
  const [busy, setBusy] = useState(false);
  useEffect(() => setText(clip?.text ?? ''), [clip?.id, clip?.text]);
  if (!clip) {
    return (
      <div className="space-y-4">
        <Button variant="ghost" onClick={onBack}>
          <ArrowLeft /> Volver
        </Button>
        <p className="text-sm text-muted-foreground">Este sonido ya no está en la película.</p>
      </div>
    );
  }
  const set = (patch: Partial<AudioClip>, step: 'none' = 'none'): void => session.edit((p) => updateClip(p, clip.id, patch), { kind: step });
  const isVoice = clip.origin === 'speech' || clip.origin === 'recording' || clip.origin === 'import';

  const speakAgain = async (): Promise<void> => {
    if (!text.trim()) {
      return;
    }
    setBusy(true);
    try {
      const r = await rpc<{ file: string; duration: number; voice: string }>('tts.speak', { text, voice: clip.voice ?? undefined }).promise;
      set({ file: r.file, duration: r.duration, text, voice: r.voice, in: 0 });
    } catch (e) {
      toast.error('No se ha podido crear la voz', { description: errorMessage(e) });
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-5">
      <div className="flex items-center gap-2">
        <Button variant="ghost" size="icon" className="size-9" onClick={onBack} aria-label="Volver al panel de sonido">
          <ArrowLeft />
        </Button>
        <Input
          aria-label="Nombre del sonido"
          defaultValue={clip.label ?? ''}
          key={clip.id}
          placeholder="Sonido"
          onBlur={(e) => e.target.value.trim() !== (clip.label ?? '') && set({ label: e.target.value.trim() })}
          className="min-w-0 flex-1"
        />
      </div>

      <CommitSlider label="Volumen" value={clip.volume ?? 1} min={0} max={2} step={0.05} onCommit={(v) => set({ volume: v })} format={percent} />
      <div className="grid grid-cols-2 gap-4">
        <CommitSlider label="Entrada" value={clip.fadeIn ?? 0} min={0} max={Math.max(0.5, Math.min(5, clip.duration / 2))} step={0.1} onCommit={(v) => set({ fadeIn: v })} format={secs} />
        <CommitSlider label="Salida" value={clip.fadeOut ?? 0} min={0} max={Math.max(0.5, Math.min(5, clip.duration / 2))} step={0.1} onCommit={(v) => set({ fadeOut: v })} format={secs} />
      </div>

      <Field label="Empieza en" value={`dura ${secs(clip.duration)}`}>
        <Input
          type="number"
          min={0}
          step={0.1}
          aria-label="Segundo en que empieza"
          defaultValue={clip.start}
          key={`${clip.id}-${clip.start}`}
          onBlur={(e) => {
            const n = Number(e.target.value);
            if (Number.isFinite(n) && n >= 0 && n !== clip.start) {
              set({ start: Math.round(n * 100) / 100 });
            }
          }}
        />
      </Field>

      <Field label="Subir y bajar el volumen">
        <EnvelopeEditor points={clip.envelope ?? []} length={Math.max(0.5, clip.duration)} onChange={(envelope) => set({ envelope })} />
      </Field>

      <Field label="Ecualizador">
        <EqEditor eq={clip.eq} onChange={(eq) => set({ eq })} />
      </Field>

      {isVoice ? (
        <div className="space-y-3">
          <label className="flex items-center justify-between gap-4">
            <span>
              <span className="block text-sm font-medium">Quitar el ruido de fondo</span>
              <span className="block text-xs text-muted-foreground">Ventilador, tráfico, zumbidos.</span>
            </span>
            <Switch checked={!!clip.denoise} onCheckedChange={(v) => set({ denoise: v })} aria-label="Quitar el ruido de fondo" />
          </label>
          <Field label="Mejorar la voz">
            <Segmented
              label="Mejorar la voz"
              value={clip.enhance ?? 'none'}
              onChange={(v) => set({ enhance: v === 'none' ? null : v })}
              options={[
                { value: 'none', label: 'No' },
                { value: 'voice-clear', label: 'Voz clara' },
                { value: 'warm', label: 'Cálida' },
              ]}
            />
          </Field>
        </div>
      ) : null}

      {clip.origin === 'speech' ? (
        <Field label="Lo que dice">
          <textarea
            value={text}
            onChange={(e) => setText(e.target.value)}
            rows={4}
            aria-label="Texto de la voz"
            className="w-full select-text resize-y rounded-lg border border-border bg-raised px-3 py-2 text-sm leading-relaxed focus-visible:border-accent focus-visible:outline-none"
          />
          <div className="flex items-center gap-2">
            <select aria-label="Voz" value={clip.voice ?? ''} onChange={(e) => set({ voice: e.target.value })} className="h-10 min-w-0 flex-1 rounded-lg border border-border bg-raised px-3 text-sm">
              {voices.map((v) => (
                <option key={v.id} value={v.id}>
                  {v.name} ({v.gender})
                </option>
              ))}
            </select>
            <Button variant="secondary" disabled={busy || !text.trim() || text === clip.text} onClick={() => void speakAgain()}>
              {busy ? <Loader2 className="animate-spin" /> : <Wand2 />} Decirlo otra vez
            </Button>
          </div>
        </Field>
      ) : null}

      {clip.origin === 'recording' ? (
        <Button variant="secondary" className="w-full" onClick={() => onRerecord(clip)}>
          <Mic /> Grabar otra vez
        </Button>
      ) : null}

      {clip.credit ? <p className="rounded-lg bg-raised px-3 py-2 text-xs text-muted-foreground">Crédito que saldrá al final: {clip.credit}</p> : null}

      <Button
        variant="danger"
        className="w-full"
        onClick={() => {
          session.edit((p) => removeClip(p, clip.id), { kind: 'none' });
          onBack();
          toast('Sonido quitado', { action: { label: 'Deshacer', onClick: () => session.undo() } });
        }}
      >
        <Trash2 /> Quitar este sonido
      </Button>
    </div>
  );
}

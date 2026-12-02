import { Captions, Download, Loader2, Plus, Trash2 } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { CommitSlider, Field, type Transport } from '@/components/audio/shared';
import { useAudioTools } from '@/components/audio/useVoices';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { addCue, editCueText, removeCue, setSubtitles, updateCue } from '@/lib/audio';
import { clock } from '@/lib/format';
import { pickWhisperModel, useWhisperModel } from '@/lib/prefs';
import { errorMessage, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { SubtitleCue, SubtitlePreset } from '@/lib/types';
import { cn } from '@/lib/utils';

const PRESET_OPTIONS: { value: SubtitlePreset; label: string }[] = [
  { value: 'classic', label: 'Clásico' },
  { value: 'box', label: 'Caja' },
  { value: 'karaoke', label: 'Karaoke' },
  { value: 'cine', label: 'Cine' },
];

const PRESET_HINT: Record<SubtitlePreset, string> = {
  classic: 'Letras blancas con contorno.',
  box: 'Letras sobre una caja oscura, fáciles de leer sobre cualquier foto.',
  karaoke: 'La palabra que suena se ilumina. Funciona con los subtítulos creados desde la voz.',
  cine: 'Cursiva fina y elegante, como en una película.',
};

function CueRow({ cue, active, onSeek, session }: { cue: SubtitleCue; active: boolean; onSeek: () => void; session: Session }): React.JSX.Element {
  return (
    <li className={cn('space-y-1.5 rounded-xl border p-2.5 transition-colors', active ? 'border-accent/60 bg-accent/10' : 'border-transparent bg-raised/60')}>
      <div className="flex items-center justify-between gap-2">
        <button type="button" onClick={onSeek} className="rounded-md px-1.5 py-0.5 text-xs tabular text-muted-foreground hover:bg-raised hover:text-foreground" aria-label={`Ir al segundo ${Math.round(cue.start)}`}>
          {clock(cue.start)} → {clock(cue.end)}
        </button>
        <button type="button" onClick={() => session.edit((p) => removeCue(p, cue.id), { kind: 'none' })} aria-label="Quitar este subtítulo" className="grid size-7 place-items-center rounded-md text-muted-foreground hover:bg-raised hover:text-destructive">
          <Trash2 className="size-3.5" />
        </button>
      </div>
      <textarea
        defaultValue={cue.text}
        key={`${cue.id}-${cue.text}`}
        rows={Math.min(3, cue.text.split('\n').length)}
        aria-label="Texto del subtítulo"
        onBlur={(e) => e.target.value !== cue.text && session.edit((p) => editCueText(p, cue.id, e.target.value), { kind: 'none' })}
        className="w-full select-text resize-none rounded-lg bg-transparent px-1.5 text-sm leading-snug focus-visible:bg-surface focus-visible:outline-none"
      />
      <div className="flex gap-2">
        {(['start', 'end'] as const).map((k) => (
          <label key={k} className="flex items-center gap-1.5 text-xs text-muted-foreground">
            {k === 'start' ? 'Entra' : 'Sale'}
            <input
              type="number"
              step={0.1}
              min={0}
              defaultValue={cue[k]}
              key={`${cue.id}-${k}-${cue[k]}`}
              aria-label={k === 'start' ? 'Segundo de entrada' : 'Segundo de salida'}
              onBlur={(e) => {
                const n = Number(e.target.value);
                if (Number.isFinite(n) && n >= 0 && n !== cue[k]) {
                  session.edit((p) => updateCue(p, cue.id, { [k]: n, words: [] }), { kind: 'none' });
                }
              }}
              className="h-8 w-[72px] rounded-md border border-border bg-surface px-2 text-xs tabular text-foreground"
            />
          </label>
        ))}
      </div>
    </li>
  );
}

export function SubtitlesTab({ session, transport, time }: { session: Session; transport: Transport; time: number }): React.JSX.Element {
  const tools = useAudioTools();
  const film = session.project.films[0]!;
  const subs = film.subtitles;
  const cues = subs?.cues ?? [];
  const [busy, setBusy] = useState(false);
  const [wanted, setModel] = useWhisperModel();
  const models = tools?.subtitles.models ?? [];
  const model = pickWhisperModel(wanted, models);

  const generate = async (): Promise<void> => {
    setBusy(true);
    try {
      const { cues: made } = await rpc<{ cues: SubtitleCue[] }>('subtitles.generate', { project: session.project, language: 'es', model }).promise;
      if (made.length === 0) {
        toast('No he oído a nadie hablar', { description: 'Graba una voz en off o usa un vídeo con voz, y vuelve a probar.' });
      } else {
        session.edit((p) => setSubtitles(p, (s) => ({ ...s, enabled: true, cues: made })), { kind: 'none' });
        toast.success(`${made.length} subtítulos listos. Puedes corregirlos.`);
      }
    } catch (e) {
      toast.error('No se han podido crear los subtítulos', { description: errorMessage(e) });
    } finally {
      setBusy(false);
    }
  };

  const saveSrt = async (): Promise<void> => {
    const target = await window.muninn.pickSavePath(`${session.project.name || 'subtitulos'}`, 'srt', 'Guardar los subtítulos');
    if (!target) {
      return;
    }
    try {
      await rpc('subtitles.save', { cues, path: target, format: 'srt' }).promise;
      toast.success('Subtítulos guardados');
    } catch (e) {
      toast.error('No se han podido guardar', { description: errorMessage(e) });
    }
  };

  const style = subs?.style ?? {};
  const currentPreset: SubtitlePreset = style.preset ?? (style.highlight ? 'karaoke' : style.background === false ? 'classic' : 'box');
  const setStyle = (patch: NonNullable<typeof subs>['style']): void => session.edit((p) => setSubtitles(p, (s) => ({ ...s, style: { ...s.style, ...patch } })), { kind: 'none' });

  if (cues.length === 0) {
    return (
      <div className="space-y-4">
        <div className="space-y-3 rounded-2xl bg-raised p-4">
          <Captions className="size-6 text-accent-text" />
          <div>
            <h3 className="text-sm font-medium">Subtítulos con lo que se dice</h3>
            <p className="mt-1 text-xs text-muted-foreground">Muninn escucha la voz en off y el sonido de tus vídeos y escribe el texto, en tu ordenador y sin internet. Después lo corriges a tu gusto.</p>
          </div>
          {models.length > 1 ? (
            <Segmented
              label="Calidad"
              value={model}
              onChange={setModel}
              options={models
                .filter((m) => m === 'small' || m === 'medium' || m === 'base')
                .map((m) => ({ value: m, label: m === 'small' ? 'Rápida' : m === 'medium' ? 'Mejor' : 'Muy rápida' }))}
            />
          ) : null}
          <Button variant="primary" className="w-full" disabled={busy || (tools !== null && !tools.subtitles.available)} onClick={() => void generate()}>
            {busy ? <Loader2 className="animate-spin" /> : <Captions />} {busy ? 'Escuchando…' : 'Crear los subtítulos'}
          </Button>
          {tools && !tools.subtitles.available ? <p className="text-xs text-muted-foreground">Falta instalar Whisper: ejecuta tools/setup-audio.sh.</p> : null}
        </div>
        <Button variant="outline" className="w-full" onClick={() => session.edit((p) => addCue(p, transport.time()), { kind: 'none' })}>
          <Plus /> Escribirlos a mano
        </Button>
      </div>
    );
  }

  return (
    <div className="space-y-5">
      <label className="flex items-center justify-between gap-4">
        <span className="text-sm font-medium">Mostrar los subtítulos</span>
        <Switch checked={subs?.enabled !== false} onCheckedChange={(v) => session.edit((p) => setSubtitles(p, (s) => ({ ...s, enabled: v })), { kind: 'none' })} aria-label="Mostrar los subtítulos" />
      </label>
      <Field label="Cómo salen en el vídeo">
        <Segmented
          label="Cómo salen en el vídeo"
          value={subs?.burn ? 'burn' : 'track'}
          onChange={(v) => session.edit((p) => setSubtitles(p, (s) => ({ ...s, burn: v === 'burn' })), { kind: 'none' })}
          options={[
            { value: 'track', label: 'Activables' },
            { value: 'burn', label: 'En la imagen' },
          ]}
        />
        <p className="text-xs text-muted-foreground">{subs?.burn ? 'Se ven siempre, en cualquier reproductor, con el estilo de abajo.' : 'El reproductor los puede encender y apagar. El estilo solo cuenta si van en la imagen.'}</p>
      </Field>
      <Field label="Estilo del texto">
        <Segmented
          label="Estilo del texto"
          value={currentPreset}
          onChange={(v: SubtitlePreset) => setStyle({ preset: v, highlight: v === 'karaoke', background: v === 'box' })}
          options={PRESET_OPTIONS}
          className="w-full [&>button]:flex-1 [&>button]:px-1.5"
        />
        <p className="text-xs text-muted-foreground">{PRESET_HINT[currentPreset]}</p>
      </Field>
      <div className="grid grid-cols-2 gap-4">
        <Field label="Sitio">
          <Segmented label="Sitio" value={style.position ?? 'bottom'} onChange={(v) => setStyle({ position: v })} options={[{ value: 'bottom', label: 'Abajo' }, { value: 'top', label: 'Arriba' }]} className="[&>button]:px-2" />
        </Field>
        <CommitSlider label="Tamaño" value={style.size ?? 5.2} min={3} max={9} step={0.2} onCommit={(v) => setStyle({ size: v })} format={(v) => `${v.toFixed(1).replace('.', ',')}`} />
      </div>
      <ul className="space-y-2" aria-label="Subtítulos">
        {cues.map((c) => (
          <CueRow key={c.id} cue={c} active={time >= c.start && time < c.end} onSeek={() => transport.seek(c.start)} session={session} />
        ))}
      </ul>
      <div className="grid grid-cols-2 gap-2">
        <Button variant="outline" onClick={() => session.edit((p) => addCue(p, transport.time()), { kind: 'none' })}>
          <Plus /> Añadir
        </Button>
        <Button variant="outline" onClick={() => void saveSrt()}>
          <Download /> Guardar SRT
        </Button>
      </div>
      <Button variant="ghost" className="w-full text-muted-foreground" disabled={busy} onClick={() => void generate()}>
        {busy ? <Loader2 className="animate-spin" /> : null} Volver a crearlos desde la voz
      </Button>
      <Button variant="ghost" className="w-full text-muted-foreground" onClick={() => session.edit((p) => setSubtitles(p, (s) => ({ ...s, cues: [] })), { kind: 'none' })}>
        Quitar todos los subtítulos
      </Button>
    </div>
  );
}

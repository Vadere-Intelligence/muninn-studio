import { Copy, Loader2, Music2 } from 'lucide-react';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { toast } from 'sonner';
import { CommitSlider, Field, percent, secs } from '@/components/audio/shared';
import { EqEditor } from '@/components/audio/EqEditor';
import { Button } from '@/components/ui/button';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { creditLines, DUCK_LEVELS, duckLevel, setDucking, setTrack, trackOf, updateSong, type DuckLevel } from '@/lib/audio';
import { songTitle } from '@/lib/format';
import { errorMessage, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';

function Row({ title, hint, checked, onChange }: { title: string; hint?: string; checked: boolean; onChange: (v: boolean) => void }): React.JSX.Element {
  return (
    <label className="flex items-center justify-between gap-4">
      <span>
        <span className="block text-sm font-medium">{title}</span>
        {hint ? <span className="block text-xs text-muted-foreground">{hint}</span> : null}
      </span>
      <Switch checked={checked} onCheckedChange={onChange} aria-label={title} />
    </label>
  );
}

function SongTools({ session }: { session: Session }): React.JSX.Element | null {
  const film = session.project.films[0]!;
  const songs = trackOf(film, 'music')?.songs ?? [];
  const [index, setIndex] = useState(0);
  const [full, setFull] = useState<Record<string, number>>({});
  const song = songs[Math.min(index, songs.length - 1)];
  useEffect(() => {
    if (!song || full[song.file]) {
      return;
    }
    let alive = true;
    void rpc<{ duration: number }>('media.waveform', { file: song.file, buckets: 400 })
      .promise.then((w) => alive && setFull((f) => ({ ...f, [song.file]: w.duration })))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [song, full]);
  if (!song) {
    return null;
  }
  const i = songs.indexOf(song);
  const length = full[song.file] ?? (song.in ?? 0) + song.duration;
  const start = song.in ?? 0;
  const edit = (patch: Parameters<typeof updateSong>[2], retime = true): void => session.edit((p) => updateSong(p, i, patch), retime ? { kind: 'update' } : { kind: 'none' });
  const loop = song.loop;
  return (
    <div className="space-y-4">
      {songs.length > 1 ? (
        <select aria-label="Canción" value={i} onChange={(e) => setIndex(Number(e.target.value))} className="h-10 w-full rounded-lg border border-border bg-raised px-3 text-sm">
          {songs.map((s, k) => (
            <option key={`${k}-${s.file}`} value={k}>
              {s.title?.trim() || songTitle(s.file)}
            </option>
          ))}
        </select>
      ) : (
        <p className="flex items-center gap-2 text-sm text-muted-foreground">
          <Music2 className="size-4" /> {song.title?.trim() || songTitle(song.file)}
        </p>
      )}
      <CommitSlider label="Volumen de esta canción" value={song.volume ?? 1} min={0} max={1.5} step={0.05} onCommit={(v) => edit({ volume: v }, false)} format={percent} />
      <div className="grid grid-cols-2 gap-4">
        <CommitSlider label="Entrada" value={song.fadeIn ?? 0} min={0} max={8} step={0.5} onCommit={(v) => edit({ fadeIn: v }, false)} format={secs} />
        <CommitSlider label="Salida" value={song.fadeOut ?? 0} min={0} max={10} step={0.5} onCommit={(v) => edit({ fadeOut: v }, false)} format={secs} />
      </div>
      <CommitSlider
        label="Empieza en el segundo"
        value={start}
        min={0}
        max={Math.max(1, length - 5)}
        step={0.5}
        onCommit={(v) => edit({ in: v, duration: Math.max(1, Math.min(song.duration, length - v)), loop: loop && loop.start < v ? null : loop })}
        format={(v) => `${v.toFixed(1).replace('.', ',')} s`}
      />
      <CommitSlider label="Cuánto suena" value={song.duration} min={5} max={Math.max(6, length - start)} step={0.5} onCommit={(v) => edit({ duration: v })} format={secs} />
      <Row
        title="Repetir un trozo"
        hint="Para alargar una canción sin cortarla: el trozo elegido se repite."
        checked={!!loop}
        onChange={(v) => edit(v ? { loop: { start: Math.round((start + song.duration * 0.25) * 10) / 10, end: Math.round((start + song.duration * 0.75) * 10) / 10 }, duration: Math.round(song.duration * 1.6 * 10) / 10 } : { loop: null })}
      />
      {loop ? (
        <div className="grid grid-cols-2 gap-4">
          <CommitSlider label="Empieza a repetir" value={loop.start} min={start} max={Math.max(start + 1, loop.end - 1)} step={0.1} onCommit={(v) => edit({ loop: { start: v, end: loop.end } })} format={(v) => `${v.toFixed(1).replace('.', ',')} s`} />
          <CommitSlider label="Vuelve atrás en" value={loop.end} min={loop.start + 1} max={Math.max(loop.start + 2, length)} step={0.1} onCommit={(v) => edit({ loop: { start: loop.start, end: v } })} format={(v) => `${v.toFixed(1).replace('.', ',')} s`} />
        </div>
      ) : null}
    </div>
  );
}

export function MixTab({ session }: { session: Session }): React.JSX.Element {
  const film = session.project.films[0]!;
  const ducking = film.ducking ?? {};
  const original = trackOf(film, 'original');
  const credits = creditLines(film);
  const [exporting, setExporting] = useState<string | null>(null);
  const level = duckLevel(film);

  const exportAudio = async (format: 'wav' | 'mp3'): Promise<void> => {
    const target = await window.muninn.pickSavePath(session.project.name || 'sonido', format, 'Guardar el sonido de la película');
    if (!target) {
      return;
    }
    setExporting(format);
    try {
      await rpc('audio.export', { project: session.project, out: target, format, loudness: 'file' }).promise;
      toast.success('Sonido guardado', { action: { label: 'Mostrar', onClick: () => window.muninn.showInFolder(target) } });
    } catch (e) {
      toast.error('No se ha podido guardar el sonido', { description: errorMessage(e) });
    } finally {
      setExporting(null);
    }
  };

  return (
    <div className="space-y-7">
      <section className="space-y-3">
        <h3 className="text-sm font-medium">La música baja sola cuando alguien habla</h3>
        <Row title="Bajar la música" checked={ducking.enabled !== false} onChange={(v) => session.edit((p) => setDucking(p, { enabled: v }), { kind: 'none' })} />
        {ducking.enabled !== false ? (
          <>
            <Segmented
              label="Cuánto baja"
              value={level}
              onChange={(v: DuckLevel) => session.edit((p) => setDucking(p, { ratio: DUCK_LEVELS[v].ratio, threshold: DUCK_LEVELS[v].threshold }), { kind: 'none' })}
              options={[
                { value: 'soft', label: 'Poco' },
                { value: 'normal', label: 'Normal' },
                { value: 'strong', label: 'Mucho' },
              ]}
            />
            <div className="space-y-2 pt-1">
              <Row title="Cuando suena mi voz" checked={ducking.voice !== false} onChange={(v) => session.edit((p) => setDucking(p, { voice: v }), { kind: 'none' })} />
              <Row title="Cuando hablan en los vídeos" checked={ducking.original !== false} onChange={(v) => session.edit((p) => setDucking(p, { original: v }), { kind: 'none' })} />
              <Row title="Cuando suena un sonido" checked={!!ducking.effects} onChange={(v) => session.edit((p) => setDucking(p, { effects: v }), { kind: 'none' })} />
            </div>
          </>
        ) : null}
      </section>

      {original ? (
        <section className="space-y-3">
          <h3 className="text-sm font-medium">Sonido de tus vídeos</h3>
          <CommitSlider label="Volumen" value={original.volume} min={0} max={2} step={0.05} onCommit={(v) => session.edit((p) => setTrack(p, 'original', { volume: v }), { kind: 'none' })} format={percent} />
          <Row title="Quitar el ruido de fondo" hint="Viento, motores, zumbidos." checked={!!original.denoise} onChange={(v) => session.edit((p) => setTrack(p, 'original', { denoise: v }), { kind: 'none' })} />
          <Field label="Mejorar las voces">
            <Segmented
              label="Mejorar las voces"
              value={original.enhance ?? 'none'}
              onChange={(v) => session.edit((p) => setTrack(p, 'original', { enhance: v === 'none' ? null : v }), { kind: 'none' })}
              options={[
                { value: 'none', label: 'No' },
                { value: 'voice-clear', label: 'Voz clara' },
                { value: 'warm', label: 'Cálida' },
              ]}
            />
          </Field>
          <Field label="Ecualizador">
            <EqEditor eq={original.eq} onChange={(eq) => session.edit((p) => setTrack(p, 'original', { eq }), { kind: 'none' })} />
          </Field>
        </section>
      ) : null}

      <section className="space-y-3">
        <h3 className="text-sm font-medium">Música</h3>
        <SongTools session={session} />
        {trackOf(film, 'music') ? (
          <Field label="Ecualizador de la música">
            <EqEditor eq={trackOf(film, 'music')?.eq} onChange={(eq) => session.edit((p) => setTrack(p, 'music', { eq }), { kind: 'none' })} />
          </Field>
        ) : null}
      </section>

      <section className="space-y-3">
        <div>
          <h3 className="text-sm font-medium">Guardar solo el sonido</h3>
          <p className="text-xs text-muted-foreground">La misma mezcla de la película, para escucharla aparte.</p>
        </div>
        <div className="grid grid-cols-2 gap-2">
          {(['wav', 'mp3'] as const).map((f) => (
            <Button key={f} variant="outline" disabled={exporting !== null} onClick={() => void exportAudio(f)}>
              {exporting === f ? <Loader2 className="animate-spin" /> : null} {f === 'wav' ? 'WAV (sin pérdida)' : 'MP3'}
            </Button>
          ))}
        </div>
      </section>

      {credits.length > 0 ? (
        <section className="space-y-2">
          <h3 className="text-sm font-medium">Créditos de música y sonidos</h3>
          <ul className="space-y-1.5 rounded-xl bg-raised p-3 text-xs text-muted-foreground">
            {credits.map((c) => (
              <li key={c}>{c}</li>
            ))}
          </ul>
          <Button
            variant="ghost"
            onClick={() => {
              void navigator.clipboard.writeText(credits.join('\n')).then(() => toast('Créditos copiados'));
            }}
          >
            <Copy /> Copiar
          </Button>
        </section>
      ) : null}
    </div>
  );
}

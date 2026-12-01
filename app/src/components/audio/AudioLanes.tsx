import { ChevronDown, Mic, Plus, Volume2, VolumeX } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { TRACK_COLOR } from '@/components/audio/shared';
import { waveform, type Wave } from '@/components/MusicLane';
import { Tip } from '@/components/ui/tooltip';
import { LANE_KINDS, moveClip, setTrack, trackAudible, trackOf, TRACK_LABEL, updateClip } from '@/lib/audio';
import type { Session } from '@/lib/session';
import type { AudioClip, AudioTrackKind, Film } from '@/lib/types';
import { cn } from '@/lib/utils';

export interface VideoSpan {
  id: string;
  start: number;
  end: number;
}

const ROW = 36;

function MiniWave({ clip, width, color }: { clip: AudioClip; width: number; color: string }): React.JSX.Element {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [wave, setWave] = useState<Wave | null>(null);
  useEffect(() => {
    let alive = true;
    void waveform(clip.file)
      .then((w) => alive && setWave(w))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [clip.file]);
  useEffect(() => {
    const c = canvas.current;
    const ctx = c?.getContext('2d');
    if (!c || !ctx || !wave || wave.peaks.length === 0) {
      return;
    }
    const w = (c.width = Math.max(20, Math.round(width * 2)));
    const h = (c.height = 56);
    ctx.clearRect(0, 0, w, h);
    ctx.fillStyle = color;
    ctx.globalAlpha = 0.7;
    const from = Math.floor(((clip.in ?? 0) / wave.duration) * wave.peaks.length);
    const to = Math.max(from + 1, Math.ceil((((clip.in ?? 0) + (clip.duration || wave.duration)) / wave.duration) * wave.peaks.length));
    const bars = Math.floor(w / 3);
    for (let i = 0; i < bars; i++) {
      const idx = Math.min(wave.peaks.length - 1, from + Math.floor((i / bars) * (to - from)));
      const bh = Math.max(2, Math.min(1, wave.peaks[idx] ?? 0) * (h - 6));
      ctx.fillRect(i * 3, (h - bh) / 2, 2, bh);
    }
  }, [wave, clip.in, clip.duration, width, color]);
  return <canvas ref={canvas} className="absolute inset-0 size-full" aria-hidden="true" />;
}

function ClipBlock({ clip, kind, left, width, laneWidth, duration, selected, dimmed, onSelect, session, label }: { clip: AudioClip; kind: AudioTrackKind; left: number; width: number; laneWidth: number; duration: number; selected: boolean; dimmed: boolean; onSelect: () => void; session: Session; label: string }): React.JSX.Element {
  const [dragX, setDragX] = useState<number | null>(null);
  const [gainDraft, setGainDraft] = useState<number | null>(null);
  const color = TRACK_COLOR[kind] ?? 'var(--accent)';
  const gain = gainDraft ?? clip.volume ?? 1;
  const pxPerSecond = laneWidth / Math.max(1, duration);
  const shownLeft = dragX ?? left;

  return (
    <div
      role="button"
      tabIndex={0}
      aria-label={`${label}. Pulsa para editar, arrastra para moverlo.`}
      aria-pressed={selected}
      data-clip={clip.id}
      onKeyDown={(e) => {
        if (e.key === 'Enter' || e.key === ' ') {
          e.preventDefault();
          onSelect();
        } else if (e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
          e.preventDefault();
          session.edit((p) => moveClip(p, clip.id, clip.start + (e.key === 'ArrowRight' ? 0.5 : -0.5), duration), { kind: 'none' });
        }
      }}
      onPointerDown={(e) => {
        if ((e.target as HTMLElement).dataset.handle) {
          return;
        }
        const startX = e.clientX;
        const startLeft = left;
        let moved = false;
        const el = e.currentTarget;
        el.setPointerCapture(e.pointerId);
        const move = (ev: PointerEvent): void => {
          const dx = ev.clientX - startX;
          if (Math.abs(dx) > 4) {
            moved = true;
          }
          if (moved) {
            setDragX(Math.max(0, Math.min(laneWidth - Math.min(width, 12), startLeft + dx)));
          }
        };
        const up = (ev: PointerEvent): void => {
          el.removeEventListener('pointermove', move);
          el.removeEventListener('pointerup', up);
          if (moved) {
            const next = Math.max(0, Math.min(laneWidth, startLeft + (ev.clientX - startX))) / pxPerSecond;
            setDragX(null);
            session.edit((p) => moveClip(p, clip.id, next, duration), { kind: 'none' });
          } else {
            onSelect();
          }
        };
        el.addEventListener('pointermove', move);
        el.addEventListener('pointerup', up);
      }}
      className={cn('absolute inset-y-[3px] min-w-[6px] cursor-grab touch-none overflow-hidden rounded-md border text-left transition-[opacity,box-shadow] active:cursor-grabbing', dimmed && 'opacity-40', selected ? 'border-accent ring-2 ring-accent/60' : 'border-border hover:border-muted-foreground')}
      style={{ left: shownLeft, width: Math.max(6, width), background: `color-mix(in srgb, ${color} 16%, var(--raised))`, zIndex: dragX !== null || selected ? 5 : 1 }}
    >
      <MiniWave clip={clip} width={width} color={color} />
      {(clip.envelope?.length ?? 0) >= 2 ? (
        <svg className="pointer-events-none absolute inset-0 size-full" viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">
          <polyline
            points={[...(clip.envelope ?? [])]
              .sort((a, b) => a.time - b.time)
              .map((p) => `${(p.time / Math.max(0.1, clip.duration)) * 100},${100 - Math.min(1.5, p.gain) * 66}`)
              .join(' ')}
            fill="none"
            stroke="white"
            strokeOpacity={0.9}
            strokeWidth={1.5}
            vectorEffect="non-scaling-stroke"
          />
        </svg>
      ) : null}
      <span className="pointer-events-none absolute inset-x-1.5 top-0.5 truncate text-[10px] leading-3 text-foreground/90">{label}</span>
      {/* Volume handle: drag up or down to change the level of this piece. */}
      <div
        data-handle="gain"
        title={`Volumen ${Math.round(gain * 100)} %`}
        aria-label={`Volumen de ${label}: ${Math.round(gain * 100)} %`}
        role="slider"
        aria-valuemin={0}
        aria-valuemax={200}
        aria-valuenow={Math.round(gain * 100)}
        tabIndex={-1}
        className="absolute left-0 right-0 z-10 h-2 cursor-ns-resize"
        style={{ top: `calc(${(1 - Math.min(2, gain) / 2) * 100}% - 4px)` }}
        onPointerDown={(e) => {
          e.stopPropagation();
          const el = e.currentTarget;
          el.setPointerCapture(e.pointerId);
          const box = el.parentElement!.getBoundingClientRect();
          const read = (ev: PointerEvent): number => Math.round(Math.min(2, Math.max(0, (1 - (ev.clientY - box.top) / box.height) * 2)) * 20) / 20;
          const move = (ev: PointerEvent): void => setGainDraft(read(ev));
          const up = (ev: PointerEvent): void => {
            el.removeEventListener('pointermove', move);
            el.removeEventListener('pointerup', up);
            const v = read(ev);
            setGainDraft(null);
            session.edit((p) => updateClip(p, clip.id, { volume: v }), { kind: 'none' });
          };
          el.addEventListener('pointermove', move);
          el.addEventListener('pointerup', up);
        }}
      >
        <span data-handle="gain" className="pointer-events-auto absolute inset-x-0 top-[3px] h-[2px] bg-foreground/70" />
      </div>
    </div>
  );
}

function TrackLabel({ film, kind, session }: { film: Film; kind: AudioTrackKind; session: Session }): React.JSX.Element {
  const track = trackOf(film, kind);
  const audible = track ? trackAudible(film, track) : true;
  const vol = track?.volume ?? 1;
  const flag = (patch: { muted?: boolean; solo?: boolean }): void => session.edit((p) => setTrack(p, kind, patch), { kind: 'none' });
  return (
    <div className="flex h-[36px] flex-col justify-center gap-0.5" style={{ opacity: audible ? 1 : 0.55 }}>
      <div className="flex items-center gap-1">
        <span className="size-2 shrink-0 rounded-full" style={{ background: TRACK_COLOR[kind] }} />
        <span className="min-w-0 flex-1 truncate text-xs font-medium">{TRACK_LABEL[kind]}</span>
        <Tip label={track?.muted ? 'Quitar el silencio' : 'Silenciar la pista'}>
          <button type="button" aria-pressed={!!track?.muted} aria-label={`Silenciar ${TRACK_LABEL[kind]}`} onClick={() => flag({ muted: !track?.muted })} className={cn('grid size-5 place-items-center rounded text-muted-foreground hover:text-foreground', track?.muted && 'bg-destructive/20 text-destructive')}>
            {track?.muted ? <VolumeX className="size-3" /> : <Volume2 className="size-3" />}
          </button>
        </Tip>
        <Tip label="Oír solo esta pista">
          <button type="button" aria-pressed={!!track?.solo} aria-label={`Solo ${TRACK_LABEL[kind]}`} onClick={() => flag({ solo: !track?.solo })} className={cn('grid size-5 place-items-center rounded text-[10px] font-bold text-muted-foreground hover:text-foreground', track?.solo && 'bg-accent text-accent-foreground')}>
            S
          </button>
        </Tip>
      </div>
      <input
        type="range"
        min={0}
        max={2}
        step={0.05}
        aria-label={`Volumen de la pista ${TRACK_LABEL[kind]}`}
        onPointerUp={(e) => {
          const v = Number((e.target as HTMLInputElement).value);
          session.edit((p) => setTrack(p, kind, { volume: v }), { kind: 'none' });
        }}
        onInput={(e) => {
          (e.target as HTMLInputElement).title = `${Math.round(Number((e.target as HTMLInputElement).value) * 100)} %`;
        }}
        onKeyUp={(e) => {
          const v = Number((e.target as HTMLInputElement).value);
          if (e.key.startsWith('Arrow')) {
            session.edit((p) => setTrack(p, kind, { volume: v }), { kind: 'none' });
          }
        }}
        className="lane-volume h-3 w-full cursor-pointer"
        defaultValue={vol}
        key={`${kind}-${vol}`}
      />
    </div>
  );
}

/** The parallel tracks under the music lane: voice, sounds and the original sound of the videos. Compact by default, expandable. */
export function AudioLanes({
  film,
  duration,
  time,
  session,
  videoSpans,
  selectedClip,
  onSelectClip,
  onAdd,
}: {
  film: Film;
  duration: number;
  time: number;
  session: Session;
  videoSpans: VideoSpan[];
  selectedClip: string | null;
  onSelectClip: (id: string) => void;
  onAdd: (kind: 'voice' | 'effects') => void;
}): React.JSX.Element {
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(600);
  useEffect(() => {
    const el = box.current;
    if (!el) {
      return;
    }
    const ro = new ResizeObserver(() => setWidth(Math.max(100, el.clientWidth)));
    ro.observe(el);
    setWidth(Math.max(100, el.clientWidth));
    return () => ro.disconnect();
  }, [open]);

  const clipsOf = (kind: AudioTrackKind): AudioClip[] => trackOf(film, kind)?.clips ?? [];
  const total = clipsOf('voice').length + clipsOf('effects').length;
  const px = (t: number): number => (t / Math.max(1, duration)) * width;
  const kinds = LANE_KINDS.filter((k) => k !== 'original' || trackOf(film, 'original') || videoSpans.length > 0);
  const hasVoice = clipsOf('voice').length > 0;

  return (
    <>
      <div className="flex h-8 items-center">
        <button type="button" onClick={() => setOpen((o) => !o)} aria-expanded={open} aria-controls="audio-lanes" className="group flex h-8 items-center gap-1.5 rounded-lg pr-2 text-sm text-muted-foreground transition-colors hover:text-foreground">
          <ChevronDown className={cn('size-4 transition-transform', !open && '-rotate-90')} />
          Voz y sonidos
          {total > 0 ? <span className="rounded-full bg-raised px-1.5 text-xs tabular text-foreground">{total}</span> : null}
        </button>
      </div>
      <div className="flex h-8 items-center gap-1.5" ref={open ? undefined : box}>
        {open ? (
          <span className="flex-1 text-xs text-muted-foreground">{total === 0 ? 'Aquí van tu voz y los sonidos. Pulsa + para empezar.' : ''}</span>
        ) : (
          <div className="relative h-5 flex-1 overflow-hidden rounded-md bg-raised/60" aria-label="Resumen de la voz y los sonidos">
            {(['voice', 'effects'] as const).flatMap((k) => clipsOf(k).map((c) => <span key={c.id} className="absolute inset-y-0.5 rounded-sm" style={{ left: `${(c.start / Math.max(1, duration)) * 100}%`, width: `max(4px, ${(c.duration / Math.max(1, duration)) * 100}%)`, background: TRACK_COLOR[k], opacity: 0.75 }} />))}
            <span aria-hidden="true" className="pointer-events-none absolute inset-y-0 w-px bg-accent" style={{ left: `${Math.min(1, time / Math.max(1, duration)) * 100}%` }} />
          </div>
        )}
        {open ? null : (
          <Tip label="Grabar o añadir una voz">
            <button type="button" onClick={() => onAdd('voice')} aria-label="Grabar o añadir una voz" className="grid h-7 w-9 shrink-0 place-items-center rounded-md border border-dashed border-border text-muted-foreground transition-colors hover:border-accent hover:text-accent-text">
              {hasVoice ? <Plus className="size-4" /> : <Mic className="size-4" />}
            </button>
          </Tip>
        )}
      </div>

      {open
        ? kinds.map((kind, idx) => {
            const clips = clipsOf(kind);
            const track = trackOf(film, kind);
            const audible = track ? trackAudible(film, track) : true;
            return (
              <React.Fragment key={kind}>
                <TrackLabel film={film} kind={kind} session={session} />
                <div className="flex items-stretch gap-1.5" style={{ height: ROW }}>
                  <div ref={idx === 0 ? box : undefined} id={idx === 0 ? 'audio-lanes' : undefined} className="relative min-w-0 flex-1 overflow-hidden rounded-md bg-raised/50" data-lane={kind}>
                    {kind === 'original'
                      ? videoSpans.map((v) => <span key={v.id} className="absolute inset-y-[6px] rounded-sm" style={{ left: px(v.start), width: Math.max(3, px(v.end - v.start)), background: TRACK_COLOR.original, opacity: audible ? 0.45 : 0.15 }} />)
                      : clips.map((c) => (
                          <ClipBlock
                            key={c.id}
                            clip={c}
                            kind={kind}
                            left={px(c.start)}
                            width={Math.max(8, px(c.duration || 1))}
                            laneWidth={width}
                            duration={duration}
                            selected={selectedClip === c.id}
                            dimmed={!audible}
                            onSelect={() => onSelectClip(c.id)}
                            session={session}
                            label={c.label?.trim() || (c.origin === 'speech' ? 'Voz en off' : kind === 'voice' ? 'Mi voz' : 'Sonido')}
                          />
                        ))}
                    <span aria-hidden="true" className="pointer-events-none absolute inset-y-0 z-10 w-px bg-accent" style={{ left: `${Math.min(1, time / Math.max(1, duration)) * 100}%` }} />
                  </div>
                  {kind === 'original' ? (
                    <span className="w-9 shrink-0" />
                  ) : (
                    <Tip label={kind === 'voice' ? 'Grabar o añadir una voz' : 'Buscar un sonido'}>
                      <button type="button" onClick={() => onAdd(kind === 'voice' ? 'voice' : 'effects')} aria-label={kind === 'voice' ? 'Añadir a la pista de voz' : 'Añadir a la pista de sonidos'} className="grid w-9 shrink-0 place-items-center rounded-md border border-dashed border-border text-muted-foreground transition-colors hover:border-accent hover:text-accent-text">
                        <Plus className="size-4" />
                      </button>
                    </Tip>
                  )}
                </div>
              </React.Fragment>
            );
          })
        : null}
    </>
  );
}

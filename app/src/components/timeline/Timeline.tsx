import { PARTICLE_STYLES } from 'muninn-renderer';
import { speedOf } from '@/lib/clipSpeed';
import { Aperture, Copy, Film as FilmIcon, Layers, Lock, Magnet, Maximize2, Mic, Music2, Scissors, Type, Volume2, VolumeX, ZoomIn, ZoomOut, Blend, AudioLines, Plus, ChevronsRight, Check } from 'lucide-react';
import type { PlanOverlay, PlanText, RenderPlan } from 'muninn-renderer';
import * as React from 'react';
import { forwardRef, memo, useCallback, useEffect, useImperativeHandle, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { LABEL, RulerCanvas, WaveCanvas, type WaveItem } from '@/components/timeline/canvases';
import type { Selection } from '@/components/Storyboard';
import { Tip } from '@/components/ui/tooltip';
import { TRACK_COLOR } from '@/components/audio/shared';
import { motionModeOf } from '@/lib/motion';
import { mapClip, orderClips, seconds1, visibleSeconds } from '@/lib/edit';
import { baseName } from '@/lib/format';
import { mediaInfo } from '@/lib/hooks';
import { dataLabel } from '@/lib/dataLabels';
import { t, useT } from '@/lib/i18n';
import { shownTitle, useOriginalTitles } from '@/lib/libraryTitles';
import { fileName, overlayLabel, patchOverlay, startAt, type OverlayItem } from '@/lib/overlay';
import { companionId } from '@/lib/pair';
import { useClock, type ClockStore } from '@/lib/playhead';
import { fileUrl } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import { moveClip, setTrack, trackOf } from '@/lib/audio';
import { patchText, textItems } from '@/lib/text';
import {
  beatTimes,
  clampPhotoLength,
  clampPps,
  clampVideoTrim,
  fitPps,
  followScroll,
  insertionBefore,
  itemKey,
  moveBlock,
  moveSong,
  packRows,
  parseKey,
  ripple,
  sceneWindow,
  snap,
  snapBlock,
  songLayout,
  zoomAround,
  type Guide,
  type ItemKind,
} from '@/lib/timeline';
import { useStable } from '@/lib/stable';
import type { AudioClip, AudioTrackKind, Clip, Film, Song } from '@/lib/types';
import { ContextMenu as C } from 'radix-ui';
import { cn } from '@/lib/utils';
import { useWorkingKind } from '@/lib/working';

export interface TimelineHandle {
  zoom: (factor: number) => void;
  fit: () => void;
}

export interface TimelineProps {
  session: Session;
  film: Film;
  plan: RenderPlan;
  thumbnails: Record<string, string>;
  fps: number;
  duration: number;
  /** The playhead, outside React state: only the line that marks it listens, the blocks never draw again for it. */
  clock: ClockStore;
  playing: boolean;
  selection: Selection;
  clipStarts: Map<string, number>;
  ripple: boolean;
  onRipple: (on: boolean) => void;
  select: (sel: Selection, seek: { clipId: string } | null) => void;
  onSeek: (t: number) => void;
  onReveal: (kind: 'text' | 'overlay', id: string) => void;
  onAudio: (tab: 'voice' | 'sounds' | 'mix', clipId: string | null) => void;
  /** Selects the song at this place of the music track (and shows its mix). */
  onSong: (index: number) => void;
  /** Changes the songs of the film, which is put together again on the new list. */
  onSongs: (change: (songs: Song[]) => Song[]) => void;
  /** Takes the song at this place out of the music track (with an undo). */
  onRemoveSong: (index: number) => void;
  onSplit: () => void;
  onDuplicate: () => void;
  canSplit: boolean;
  canDuplicate: boolean;
  /** Opens the new text panel (the empty text lane offers it). */
  onAddText?: () => void;
}

type BodyProps = Omit<TimelineProps, 'session'> & { edit: Session['edit'] };

const RULER = 26;
const SCENES = 58;
const ROW = 20;
const GAP = 3;
const SNAP_PX = 8;
const HINT_KEY = 'muninn.timeline.hint';

// ---- a tiny pointer-drag helper: window listeners, so the block can re-render freely while it is dragged ----

/** `onCancel` runs instead of `onEnd` when the gesture is taken away (pointercancel) or the user presses Escape: nothing is applied. */
function drag(e: React.PointerEvent, onMove: (dx: number, ev: PointerEvent) => void, onEnd: (moved: boolean, dx: number, ev: PointerEvent) => void, onCancel: () => void): void {
  if (e.button !== 0) {
    return;
  }
  e.stopPropagation();
  const startX = e.clientX;
  let moved = false;
  const move = (ev: PointerEvent): void => {
    const dx = ev.clientX - startX;
    if (!moved && Math.abs(dx) < 4) {
      return;
    }
    moved = true;
    onMove(dx, ev);
  };
  const stop = (): void => {
    window.removeEventListener('pointermove', move);
    window.removeEventListener('pointerup', up);
    window.removeEventListener('pointercancel', cancel);
    window.removeEventListener('keydown', key, true);
  };
  const up = (ev: PointerEvent): void => {
    stop();
    onEnd(moved, ev.clientX - startX, ev);
  };
  const cancel = (): void => {
    stop();
    onCancel();
  };
  const key = (ev: KeyboardEvent): void => {
    if (ev.key === 'Escape') {
      ev.preventDefault();
      ev.stopPropagation();
      cancel();
    }
  };
  window.addEventListener('pointermove', move);
  window.addEventListener('pointerup', up);
  window.addEventListener('pointercancel', cancel);
  window.addEventListener('keydown', key, true);
}

function readHint(): boolean {
  try {
    return window.localStorage.getItem(HINT_KEY) !== 'seen';
  } catch {
    return true;
  }
}

function markHint(): void {
  try {
    window.localStorage.setItem(HINT_KEY, 'seen');
  } catch {
    // Private mode or blocked storage: the hint just comes back next time.
  }
}

// ---- derived rows ----

interface SceneSpan {
  id: string;
  start: number;
  end: number;
  clip: Clip | null;
  index: number;
  visible: number;
  thumb: string | null;
  /** The right photo of a diptych scene (the bar shows both side by side). */
  thumb2: string | null;
  /** Seconds this scene overlaps the next one (the transition). */
  overlap: number;
  /** Seconds it overlaps the previous one. */
  before: number;
  transition: string | null;
  /** Plays the clip of a motion photo. */
  motion: boolean;
}

interface Bar {
  id: string;
  start: number;
  end: number;
  label: string;
  kind: ItemKind;
  auto: boolean;
  sound: boolean;
}

function nameOfOverlay(o: PlanOverlay): string {
  if (o.item.kind === 'particles') {
    const style = PARTICLE_STYLES.find((s) => `particles:${s.id}` === o.item.source);
    return style ? dataLabel('particle', style.id, style.label) : t('timeline.particles');
  }
  if (o.item.kind === 'blur') {
    return overlayLabel(o.item);
  }
  if (o.item.kind === 'sticker') {
    return o.item.source.replace('sticker:', '').replace(/-/g, ' ');
  }
  return fileName(o.item.source).replace(/\.[^.]+$/, '') || overlayLabel(o.item);
}

const SceneBlock = memo(function SceneBlock({
  span,
  pps,
  selected,
  dragging,
  onDown,
  onEdge,
  onTransition,
  transitionSelected,
}: {
  span: SceneSpan;
  pps: number;
  selected: boolean;
  dragging: boolean;
  onDown: (e: React.PointerEvent, span: SceneSpan) => void;
  onEdge: (e: React.PointerEvent, span: SceneSpan, edge: 'start' | 'end') => void;
  onTransition: (span: SceneSpan) => void;
  transitionSelected: boolean;
}): React.JSX.Element {
  const { t } = useT();
  const width = Math.max(6, (span.end - span.start) * pps);
  const clip = span.clip;
  const wide = width > 34;
  const full = width > 92;
  return (
    <>
      <div
        role="button"
        tabIndex={0}
        aria-pressed={selected}
        aria-label={clip ? t(clip.kind === 'video' ? 'timeline.sceneVideo' : 'timeline.scene', { n: span.index + 1, seconds: seconds1(span.visible) }) : t('timeline.cover')}
        data-scene={span.id}
        onPointerDown={(e) => onDown(e, span)}
        className={cn(
          'group absolute inset-y-0 touch-none select-none overflow-hidden rounded-lg bg-raised outline-offset-2 transition-[box-shadow,opacity] duration-150',
          selected ? 'z-[3] shadow-[0_0_0_3px_var(--accent),0_0_0_5px_color-mix(in_srgb,var(--accent)_35%,transparent),0_8px_18px_-6px_var(--accent)]' : 'z-[1] shadow-[0_0_0_1px_var(--border)] hover:shadow-[0_0_0_1px_var(--muted-foreground)]',
          dragging && 'opacity-45',
          !span.clip && 'cursor-default',
        )}
        style={{ left: span.start * pps, width, backgroundImage: span.thumb && !span.thumb2 ? `url("${fileUrl(span.thumb)}")` : undefined, backgroundSize: 'auto 100%', backgroundRepeat: 'repeat-x', cursor: clip ? 'grab' : 'pointer' }}
      >
        {span.thumb && span.thumb2 ? (
          <span className="pointer-events-none absolute inset-0 flex gap-px bg-black" data-pair-thumbs="">
            <img src={fileUrl(span.thumb)} alt="" className="h-full min-w-0 flex-1 object-cover" draggable={false} />
            <img src={fileUrl(span.thumb2)} alt="" className="h-full min-w-0 flex-1 object-cover" draggable={false} />
          </span>
        ) : null}
        <span className="pointer-events-none absolute inset-0 bg-gradient-to-t from-black/55 via-transparent to-black/10" />
        {selected ? <SelectedMark rounded="rounded-lg" check={width > 26} /> : null}
        {wide ? (
          <span className={cn('pointer-events-none absolute bottom-1 flex ', span.index > 0 || !clip ? 'left-4' : 'left-1.5')} data-label="scene"><span className="flex items-center gap-1 rounded bg-black/60 px-1.5 text-[10.5px] leading-[18px] tabular text-white">
            {clip?.kind === 'video' ? <FilmIcon className="size-3" /> : null}
            {span.motion ? <Aperture className="size-3" role="img" aria-label={t('timeline.motionBadge')} /> : null}
            {clip ? span.index + 1 : full ? t('timeline.cover') : ''}
            {full ? <span className="text-white/70">{t('common.seconds_short', { value: seconds1(span.visible) })}</span> : null}
            {full && clip?.durationLocked ? <Lock className="size-2.5 text-white/70" /> : null}
          </span></span>
        ) : null}
      </div>
      {clip ? (
        <>
          <span
            data-edge="end"
            data-scene-edge={span.id}
            role="slider"
            aria-label={t('timeline.trimEnd')}
            aria-valuenow={Math.round(span.visible)}
            tabIndex={-1}
            onPointerDown={(e) => onEdge(e, span, 'end')}
            className="absolute inset-y-0 z-[5] w-[7px] cursor-ew-resize rounded-l bg-accent/0 transition-colors hover:bg-accent/85"
            style={{ left: (span.end - span.overlap / 2) * pps - 7 }}
          />
          <span
            data-edge="start"
            data-scene-edge={span.id}
            role="slider"
            aria-label={t('timeline.trimStart')}
            aria-valuenow={Math.round(span.visible)}
            tabIndex={-1}
            onPointerDown={(e) => onEdge(e, span, 'start')}
            className="absolute inset-y-0 z-[5] w-[7px] cursor-ew-resize rounded-r bg-accent/0 transition-colors hover:bg-accent/85"
            style={{ left: (span.start + span.before / 2) * pps }}
          />
        </>
      ) : null}
      {span.transition !== null && span.overlap > 0.05 ? (
        <button
          type="button"
          data-transition={span.id}
          aria-label={t('timeline.changeTransition')}
          aria-pressed={transitionSelected}
          onPointerDown={(e) => e.stopPropagation()}
          onClick={() => onTransition(span)}
          className={cn(
            'absolute bottom-0 z-[6] grid size-4 -translate-x-1/2 translate-y-1/3 rotate-45 place-items-center rounded-[4px] border transition-[transform,background] duration-150 hover:scale-110',
            transitionSelected ? 'border-accent bg-accent text-accent-foreground' : 'border-white/70 bg-black/70 text-white hover:bg-accent hover:text-accent-foreground',
          )}
          style={{ left: (span.end - span.overlap / 2) * pps }}
        >
          <Blend className="size-2.5 -rotate-45" />
        </button>
      ) : null}
    </>
  );
});

/**
 * What marks a selected block on the timeline, so it shows over any thumbnail in light and dark (Pedro, 2026-12-14: «tienen muy poco resalte»):
 * a white line just inside the accent ring, an accent veil over the picture and a ✓ in the top corner.
 */
function SelectedMark({ rounded, check }: { rounded: string; check: boolean }): React.JSX.Element {
  return (
    <>
      <span className={cn('pointer-events-none absolute inset-0 bg-accent/30 shadow-[inset_0_0_0_2px_#fff]', rounded)} data-selected-mark="" />
      {check ? (
        <span className="pointer-events-none absolute right-2 top-1 grid size-4 place-items-center rounded-full bg-accent text-accent-foreground shadow-[0_0_0_1.5px_#fff,0_1px_3px_rgba(0,0,0,0.5)]" aria-hidden="true">
          <Check className="size-3" strokeWidth={3.5} />
        </span>
      ) : null}
    </>
  );
}

function BarBlock({ bar, pps, row, selected, multi, color, onDown, onResize, ghost }: { bar: Bar; pps: number; row: number; selected: boolean; multi: boolean; color: string; onDown: (e: React.PointerEvent, bar: Bar) => void; onResize: (e: React.PointerEvent, bar: Bar) => void; ghost: { start: number; end: number } | null }): React.JSX.Element {
  const start = ghost?.start ?? bar.start;
  const end = ghost?.end ?? bar.end;
  const width = Math.max(6, (end - start) * pps);
  const picked = selected || multi;
  return (
    <div
      role="button"
      tabIndex={0}
      aria-pressed={picked}
      aria-label={bar.label}
      data-bar={bar.id}
      onPointerDown={(e) => onDown(e, bar)}
      className={cn('absolute cursor-grab touch-none overflow-hidden rounded-md border px-1.5 text-left text-[10.5px] leading-[16px] text-foreground transition-[box-shadow,filter] active:cursor-grabbing', picked ? 'z-[3] border-white shadow-[0_0_0_2px_var(--accent),0_0_0_4px_color-mix(in_srgb,var(--accent)_35%,transparent)]' : 'z-[1] border-transparent hover:brightness-125', ghost && 'opacity-80')}
      style={{ left: start * pps, width, top: row * ROW + 2, height: ROW - 3, background: picked ? `color-mix(in srgb, var(--accent) 45%, color-mix(in srgb, ${color} 70%, var(--raised)))` : `color-mix(in srgb, ${color} 42%, var(--raised))` }}
    >
      <span className="pointer-events-none flex items-center gap-1 truncate">
        {picked && width > 22 ? <Check className="size-2.5 shrink-0" strokeWidth={3.5} aria-hidden="true" data-selected-mark="" /> : null}
        {bar.sound ? <Volume2 className="size-2.5 shrink-0" /> : null}
        <span className="truncate">{width > 34 ? bar.label : ''}</span>
      </span>
      <span data-edge="end" onPointerDown={(e) => onResize(e, bar)} aria-hidden="true" className="absolute inset-y-0 right-0 w-1.5 cursor-ew-resize bg-foreground/0 hover:bg-foreground/40" />
    </div>
  );
}

function Label({ icon, children, height, muted, onMute, color }: { icon: React.ReactNode; children: React.ReactNode; height: number; muted?: boolean; onMute?: () => void; color?: string }): React.JSX.Element {
  const { t } = useT();
  return (
    <div className="sticky left-0 z-[20] flex shrink-0 items-center gap-1.5 bg-surface pl-1 pr-1.5 text-xs text-muted-foreground" style={{ width: LABEL, height }}>
      <span className="grid size-5 shrink-0 place-items-center" style={color ? { color } : undefined}>
        {icon}
      </span>
      <span className="min-w-0 flex-1 truncate">{children}</span>
      {onMute ? (
        <Tip label={muted ? t('timeline.unmuteTrack') : t('timeline.muteTrack')}>
          <button type="button" onClick={onMute} aria-pressed={!!muted} aria-label={t('timeline.muteTrack')} className={cn('grid size-5 shrink-0 place-items-center rounded transition-colors hover:text-foreground', muted && 'bg-destructive/20 text-destructive')}>
            {muted ? <VolumeX className="size-3" /> : <Volume2 className="size-3" />}
          </button>
        </Tip>
      ) : null}
    </div>
  );
}

const MENU_ITEM = 'flex cursor-default select-none items-center rounded-lg px-3 py-2 text-sm outline-none data-[highlighted]:bg-raised data-[disabled]:opacity-40';

const songLabel = (s: Song): string => (s.title && s.title.trim() ? s.title : baseName(s.file).replace(/\.[^.]+$/, ''));

const Body = memo(forwardRef<TimelineHandle, BodyProps>(function Body(props, ref) {
  const { t } = useT();
  const titles = useOriginalTitles();
  const { edit, clock: clockStore, film, plan, thumbnails, fps, duration, playing, selection, clipStarts } = props;
  const scroller = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(900);
  const [pps, setPps] = useState(20);
  const [scroll, setScroll] = useState(0);
  const userZoomed = useRef(false);
  const pendingScroll = useRef<number | null>(null);
  const [snapOn, setSnapOn] = useState(true);
  const [hint, setHint] = useState(readHint);
  const [multi, setMulti] = useState<Set<string>>(new Set());
  const [drop, setDrop] = useState<{ before: string | null; t: number; moving: string[] } | null>(null);
  const [guide, setGuide] = useState<number | null>(null);
  const [trim, setTrim] = useState<{ id: string; edge: 'start' | 'end'; delta: number } | null>(null);
  const [ghosts, setGhosts] = useState<Record<string, { start: number; end: number }>>({});
  // Let go of, a block stays where it was left (and a trimmed edge where it was put) until the film has the change: it went back to its old place
  // for the moment the server takes, and then jumped again.
  const [sent, setSent] = useState(false);
  const applying = useWorkingKind('edit');
  const clearGesture = useCallback(() => {
    setSent(false);
    setDrop(null);
    setTrim(null);
    setGhosts({});
  }, []);
  useEffect(() => {
    if (sent && !applying) {
      clearGesture();
    }
  }, [sent, applying, clearGesture]);
  const timeRef = { current: 0 };
  Object.defineProperty(timeRef, 'current', { get: () => clockStore.get() });

  // ---- size and zoom ----
  useLayoutEffect(() => {
    const el = scroller.current;
    if (!el) {
      return;
    }
    const ro = new ResizeObserver(() => setWidth(el.clientWidth));
    ro.observe(el);
    setWidth(el.clientWidth);
    return () => ro.disconnect();
  }, []);

  // before the first paint, so the film is not drawn at one zoom and at once at another
  useLayoutEffect(() => {
    if (!userZoomed.current && width > LABEL + 40) {
      setPps(fitPps(duration, width - LABEL - 24));
    }
  }, [duration, width]);

  useLayoutEffect(() => {
    if (pendingScroll.current !== null && scroller.current) {
      scroller.current.scrollLeft = pendingScroll.current;
      pendingScroll.current = null;
    }
  }, [pps]);

  useEffect(() => {
    const el = scroller.current;
    if (!el) {
      return;
    }
    let frame = 0;
    const onScroll = (): void => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => setScroll(Math.floor(el.scrollLeft / 160) * 160));
    };
    el.addEventListener('scroll', onScroll, { passive: true });
    return () => {
      el.removeEventListener('scroll', onScroll);
      cancelAnimationFrame(frame);
    };
  }, []);

  const zoomTo = useCallback(
    (factor: number, anchorX?: number) => {
      const el = scroller.current;
      if (!el) {
        return;
      }
      userZoomed.current = true;
      if (hint) {
        setHint(false);
        markHint();
      }
      const anchor = anchorX ?? Math.min(Math.max(0, timeRef.current * pps - el.scrollLeft), el.clientWidth - LABEL) ;
      const next = zoomAround({ pps, scroll: el.scrollLeft }, factor, anchor);
      pendingScroll.current = next.scroll;
      setPps(next.pps);
    },
    [pps, hint],
  );
  const fit = useCallback(() => {
    userZoomed.current = false;
    pendingScroll.current = 0;
    setPps(fitPps(duration, (scroller.current?.clientWidth ?? 900) - LABEL - 24));
  }, [duration]);
  useImperativeHandle(ref, () => ({ zoom: (f) => zoomTo(f), fit }), [zoomTo, fit]);

  // ctrl + wheel (and the trackpad pinch, which arrives the same way) zooms around the pointer; plain wheel scrolls sideways.
  useEffect(() => {
    const el = scroller.current;
    if (!el) {
      return;
    }
    const onWheel = (e: WheelEvent): void => {
      if (e.ctrlKey || e.metaKey) {
        e.preventDefault();
        const rect = el.getBoundingClientRect();
        zoomTo(Math.exp(-e.deltaY * 0.0022), e.clientX - rect.left - LABEL);
      } else if (!e.shiftKey && Math.abs(e.deltaX) < Math.abs(e.deltaY) && el.scrollWidth > el.clientWidth && !e.altKey) {
        // Vertical wheel pans the film sideways, but lets the page scroll when the tracks themselves need it.
        if (el.scrollHeight <= el.clientHeight + 1) {
          e.preventDefault();
          el.scrollLeft += e.deltaY;
        }
      }
    };
    el.addEventListener('wheel', onWheel, { passive: false });
    return () => el.removeEventListener('wheel', onWheel);
  }, [zoomTo]);

  // While playing, the view follows the playhead.
  useEffect(() => {
    const el = scroller.current;
    if (!playing || !el) {
      return;
    }
    return clockStore.subscribe(() => {
      const next = followScroll(el.scrollLeft, el.clientWidth - LABEL, clockStore.get() * pps);
      if (next !== el.scrollLeft) {
        el.scrollLeft = next;
      }
    });
  }, [clockStore, playing, pps]);

  // ---- derived tracks ----
  const spans = useMemo<SceneSpan[]>(() => {
    const index = new Map(film.tracks.visual.map((c, i) => [c.id, i]));
    return plan.clips.map((p, k) => {
      const i = index.get(p.id);
      const clip = i === undefined ? null : film.tracks.visual[i]!;
      const next = plan.clips[k + 1];
      const start = p.startFrame / fps;
      const end = (p.startFrame + p.frames) / fps;
      return {
        id: p.id,
        start,
        end,
        clip,
        index: i ?? -1,
        visible: clip && i !== undefined ? visibleSeconds(film, i) : (end - start),
        thumb: thumbnails[p.id] ?? null,
        thumb2: clip?.pair ? (thumbnails[companionId(clip.id)] ?? null) : null,
        overlap: next ? Math.max(0, end - next.startFrame / fps) : 0,
        before: k > 0 ? Math.max(0, plan.clips[k - 1]!.startFrame / fps + plan.clips[k - 1]!.frames / fps - start) : 0,
        transition: clip?.transition?.name ?? (p.id === 'intro' ? 'intro' : null),
        motion: !!clip && motionModeOf(film, clip) !== 'still',
      };
    });
  }, [film, plan.clips, fps, thumbnails]);

  const cuts = useMemo(() => spans.slice(1).map((s, i) => s.start + Math.max(0, spans[i]!.end - s.start) / 2), [spans]);

  const overlayBars = useMemo<Bar[]>(
    () => (plan.overlays ?? []).map((o) => ({ id: o.id, start: o.startFrame / fps, end: (o.startFrame + o.frames) / fps, label: `${overlayLabel(o.item)}: ${nameOfOverlay(o)}`, kind: 'overlay' as const, auto: false, sound: !!o.item.hasAudio && (o.item.volume ?? 1) > 0 })),
    [plan.overlays, fps],
  );
  const textBars = useMemo<Bar[]>(
    () => (plan.texts ?? []).map((t: PlanText) => ({ id: t.id, start: t.startFrame / fps, end: (t.startFrame + t.frames) / fps, label: t.item.text.replace(/^# /, '').split('\n')[0] ?? '', kind: 'text' as const, auto: !!t.item.auto, sound: false })),
    [plan.texts, fps],
  );
  const overlayRows = useMemo(() => packRows(overlayBars, 2), [overlayBars]);
  const textRows = useMemo(() => packRows(textBars, 2), [textBars]);
  const overlayRowCount = Math.max(1, ...overlayRows.map((r) => r.row + 1));
  const textRowCount = Math.max(1, ...textRows.map((r) => r.row + 1));

  const music = trackOf(film, 'music');
  const songs = music?.songs ?? [];
  const crossfade = music?.crossfade ?? 0;
  // Each song is drawn up to the middle of its crossfade (as scenes are with their transition), with the fade marked on the seam.
  const songSpans = useMemo(() => songLayout(songs, crossfade).map((l) => ({ ...l, s: songs[l.index]!, i: l.index })), [songs, crossfade]);
  /** The person's songs: the repeats that fill a fixed photo time come after them and are only shown. */
  const ownSpans = useMemo(() => songSpans.filter((s) => !s.s.repeat), [songSpans]);
  const selectedSong = selection?.type === 'song' ? selection.index : null;
  const [songDrag, setSongDrag] = useState<{ index: number; dx: number } | null>(null);
  const [songDrop, setSongDrop] = useState<{ before: string | null; t: number } | null>(null);

  const originalSpans = useMemo(
    () =>
      film.tracks.visual
        .map((c) => ({ c, p: plan.clips.find((x) => x.id === c.id) }))
        .filter((x) => x.c.kind === 'video' && x.c.hasAudio && x.p)
        .map((x) => ({ clip: x.c, start: x.p!.startFrame / fps, end: (x.p!.startFrame + x.p!.frames) / fps })),
    [film.tracks.visual, plan.clips, fps],
  );
  const originalTrack = trackOf(film, 'original');
  const voiceClips = trackOf(film, 'voice')?.clips ?? [];
  const effectClips = trackOf(film, 'effects')?.clips ?? [];

  const selectedScene = useMemo(() => new Set(selection?.type === 'clips' ? selection.ids : []), [selection]);
  const selectedText = selection?.type === 'text' ? selection.id : null;
  const selectedOverlay = selection?.type === 'overlay' ? selection.id : null;

  // Visible window (with a margin), in seconds: only what is in it becomes DOM.
  const t0 = Math.max(0, scroll / pps - 300 / pps);
  const t1 = (scroll + width + 600) / pps;
  const visibleScenes = useMemo(() => sceneWindow(spans, t0, t1), [spans, t0, t1]);
  const total = Math.max(duration, 1);
  const contentWidth = Math.ceil(total * pps) + 80;

  // ---- helpers for gestures ----
  const timeAtEvent = useCallback(
    (clientX: number): number => {
      const el = scroller.current!;
      return (clientX - el.getBoundingClientRect().left - LABEL + el.scrollLeft) / pps;
    },
    [pps],
  );

  const guidesFor = useCallback(
    (skip: Set<string>): Guide[] => {
      const g: Guide[] = [{ t: timeRef.current, kind: 'playhead' }, { t: 0, kind: 'cut' }, { t: duration, kind: 'cut' }];
      for (const c of cuts) {
        g.push({ t: c, kind: 'cut' });
      }
      for (const b of [...overlayBars, ...textBars]) {
        if (!skip.has(itemKey(b.kind, b.id))) {
          g.push({ t: b.start, kind: 'edge' }, { t: b.end, kind: 'edge' });
        }
      }
      for (const c of [...voiceClips, ...effectClips]) {
        if (!skip.has(itemKey('audio', c.id))) {
          g.push({ t: c.start, kind: 'edge' }, { t: c.start + (c.duration || 0), kind: 'edge' });
        }
      }
      for (const b of beatTimes(songs, crossfade, 0, duration)) {
        g.push({ t: b, kind: 'beat' });
      }
      return g;
    },
    [cuts, overlayBars, textBars, voiceClips, effectClips, songs, crossfade, duration],
  );

  const scrub = useCallback(
    (e: React.PointerEvent) => {
      if (e.button !== 0) {
        return;
      }
      const to = (ev: { clientX: number }): void => props.onSeek(Math.min(duration, Math.max(0, timeAtEvent(ev.clientX))));
      to(e);
      const move = (ev: PointerEvent): void => to(ev);
      const up = (): void => {
        window.removeEventListener('pointermove', move);
        window.removeEventListener('pointerup', up);
        window.removeEventListener('pointercancel', up);
      };
      window.addEventListener('pointermove', move);
      window.addEventListener('pointerup', up);
      window.addEventListener('pointercancel', up);
    },
    [props, duration, timeAtEvent],
  );

  // ---- scenes: select, reorder, trim ----
  const sceneOrder = useMemo(() => film.tracks.visual.map((c) => c.id), [film.tracks.visual]);
  const anchorScene = useRef<string | null>(null);

  const sceneDown = useStable(
    (e: React.PointerEvent, span: SceneSpan) => {
      if ((e.target as HTMLElement).dataset.edge) {
        return;
      }
      clearGesture();
      const shift = e.shiftKey;
      const ctrl = e.ctrlKey || e.metaKey;
      const wasSelected = selectedScene.has(span.id);
      const moving = span.clip ? (wasSelected ? sceneOrder.filter((id) => selectedScene.has(id)) : [span.id]) : [];
      let target: string | null = null;
      drag(
        e,
        (_dx, ev) => {
          if (!span.clip) {
            return;
          }
          const t = timeAtEvent(ev.clientX);
          const real = spans.filter((s) => s.clip);
          const before = insertionBefore(real, moving, t);
          target = before;
          setDrop({ before, t: before ? (real.find((s) => s.id === before)?.start ?? t) : (real[real.length - 1]?.end ?? t), moving });
        },
        (moved) => {
          if (moved && span.clip) {
            const next = moveBlock(sceneOrder, moving, target);
            if (next.join() !== sceneOrder.join()) {
              edit((p) => orderClips(p, next));
              setSent(true);
            } else {
              setDrop(null);
            }
            return;
          }
          setDrop(null);
          let ids: string[];
          if (shift && anchorScene.current && span.clip) {
            const a = sceneOrder.indexOf(anchorScene.current);
            const b = sceneOrder.indexOf(span.id);
            ids = sceneOrder.slice(Math.min(a, b), Math.max(a, b) + 1);
          } else if (ctrl && span.clip) {
            ids = wasSelected ? [...selectedScene].filter((x) => x !== span.id) : [...selectedScene, span.id];
            anchorScene.current = span.id;
          } else {
            ids = [span.id];
            anchorScene.current = span.id;
          }
          setMulti(new Set());
          if (!span.clip) {
            props.select({ type: 'intro' }, { clipId: 'intro' });
          } else {
            props.select(ids.length ? { type: 'clips', ids } : null, ids.length === 1 ? { clipId: ids[0]! } : null);
          }
        },
        () => setDrop(null),
      );
    },
  );

  const edgeDown = useStable(
    (e: React.PointerEvent, span: SceneSpan, edge: 'start' | 'end') => {
      const clip = span.clip;
      if (!clip) {
        return;
      }
      clearGesture();
      const isVideo = clip.kind === 'video';
      let source: number | null = null;
      if (isVideo) {
        void mediaInfo(clip.source).then((i) => (source = i.duration > 0 ? i.duration : null)).catch(() => undefined);
      }
      const speed = speedOf(clip);
      const guides = guidesFor(new Set());
      const shownEnd = span.end - (clip.transition?.duration ?? 0) / 2;
      const shownStart = span.start + (span.index > 0 ? (film.tracks.visual[span.index - 1]?.transition?.duration ?? 0) / 2 : 0);
      const edgeTime = edge === 'end' ? shownEnd : shownStart;
      const resolve = (dx: number, ev: PointerEvent | null): number => {
        let delta = dx / pps;
        if (snapOn && !(ev?.altKey)) {
          const s = snap(edgeTime + delta, guides, SNAP_PX, pps);
          if (s.guide) {
            delta = s.value - edgeTime;
            setGuide(s.value);
          } else {
            setGuide(null);
          }
        } else {
          setGuide(null);
        }
        if (isVideo && source !== null) {
          const r = clampVideoTrim(edge, edge === 'end' ? delta : delta, { in: clip.in ?? 0, visible: span.visible }, source, speed);
          return edge === 'end' ? r.visible - span.visible : span.visible - r.visible;
        }
        if (isVideo) {
          // The length of the original is not known yet (or cannot be read): a video is never stretched past its end.
          return 0;
        }
        return edge === 'end' ? clampPhotoLength(span.visible + delta) - span.visible : span.visible - clampPhotoLength(span.visible - delta);
      };
      drag(
        e,
        (dx, ev) => setTrim({ id: span.id, edge, delta: resolve(dx, ev) }),
        (moved, dx, ev) => {
          const delta = moved ? resolve(dx, ev) : 0;
          setGuide(null);
          if (Math.abs(delta) < 0.04) {
            setTrim(null);
            return;
          }
          let visible = clampPhotoLength(span.visible + (edge === 'end' ? delta : -delta));
          let nextIn = clip.in ?? 0;
          if (isVideo && source !== null) {
            const r = clampVideoTrim(edge, edge === 'end' ? delta : delta, { in: nextIn, visible: span.visible }, source, speed);
            visible = r.visible;
            nextIn = r.in;
          }
          const change = visible - span.visible;
          edit(
            (p) => {
              const edited = mapClip(p, clip.id, (c) => ({ ...c, durationLocked: true, ...(isVideo && source !== null ? { in: nextIn } : {}) }));
              return props.ripple ? ripple(edited, shownEnd, change) : edited;
            },
            { kind: 'update', options: { durations: { [clip.id]: visible } } },
          );
          setSent(true);
        },
        () => {
          setTrim(null);
          setGuide(null);
        },
      );
    },
  );

  const transitionClick = useStable((span: SceneSpan) => props.select({ type: 'transition', clipId: span.id }, null));

  // ---- time-based items: texts, overlays, audio pieces ----
  const startOf = useCallback(
    (key: string): { start: number; end: number } | null => {
      const { kind, id } = parseKey(key);
      if (kind === 'text') {
        const b = textBars.find((x) => x.id === id);
        return b ? { start: b.start, end: b.end } : null;
      }
      if (kind === 'overlay') {
        const b = overlayBars.find((x) => x.id === id);
        return b ? { start: b.start, end: b.end } : null;
      }
      const c = [...voiceClips, ...effectClips].find((x) => x.id === id);
      return c ? { start: c.start, end: c.start + (c.duration || 0) } : null;
    },
    [textBars, overlayBars, voiceClips, effectClips],
  );

  const commitItems = useCallback(
    (moves: { key: string; start: number; length: number }[]) => {
      edit(
        (p) => {
          let next = p;
          const f = () => next.films[0]!;
          for (const m of moves) {
            const { kind, id } = parseKey(m.key);
            const start = Math.max(0, Math.round(m.start * 10) / 10);
            const length = Math.max(0.5, Math.round(m.length * 10) / 10);
            if (kind === 'overlay') {
              const item = (f().overlays ?? []).find((o) => o.id === id);
              if (item) {
                next = patchOverlay(next, id, { ...startAt(item, start, f(), clipStarts), duration: length });
              }
            } else if (kind === 'text') {
              const item = textItems(f()).find((t) => t.id === id);
              if (item) {
                next = patchText(next, id, { ...startAt(item as unknown as OverlayItem, start, f(), clipStarts), duration: length });
              }
            } else {
              next = moveClip(next, id, m.start, duration);
            }
          }
          return next;
        },
        { kind: 'none' },
      );
    },
    [edit, clipStarts, duration],
  );

  const barDown = useCallback(
    (e: React.PointerEvent, bar: Bar, mode: 'move' | 'resize') => {
      const key = itemKey(bar.kind, bar.id);
      if (e.shiftKey || e.ctrlKey || e.metaKey) {
        e.stopPropagation();
        setMulti((m) => {
          const next = new Set(m);
          if (next.has(key)) {
            next.delete(key);
          } else {
            next.add(key);
          }
          return next;
        });
        return;
      }
      clearGesture();
      const group = mode === 'move' && multi.has(key) && multi.size > 1 ? [...multi] : [key];
      const base = group.map((k) => ({ key: k, ...(startOf(k) ?? { start: 0, end: 0 }) }));
      const guides = guidesFor(new Set(group));
      const anchorItem = base.find((b) => b.key === key)!;
      const open = (): void => {
        if (bar.kind === 'text') {
          props.select({ type: 'text', id: bar.id }, null);
          props.onReveal('text', bar.id);
        } else if (bar.kind === 'overlay') {
          props.select({ type: 'overlay', id: bar.id }, null);
          props.onReveal('overlay', bar.id);
        } else {
          props.onAudio(trackOfClip(film, bar.id) === 'effects' ? 'sounds' : 'voice', bar.id);
        }
      };
      let latest: { key: string; start: number; end: number }[] = base;
      drag(
        e,
        (dx, ev) => {
          let d = dx / pps;
          if (mode === 'move') {
            let s = anchorItem.start + d;
            if (snapOn && !ev.altKey) {
              const r = snapBlock(s, anchorItem.end - anchorItem.start, guides, SNAP_PX, pps);
              s = r.start;
              setGuide(r.guide?.t ?? null);
            } else {
              setGuide(null);
            }
            d = Math.max(-Math.min(...base.map((b) => b.start)), s - anchorItem.start);
            latest = base.map((b) => ({ key: b.key, start: b.start + d, end: b.end + d }));
          } else {
            let end = anchorItem.end + d;
            if (snapOn && !ev.altKey) {
              const r = snap(end, guides, SNAP_PX, pps);
              end = r.value;
              setGuide(r.guide?.t ?? null);
            } else {
              setGuide(null);
            }
            latest = [{ key, start: anchorItem.start, end: Math.max(anchorItem.start + 0.5, end) }];
          }
          setGhosts(Object.fromEntries(latest.map((l) => [l.key, { start: l.start, end: l.end }])));
        },
        (moved) => {
          setGuide(null);
          if (!moved) {
            setGhosts({});
            setMulti(new Set());
            open();
            return;
          }
          commitItems(latest.map((l) => ({ key: l.key, start: l.start, length: l.end - l.start })));
          setSent(true);
        },
        () => {
          setGhosts({});
          setGuide(null);
        },
      );
    },
    [multi, startOf, guidesFor, pps, snapOn, film, commitItems, props, clearGesture],
  );

  /** Moves a song to another place of the playlist; it stays selected. */
  const moveSongTo = useCallback(
    (from: number, to: number) => {
      if (moveSong(songs, from, to) !== songs) {
        props.onSongs((now) => moveSong(now, from, to));
        props.onSong(to);
      }
    },
    [songs, props],
  );

  // Songs play one after the other: dragging one reorders the playlist (the block follows the pointer, a line shows where it lands). A click selects it.
  const songDown = useCallback(
    (e: React.PointerEvent, index: number) => {
      const order = ownSpans.map((s) => String(s.i));
      const shown = ownSpans.map((s) => ({ id: String(s.i), start: s.shownStart, end: s.shownEnd }));
      const landing = (before: string | null): number => (before ? songSpans[Number(before)]!.shownStart : (ownSpans[ownSpans.length - 1]?.shownEnd ?? 0));
      drag(
        e,
        (dx, ev) => {
          const before = insertionBefore(shown, [String(index)], timeAtEvent(ev.clientX));
          setSongDrag({ index, dx });
          setSongDrop({ before, t: landing(before) });
        },
        (moved, _dx, ev) => {
          setSongDrag(null);
          setSongDrop(null);
          if (!moved) {
            props.onSong(index);
            return;
          }
          const before = insertionBefore(shown, [String(index)], timeAtEvent(ev.clientX));
          const next = moveBlock(order, [String(index)], before);
          if (next.join() !== order.join()) {
            moveSongTo(index, ownSpans[next.indexOf(String(index))]!.i);
          } else {
            props.onSong(index);
          }
        },
        () => {
          setSongDrag(null);
          setSongDrop(null);
        },
      );
    },
    [songSpans, ownSpans, timeAtEvent, props, moveSongTo],
  );

  // ---- wave items ----
  const musicWaves = useMemo<WaveItem[]>(
    () => songSpans.map(({ s, i, start, shownStart, shownEnd }) => ({ key: `m${i}`, start: shownStart, end: shownEnd, file: s.file, from: (s.in ?? 0) + (shownStart - start), span: Math.max(0.01, shownEnd - shownStart), color: TRACK_COLOR.music! })),
    [songSpans],
  );
  const originalWaves = useMemo<WaveItem[]>(
    () => originalSpans.map(({ clip, start, end }) => ({ key: clip.id, start, end, file: clip.source, from: clip.in ?? 0, span: (end - start) * speedOf(clip), color: TRACK_COLOR.original!, muted: (clip.volume ?? 1) <= 0 })),
    [originalSpans],
  );
  const clipWaves = useCallback(
    (clips: AudioClip[], kind: AudioTrackKind): WaveItem[] =>
      clips.map((c) => {
        const g = ghosts[itemKey('audio', c.id)];
        return { key: c.id, start: g?.start ?? c.start, end: g?.end ?? c.start + (c.duration || 1), file: c.file, from: c.in ?? 0, span: c.duration || 1, color: TRACK_COLOR[kind]! };
      }),
    [ghosts],
  );
  const voiceWaves = useMemo(() => clipWaves(voiceClips, 'voice'), [clipWaves, voiceClips]);
  const effectWaves = useMemo(() => clipWaves(effectClips, 'effects'), [clipWaves, effectClips]);

  // Flips what the project says now (not what this render saw: two quick clicks must mute and unmute).
  const muteFlag = (kind: AudioTrackKind) => (): void => edit((p) => setTrack(p, kind, { muted: !trackOf(p.films[0]!, kind)?.muted }), { kind: 'none' });

  const barLane = (rows: { item: Bar; row: number }[], count: number, selected: string | null, color: string, onEmpty: React.ReactNode): React.JSX.Element => (
    <div className="relative shrink-0 rounded-md bg-raised/50" style={{ width: contentWidth, height: count * ROW + 4 }} onPointerDown={(e) => e.target === e.currentTarget && scrub(e)}>
      {rows.length === 0 ? onEmpty : null}
      {rows
        .filter((r) => r.item.end >= t0 && r.item.start <= t1)
        .map(({ item, row }) => {
          const key = itemKey(item.kind, item.id);
          return <BarBlock key={key} bar={item} row={row} pps={pps} selected={selected === item.id} multi={multi.has(key)} ghost={ghosts[key] ?? null} color={item.auto ? 'var(--muted-foreground)' : color} onDown={(ev, b) => barDown(ev, b, 'move')} onResize={(ev, b) => barDown(ev, b, 'resize')} />;
        })}
    </div>
  );

  const audioBlocks = (clips: AudioClip[], kind: AudioTrackKind, height: number): React.JSX.Element[] =>
    clips
      .filter((c) => c.start + (c.duration || 1) >= t0 && c.start <= t1)
      .map((c) => {
        const key = itemKey('audio', c.id);
        const g = ghosts[key];
        const start = g?.start ?? c.start;
        const w = Math.max(6, ((g?.end ?? c.start + (c.duration || 1)) - start) * pps);
        const bar: Bar = { id: c.id, start: c.start, end: c.start + (c.duration || 1), label: c.label || c.text || fileName(c.file), kind: 'audio', auto: false, sound: false };
        return (
          <div
            key={c.id}
            role="button"
            tabIndex={0}
            aria-label={bar.label}
            data-audio={c.id}
            onPointerDown={(e) => barDown(e, bar, 'move')}
            className={cn('absolute inset-y-[2px] z-[1] cursor-grab touch-none overflow-hidden rounded-md border px-1.5 text-[10.5px] leading-4 text-foreground active:cursor-grabbing', multi.has(key) ? 'border-accent shadow-[0_0_0_1.5px_var(--accent)]' : 'border-border hover:border-muted-foreground')}
            style={{ left: start * pps, width: w, height: height - 4, background: `color-mix(in srgb, ${TRACK_COLOR[kind]} 14%, transparent)` }}
          >
            <span className="pointer-events-none relative z-[1] truncate">{w > 34 ? bar.label : ''}</span>
          </div>
        );
      });

  const hasOriginal = originalSpans.length > 0 || !!originalTrack;
  const rowGap = { gap: GAP };

  return (
    <div className="flex min-h-0 flex-1 flex-col" aria-label={t('timeline.label')}>
      <Toolbar {...props} pps={pps} zoomTo={zoomTo} fit={fit} snapOn={snapOn} onSnap={setSnapOn} hint={hint} />
      <div ref={scroller} className="relative min-h-0 flex-1 overflow-auto rounded-xl bg-surface ring-1 ring-border" data-timeline="scroller" style={{ scrollbarGutter: 'stable' }}>
        <div className="relative flex flex-col pb-2" style={{ width: LABEL + contentWidth, ...rowGap }}>
          {/* ruler */}
          <div className="sticky top-0 z-[25] flex shrink-0 bg-surface" style={{ height: RULER }}>
            <div className="sticky left-0 z-[26] shrink-0 bg-surface" style={{ width: LABEL }} />
            <div className="relative cursor-col-resize" style={{ width: contentWidth, height: RULER }} onPointerDown={scrub} data-timeline="ruler">
              <RulerCanvas pps={pps} duration={duration} scroller={scroller} height={RULER} viewWidth={width} />
            </div>
          </div>

          {/* scenes */}
          <div className="flex shrink-0">
            <Label icon={<FilmIcon className="size-3.5" />} height={SCENES}>
              {t('timeline.scenes')} <span className="tabular">{film.tracks.visual.length}</span>
            </Label>
            <div className="relative shrink-0" style={{ width: contentWidth, height: SCENES }} onPointerDown={(e) => e.target === e.currentTarget && scrub(e)} data-timeline="scenes">
              {visibleScenes.map((s) => (
                <SceneBlock
                  key={s.id}
                  span={s}
                  pps={pps}
                  selected={selectedScene.has(s.id) || (s.id === 'intro' && selection?.type === 'intro')}
                  dragging={!!drop?.moving.includes(s.id)}
                  onDown={sceneDown}
                  onEdge={edgeDown}
                  onTransition={transitionClick}
                  transitionSelected={selection?.type === 'transition' && selection.clipId === s.id}
                />
              ))}
              {trim ? <TrimShade spans={spans} trim={trim} pps={pps} /> : null}
              {drop ? <div className="pointer-events-none absolute inset-y-[-3px] z-[8] w-[3px] -translate-x-1/2 rounded-full bg-accent shadow-[0_0_10px_var(--accent)]" style={{ left: drop.t * pps }} /> : null}
            </div>
          </div>

          {/* layers and texts */}
          <div className="flex shrink-0">
            <Label icon={<Layers className="size-3.5" />} height={overlayRowCount * ROW + 4}>
              {t('timeline.layers')} <span className="tabular">{overlayBars.length || ''}</span>
            </Label>
            {barLane(overlayRows, overlayRowCount, selectedOverlay, '#34d399', <span className="pointer-events-none absolute inset-y-0 left-3 flex items-center text-[11px] text-muted-foreground/80">{t('timeline.layersEmpty')}</span>)}
          </div>
          <div className="flex shrink-0">
            <Label icon={<Type className="size-3.5" />} height={textRowCount * ROW + 4}>
              {t('timeline.texts')} <span className="tabular">{textBars.length || ''}</span>
            </Label>
            {barLane(
              textRows,
              textRowCount,
              selectedText,
              'var(--accent)',
              <span className="absolute inset-y-0 left-3 flex items-center text-[11px] text-muted-foreground/80">
                {t('timeline.textsEmpty')}
                <button type="button" onClick={props.onAddText} className="ml-1 rounded px-1 text-accent-text underline-offset-2 hover:underline">
                  {t('timeline.addOne')}
                </button>
              </span>,
            )}
          </div>

          {/* music */}
          <div className="flex shrink-0">
            <Label icon={<Music2 className="size-3.5" />} height={38} muted={music?.muted} onMute={muteFlag('music')} color={TRACK_COLOR.music}>
              {t('timeline.music')}
            </Label>
            <div className="relative shrink-0 rounded-md bg-raised/50" style={{ width: contentWidth, height: 38 }} onPointerDown={(e) => e.target === e.currentTarget && scrub(e)}>
              <WaveCanvas items={musicWaves} pps={pps} scroller={scroller} height={38} viewWidth={width} />
              {songSpans
                .filter((s) => s.end >= t0 && s.start <= t1)
                .map(({ s, i, shownStart, shownEnd }) => {
                  const title = shownTitle(titles, s.libraryId, songLabel(s));
                  if (s.repeat) {
                    // pressing it is pressing the empty strip: the playhead goes there
                    return (
                      <div
                        key={`${i}|${s.file}`}
                        data-song-repeat={i}
                        className={cn('pointer-events-none absolute inset-y-[2px] z-[1] select-none overflow-hidden rounded-md border border-dashed border-border px-1.5 text-[10.5px] leading-4 text-muted-foreground', music?.muted && 'opacity-50')}
                        style={{ left: shownStart * pps, width: Math.max(8, (shownEnd - shownStart) * pps) }}
                      >
                        <span className="relative truncate">{t('timeline.songRepeat', { title })}</span>
                      </div>
                    );
                  }
                  const place = ownSpans.findIndex((o) => o.i === i);
                  const selected = selectedSong === i;
                  const dragged = songDrag?.index === i;
                  return (
                    <C.Root
                      key={`${i}|${s.file}`}
                      onOpenChange={(open) => {
                        if (open && !selected) {
                          props.onSong(i);
                        }
                      }}
                    >
                      <C.Trigger asChild>
                        <div
                          role="button"
                          tabIndex={0}
                          aria-pressed={selected}
                          aria-label={t('timeline.song', { title })}
                          data-song={i}
                          onPointerDown={(e) => songDown(e, i)}
                          onKeyDown={(e) => {
                            if (e.key === 'Enter') {
                              e.preventDefault();
                              props.onSong(i);
                            }
                          }}
                          className={cn(
                            'absolute inset-y-[2px] cursor-grab touch-none select-none overflow-hidden rounded-md border px-1.5 text-[10.5px] leading-4 transition-[border-color,box-shadow,opacity] active:cursor-grabbing',
                            selected ? 'z-[3] border-accent shadow-[0_0_0_1.5px_var(--accent)]' : 'z-[1] border-border hover:border-muted-foreground',
                            dragged && 'z-[6] opacity-80 shadow-lg',
                            music?.muted && 'opacity-50',
                          )}
                          style={{
                            left: shownStart * pps,
                            width: Math.max(8, (shownEnd - shownStart) * pps),
                            transform: dragged ? `translateX(${songDrag.dx}px)` : undefined,
                            background: `color-mix(in srgb, var(--accent) ${selected ? 24 : 10}%, transparent)`,
                          }}
                        >
                          <span className="pointer-events-none relative truncate">{title}</span>
                        </div>
                      </C.Trigger>
                      <C.Portal>
                        <C.Content className="z-50 min-w-[200px] rounded-xl border border-border bg-surface p-1.5 shadow-2xl outline-none data-[state=open]:animate-in data-[state=open]:fade-in-0 motion-reduce:animate-none">
                          <C.Item disabled={place === 0} onSelect={() => moveSongTo(i, ownSpans[place - 1]!.i)} className={MENU_ITEM}>
                            {t('timeline.songMenu.before')}
                          </C.Item>
                          <C.Item disabled={place === ownSpans.length - 1} onSelect={() => moveSongTo(i, ownSpans[place + 1]!.i)} className={MENU_ITEM}>
                            {t('timeline.songMenu.after')}
                          </C.Item>
                          <C.Item onSelect={() => props.onRemoveSong(i)} className={cn(MENU_ITEM, 'text-destructive')}>
                            {t('timeline.songMenu.remove')}
                          </C.Item>
                        </C.Content>
                      </C.Portal>
                    </C.Root>
                  );
                })}
              {/* the crossfades: where one song fades into the next */}
              {songSpans
                .filter((s) => s.fadeOut > 0.05 && s.end >= t0 && s.end - s.fadeOut <= t1)
                .map(({ i, end, fadeOut }) => (
                  <svg
                    key={`fade${i}`}
                    aria-hidden="true"
                    data-crossfade={i}
                    className="pointer-events-none absolute inset-y-[2px] z-[4] overflow-visible text-accent"
                    style={{ left: (end - fadeOut) * pps, width: Math.max(2, fadeOut * pps), height: 34 }}
                    viewBox="0 0 100 100"
                    preserveAspectRatio="none"
                  >
                    <path d="M0 4 L100 96 M0 96 L100 4" stroke="currentColor" strokeOpacity="0.7" strokeWidth="1.5" vectorEffect="non-scaling-stroke" fill="none" />
                  </svg>
                ))}
              {songDrop ? <div className="pointer-events-none absolute inset-y-[-3px] z-[8] w-[3px] -translate-x-1/2 rounded-full bg-accent shadow-[0_0_10px_var(--accent)]" style={{ left: songDrop.t * pps }} /> : null}
            </div>
          </div>

          {/* sound of the videos */}
          {hasOriginal ? (
            <div className="flex shrink-0">
              <Label icon={<AudioLines className="size-3.5" />} height={28} muted={originalTrack?.muted} onMute={muteFlag('original')} color={TRACK_COLOR.original}>
                {t('timeline.videos')}
              </Label>
              <div className="relative shrink-0 rounded-md bg-raised/50" style={{ width: contentWidth, height: 28 }} onPointerDown={(e) => e.target === e.currentTarget && scrub(e)}>
                <WaveCanvas items={originalWaves} pps={pps} scroller={scroller} height={28} viewWidth={width} />
                {originalSpans
                  .filter((s) => s.end >= t0 && s.start <= t1)
                  .map(({ clip, start, end }) => (
                    <div key={clip.id} className="pointer-events-none absolute inset-y-[2px] rounded-md border border-border" style={{ left: start * pps, width: Math.max(4, (end - start) * pps), background: `color-mix(in srgb, ${TRACK_COLOR.original} 10%, transparent)`, opacity: (clip.volume ?? 1) <= 0 ? 0.4 : 1 }} />
                  ))}
              </div>
            </div>
          ) : null}

          {/* voice and sounds */}
          {(['voice', 'effects'] as const).map((kind) => {
            const clips = kind === 'voice' ? voiceClips : effectClips;
            const tr = trackOf(film, kind);
            return (
              <div key={kind} className="flex shrink-0">
                <Label icon={kind === 'voice' ? <Mic className="size-3.5" /> : <Volume2 className="size-3.5" />} height={28} muted={tr?.muted} onMute={muteFlag(kind)} color={TRACK_COLOR[kind]}>
                  {kind === 'voice' ? t('timeline.voice') : t('timeline.sounds')}
                </Label>
                <div className="relative shrink-0 rounded-md bg-raised/50" style={{ width: contentWidth, height: 28 }} onPointerDown={(e) => e.target === e.currentTarget && scrub(e)}>
                  <WaveCanvas items={kind === 'voice' ? voiceWaves : effectWaves} pps={pps} scroller={scroller} height={28} viewWidth={width} />
                  {clips.length === 0 ? (
                    <button type="button" onClick={() => props.onAudio(kind === 'voice' ? 'voice' : 'sounds', null)} className="sticky z-[2] flex h-full items-center gap-1.5 px-3 text-[11px] text-muted-foreground/80 transition-colors hover:text-accent-text" style={{ left: LABEL }}>
                      <Plus className="size-3" /> {kind === 'voice' ? t('timeline.addVoice') : t('timeline.addSounds')}
                    </button>
                  ) : null}
                  {audioBlocks(clips, kind, 28)}
                </div>
              </div>
            );
          })}

          {guide !== null ? <div className="pointer-events-none absolute bottom-0 top-0 z-[15] w-px border-l border-dashed border-accent" style={{ left: LABEL + guide * pps }} /> : null}
          <Playhead clock={clockStore} pps={pps} />
        </div>
      </div>
    </div>
  );
}));

/** The multitrack timeline. A thin shell gives the memoised body actions that never change, so it is drawn again only when the film or the selection do. */
export const Timeline = forwardRef<TimelineHandle, TimelineProps>(function Timeline(props, ref) {
  const latest = useRef(props);
  latest.current = props;
  const stable = useMemo(
    () => ({
      onRipple: (on: boolean) => latest.current.onRipple(on),
      select: (sel: Selection, seek: { clipId: string } | null) => latest.current.select(sel, seek),
      onSeek: (t: number) => latest.current.onSeek(t),
      onReveal: (kind: 'text' | 'overlay', id: string) => latest.current.onReveal(kind, id),
      onAudio: (tab: 'voice' | 'sounds' | 'mix', clipId: string | null) => latest.current.onAudio(tab, clipId),
      onSplit: () => latest.current.onSplit(),
      onDuplicate: () => latest.current.onDuplicate(),
      onSong: (index: number) => latest.current.onSong(index),
      onSongs: (change: (songs: Song[]) => Song[]) => latest.current.onSongs(change),
      onRemoveSong: (index: number) => latest.current.onRemoveSong(index),
      onAddText: () => latest.current.onAddText?.(),
    }),
    [],
  );
  const { session, onRipple: _a, select: _b, onSeek: _c, onReveal: _d, onAudio: _e, onSplit: _f, onDuplicate: _g, onSong: _h, onRemoveSong: _i, onAddText: _j, onSongs: _k, ...data } = props;
  void [_a, _b, _c, _d, _e, _f, _g, _h, _i, _j, _k];
  return <Body ref={ref} {...data} {...stable} edit={session.edit} />;
});

function trackOfClip(film: Film, id: string): AudioTrackKind | null {
  return film.tracks.audio.find((t) => t.clips?.some((c) => c.id === id))?.kind ?? null;
}

/** Shows how the scene being trimmed will end up: the new edge as a bright bar and the cut-off stretch dimmed. */
function TrimShade({ spans, trim, pps }: { spans: SceneSpan[]; trim: { id: string; edge: 'start' | 'end'; delta: number }; pps: number }): React.JSX.Element | null {
  const s = spans.find((x) => x.id === trim.id);
  if (!s) {
    return null;
  }
  const grow = trim.edge === 'end' ? trim.delta : -trim.delta;
  const x = trim.edge === 'end' ? s.end + trim.delta : s.start + (grow < 0 ? -grow : 0);
  const from = trim.edge === 'end' ? Math.min(s.end, s.end + trim.delta) : s.start;
  const to = trim.edge === 'end' ? Math.max(s.end, s.end + trim.delta) : s.start + Math.abs(trim.delta);
  return (
    <>
      <div className="pointer-events-none absolute inset-y-0 z-[7] rounded bg-accent/25" style={{ left: from * pps, width: Math.max(1, (to - from) * pps) }} />
      <div className="pointer-events-none absolute inset-y-[-2px] z-[9] w-[3px] -translate-x-1/2 rounded-full bg-accent" style={{ left: (trim.edge === 'end' ? x : s.start + trim.delta) * pps }} />
      <span className="pointer-events-none absolute -top-5 z-[9] -translate-x-1/2 rounded bg-accent px-1.5 text-[10.5px] font-medium leading-4 tabular text-accent-foreground" style={{ left: (trim.edge === 'end' ? x : s.start + trim.delta) * pps }}>
        {trim.delta >= 0 ? '+' : '−'}
        {t('common.seconds_short', { value: seconds1(Math.abs(trim.delta)) })}
      </span>
    </>
  );
}

/** The playhead: the only thing that follows the clock, moved with a transform so the blocks never re-render for it. */
const Playhead = memo(function Playhead({ clock: store, pps }: { clock: ClockStore; pps: number }): React.JSX.Element {
  const time = useClock(store);
  return (
    <div className="pointer-events-none absolute bottom-0 top-0 z-[18] w-0" style={{ left: LABEL, transform: `translateX(${time * pps}px)` }} aria-hidden="true">
      <div className="absolute inset-y-0 -left-px w-[2px] bg-accent shadow-[0_0_8px_var(--accent)]" />
      <div className="absolute -left-[6px] top-0 size-3 rotate-45 rounded-[3px] bg-accent" />
    </div>
  );
});

function Toolbar(props: BodyProps & { pps: number; zoomTo: (f: number) => void; fit: () => void; snapOn: boolean; onSnap: (b: boolean) => void; hint: boolean }): React.JSX.Element {
  const { t } = useT();
  // in a film whose songs were changed the engine keeps everything on its scene (see `ripple` in lib/timeline)
  const followsScenes = props.film.timedTo?.arranged === true;
  const btn = 'inline-flex h-8 items-center gap-1.5 rounded-lg px-2.5 text-xs font-medium text-muted-foreground transition-colors hover:bg-raised hover:text-foreground disabled:pointer-events-none disabled:opacity-40';
  return (
    <div className="flex h-10 shrink-0 items-center gap-1 pb-1.5">
      <Tip label={t('timeline.splitTip')} shortcut="S">
        <button type="button" className={btn} disabled={!props.canSplit} onClick={props.onSplit}>
          <Scissors className="size-3.5" /> {t('timeline.split')}
        </button>
      </Tip>
      <Tip label={t('timeline.duplicateTip')} shortcut="Ctrl+D">
        <button type="button" className={btn} disabled={!props.canDuplicate} onClick={props.onDuplicate}>
          <Copy className="size-3.5" /> {t('timeline.duplicate')}
        </button>
      </Tip>
      <span className="mx-1 h-4 w-px bg-border" />
      <Tip label={t('timeline.snapTip')}>
        <button type="button" aria-pressed={props.snapOn} onClick={() => props.onSnap(!props.snapOn)} className={cn(btn, props.snapOn && 'bg-raised text-accent-text')}>
          <Magnet className="size-3.5" /> {t('timeline.snap')}
        </button>
      </Tip>
      {/* (not `disabled`: the reason is in its tip) */}
      <Tip label={t(followsScenes ? 'timeline.rippleOff' : 'timeline.rippleTip')}>
        <button type="button" aria-disabled={followsScenes || undefined} aria-pressed={props.ripple && !followsScenes} onClick={() => !followsScenes && props.onRipple(!props.ripple)} className={cn(btn, followsScenes ? 'cursor-default opacity-40 hover:bg-transparent hover:text-muted-foreground' : props.ripple && 'bg-raised text-accent-text')}>
          <ChevronsRight className="size-3.5" /> {t('timeline.ripple')}
        </button>
      </Tip>
      <div className="ml-auto flex items-center gap-1">
        {props.hint ? <span className="mr-2 hidden text-xs text-muted-foreground lg:inline">{t('timeline.zoomHint')}</span> : null}
        <Tip label={t('timeline.zoomOut')} shortcut="−">
          <button type="button" className={cn(btn, 'px-2')} onClick={() => props.zoomTo(1 / 1.5)} aria-label={t('timeline.zoomOut')}>
            <ZoomOut className="size-4" />
          </button>
        </Tip>
        <Tip label={t('timeline.zoomIn')} shortcut="+">
          <button type="button" className={cn(btn, 'px-2')} onClick={() => props.zoomTo(1.5)} aria-label={t('timeline.zoomIn')}>
            <ZoomIn className="size-4" />
          </button>
        </Tip>
        <Tip label={t('timeline.fitTip')} shortcut="\\">
          <button type="button" className={btn} onClick={props.fit}>
            <Maximize2 className="size-3.5" /> {t('timeline.fit')}
          </button>
        </Tip>
      </div>
    </div>
  );
}

export { clampPps };

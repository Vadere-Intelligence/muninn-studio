import { ArrowLeft, ChevronDown, ClipboardCopy, CopyCheck, Film as FilmIcon, Lightbulb, Shuffle, Trash2, Type, Volume2, VolumeX, X } from 'lucide-react';
import { PRESET_BY_ID } from 'muninn-renderer';
import { Collapsible } from 'radix-ui';
import * as React from 'react';
import { useState } from 'react';
import { MapPanel } from '@/components/map/MapPanel';
import { CollagePanel, CollagePicker } from '@/components/overlay/CollagePanel';
import { OverlayPanel, type OverlayPanelProps } from '@/components/overlay/OverlayPanel';
import { ThemePicker } from '@/components/ThemePicker';
import { AutoTextSettings, autoTextSummary, MapStartSettings, mapSummary } from '@/components/text/AutoTextSettings';
import { SuggestBox } from '@/components/text/SuggestBox';
import { suggest } from '@/lib/suggest';
import { TextPanel, type TextPanelProps } from '@/components/text/TextPanel';
import { CanvasSection, canvasOf } from '@/components/inspector/CanvasSection';
import { JoinPanorama } from '@/components/inspector/JoinPanorama';
import { FaceBlurSection } from '@/components/inspector/FaceBlurSection';
import { LookSection, type LiveLook } from '@/components/inspector/LookSection';
import { copyClipSettings, PasteSettings } from '@/components/inspector/PasteSettings';
import { KenBurnsEditor } from '@/components/inspector/KenBurnsEditor';
import { PanoramaSection } from '@/components/inspector/PanoramaSection';
import { MiniMapSection } from '@/components/map/GpxSection';
import { applyTransitionToAll } from '@/lib/bulk';
import { BulkSections } from '@/components/inspector/BulkSections';
import { Section, SecondsLock, Shell, SummaryFold, TabbedShell, useRememberedTab } from '@/components/inspector/parts';
import { TransitionPrefsSection, transitionPrefsSummary } from '@/components/SettingsPanel';
import { useTransitionPrefs } from '@/lib/transitionPrefs';
import { RandomButton, randomTransition, TransitionPicker, useTransitions } from '@/components/inspector/TransitionPicker';
import { TrimEditor } from '@/components/inspector/TrimEditor';
import { VideoTools } from '@/components/inspector/VideoTools';
import type { Selection } from '@/components/Storyboard';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { friendlyWhy, transitionLabel, mapClip, sameKenBurns, setIntro, setKenBurns, setTiming, setTransition, visibleSeconds } from '@/lib/edit';
import { useMediaInfo } from '@/lib/hooks';
import { hasLook } from '@/lib/look';
import { markTheme, useThemes } from '@/lib/themes';
import { fileUrl } from '@/lib/rpc';
import { isFrozen, offsetInScene, speedOf } from '@/lib/video';
import type { Session } from '@/lib/session';
import type { KenBurns, Project, Style, TimeSetting } from '@/lib/types';
import { cn } from '@/lib/utils';

interface Props {
  session: Session;
  selection: Selection;
  settingsOpen: boolean;
  autoKenBurns: Map<string, KenBurns | null | undefined>;
  onClose: () => void;
  onSelect: (s: Selection) => void;
  onRemove: (ids: string[]) => void;
  onVary: () => void;
  projectName?: string;
  /** The film this one was made from with «Otra versión», to go back to it. */
  previousVersion?: { name: string; onOpen: () => void } | null;
  /** What the text panel needs from the editor (frame size, playhead, live preview). */
  text: Omit<TextPanelProps, 'session' | 'id' | 'newOnClip' | 'onSelect' | 'onClose'>;
  /** What the overlay panels need from the editor (playhead, live preview). */
  overlay: Omit<OverlayPanelProps, 'session' | 'id' | 'onSelect' | 'onClose'> & { onCollageCreated: (clipId: string) => void };
  live: LiveLook;
}

const DEFAULT_MOVE: KenBurns = { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.15, y: 0.15, w: 0.7, h: 0.7 }, easing: 'ease-in-out' };

function Thumb({ src, className }: { src: string | null; className?: string }): React.JSX.Element {
  return <div className={cn('relative aspect-video w-full overflow-hidden rounded-xl bg-raised ring-1 ring-border', className)}>{src ? <img src={fileUrl(src)} alt="" className="size-full object-cover" draggable={false} /> : null}</div>;
}

// ---- clips ----

function ClipPanel({ session, ids, autoKenBurns, time, clipStarts, onClose, onRemove, onAddText, live }: { session: Session; ids: string[]; autoKenBurns: Props['autoKenBurns']; time: number; clipStarts: Map<string, number>; onClose: () => void; onRemove: (ids: string[]) => void; onAddText: (clipId: string) => void; live: LiveLook }): React.JSX.Element | null {
  const { project, preview, edit } = session;
  const film = project.films[0]!;
  const clips = film.tracks.visual;
  const first = clips.find((c) => c.id === ids[0]);
  const info = useMediaInfo(first?.kind === 'video' && ids.length === 1 ? first.source : null);
  const [picked, setPicked] = useState<{ id: string; mode: 'manual' } | null>(null);
  const [tab, setTab] = useRememberedTab('clip', 'basic');
  if (!first) {
    return null;
  }
  if (first.kind === 'map' && ids.length === 1) {
    return <MapPanel session={session} clipId={first.id} onClose={onClose} onRemove={onRemove} />;
  }
  if (first.kind === 'collage' && ids.length === 1) {
    return <CollagePanel session={session} clipId={first.id} onClose={onClose} onRemove={onRemove} />;
  }
  const index = clips.indexOf(first);
  const thumb = preview.thumbnails[first.id] ?? null;

  const setLength = (targets: string[], seconds: number | null): void => {
    const durations = Object.fromEntries(targets.map((id) => [id, seconds]));
    edit(
      (p) => targets.reduce((acc, id) => mapClip(acc, id, (c) => ({ ...c, durationLocked: seconds !== null })), p),
      { kind: 'update', options: { durations } },
    );
  };

  if (ids.length > 1) {
    const chosen = clips.filter((c) => ids.includes(c.id));
    const allLocked = chosen.every((c) => c.durationLocked);
    const average = chosen.reduce((s, c) => s + visibleSeconds(film, clips.indexOf(c)), 0) / chosen.length;
    return (
      <Shell
        title={`${chosen.length} escenas`}
        subtitle="Cambios para todas a la vez"
        onClose={onClose}
        footer={
          <Button variant="danger" className="w-full" onClick={() => onRemove(ids)}>
            <Trash2 /> Quitar {chosen.length} escenas
          </Button>
        }
      >
        <div className="grid grid-cols-4 gap-1.5">
          {chosen.slice(0, 8).map((c) => (
            <Thumb key={c.id} src={preview.thumbnails[c.id] ?? null} className="rounded-md" />
          ))}
        </div>
        <Section title="Duración de cada una">
          <SecondsLock label="Duración" value={average} locked={allLocked} min={1} max={15} step={0.5} autoLabel="Auto" onCommit={(s) => setLength(chosen.filter((c) => c.kind === 'photo').map((c) => c.id), s)} onUnlock={() => setLength(chosen.map((c) => c.id), null)} />
        </Section>
        <BulkSections session={session} ids={ids} autoKenBurns={autoKenBurns} />
        <LookSection session={session} ids={chosen.filter((c) => c.kind === 'photo').map((c) => c.id)} live={live} />
        <PasteSettings session={session} ids={ids} />
        <JoinPanorama session={session} ids={ids} />
      </Shell>
    );
  }

  const isVideo = first.kind === 'video';
  const visible = visibleSeconds(film, index);
  const derived: 'auto' | 'off' | 'manual' = !first.kenBurns ? 'off' : sameKenBurns(first.kenBurns, autoKenBurns.get(first.id)) ? 'auto' : 'manual';
  const mode = picked?.id === first.id ? picked.mode : derived;
  const why = friendlyWhy(first.why ?? [], first.kind === 'video' ? 'video' : 'photo');

  const setMode = (m: 'auto' | 'off' | 'manual'): void => {
    setPicked(m === 'manual' ? { id: first.id, mode: 'manual' } : null);
    if (m === 'manual' && first.kenBurns) {
      return;
    }
    const next = m === 'off' ? null : m === 'auto' ? (autoKenBurns.get(first.id) ?? null) : (first.kenBurns ?? DEFAULT_MOVE);
    edit((p) => setKenBurns(p, first.id, next), { kind: 'update' });
  };

  const whyBlock = (
    <Collapsible.Root>
      <Collapsible.Trigger className="group flex h-10 w-full items-center justify-between gap-2 rounded-lg px-1 text-sm font-medium hover:text-accent-text">
        <span className="flex items-center gap-2">
          <Lightbulb className="size-4 text-accent-text" /> {isVideo ? '¿Por qué este vídeo?' : '¿Por qué esta foto?'}
        </span>
        <ChevronDown className="size-4 text-muted-foreground transition-transform group-data-[state=open]:rotate-180" />
      </Collapsible.Trigger>
      <Collapsible.Content>
        <ul className="space-y-1.5 pb-1 pl-7 text-sm text-muted-foreground">
          {why.map((w) => (
            <li key={w} className="list-disc">
              {w}
            </li>
          ))}
        </ul>
      </Collapsible.Content>
    </Collapsible.Root>
  );

  const frameAspect = project.output.width / project.output.height;
  const basic = isVideo ? (
    <>
      <Section title="Qué parte se ve" hint="Arrastra los extremos para recortar el vídeo.">
        {info && info.duration > 0 ? (
          <TrimEditor
            source={first.source}
            total={info.duration}
            start={first.in ?? 0}
            length={isFrozen(first) ? Math.min(visible, 1) : visible * speedOf(first)}
            onCommit={(start, length) => {
              edit(
                (p) => mapClip(p, first.id, (c) => ({ ...c, in: start, durationLocked: true })),
                { kind: 'update', options: { durations: { [first.id]: isFrozen(first) ? visible : length / speedOf(first) } } },
              );
            }}
          />
        ) : (
          <div className="h-14 animate-pulse rounded-lg bg-raised" />
        )}
      </Section>
      <VideoTools
        session={session}
        clip={first}
        visible={visible}
        sourceDuration={info?.duration ?? 0}
        playhead={offsetInScene(time, clipStarts.get(first.id) ?? 0, first.duration)}
      />
      <FaceBlurSection session={session} clip={first} visible={visible} playhead={offsetInScene(time, clipStarts.get(first.id) ?? 0, first.duration)} />
      <Section title="Encuadre" hint="Acerca la imagen del vídeo o la mueve despacio.">
        <Segmented
          label="Encuadre del vídeo"
          className="w-full [&>button]:flex-1"
          value={first.kenBurns ? 'manual' : 'off'}
          onChange={(m) => edit((p) => setKenBurns(p, first.id, m === 'manual' ? (first.kenBurns ?? DEFAULT_MOVE) : null), { kind: 'update' })}
          options={[
            { value: 'off', label: 'Entero' },
            { value: 'manual', label: 'Acercar o mover' },
          ]}
        />
        {first.kenBurns ? <KenBurnsEditor key={first.id} clip={first} thumbnail={thumb} frameAspect={frameAspect} value={first.kenBurns} onChange={(kb) => edit((p) => setKenBurns(p, first.id, kb), { kind: 'update' })} /> : null}
      </Section>
      {first.hasAudio && !isFrozen(first) ? <VolumeRow key={first.id} value={first.volume ?? 1} onCommit={(v) => edit((p) => mapClip(p, first.id, (c) => ({ ...c, volume: v })), { kind: 'update' })} /> : null}
    </>
  ) : (
    <>
      <Section title="Cuánto dura" hint="Si la fijas, Muninn no la cambia al ajustar el resto.">
        <SecondsLock label="Duración" value={visible} locked={!!first.durationLocked} min={1} max={15} step={0.5} autoValue onCommit={(s) => setLength([first.id], s)} onUnlock={() => setLength([first.id], null)} />
      </Section>
      <Section title="Encuadre" hint="El movimiento lento de cámara sobre la foto.">
        <Segmented
          label="Encuadre"
          className="w-full [&>button]:flex-1"
          value={mode}
          onChange={setMode}
          options={[
            { value: 'auto', label: 'Automático' },
            { value: 'off', label: 'Quieta' },
            { value: 'manual', label: 'A mano' },
          ]}
        />
        {mode === 'auto' ? <p className="text-xs text-muted-foreground">Muninn mueve la cámara hacia las caras y lo más importante.</p> : null}
        {mode === 'manual' && first.kenBurns ? <KenBurnsEditor key={first.id} clip={first} thumbnail={thumb} frameAspect={frameAspect} output={project.output} overlap={Math.max(0, first.duration - visible)} onFitDuration={(s) => setLength([first.id], s)} value={first.kenBurns} onChange={(kb) => edit((p) => setKenBurns(p, first.id, kb), { kind: 'update' })} /> : null}
      </Section>
      <PanoramaSection session={session} clip={first} />
      <LookSection session={session} ids={[first.id]} live={live} part="crop" />
      <FaceBlurSection session={session} clip={first} visible={visible} playhead={null} />
    </>
  );

  const aspect = <LookSection session={session} ids={[first.id]} live={live} part="aspect" />;

  const more = (
    <>
      {isVideo ? null : <LookSection session={session} ids={[first.id]} live={live} part="more" />}
      <PasteSettings session={session} ids={[first.id]} />
      <MiniMapSection session={session} clipId={first.id} />
      {whyBlock}
    </>
  );

  return (
    <TabbedShell
      title={isVideo ? 'Vídeo' : 'Foto'}
      subtitle={`Escena ${index + 1} de ${clips.length}`}
      onClose={onClose}
      tab={tab}
      onTab={setTab}
      tabs={[
        { id: 'basic', label: 'Básico', content: basic },
        { id: 'look', label: 'Aspecto', content: aspect },
        { id: 'more', label: 'Más', content: more },
      ]}
      footer={
        <>
          <Button variant="secondary" className="h-14 min-w-0 flex-1 flex-col gap-1 px-1 text-xs" onClick={() => onAddText(first.id)}>
            <Type /> Añadir texto
          </Button>
          <Button variant="secondary" className="h-14 min-w-0 flex-1 flex-col gap-1 px-1 text-xs" onClick={() => copyClipSettings(first)} data-testid="settings-copy">
            <ClipboardCopy /> Copiar ajustes
          </Button>
          <Button variant="danger" className="h-14 min-w-0 flex-1 flex-col gap-1 px-1 text-xs" onClick={() => onRemove([first.id])} aria-label="Quitar de la película">
            <Trash2 /> Quitar
          </Button>
        </>
      }
    />
  );
}

/** Volume of one video scene: a slider (the old on/off switch could only mute). */
function VolumeRow({ value, onCommit }: { value: number; onCommit: (v: number) => void }): React.JSX.Element {
  const [draft, setDraft] = useState<number | null>(null);
  const shown = draft ?? value;
  return (
    <Section title="Volumen del vídeo" hint="El sonido de esta escena frente a la música.">
      <div className="flex items-center gap-3">
        {shown > 0 ? <Volume2 className="size-4 shrink-0 text-accent-text" /> : <VolumeX className="size-4 shrink-0 text-muted-foreground" />}
        <Slider aria-label="Volumen del vídeo" min={0} max={1} step={0.05} value={[shown]} onValueChange={([v]) => setDraft(v ?? null)} onValueCommit={([v]) => { setDraft(null); if (v !== undefined) { onCommit(v); } }} />
        <span className="w-10 shrink-0 text-right text-sm tabular">{Math.round(shown * 100)} %</span>
      </div>
    </Section>
  );
}

// ---- transitions ----

function TransitionPanel({ session, clipId, onClose }: { session: Session; clipId: string | 'intro'; onClose: () => void }): React.JSX.Element | null {
  const { project, preview, edit } = session;
  const film = project.films[0]!;
  const clips = film.tracks.visual;
  const list = useTransitions();
  const isIntro = clipId === 'intro';
  const index = isIntro ? -1 : clips.findIndex((c) => c.id === clipId);
  const clip = isIntro ? null : clips[index];
  const transition = isIntro ? film.intro?.transition : clip?.transition;
  if (!transition) {
    return null;
  }
  const next = clips[isIntro ? 0 : index + 1];
  const from = isIntro ? clips[0] : clip;
  const style = (['soft', 'travel', 'energetic'].includes(project.style) ? project.style : 'soft') as Style;
  const apply = (change: Partial<typeof transition>): void => {
    edit(
      (p) => {
        if (isIntro) {
          const t = p.films[0]?.intro?.transition;
          return t ? setIntro(p, { transition: { ...t, ...change } }) : p;
        }
        return setTransition(p, clipId, change);
      },
      { kind: 'update' },
    );
  };
  const fromThumb = preview.thumbnails[from?.id ?? ''] ?? null;
  const toThumb = preview.thumbnails[next?.id ?? ''] ?? fromThumb;

  return (
    <Shell title={isIntro ? 'Paso de la portada' : 'Transición'} subtitle={isIntro ? 'De la portada a la primera escena' : `Entre la escena ${index + 1} y la ${index + 2}`} onClose={onClose}>
      <div className="flex items-center gap-2">
        <div className="min-w-0 flex-1">
          <div className="truncate font-medium">{transitionLabel(transition.name)}</div>
          <div className="text-xs text-muted-foreground">{transition.locked ? 'Fijada: se mantiene al variar la película' : 'No está fijada: puede cambiar si pides otra versión.'}</div>
        </div>
        <RandomButton
          onClick={() => {
            const name = randomTransition(list, style, transition.name);
            if (name) {
              apply({ name });
            }
          }}
        />
      </div>
      <Section title="Cuánto dura" hint={transition.duration === 0 ? 'Con 0 segundos es un corte seco.' : undefined}>
        <SecondsLock label="Duración" value={transition.duration} locked={!!transition.locked} min={0} max={3} step={0.1} onCommit={(s) => apply({ duration: s, locked: true })} onUnlock={() => apply({ locked: false })} />
      </Section>
      {isIntro ? null : (
        <Button
          variant="outline"
          className="w-full"
          onClick={() => {
            edit((p) => applyTransitionToAll(p, transition), { kind: 'update' });
            toast.success('Transición puesta en toda la película', { description: `«${transitionLabel(transition.name)}» en todos los pasos entre escenas.`, action: { label: 'Deshacer', onClick: session.undoAction() } });
          }}
        >
          <CopyCheck /> Aplicar a todas
        </Button>
      )}
      <Section title="Elige una">
        {fromThumb && toThumb ? <TransitionPicker current={transition.name} style={style} fromThumb={fromThumb} toThumb={toThumb} onPick={(name) => apply({ name, locked: true })} /> : null}
      </Section>
    </Shell>
  );
}

// ---- intro ----

function IntroPanel({ session, onClose }: { session: Session; onClose: () => void }): React.JSX.Element {
  const film = session.project.films[0]!;
  const intro = film.intro;
  const [place, setPlace] = useState(intro?.place ?? '');
  const [date, setDate] = useState(intro?.date ?? '');
  const timer = React.useRef<number | undefined>(undefined);
  const latest = React.useRef({ place, date });
  latest.current = { place, date };

  const commit = (): void => {
    window.clearTimeout(timer.current);
    const { place: pl, date: da } = latest.current;
    if (pl !== (intro?.place ?? '') || da !== (intro?.date ?? '')) {
      session.edit((p) => setIntro(p, { place: pl, date: da }), { kind: 'update' });
    }
  };
  const later = (): void => {
    window.clearTimeout(timer.current);
    timer.current = window.setTimeout(commit, 700);
  };
  React.useEffect(() => () => window.clearTimeout(timer.current), []);

  return (
    <Shell title="Portada" subtitle="Lo primero que se ve de la película" onClose={onClose}>
      <label className="flex items-center justify-between gap-4">
        <span className="text-sm font-medium">Mostrar la portada</span>
        <Switch checked={intro?.enabled !== false} onCheckedChange={(on) => session.edit((p) => setIntro(p, { enabled: on }), { kind: 'update' })} aria-label="Mostrar la portada" />
      </label>
      <Section title="Lugar" hint="La línea grande.">
        <Input
          className="w-full"
          value={place}
          placeholder="Por ejemplo, Gijón"
          onChange={(e) => {
            setPlace(e.target.value);
            later();
          }}
          onBlur={commit}
          onKeyDown={(e) => e.key === 'Enter' && commit()}
          aria-label="Lugar"
        />
      </Section>
      <Section title="Ideas para el título" hint="Salen del lugar, las fechas y lo que se ve en tus fotos, sin salir de tu equipo.">
        <SuggestBox
          label="Sugerir un título"
          load={async (seed, exclude) => {
            const reply = await suggest(session.project, { kind: 'film', seed, exclude });
            return { options: reply.options ?? [], modelMissing: reply.modelMissing };
          }}
          onPick={(text) => {
            window.clearTimeout(timer.current);
            setPlace(text);
            latest.current = { ...latest.current, place: text };
            session.edit((p) => setIntro(p, { place: text }), { kind: 'update' });
          }}
        />
      </Section>
      <Section title="Fecha" hint="La línea pequeña de debajo.">
        <Input
          className="w-full"
          value={date}
          placeholder="Por ejemplo, agosto de 2025"
          onChange={(e) => {
            setDate(e.target.value);
            later();
          }}
          onBlur={commit}
          onKeyDown={(e) => e.key === 'Enter' && commit()}
          aria-label="Fecha"
        />
      </Section>
      <p className="text-xs text-muted-foreground">Los cambios se ven al instante en la vista previa.</p>
    </Shell>
  );
}

// ---- film settings ----

const STYLE_HINT: Record<Style, string> = {
  soft: 'Transiciones largas y calmadas, para recuerdos.',
  travel: 'Ritmo medio y más variedad, para viajes.',
  energetic: 'Cortes rápidos al compás, para fiestas.',
};

function TimeRow({ label, hint, value, min, max, step, fallback, onChange }: { label: string; hint: string; value: TimeSetting; min: number; max: number; step: number; fallback: number; onChange: (v: TimeSetting) => void }): React.JSX.Element {
  const fixed = value !== 'auto';
  const [draft, setDraft] = useState<number | null>(null);
  const shown = draft ?? (fixed ? value : fallback);
  return (
    <Section title={label} hint={hint}>
      <div className="flex items-center gap-3">
        <Segmented label={label} value={fixed ? 'fixed' : 'auto'} onChange={(v) => onChange(v === 'auto' ? 'auto' : fallback)} options={[{ value: 'auto', label: 'Auto' }, { value: 'fixed', label: 'Fijo' }]} />
        <span className={cn('ml-auto text-sm tabular', fixed ? 'text-foreground' : 'text-muted-foreground')}>{fixed ? `${shown.toFixed(1).replace('.', ',')} s` : ''}</span>
      </div>
      {fixed ? (
        <SecondsLockSlider label={label} value={shown} min={min} max={max} step={step} onDraft={setDraft} onCommit={(v) => { setDraft(null); onChange(v); }} />
      ) : null}
    </Section>
  );
}

function SecondsLockSlider({ label, value, min, max, step, onDraft, onCommit }: { label: string; value: number; min: number; max: number; step: number; onDraft: (v: number) => void; onCommit: (v: number) => void }): React.JSX.Element {
  return <Slider aria-label={label} min={min} max={max} step={step} value={[value]} onValueChange={([v]) => v !== undefined && onDraft(v)} onValueCommit={([v]) => v !== undefined && onCommit(v)} />;
}

const PACE_LABEL: Record<Style, string> = { soft: 'Tranquilo', travel: 'Normal', energetic: 'Animado' };

function seconds(v: TimeSetting): string {
  return v === 'auto' ? 'automático' : `${v.toFixed(1).replace('.', ',')} s`;
}

function SettingsPanel({ session, onClose, onSelect, onVary, projectName, previousVersion, live }: { session: Session; onClose: () => void; onSelect: (s: Selection) => void; onVary: () => void; projectName?: string; previousVersion?: { name: string; onOpen: () => void } | null; live: LiveLook }): React.JSX.Element {
  const { project, edit } = session;
  const film = project.films[0]!;
  const style = (['soft', 'travel', 'energetic'].includes(project.style) ? project.style : 'soft') as Style;
  const timing = film.timing;
  const themes = useThemes();
  const theme = themes.find((t) => t.id === film.theme) ?? null;
  const [confirmVary, setConfirmVary] = useState(false);
  const retime = (change: Partial<typeof timing>): void => {
    const next = { ...timing, ...change };
    edit((p) => setTiming(p, next), { kind: 'retime', timing: next });
  };
  const [prefs] = useTransitionPrefs();
  const preset = film.look?.preset && film.look.preset !== 'none' ? PRESET_BY_ID.get(film.look.preset)?.label : null;
  const portadaOn = !!film.intro && film.intro.enabled !== false;
  return (
    <Shell title="Ajustes de la película" subtitle={projectName || undefined} onClose={onClose}>
      {previousVersion ? (
        <div className="flex items-center gap-2 rounded-lg bg-raised/60 p-2.5" data-testid="previous-version">
          <p className="min-w-0 flex-1 text-xs text-muted-foreground">
            Esta es una versión nueva de <span className="font-medium text-foreground">{previousVersion.name}</span>.
          </p>
          <Button variant="secondary" className="shrink-0" onClick={previousVersion.onOpen}>
            <ArrowLeft /> Volver a la anterior
          </Button>
        </div>
      ) : null}
      <div className="pt-2">
        {themes.length > 0 ? (
          <SummaryFold title="Estilo" summary={theme ? theme.name : 'Automático'}>
            <Section title="Estilo de la película" hint={theme ? theme.blurb : 'Cambia el ritmo, los rótulos y los colores de golpe. Luego lo puedes retocar todo.'}>
              <ThemePicker compact themes={themes} value={film.theme ?? null} onChange={(id) => edit((p) => markTheme(p, id), { kind: 'update', options: { theme: id ?? 'none' } })} />
            </Section>
          </SummaryFold>
        ) : null}
        <SummaryFold title="Ritmo" summary={theme ? `Lo decide el estilo «${theme.name}»` : PACE_LABEL[style]}>
          <Section title="Ritmo" hint={theme ? `Lo decide el estilo «${theme.name}».` : STYLE_HINT[style]}>
            <Segmented
              label="Ritmo"
              className="w-full [&>button]:flex-1"
              value={style}
              onChange={(v) => edit((p) => ({ ...p, style: v }), { kind: 'update', options: { style: v } })}
              options={[
                { value: 'soft', label: 'Tranquilo' },
                { value: 'travel', label: 'Normal' },
                { value: 'energetic', label: 'Animado' },
              ]}
            />
          </Section>
        </SummaryFold>
        <SummaryFold title="Formato" summary={canvasOf(project.output)} testId="fold-canvas">
          <CanvasSection session={session} />
        </SummaryFold>
        <SummaryFold title="Tiempos" summary={`Foto ${seconds(timing.photoSeconds)} · transición ${seconds(timing.transitionSeconds)}`}>
          <TimeRow label="Tiempo por foto" hint="En automático sigue el ritmo de la música." value={timing.photoSeconds} min={1} max={12} step={0.5} fallback={style === 'energetic' ? 3 : style === 'travel' ? 4.5 : 5.5} onChange={(v) => retime({ photoSeconds: v })} />
          <TimeRow label="Tiempo de transición" hint={timing.transitionSeconds === 0 ? 'Con 0 segundos pasa de una foto a otra con un corte seco.' : 'Lo que tarda en pasar de una foto a la siguiente.'} value={timing.transitionSeconds} min={0} max={3} step={0.1} fallback={1} onChange={(v) => retime({ transitionSeconds: v })} />
        </SummaryFold>
        <SummaryFold title="Portada" summary={portadaOn ? 'Con lugar y fecha' : 'Sin portada'}>
          <label className="flex min-h-10 items-center justify-between gap-4">
            <span>
              <span className="block text-sm font-medium">Portada con lugar y fecha</span>
              <Button variant="ghost" className="-ml-3 h-8 text-xs text-accent-text" onClick={() => onSelect({ type: 'intro' })}>
                Editar el texto
              </Button>
            </span>
            <Switch checked={portadaOn} onCheckedChange={(on) => edit((p) => setIntro(p, { enabled: on }), { kind: 'update' })} aria-label="Portada con lugar y fecha" />
          </label>
        </SummaryFold>
        <SummaryFold title="Rótulos y créditos" summary={autoTextSummary(film)}>
          <AutoTextSettings session={session} />
        </SummaryFold>
        <SummaryFold title="Mapa del viaje" summary={mapSummary(film)}>
          <MapStartSettings session={session} />
        </SummaryFold>
        <SummaryFold title="Transiciones al azar" summary={transitionPrefsSummary(prefs.favourite.length, prefs.banned.length)} testId="fold-transition-prefs">
          <TransitionPrefsSection />
        </SummaryFold>
        <SummaryFold title="Aspecto de toda la película" summary={preset ?? (film.look && hasLook(film.look) ? 'Con ajustes' : 'Sin filtro')} testId="fold-look">
          <LookSection session={session} ids={null} live={live} />
        </SummaryFold>
      </div>
      <div className="space-y-2">
        <Button variant="secondary" className="w-full" onClick={() => edit((p) => p, { kind: 'update', options: { shuffleTransitions: Math.floor(Math.random() * 1_000_000) } })}>
          <Shuffle /> Variar las transiciones
        </Button>
        <p className="text-xs text-muted-foreground">Cambia las transiciones que no hayas fijado con el candado.</p>
        <Button variant="secondary" className="w-full" onClick={() => setConfirmVary(true)} data-testid="other-version">
          <FilmIcon /> Otra versión de toda la película
        </Button>
        <p className="text-xs text-muted-foreground">Monta la película otra vez con otras decisiones. La actual no se pierde.</p>
      </div>
      <Dialog open={confirmVary} onOpenChange={setConfirmVary}>
        <DialogContent title="¿Montar otra versión?" description="Muninn montará otra versión. La actual se guarda y podrás volver a ella desde Ajustes.">
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setConfirmVary(false)}>
              Cancelar
            </Button>
            <Button
              variant="primary"
              onClick={() => {
                setConfirmVary(false);
                onVary();
              }}
              data-testid="other-version-confirm"
            >
              Montar otra versión
            </Button>
          </div>
        </DialogContent>
      </Dialog>
    </Shell>
  );
}

export function Inspector({ session, selection, settingsOpen, autoKenBurns, onClose, onSelect, onRemove, onVary, projectName, previousVersion, text, overlay, live }: Props): React.JSX.Element | null {
  if (settingsOpen) {
    return <SettingsPanel session={session} onClose={onClose} onSelect={onSelect} onVary={onVary} projectName={projectName} previousVersion={previousVersion} live={live} />;
  }
  if (selection?.type === 'text') {
    return <TextPanel session={session} id={selection.id} newOnClip={selection.clipId ?? null} onSelect={(id) => onSelect({ type: 'text', id })} onClose={onClose} {...text} />;
  }
  if (selection?.type === 'overlay') {
    if (selection.mode === 'collage') {
      return <CollagePicker session={session} clipIds={selection.clipIds ?? []} onCreated={overlay.onCollageCreated} onClose={onClose} />;
    }
    return <OverlayPanel session={session} id={selection.id} onSelect={(id) => onSelect({ type: 'overlay', id })} onClose={onClose} {...overlay} />;
  }
  if (selection?.type === 'clips') {
    return <ClipPanel session={session} ids={selection.ids} autoKenBurns={autoKenBurns} time={text.time} clipStarts={text.clipStarts} onClose={onClose} onRemove={onRemove} onAddText={(clipId) => onSelect({ type: 'text', id: null, clipId })} live={live} />;
  }
  if (selection?.type === 'transition') {
    return <TransitionPanel session={session} clipId={selection.clipId} onClose={onClose} />;
  }
  if (selection?.type === 'introTransition') {
    return <TransitionPanel session={session} clipId="intro" onClose={onClose} />;
  }
  if (selection?.type === 'intro') {
    return <IntroPanel session={session} onClose={onClose} />;
  }
  return null;
}

export type { Project };

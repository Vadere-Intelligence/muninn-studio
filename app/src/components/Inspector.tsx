import { ArrowLeft, ChevronDown, ClipboardCopy, CopyCheck, Film as FilmIcon, Lightbulb, Maximize2, Music2, Shuffle, Trash2, Type, Volume2, VolumeX, X } from 'lucide-react';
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
import { CanvasSection } from '@/components/inspector/CanvasSection';
import { canvasOf } from '@/lib/canvas';
import { JoinPanorama } from '@/components/inspector/JoinPanorama';
import { FaceBlurSection } from '@/components/inspector/FaceBlurSection';
import { SoundSeparationSection } from '@/components/inspector/SoundSeparationSection';
import { RetouchHistory } from '@/components/inspector/RetouchHistory';
import { LookSection, type LiveLook } from '@/components/inspector/LookSection';
import { copyClipSettings, PasteSettings } from '@/components/inspector/PasteSettings';
import { KenBurnsEditor } from '@/components/inspector/KenBurnsEditor';
import { MOTION_LABEL, MotionSection } from '@/components/inspector/MotionSection';
import { Depth3dIcon, Depth3dSection } from '@/components/inspector/Depth3dSection';
import { PanoramaSection } from '@/components/inspector/PanoramaSection';
import { PairIcon, PairSection, type PairSide } from '@/components/inspector/PairSection';
import { MiniMapSection } from '@/components/map/GpxSection';
import { applyTransitionToAll } from '@/lib/bulk';
import { BulkSections } from '@/components/inspector/BulkSections';
import { MoveToSection } from '@/components/inspector/MoveToSection';
import { Section, SecondsLock, Shell, SummaryFold, TabbedShell, useRememberedTab } from '@/components/inspector/parts';
import { TransitionPrefsSection, transitionPrefsSummary } from '@/components/SettingsPanel';
import { useTransitionPrefs } from '@/lib/transitionPrefs';
import { RandomButton, randomTransition, TransitionPicker, useTransitions } from '@/components/inspector/TransitionPicker';
import { ChaptersSection } from '@/components/inspector/ChaptersSection';
import { TrimEditor } from '@/components/inspector/TrimEditor';
import { BestMoments } from '@/components/inspector/BestMoments';
import { LongVideosSettings, longVideosSummary } from '@/components/inspector/LongVideosSettings';
import { VideoTools } from '@/components/inspector/VideoTools';
import type { Selection } from '@/components/Storyboard';
import { toast } from 'sonner';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import { canEditPhoto } from '@/lib/photoEditor';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Input } from '@/components/ui/input';
import { Segmented } from '@/components/ui/segmented';
import { Skeleton } from '@/components/ui/skeleton';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { musicUnderVideoOf, sceneMusicLevel, setSceneMusicLevel } from '@/lib/audio';
import { friendlyError } from '@/lib/errors';
import { changeProject } from '@/lib/projectWork';
import { coverFallbackTitle, friendlyWhy, transitionLabel, mapClip, sameKenBurns, setIntro, setKenBurns, setTiming, setTransition, visibleSeconds } from '@/lib/edit';
import { useMediaInfo } from '@/lib/hooks';
import { hasLook } from '@/lib/look';
import { markTheme, useThemes } from '@/lib/themes';
import { fileUrl } from '@/lib/rpc';
import { isMotionPhoto, setFilmMotionMode } from '@/lib/motion';
import { applyDepth3d, depth3dAutoOn, depth3dCount } from '@/lib/depth3d';
import { applyPairs, canvasAllowsPairs, closePortraitNeighbours, companionClip, PAIR_MAX_GAP_MINUTES, pairsOn } from '@/lib/pair';
import { WorkingNote } from '@/components/WorkingNote';
import { useEditBusy } from '@/lib/editBusy';
import { StructureSetting } from '@/components/inspector/StructureSetting';
import { structureOn } from '@/lib/structure';
import { isFrozen, offsetInScene, speedOf } from '@/lib/video';
import type { Session } from '@/lib/session';
import type { Film, KenBurns, Project, Style, TimeSetting } from '@/lib/types';
import { durationWords } from '@/components/ExportShell';
import { baseName, clock } from '@/lib/format';
import { runsPastMusic } from '@/lib/fitMusic';
import { cn } from '@/lib/utils';
import { t, useT } from '@/lib/i18n';
import { useModelFeature } from '@/lib/modelFeatures';
import { usePreparedLooks } from '@/lib/preparedLooks';
import { dataLabel } from '@/lib/dataLabels';
import { ModelOffer } from '@/components/ModelOffer';

interface Props {
  session: Session;
  selection: Selection;
  settingsOpen: boolean;
  autoKenBurns: Map<string, KenBurns | null | undefined>;
  onClose: () => void;
  onSelect: (s: Selection) => void;
  onRemove: (ids: string[]) => void;
  /** Takes scenes to another section of the film. */
  onMoveToSection: (section: string, ids: string[]) => void;
  onVary: () => void;
  projectName?: string;
  /** The film this one was made from with «Otra versión», to go back to it. */
  previousVersion?: { name: string; onOpen: () => void } | null;
  /** What the text panel needs from the editor (frame size, playhead, live preview). */
  text: Omit<TextPanelProps, 'session' | 'id' | 'newOnClip' | 'onSelect' | 'onClose'>;
  /** What the overlay panels need from the editor (playhead, live preview). */
  overlay: Omit<OverlayPanelProps, 'session' | 'id' | 'onSelect' | 'onClose'> & { onCollageCreated: (clipId: string) => void };
  live: LiveLook;
  /** Moves the playhead of the film. */
  onSeek: (time: number) => void;
  /** «Editor grande» of a photo scene: opens the big photo editor on it. */
  onOpenPhotoEditor?: (clipId: string) => void;
  /** The inspector is the side panel of the big photo editor: wider, the retouch history in a «Historial» tab of its own, and «Cerrar» closes the editor. */
  photoMode?: boolean;
}

/** A video must be longer than this for «Mejores momentos» to be offered (a few seconds are not worth searching). */
const MIN_BEST_MOMENTS_SOURCE = 10;

const DEFAULT_MOVE: KenBurns = { from: { x: 0, y: 0, w: 1, h: 1 }, to: { x: 0.15, y: 0.15, w: 0.7, h: 0.7 }, easing: 'ease-in-out' };

function Thumb({ src, className }: { src: string | null; className?: string }): React.JSX.Element {
  return <div className={cn('relative aspect-video w-full overflow-hidden rounded-xl bg-raised ring-1 ring-border', className)}>{src ? <img src={fileUrl(src)} alt="" className="size-full object-cover" draggable={false} /> : null}</div>;
}

// ---- clips ----

function ClipPanel({ session, ids, autoKenBurns, time, clipStarts, onClose, onRemove, onMoveToSection, onAddText, live, onSeek, onOpenPhotoEditor, photoMode }: { session: Session; ids: string[]; autoKenBurns: Props['autoKenBurns']; time: number; clipStarts: Map<string, number>; onClose: () => void; onRemove: (ids: string[]) => void; onMoveToSection: Props['onMoveToSection']; onAddText: (clipId: string) => void; live: LiveLook; onSeek: (time: number) => void; onOpenPhotoEditor?: (clipId: string) => void; photoMode?: boolean }): React.JSX.Element | null {
  const { t } = useT();
  const { project, preview, edit } = session;
  const film = project.films[0]!;
  const clips = film.tracks.visual;
  const first = clips.find((c) => c.id === ids[0]);
  const info = useMediaInfo(first?.kind === 'video' && ids.length === 1 ? first.source : null);
  const [picked, setPicked] = useState<{ id: string; mode: 'manual' } | null>(null);
  const [halfPick, setHalfPick] = useState<{ id: string; side: PairSide } | null>(null);
  const [tab, setTab] = useRememberedTab('clip', 'basic');
  usePreparedLooks(ids.length === 1 && first && first.kind !== 'map' && first.kind !== 'collage' ? (preview.thumbnails[first.id] ?? null) : null);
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
    // Sets and indexes: with thousands of scenes selected, includes / indexOf in a loop made this quadratic.
    const picked = new Set(ids);
    const chosenIndexes = clips.flatMap((c, i) => (picked.has(c.id) ? [i] : []));
    const chosen = chosenIndexes.map((i) => clips[i]!);
    const allLocked = chosen.every((c) => c.durationLocked);
    const average = chosenIndexes.reduce((s, i) => s + visibleSeconds(film, i), 0) / chosen.length;
    return (
      <Shell
        title={t('common.scenes', { count: chosen.length })}
        subtitle={t('inspector.clip.sameChanges')}
        onClose={onClose}
        footer={
          <Button variant="danger" className="w-full" onClick={() => onRemove(ids)}>
            <Trash2 /> {t('inspector.clip.removeScenes', { count: chosen.length })}
          </Button>
        }
      >
        <div className="grid grid-cols-4 gap-1.5">
          {chosen.slice(0, 8).map((c) => (
            <Thumb key={c.id} src={preview.thumbnails[c.id] ?? null} className="rounded-md" />
          ))}
        </div>
        <Section title={t('inspector.clip.eachLength')}>
          <SecondsLock label={t('inspector.clip.length')} value={average} locked={allLocked} min={1} max={15} step={0.5} autoLabel={t('inspector.clip.auto')} onCommit={(s) => setLength(chosen.filter((c) => c.kind === 'photo').map((c) => c.id), s)} onUnlock={() => setLength(chosen.map((c) => c.id), null)} />
          <PastMusicNote film={film} />
        </Section>
        <MotionSection session={session} film={film} clips={chosen} />
        <BulkSections session={session} ids={ids} autoKenBurns={autoKenBurns} />
        <LookSection session={session} ids={chosen.filter((c) => c.kind === 'photo').map((c) => c.id)} live={live} />
        <PasteSettings session={session} ids={ids} />
        <JoinPanorama session={session} ids={ids} />
        <MoveToSection session={session} onMove={(section) => onMoveToSection(section, ids)} />
      </Shell>
    );
  }

  const isVideo = first.kind === 'video';
  const visible = visibleSeconds(film, index);
  // A diptych: the framing, the look and the reasons below belong to the photo chosen in the pair section (the right one is edited as a scene of its own).
  const second = first.pair ? companionClip(first) : null;
  const side: PairSide = second && halfPick?.id === first.id ? halfPick.side : 'left';
  const target = side === 'right' && second ? second : first;
  const derived: 'auto' | 'off' | 'manual' = !target.kenBurns ? 'off' : sameKenBurns(target.kenBurns, autoKenBurns.get(target.id)) ? 'auto' : 'manual';
  const mode = first.pair && derived === 'manual' ? 'auto' : picked?.id === target.id ? picked.mode : derived;
  const why = friendlyWhy(target.why ?? [], first.kind === 'video' ? 'video' : 'photo');

  const setMode = (m: 'auto' | 'off' | 'manual'): void => {
    setPicked(m === 'manual' ? { id: target.id, mode: 'manual' } : null);
    if (m === 'manual' && target.kenBurns) {
      return;
    }
    const next = m === 'off' ? null : m === 'auto' ? (autoKenBurns.get(target.id) ?? null) : (target.kenBurns ?? DEFAULT_MOVE);
    edit((p) => setKenBurns(p, target.id, next), { kind: 'update' });
  };
  const pairHalf = (actions: boolean): React.JSX.Element | null => (isVideo ? null : <PairSection session={session} clip={first} index={index} side={side} onSide={(s) => setHalfPick({ id: first.id, side: s })} actions={actions} />);

  const whyBlock = (
    <Collapsible.Root>
      <Collapsible.Trigger className="group flex h-10 w-full items-center justify-between gap-2 rounded-lg px-1 text-sm font-medium hover:text-accent-text">
        <span className="flex items-center gap-2">
          <Lightbulb className="size-4 text-accent-text" /> {isVideo ? t('inspector.clip.whyVideo') : t('inspector.clip.whyPhoto')}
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

  // Each photo of a diptych is framed for half the frame (a little narrower than tall).
  const frameAspect = first.pair ? (project.output.width * 0.496) / project.output.height : project.output.width / project.output.height;
  const thumbTarget = preview.thumbnails[target.id] ?? null;
  const basic = isVideo ? (
    <>
      <Section title={t('inspector.clip.visiblePart')} hint={t('inspector.clip.visiblePartHint')}>
        {info && info.duration > 0 ? (
          <TrimEditor
            source={first.source}
            total={info.duration}
            start={first.in ?? 0}
            length={isFrozen(first) ? Math.min(visible, 1) : visible * speedOf(first)}
            marks={first.chapterMarks ?? undefined}
            onCommit={(start, length) => {
              edit(
                (p) => mapClip(p, first.id, (c) => ({ ...c, in: start, durationLocked: true })),
                { kind: 'update', options: { durations: { [first.id]: isFrozen(first) ? visible : length / speedOf(first) } } },
              );
            }}
          />
        ) : (
          <Skeleton className="h-14" />
        )}
        {info && info.duration > MIN_BEST_MOMENTS_SOURCE && !isFrozen(first) ? <BestMoments key={first.id} session={session} clip={first} film={film} sourceDuration={info.duration} /> : null}
      </Section>
      {/* «I can't hear my video» is the commonest question about a video scene: its sound comes right after what is shown of it */}
      {first.hasAudio && !isFrozen(first) ? (
        <VolumeRow key={first.id} value={first.volume ?? 1} mutedByMuninn={(first.why ?? []).some((w) => /no speech/i.test(w))} onCommit={(v) => edit((p) => mapClip(p, first.id, (c) => ({ ...c, volume: v })), { kind: 'update' })} />
      ) : null}
      <MusicRow key={`music-${first.id}`} own={first.musicUnderVideo ?? null} film={film} value={sceneMusicLevel(film, first)} onChange={(v) => edit((p) => setSceneMusicLevel(p, first.id, v), { kind: 'none' })} />
      <Section title={t('inspector.clip.framing')} hint={t('inspector.clip.videoFramingHint')}>
        <Segmented
          label={t('inspector.clip.videoFramingLabel')}
          className="w-full [&>button]:flex-1"
          value={first.kenBurns ? 'manual' : 'off'}
          onChange={(m) => edit((p) => setKenBurns(p, first.id, m === 'manual' ? (first.kenBurns ?? DEFAULT_MOVE) : null), { kind: 'update' })}
          options={[
            { value: 'off', label: t('inspector.clip.whole') },
            { value: 'manual', label: t('inspector.clip.zoomOrMove') },
          ]}
        />
        {first.kenBurns ? <KenBurnsEditor key={first.id} clip={first} thumbnail={thumb} frameAspect={frameAspect} value={first.kenBurns} onChange={(kb) => edit((p) => setKenBurns(p, first.id, kb), { kind: 'update' })} /> : null}
      </Section>
      <ChaptersSection key={`chapters-${first.id}`} session={session} film={film} clip={first} start={clipStarts.get(first.id) ?? 0} playhead={offsetInScene(time, clipStarts.get(first.id) ?? 0, first.duration)} onSeek={onSeek} />
      <VideoTools
        session={session}
        clip={first}
        visible={visible}
        sourceDuration={info?.duration ?? 0}
        playhead={offsetInScene(time, clipStarts.get(first.id) ?? 0, first.duration)}
      />
      <SoundSeparationSection key={`separate-${first.id}`} session={session} clip={first} />
      <FaceBlurSection session={session} clip={first} visible={visible} playhead={offsetInScene(time, clipStarts.get(first.id) ?? 0, first.duration)} />
    </>
  ) : (
    <>
      {pairHalf(true)}
      <MotionSection session={session} film={film} clips={[first]} />
      <Section title={t('inspector.clip.howLong')} hint={t('inspector.clip.howLongHint')}>
        <SecondsLock label={t('inspector.clip.length')} value={visible} locked={!!first.durationLocked} min={1} max={15} step={0.5} autoValue onCommit={(s) => setLength([first.id], s)} onUnlock={() => setLength([first.id], null)} />
        <PastMusicNote film={film} />
      </Section>
      <Section title={t('inspector.clip.framing')} hint={t('inspector.clip.photoFramingHint')}>
        <Segmented
          label={t('inspector.clip.framing')}
          className="w-full [&>button]:flex-1"
          value={mode}
          onChange={setMode}
          options={[
            { value: 'auto' as const, label: t('inspector.clip.modeAuto') },
            { value: 'off' as const, label: t('inspector.clip.modeStill') },
            // the camera is drawn over the whole frame, and a photo of a diptych only has half of it
            ...(first.pair ? [] : [{ value: 'manual' as const, label: t('inspector.clip.modeManual') }]),
          ]}
        />
        {mode === 'auto' ? <p className="text-xs text-muted-foreground">{t('inspector.clip.autoHint')}</p> : null}
        {mode === 'manual' && target.kenBurns ? <KenBurnsEditor key={target.id} clip={target} thumbnail={thumbTarget} frameAspect={frameAspect} output={project.output} overlap={Math.max(0, first.duration - visible)} onFitDuration={(s) => setLength([first.id], s)} value={target.kenBurns} onChange={(kb) => edit((p) => setKenBurns(p, target.id, kb), { kind: 'update' })} /> : null}
      </Section>
      {first.pair ? null : <PanoramaSection session={session} clip={first} />}
      <Depth3dSection key={`depth3d-${first.id}`} session={session} clip={first} />
      <LookSection key={target.id} session={session} ids={[target.id]} live={live} part="crop" />
      {side === 'right' ? null : <FaceBlurSection session={session} clip={first} visible={visible} playhead={null} />}
    </>
  );

  const aspect = (
    <>
      {pairHalf(false)}
      <LookSection key={target.id} session={session} ids={[target.id]} live={live} part="aspect" />
      {photoMode ? null : <RetouchHistory key={`history-${target.id}`} session={session} sceneId={target.id} live={live} />}
    </>
  );

  const more = (
    <>
      {isVideo ? null : <LookSection key={target.id} session={session} ids={[target.id]} live={live} part="more" />}
      <PasteSettings session={session} ids={[first.id]} />
      <MiniMapSection session={session} clipId={first.id} />
      <MoveToSection session={session} onMove={(section) => onMoveToSection(section, [first.id])} />
      {whyBlock}
    </>
  );

  const bigEditor =
    !photoMode && onOpenPhotoEditor && canEditPhoto(first) ? (
      <Tip label={t('editor.photo.openTip')}>
        <Button variant="secondary" className="h-8 shrink-0 gap-1.5 px-2.5 text-xs" onClick={() => onOpenPhotoEditor(first.id)} data-testid="photo-editor-open">
          <Maximize2 /> {t('editor.photo.openShort')}
        </Button>
      </Tip>
    ) : null;

  return (
    <TabbedShell
      title={isVideo ? t('inspector.clip.video') : t('inspector.clip.photo')}
      subtitle={t('inspector.clip.sceneOf', { index: index + 1, total: clips.length })}
      onClose={onClose}
      action={bigEditor}
      wide={!!photoMode}
      tab={tab}
      onTab={setTab}
      tabs={[
        { id: 'basic', label: t('inspector.clip.tabBasic'), content: basic },
        { id: 'look', label: t('inspector.clip.tabLook'), content: aspect },
        { id: 'more', label: t('inspector.clip.tabMore'), content: more },
        ...(photoMode && !isVideo ? [{ id: 'history', label: t('editor.photo.history'), content: <RetouchHistory key={`history-${target.id}`} session={session} sceneId={target.id} live={live} /> }] : []),
      ]}
      footer={
        photoMode ? undefined : <>
          <Button variant="secondary" className="h-14 min-w-0 flex-1 flex-col gap-1 px-1 text-xs" onClick={() => onAddText(first.id)}>
            <Type /> {t('inspector.clip.addText')}
          </Button>
          <Button variant="secondary" className="h-14 min-w-0 flex-1 flex-col gap-1 px-1 text-xs" onClick={() => copyClipSettings(first)} data-testid="settings-copy">
            <ClipboardCopy /> {t('inspector.clip.copySettings')}
          </Button>
          <Button variant="danger" className="h-14 min-w-0 flex-1 flex-col gap-1 px-1 text-xs" onClick={() => onRemove([first.id])} aria-label={t('inspector.clip.removeFromFilm')}>
            <Trash2 /> {t('inspector.clip.remove')}
          </Button>
        </>
      }
    />
  );
}

/** Volume of one video scene: a slider (the old on/off switch could only mute). */
function VolumeRow({ value, mutedByMuninn = false, onCommit }: { value: number; mutedByMuninn?: boolean; onCommit: (v: number) => void }): React.JSX.Element {
  const { t, f } = useT();
  const [draft, setDraft] = useState<number | null>(null);
  const shown = draft ?? value;
  return (
    <Section title={t('inspector.clip.volume')} hint={t('inspector.clip.volumeHint')}>
      <div className="flex items-center gap-3">
        {shown > 0 ? <Volume2 className="size-4 shrink-0 text-accent-text" /> : <VolumeX className="size-4 shrink-0 text-muted-foreground" />}
        <Slider aria-label={t('inspector.clip.volume')} min={0} max={1} step={0.05} value={[shown]} onValueChange={([v]) => setDraft(v ?? null)} onValueCommit={([v]) => { setDraft(null); if (v !== undefined) { onCommit(v); } }} />
        <span className="w-10 shrink-0 text-right text-sm tabular">{f.percent(shown)}</span>
      </div>
      {mutedByMuninn && shown === 0 ? <p className="text-xs text-muted-foreground" data-testid="video-muted-why">{t('inspector.clip.mutedNoSpeech')}</p> : null}
    </Section>
  );
}

/** Music level while this video scene plays: as in the film, or its own percentage. */
function MusicRow({ own, film, value, onChange }: { own: number | null; film: Film; value: number; onChange: (v: number | null) => void }): React.JSX.Element {
  const { t, f } = useT();
  const [draft, setDraft] = useState<number | null>(null);
  const shown = draft ?? value;
  return (
    <Section title={t('inspector.clip.music')} hint={t('inspector.clip.musicHint')}>
      <Segmented
        label={t('inspector.clip.music')}
        className="w-full [&>button]:flex-1"
        value={own === null ? 'film' : 'own'}
        onChange={(m) => onChange(m === 'film' ? null : musicUnderVideoOf(film))}
        options={[
          { value: 'film', label: t('inspector.clip.musicFilm') },
          { value: 'own', label: t('inspector.clip.musicOwn') },
        ]}
      />
      {own === null ? (
        <p className="text-xs text-muted-foreground">{t('inspector.clip.musicFilmNow', { value: f.percent(value) })}</p>
      ) : (
        <div className="flex items-center gap-3">
          <Music2 className="size-4 shrink-0 text-accent-text" />
          <Slider aria-label={t('inspector.clip.music')} min={0} max={1} step={0.05} value={[shown]} onValueChange={([v]) => setDraft(v ?? null)} onValueCommit={([v]) => { setDraft(null); if (v !== undefined) { onChange(v); } }} />
          <span className="w-10 shrink-0 text-right text-sm tabular">{f.percent(shown)}</span>
        </div>
      )}
    </Section>
  );
}

// ---- transitions ----

function TransitionPanel({ session, clipId, onClose }: { session: Session; clipId: string | 'intro'; onClose: () => void }): React.JSX.Element | null {
  const { t } = useT();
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
          const tr = p.films[0]?.intro?.transition;
          return tr ? setIntro(p, { transition: { ...tr, ...change } }) : p;
        }
        return setTransition(p, clipId, change);
      },
      { kind: 'update' },
    );
  };
  const transitionName = dataLabel('transition', transition.name, transitionLabel(transition.name));
  const fromThumb = preview.thumbnails[from?.id ?? ''] ?? null;
  const toThumb = preview.thumbnails[next?.id ?? ''] ?? fromThumb;

  return (
    <Shell title={isIntro ? t('inspector.transition.introTitle') : t('inspector.transition.title')} subtitle={isIntro ? t('inspector.transition.introSubtitle') : t('inspector.transition.between', { from: index + 1, to: index + 2 })} onClose={onClose}>
      <div className="flex items-center gap-2">
        <div className="min-w-0 flex-1">
          <div className="truncate font-medium">{transitionName}</div>
          <div className="text-xs text-muted-foreground">{transition.locked ? t('inspector.transition.locked') : t('inspector.transition.unlocked')}</div>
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
      <Section title={t('inspector.transition.duration')} hint={transition.duration === 0 ? t('inspector.transition.cut') : undefined}>
        <SecondsLock label={t('inspector.clip.length')} value={transition.duration} locked={!!transition.locked} min={0} max={3} step={0.1} onCommit={(s) => apply({ duration: s, locked: true })} onUnlock={() => apply({ locked: false })} />
      </Section>
      {isIntro ? null : (
        <Button
          variant="outline"
          className="w-full"
          onClick={() => {
            edit((p) => applyTransitionToAll(p, transition), { kind: 'update' });
            toast.success(t('inspector.transition.appliedToAll'), { description: t('inspector.transition.appliedToAllDetail', { name: transitionName }), action: { label: t('common.undo'), onClick: session.undoAction() } });
          }}
        >
          <CopyCheck /> {t('inspector.transition.applyToAll')}
        </Button>
      )}
      <Section title={t('inspector.transition.pickOne')}>
        {fromThumb && toThumb ? <TransitionPicker current={transition.name} style={style} fromThumb={fromThumb} toThumb={toThumb} onPick={(name) => apply({ name, locked: true })} /> : null}
      </Section>
    </Shell>
  );
}

/** «Con las duraciones puestas a mano la película dura 1:06 y la música 0:40…»: said next to the controls that set the lengths. */
function PastMusicNote({ film }: { film: Film }): React.JSX.Element | null {
  const { t } = useT();
  const past = runsPastMusic(film);
  if (!past) {
    return null;
  }
  return (
    <p className="rounded-lg bg-raised p-2.5 text-xs text-muted-foreground" data-testid="past-music" role="status">
      {t('inspector.clip.pastMusic', { film: clock(past.filmSeconds), music: clock(past.musicSeconds), past: durationWords(past.past) })}
    </p>
  );
}

// ---- intro ----

function IntroPanel({ session, onClose }: { session: Session; onClose: () => void }): React.JSX.Element {
  const { t } = useT();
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
    <Shell title={t('inspector.intro.title')} subtitle={t('inspector.intro.subtitle')} onClose={onClose}>
      <label className="flex items-center justify-between gap-4">
        <span className="text-sm font-medium">{t('inspector.intro.show')}</span>
        <Switch checked={intro?.enabled !== false} onCheckedChange={(on) => session.edit((p) => setIntro(p, { enabled: on }), { kind: 'update' })} aria-label={t('inspector.intro.show')} />
      </label>
      <Section title={t('inspector.intro.place')} hint={t('inspector.intro.placeHint')}>
        <Input
          className="w-full"
          value={place}
          // An empty title shows the film's name on the cover (the render draws it), so the field shows that name too.
          placeholder={coverFallbackTitle(film) ?? t('inspector.intro.placePlaceholder')}
          onChange={(e) => {
            setPlace(e.target.value);
            later();
          }}
          onBlur={commit}
          onKeyDown={(e) => e.key === 'Enter' && commit()}
          aria-label={t('inspector.intro.place')}
        />
      </Section>
      <Section title={t('inspector.intro.ideas')} hint={t('inspector.intro.ideasHint')}>
        <SuggestBox
          label={t('inspector.intro.suggest')}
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
      <Section title={t('inspector.intro.date')} hint={t('inspector.intro.dateHint')}>
        <Input
          className="w-full"
          value={date}
          placeholder={t('inspector.intro.datePlaceholder')}
          onChange={(e) => {
            setDate(e.target.value);
            later();
          }}
          onBlur={commit}
          onKeyDown={(e) => e.key === 'Enter' && commit()}
          aria-label={t('inspector.intro.date')}
        />
      </Section>
      <p className="text-xs text-muted-foreground">{t('inspector.intro.liveHint')}</p>
    </Shell>
  );
}

// ---- film settings ----

const styleHint = (style: Style): string => (style === 'soft' ? t('inspector.settings.hintSoft') : style === 'travel' ? t('inspector.settings.hintTravel') : t('inspector.settings.hintEnergetic'));

function TimeRow({ label, hint, value, min, max, step, fallback, onChange }: { label: string; hint: string; value: TimeSetting; min: number; max: number; step: number; fallback: number; onChange: (v: TimeSetting) => void }): React.JSX.Element {
  const { t, f } = useT();
  const fixed = value !== 'auto';
  const [draft, setDraft] = useState<number | null>(null);
  const shown = draft ?? (fixed ? value : fallback);
  return (
    <Section title={label} hint={hint}>
      <div className="flex items-center gap-3">
        <Segmented label={label} value={fixed ? 'fixed' : 'auto'} onChange={(v) => onChange(v === 'auto' ? 'auto' : fallback)} options={[{ value: 'auto', label: t('inspector.settings.auto') }, { value: 'fixed', label: t('inspector.settings.fixed') }]} />
        <span className={cn('ml-auto text-sm tabular', fixed ? 'text-foreground' : 'text-muted-foreground')}>{fixed ? t('common.seconds_short', { value: f.number(shown, 1) }) : ''}</span>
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

/** «Juntar fotos verticales»: the switch of the film. On pairs the portrait photos that belong together; off splits every pair. Only in landscape formats. */
function PairSetting({ session }: { session: Session }): React.JSX.Element {
  const { t } = useT();
  const [busy, setBusy] = useState(false);
  /** Why the switch paired nothing (shown under it until it is switched again). */
  const [none, setNone] = useState<string | null>(null);
  const film = session.project.films[0];
  const allowed = canvasAllowsPairs(session.project);
  const on = allowed && pairsOn(film);
  const pairs = film?.tracks.visual.filter((c) => c.pair).length ?? 0;
  const change = async (enabled: boolean): Promise<void> => {
    if (busy) {
      return;
    }
    setBusy(true);
    setNone(null);
    try {
      const base = session.current();
      const next = await changeProject(session, { title: enabled ? t('inspector.settings.pairsWorking') : t('common.applyingChange') }, (_, notice) =>
        // photos added by hand are looked at now (how alike two are): it can take a while the first time
        applyPairs(base, enabled, (p) => {
          if (p.total > 1) {
            notice.update({ done: p.done, total: p.total, detail: p.current ? baseName(p.current) : null });
          }
        }),
      );
      const made = next.films[0]?.tracks.visual.filter((c) => c.pair).length ?? 0;
      if (enabled && made === 0) {
        // the time and the shape can be checked here; when they are right, the photos did not look like the same moment
        const reason = closePortraitNeighbours(base.films[0]) === 0 ? t('inspector.settings.pairsNoneClose', { minutes: PAIR_MAX_GAP_MINUTES }) : t('inspector.settings.pairsNoneAlike');
        setNone(reason);
        toast(t('inspector.settings.pairsNone'), { description: reason, action: { label: t('common.undo'), onClick: session.undoAction() } });
      } else {
        toast.success(enabled ? t('inspector.settings.pairsOnDone', { count: made }) : t('inspector.settings.pairsOffDone'), { action: { label: t('common.undo'), onClick: session.undoAction() } });
      }
    } catch (e) {
      toast.error(t('inspector.pair.failed'), { description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="space-y-2">
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="flex items-center gap-2 text-sm font-medium">
          <PairIcon className="size-4 text-accent-text" /> {t('inspector.settings.pairsSwitch')}
        </span>
        <Switch checked={on} disabled={!allowed || busy} onCheckedChange={(v) => void change(v)} aria-label={t('inspector.settings.pairsSwitch')} data-testid="pair-switch" />
      </label>
      <p className="text-xs text-muted-foreground">{allowed ? (on ? t('inspector.settings.pairsHintOn', { count: pairs, minutes: PAIR_MAX_GAP_MINUTES }) : t('inspector.settings.pairsHint', { minutes: PAIR_MAX_GAP_MINUTES })) : t('inspector.settings.pairsOnlyWide')}</p>
      {on && pairs === 0 && none ? (
        <p className="rounded-lg bg-raised/60 p-2.5 text-xs" data-testid="pairs-none">
          {none}
        </p>
      ) : null}
    </div>
  );
}

/** «Fotos en 3D automáticas»: the switch of the film. On, the photos with a clear foreground against the background are shown in 3D (never more than one scene in four); off, only the ones chosen automatically go back to flat. */
function Depth3dSetting({ session }: { session: Session }): React.JSX.Element {
  const { t } = useT();
  const [busy, setBusy] = useState(false);
  /** The switch found no photo for 3D: say why and what to do, under it, until it is switched again. */
  const [none, setNone] = useState(false);
  const film = session.project.films[0];
  const on = depth3dAutoOn(film);
  const hasDepth = useModelFeature('depth');
  const count = depth3dCount(film);
  const change = async (enabled: boolean): Promise<void> => {
    if (busy) {
      return;
    }
    setBusy(true);
    setNone(false);
    try {
      const next = await changeProject(session, { title: enabled ? t('inspector.settings.depth3dWorking') : t('common.applyingChange') }, (base) => applyDepth3d(base, enabled));
      const made = depth3dCount(next.films[0]).auto;
      if (enabled && made === 0 && hasDepth !== false) {
        setNone(true);
        toast(t('inspector.settings.depth3dNone'), { description: t('inspector.settings.depth3dNoneHint'), action: { label: t('common.undo'), onClick: session.undoAction() } });
      } else {
        toast.success(enabled ? t('inspector.settings.depth3dOnDone', { count: made }) : t('inspector.settings.depth3dOffDone'), { action: { label: t('common.undo'), onClick: session.undoAction() } });
      }
    } catch (e) {
      toast.error(t('inspector.depth3d.failed'), { description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="space-y-2">
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="flex items-center gap-2 text-sm font-medium">
          <Depth3dIcon className="size-4 text-accent-text" /> {t('inspector.settings.depth3dSwitch')}
        </span>
        <Switch checked={on} disabled={busy} onCheckedChange={(v) => void change(v)} aria-label={t('inspector.settings.depth3dSwitch')} data-testid="depth3d-auto-switch" />
      </label>
      <p className="text-xs text-muted-foreground">{on ? t('inspector.settings.depth3dHintOn', { count: count.auto }) : t('inspector.settings.depth3dHint')}</p>
      {on && none && count.auto === 0 ? (
        <p className="rounded-lg bg-raised/60 p-2.5 text-xs" data-testid="depth3d-none">
          {t('inspector.settings.depth3dNone')} {t('inspector.settings.depth3dNoneHint')}
        </p>
      ) : null}
      {hasDepth === false ? <ModelOffer pack="depth" note={t('inspector.depth3d.noModel')} className="space-y-2 rounded-lg bg-raised p-2.5" /> : null}
    </div>
  );
}

const paceLabel = (style: Style): string => (style === 'soft' ? t('inspector.settings.paceSoft') : style === 'travel' ? t('inspector.settings.paceTravel') : t('inspector.settings.paceEnergetic'));

function SettingsPanel({ session, onClose, onSelect, onVary, projectName, previousVersion, live }: { session: Session; onClose: () => void; onSelect: (s: Selection) => void; onVary: () => void; projectName?: string; previousVersion?: { name: string; onOpen: () => void } | null; live: LiveLook }): React.JSX.Element {
  const { t, f } = useT();
  const seconds = (v: TimeSetting): string => (v === 'auto' ? t('inspector.settings.automatic') : t('common.seconds_short', { value: f.number(v, 1) }));
  const { project, edit } = session;
  const film = project.films[0]!;
  const style = (['soft', 'travel', 'energetic'].includes(project.style) ? project.style : 'soft') as Style;
  const timing = film.timing;
  const themes = useThemes();
  const theme = themes.find((th) => th.id === film.theme) ?? null;
  const [confirmVary, setConfirmVary] = useState(false);
  // a new style or pace re-cuts the whole film (several seconds): said under the control that was touched
  const styleWork = useEditBusy(session.saveState);
  const paceWork = useEditBusy(session.saveState);
  const retime = (change: Partial<typeof timing>): void => {
    const next = { ...timing, ...change };
    edit((p) => setTiming(p, next), { kind: 'retime', timing: next });
  };
  const [prefs] = useTransitionPrefs();
  const presetDef = film.look?.preset && film.look.preset !== 'none' ? PRESET_BY_ID.get(film.look.preset) : null;
  const preset = presetDef && film.look ? dataLabel('preset', film.look.preset!, presetDef.label) : null;
  const portadaOn = !!film.intro && film.intro.enabled !== false;
  return (
    <Shell title={t('inspector.settings.title')} subtitle={projectName || undefined} onClose={onClose}>
      {previousVersion ? (
        <div className="flex items-center gap-2 rounded-lg bg-raised/60 p-2.5" data-testid="previous-version">
          <p className="min-w-0 flex-1 text-xs text-muted-foreground">
            {t('inspector.settings.newVersionOf', { name: '\u0001' }).split('\u0001').flatMap((part, i) => (i === 0 ? [part] : [<span key="name" className="font-medium text-foreground">{previousVersion.name}</span>, part]))}
          </p>
          <Button variant="secondary" className="shrink-0" onClick={previousVersion.onOpen}>
            <ArrowLeft /> {t('inspector.settings.backToPrevious')}
          </Button>
        </div>
      ) : null}
      <div className="pt-2">
        {themes.length > 0 ? (
          <SummaryFold title={t('inspector.settings.style')} summary={theme ? dataLabel('theme', theme.id, theme.name) : t('inspector.clip.modeAuto')}>
            <Section title={t('inspector.settings.styleOfFilm')} hint={theme ? dataLabel('themeBlurb', theme.id, theme.blurb) : t('inspector.settings.styleHint')}>
              <ThemePicker
                compact
                themes={themes}
                value={film.theme ?? null}
                onChange={(id) => {
                  styleWork.start();
                  edit((p) => markTheme(p, id), { kind: 'update', options: { theme: id ?? 'none' } });
                }}
              />
              {styleWork.busy ? <WorkingNote text={t('inspector.settings.styleWorking')} /> : null}
            </Section>
          </SummaryFold>
        ) : null}
        <SummaryFold title={t('inspector.settings.pace')} summary={theme ? t('inspector.settings.decidedByStyleSummary', { name: dataLabel('theme', theme.id, theme.name) }) : paceLabel(style)}>
          <Section title={t('inspector.settings.pace')} hint={theme ? t('inspector.settings.decidedByStyle', { name: dataLabel('theme', theme.id, theme.name) }) : styleHint(style)}>
            <Segmented
              label={t('inspector.settings.pace')}
              className="w-full [&>button]:flex-1"
              value={style}
              onChange={(v) => {
                paceWork.start();
                edit((p) => ({ ...p, style: v }), { kind: 'update', options: { style: v } });
              }}
              options={[
                { value: 'soft', label: paceLabel('soft') },
                { value: 'travel', label: paceLabel('travel') },
                { value: 'energetic', label: paceLabel('energetic') },
              ]}
            />
            {paceWork.busy ? <WorkingNote text={t('inspector.settings.paceWorking')} /> : null}
          </Section>
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.format')} summary={canvasOf(project.output)} testId="fold-canvas">
          <CanvasSection session={session} />
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.pairs')} summary={canvasAllowsPairs(project) && pairsOn(film) ? t('inspector.settings.pairsSummaryOn') : t('inspector.settings.pairsSummaryOff')} testId="fold-pairs">
          <PairSetting session={session} />
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.depth3d')} summary={depth3dAutoOn(film) ? t('inspector.settings.pairsSummaryOn') : t('inspector.settings.pairsSummaryOff')} testId="fold-depth3d">
          <Depth3dSetting session={session} />
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.structure')} summary={structureOn(film) ? t('inspector.settings.structureSummaryOn') : t('inspector.settings.structureSummaryOff')} testId="fold-structure">
          <StructureSetting session={session} />
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.timings')} summary={t('inspector.settings.timingsSummary', { photo: seconds(timing.photoSeconds), transition: seconds(timing.transitionSeconds) })}>
          <TimeRow label={t('inspector.settings.photoTime')} hint={t('inspector.settings.photoTimeHint')} value={timing.photoSeconds} min={1} max={12} step={0.5} fallback={style === 'energetic' ? 3 : style === 'travel' ? 4.5 : 5.5} onChange={(v) => retime({ photoSeconds: v })} />
          <TimeRow label={t('inspector.settings.transitionTime')} hint={timing.transitionSeconds === 0 ? t('inspector.settings.transitionTimeCut') : t('inspector.settings.transitionTimeHint')} value={timing.transitionSeconds} min={0} max={3} step={0.1} fallback={1} onChange={(v) => retime({ transitionSeconds: v })} />
          <PastMusicNote film={film} />
        </SummaryFold>
        <SummaryFold title={t('highlights.settings.title')} summary={longVideosSummary(film)} testId="fold-long-videos">
          <LongVideosSettings session={session} film={film} />
        </SummaryFold>
        {film.tracks.visual.some(isMotionPhoto) ? (
          <SummaryFold title={t('inspector.settings.motionPhotos')} summary={film.motionPhotos && film.motionPhotos !== 'still' ? t(MOTION_LABEL[film.motionPhotos]) : t('settings.motion.still')} testId="fold-motion">
            <Section title={t('inspector.settings.motionPhotos')} hint={t('inspector.settings.motionPhotosHint')}>
              <Segmented
                label={t('inspector.settings.motionPhotos')}
                className="w-full [&>button]:flex-1"
                value={film.motionPhotos ?? 'still'}
                onChange={(m) => edit((p) => setFilmMotionMode(p, m), { kind: 'update' })}
                options={[
                  { value: 'still', label: t('settings.motion.still') },
                  { value: 'motion', label: t('inspector.motion.motion') },
                  { value: 'motion-still', label: t('inspector.motion.motionStill') },
                ]}
              />
            </Section>
          </SummaryFold>
        ) : null}
        <SummaryFold title={t('inspector.settings.cover')} summary={portadaOn ? t('inspector.settings.coverWith') : t('inspector.settings.coverWithout')}>
          {/* the label is only the words: with the button inside, the browser gave the button to the label, and pressing the words opened the text instead of the switch */}
          <div className="flex min-h-10 items-center justify-between gap-4">
            <span>
              <label htmlFor="film-cover" className="block text-sm font-medium">
                {t('inspector.settings.coverPlaceDate')}
              </label>
              <Button variant="ghost" className="-ml-3 h-8 text-xs text-accent-text" onClick={() => onSelect({ type: 'intro' })}>
                {t('inspector.settings.editText')}
              </Button>
            </span>
            <Switch id="film-cover" checked={portadaOn} onCheckedChange={(on) => edit((p) => setIntro(p, { enabled: on }), { kind: 'update' })} aria-label={t('inspector.settings.coverPlaceDate')} />
          </div>
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.titlesCredits')} summary={autoTextSummary(film)}>
          <AutoTextSettings session={session} />
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.tripMap')} summary={mapSummary(film)}>
          <MapStartSettings session={session} />
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.randomTransitions')} summary={transitionPrefsSummary(prefs.favourite.length, prefs.banned.length)} testId="fold-transition-prefs">
          <TransitionPrefsSection />
        </SummaryFold>
        <SummaryFold title={t('inspector.settings.wholeLook')} summary={preset ?? (film.look && hasLook(film.look) ? t('inspector.settings.withAdjustments') : t('inspector.settings.noFilter'))} testId="fold-look">
          <LookSection session={session} ids={null} live={live} />
        </SummaryFold>
      </div>
      <div className="space-y-2">
        <Button variant="secondary" className="w-full" onClick={() => edit((p) => p, { kind: 'update', options: { shuffleTransitions: Math.floor(Math.random() * 1_000_000) } })}>
          <Shuffle /> {t('inspector.settings.varyTransitions')}
        </Button>
        <p className="text-xs text-muted-foreground">{t('inspector.settings.varyTransitionsHint')}</p>
        {/* another version is made from one folder and its songs: it would leave the other sections out */}
        {session.document.films.length > 1 ? null : (
          <>
            <Button variant="secondary" className="w-full" onClick={() => setConfirmVary(true)} data-testid="other-version">
              <FilmIcon /> {t('inspector.settings.otherVersion')}
            </Button>
            <p className="text-xs text-muted-foreground">{t('inspector.settings.otherVersionHint')}</p>
          </>
        )}
      </div>
      <Dialog open={confirmVary} onOpenChange={setConfirmVary}>
        <DialogContent title={t('inspector.settings.confirmTitle')} description={t('inspector.settings.confirmDescription')}>
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setConfirmVary(false)}>
              {t('common.cancel')}
            </Button>
            <Button
              variant="primary"
              onClick={() => {
                setConfirmVary(false);
                onVary();
              }}
              data-testid="other-version-confirm"
            >
              {t('inspector.settings.confirmButton')}
            </Button>
          </div>
        </DialogContent>
      </Dialog>
    </Shell>
  );
}

export function Inspector({ session, selection, settingsOpen, autoKenBurns, onClose, onSelect, onRemove, onMoveToSection, onVary, projectName, previousVersion, text, overlay, live, onSeek, onOpenPhotoEditor, photoMode }: Props): React.JSX.Element | null {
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
    return <ClipPanel session={session} ids={selection.ids} autoKenBurns={autoKenBurns} time={text.time} clipStarts={text.clipStarts} onClose={onClose} onRemove={onRemove} onMoveToSection={onMoveToSection} onAddText={(clipId) => onSelect({ type: 'text', id: null, clipId })} live={live} onSeek={onSeek} onOpenPhotoEditor={onOpenPhotoEditor} photoMode={photoMode} />;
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

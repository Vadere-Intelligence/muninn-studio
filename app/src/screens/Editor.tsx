import { AlertCircle, ArrowLeft, AudioLines, FolderOpen, ImagePlus, Music, Check, ChevronDown, Download, GalleryHorizontal, Images, Layers, Maximize2, MapPin, Pause, Play, Redo2, SlidersHorizontal, Sparkles, Undo2, Volume2, VolumeX, X } from 'lucide-react';
import { ensureFontsFor, readsEverywhere, resolveLook, type PhotoView, type PlanText, type RenderPlan, type TextItem } from 'muninn-renderer';
import * as React from 'react';
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { toast } from 'sonner';
import { AudioLanes } from '@/components/audio/AudioLanes';
import { AudioPanel, type AudioTab, type SoundsRequest } from '@/components/audio/AudioPanel';
import { ExcludedDrawer } from '@/components/ExcludedDrawer';
import { joinPanorama } from '@/components/inspector/JoinPanorama';
import { ExportDialog } from '@/components/ExportDialog';
import { applyCanvas } from '@/components/inspector/CanvasSection';
import { AtTime, PlayTime } from '@/components/AtTime';
import { AddMenu, type AddKind } from '@/components/overlay/AddMenu';
import { SectionTabs } from '@/components/SectionTabs';
import { OverlayLayer } from '@/components/overlay/OverlayLayer';
import { CombinedLane } from '@/components/CombinedLane';
import { FullOverlay } from '@/components/FullOverlay';
import { MissingBanner } from '@/components/MissingBanner';
import { MissingDialog } from '@/components/MissingDialog';
import { Inspector } from '@/components/Inspector';
import { FitToMusic } from '@/components/FitToMusic';
import { LeftOutNotice } from '@/components/LeftOutSongs';
import { MusicLabel, MusicLane } from '@/components/MusicLane';
import { Scrubber } from '@/components/Scrubber';
import { ShortcutsSheet } from '@/components/ShortcutsSheet';
import { TextOverlay } from '@/components/text/TextOverlay';
import { Storyboard, type SceneAction, type Selection } from '@/components/Storyboard';
import { ThemeToggle } from '@/components/ThemeToggle';
import { Timeline, type TimelineHandle } from '@/components/timeline/Timeline';
import { CameraLayer } from '@/components/CameraLayer';
import { PhotoEditorBar } from '@/components/photo/PhotoEditorBar';
import { SplitHandle } from '@/components/photo/SplitHandle';
import { useZoomPan, type ZoomStore } from '@/components/photo/useZoomPan';
import { SharpeningNote } from '@/components/photo/SharpeningNote';
import { ZoomBar } from '@/components/photo/ZoomBar';
import { Button } from '@/components/ui/button';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { Spinner } from '@/components/ui/spinner';
import { ProjectFileButton } from '@/components/project/ProjectFileButton';
import { Tip } from '@/components/ui/tooltip';
import { cueAt, trackOf } from '@/lib/audio';
import { pointsOf, withPoints } from '@/lib/camera';
import { CameraEditContext, type CameraEdit, type CameraTarget } from '@/lib/cameraEdit';
import { canExport, folderSources, isEmptyFilm, takesFolders } from '@/lib/blank';
import { droppedPaths, sortDrop } from '@/lib/drop';
import { listFolder } from '@/lib/media';
import { canSplit, duplicateClips, orderClips, pasteClips, removeClips, renameWithCover, sceneItems, setKenBurns, type SceneItems, splitClip, visibleSeconds, withoutRepeats } from '@/lib/edit';
import { moveSong, neighbourCut, ripple as rippleProject } from '@/lib/timeline';
import { patchText, setMapSettings } from '@/lib/text';
import { companionId } from '@/lib/pair';
import { PreviewFreeze } from '@/lib/previewFreeze';
import { addOverlay, collageSources, overlays as overlayItems, overlayStartSeconds, patchOverlay, removeOverlay, type OverlayItem } from '@/lib/overlay';
import { createOverlay } from '@/lib/overlayActions';
import { baseName, clock, songTitle } from '@/lib/format';
import { f, t, useT } from '@/lib/i18n';
import { friendlyError, isCancelledError } from '@/lib/errors';
import { isCancelled, rpc } from '@/lib/rpc';
import { isTyping, ownsKey } from '@/lib/keys';
import { fullPlaylist } from '@/lib/fillMusic';
import { otherNotices, photosFollowSongs, photosHaveNewLengths, voicesAtOnce } from '@/lib/musicNotices';
import { changeMusic as changeMusicOf, followSong, NEW_MUSIC_FITTED, notPlayed, withAdded, withNotPlayed, type NotPlayed } from '@/lib/musicEdit';
import { stopSongPreview } from '@/lib/songPreview';
import { useJobsGlance } from '@/lib/jobs';
import { filmChapters } from '@/lib/chapters';
import { chapterAt, createClock, sceneAt, useClockValue } from '@/lib/playhead';
import { mergeMissing, moveScenes, sectionName } from '@/lib/sections';
import { useSession, type SaveState, type Session } from '@/lib/session';
import { callWorking } from '@/lib/workingCall';
import { useStable } from '@/lib/stable';
import { autoTrimAdded } from '@/lib/highlights';
import type { Theme } from '@/lib/theme';
import type { AddMediaReply, Clip, KenBurns, Loaded, Project, ProjectReply, Rect, RelinkDoubt, Song, SongInfo } from '@/lib/types';
import { cn } from '@/lib/utils';
import { runWorking } from '@/lib/working';
import { noticeMustStay } from '@/lib/projectFile';
import { wholeShare } from '@/lib/photoView';
import { drawnByParts, naturalWidthOf, PhotoZoom } from '@/player/PhotoZoom';
import { placeCanvas } from '@/player/placeCanvas';
import { currentDetail, type DetailPicture, detailRequestKey, seekFilm, withNewLook } from '@/lib/detailPreview';
import { canEditPhoto, DETAIL_MAX_WIDTH, detailWidth, neighbourPhoto, sceneIdFromTarget } from '@/lib/photoEditor';
import { useSplitView } from '@/lib/splitView';
import { drawnBySoftware, prepareTiles } from '@/lib/lookPreview';
import { stepFrameTime } from '@/player/frames';
import { Player, PreviewSurface, type PlayerStats } from '@/player/Player';

interface Props {
  loaded: Loaded;
  theme: Theme;
  toggleTheme: () => void;
  onHome: () => void;
  onVary: () => void;
  canVary: boolean;
  /** The film this one was made from with «Otra versión» (Ajustes offers the way back). */
  previousVersion?: { name: string; onOpen: () => void } | null;
  onSaved: (path: string, name: string) => void;
  openExport: boolean;
  onExportOpenChange: (open: boolean) => void;
  /** Closes the film and opens it again (the way out when the preview cannot come back); null while it has never been saved. */
  onReopen?: (() => void) | null;
  /** Opens another project file (a `.muninn` dropped on the editor); this one is saved first. */
  onOpenProject?: ((path: string) => void) | null;
  /** «+ Sección»: chooses the photos, music and style of another part of this film, called `name` (it is saved first). */
  onAddSection: (name: string) => void;
}

/** What goes on being the same when another section comes on screen; everything else in the editor starts again with it. */
interface Shared {
  session: Session;
  /** Fired when the editor goes away: an automatic trim still searching stops (and cancels its calls) instead of editing a project nobody has open. */
  closing: React.RefObject<AbortController | null>;
  /** The files of the whole film that are not where they were. */
  missing: string[];
  setMissing: React.Dispatch<React.SetStateAction<string[]>>;
  /** Scenes copied in a section can be pasted in another. */
  clipboard: React.RefObject<{ clips: Clip[]; items: SceneItems }>;
  mutedRef: React.RefObject<boolean>;
}

declare global {
  interface Window {
    __muninn?: { debug?: () => unknown; stats: () => PlayerStats | null; seek: (t: number) => void; play: () => void; pause: () => void; time: () => number; duration: () => number; plan?: () => unknown };
  }
}

/** Largest box of the given aspect ratio that fits the element (so the preview never squashes when the side panel opens). */
function useFit(aspect: number): { ref: React.RefObject<HTMLDivElement | null>; width: number; height: number } {
  const ref = useRef<HTMLDivElement>(null);
  const [box, setBox] = useState({ w: 0, h: 0 });
  useEffect(() => {
    const el = ref.current;
    if (!el) {
      return;
    }
    const ro = new ResizeObserver(() => setBox({ w: el.clientWidth, h: el.clientHeight }));
    ro.observe(el);
    setBox({ w: el.clientWidth, h: el.clientHeight });
    return () => ro.disconnect();
  }, []);
  const width = Math.max(0, Math.min(box.w, box.h * aspect));
  return { ref, width, height: width / aspect };
}

function SaveBadge({ state, audioUpdating, photosProcessing }: { state: SaveState; audioUpdating: boolean; photosProcessing: number }): React.JSX.Element {
  const { t } = useT();
  const info =
    state === 'saved' && photosProcessing > 0
      ? { icon: <Spinner className="size-3.5" />, text: t('editor.saveBadge.processing'), tone: 'text-muted-foreground' }
      : state === 'saved' && audioUpdating
      ? { icon: <Spinner className="size-3.5" />, text: t('editor.saveBadge.updatingMusic'), tone: 'text-muted-foreground' }
      : state === 'saved'
      ? { icon: <Check className="size-3.5" />, text: t('editor.saveBadge.saved'), tone: 'text-muted-foreground' }
      : state === 'error'
        ? { icon: <AlertCircle className="size-3.5" />, text: t('editor.saveBadge.unsaved'), tone: 'text-destructive' }
        : { icon: <Spinner className="size-3.5" />, text: state === 'saving' ? t('editor.saveBadge.saving') : t('editor.saveBadge.updating'), tone: 'text-muted-foreground' };
  return (
    <span role="status" aria-live="polite" className={cn('flex w-[150px] shrink-0 items-center gap-1.5 whitespace-nowrap text-xs transition-colors', info.tone)}>
      {info.icon}
      {info.text}
    </span>
  );
}

function TitleEditor({ name, onRename }: { name: string; onRename: (name: string) => void }): React.JSX.Element {
  const { t } = useT();
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState(name);
  useEffect(() => setDraft(name), [name]);
  const finish = (): void => {
    setEditing(false);
    if (draft.trim() && draft.trim() !== name) {
      onRename(draft.trim());
    } else {
      setDraft(name);
    }
  };
  if (editing) {
    return (
      <input
        autoFocus
        value={draft}
        aria-label={t('editor.title.label')}
        onChange={(e) => setDraft(e.target.value)}
        onBlur={finish}
        onFocus={(e) => e.currentTarget.select()}
        onKeyDown={(e) => {
          if (e.key === 'Enter') {
            finish();
          } else if (e.key === 'Escape') {
            setDraft(name);
            setEditing(false);
          }
        }}
        className="h-10 w-[min(480px,38vw)] select-text rounded-lg border border-accent bg-raised px-3 font-display text-xl font-semibold tracking-tight text-foreground"
      />
    );
  }
  return (
    <Tip label={t('editor.title.rename', { name })}>
      <button type="button" onClick={() => setEditing(true)} className="h-10 min-w-0 max-w-[min(480px,38vw)] truncate rounded-lg px-3 text-left font-display text-xl font-semibold tracking-tight transition-colors hover:bg-raised" aria-label={t('editor.title.aria', { name })}>
        {name}
      </button>
    </Tip>
  );
}

type EditMode = 'board' | 'timeline';

function readPref(key: string, fallback: string): string {
  try {
    return window.localStorage.getItem(key) ?? fallback;
  } catch {
    return fallback;
  }
}

function writePref(key: string, value: string): void {
  try {
    window.localStorage.setItem(key, value);
  } catch {
    // Storage blocked: the choice is simply not remembered.
  }
}

function MuteButton({ muted, onClick }: { muted: boolean; onClick: () => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <Tip label={muted ? t('editor.preview.unmute') : t('editor.preview.mute')}>
      <Button variant="ghost" size="icon" className="size-8 shrink-0" onClick={onClick} aria-pressed={muted} aria-label={muted ? t('editor.fullOverlay.unmute') : t('editor.fullOverlay.mute')}>
        {muted ? <VolumeX /> : <Volume2 />}
      </Button>
    </Tip>
  );
}

/** Switch between the storyboard (the simple default) and the multitrack timeline. */
function ModeToggle({ mode, onChange }: { mode: EditMode; onChange: (m: EditMode) => void }): React.JSX.Element {
  const { t } = useT();
  const item = (value: EditMode, label: string): React.JSX.Element => (
    <button type="button" role="tab" aria-selected={mode === value} onClick={() => onChange(value)} className={cn('h-7 rounded-md px-2.5 text-xs font-medium transition-colors', mode === value ? 'bg-surface text-foreground shadow-sm' : 'text-muted-foreground hover:text-foreground')}>
      {label}
    </button>
  );
  return (
    <div role="tablist" aria-label={t('editor.mode.label')} className="inline-flex h-8 shrink-0 items-center gap-0.5 rounded-lg bg-raised p-0.5">
      {item('board', t('editor.mode.board'))}
      {item('timeline', t('editor.mode.timeline'))}
    </div>
  );
}

const NO_PLACES: Record<string, string> = {};
const NO_DOUBTS: Record<string, RelinkDoubt> = {};

/** True while the window is narrower than the given width (CSS pixels). */
function useNarrow(width: number): boolean {
  const query = `(max-width: ${width - 1}px)`;
  const [narrow, setNarrow] = useState(() => window.matchMedia(query).matches);
  useEffect(() => {
    const m = window.matchMedia(query);
    const on = (): void => setNarrow(m.matches);
    on();
    m.addEventListener('change', on);
    return () => m.removeEventListener('change', on);
  }, [query]);
  return narrow;
}

/** A button of the header: icon and name, or only the icon (with the name as accessible name) when the window is narrow. The tooltip always starts with the name. */
function HeaderButton({ label, ariaLabel, tip, shortcut, icon, narrow, tight = false, pressed, variant = 'outline', badge, onClick }: { label: string; /** The accessible name when it says more than the label (a count). */ ariaLabel?: string; tip?: string; shortcut?: string; icon: React.ReactNode; narrow: boolean; tight?: boolean; pressed?: boolean; variant?: 'outline' | 'primary'; badge?: React.ReactNode; onClick: () => void }): React.JSX.Element {
  const { t } = useT();
  const iconOnly = narrow && variant !== 'primary';
  return (
    <Tip label={tip ? t('editor.header.tipNamed', { name: label, tip }) : label} shortcut={shortcut}>
      <Button variant={variant} size={iconOnly ? 'icon' : 'default'} aria-label={ariaLabel ?? label} aria-pressed={pressed} className={cn('relative', tight && !iconOnly && 'px-3', pressed && 'border-accent text-accent-text')} onClick={onClick}>
        {icon}
        {iconOnly ? null : label}
        {badge}
      </Button>
    </Tip>
  );
}

/** The film that is open: its session, and the editor of the section on screen (a new one for each section, so nothing of one is left over in another). */
export function Editor(props: Props): React.JSX.Element {
  const { loaded, onSaved } = props;
  const session = useSession(loaded, onSaved);
  const closing = useRef<AbortController | null>(null);
  useEffect(() => {
    const controller = new AbortController();
    closing.current = controller;
    return () => controller.abort();
  }, []);
  const [missing, setMissing] = useState<string[]>(() => loaded.missing ?? loaded.preview.missing ?? []);
  const clipboard = useRef<Shared['clipboard']['current']>({ clips: [], items: { texts: [], overlays: [] } });
  const mutedRef = useRef(false);
  // what is told once when a film opens is not told again with every section
  const first = useRef(session.section);
  const left = useRef(false);
  left.current ||= session.section !== first.current;
  const told = useMemo<Loaded>(() => ({ ...loaded, request: null, skipped: [], missing: [], notice: null, recoveredFrom: null }), [loaded]);
  return <SectionEditor key={session.section} {...props} loaded={left.current ? told : loaded} session={session} closing={closing} missing={missing} setMissing={setMissing} clipboard={clipboard} mutedRef={mutedRef} />;
}

function SectionEditor({ loaded, theme, toggleTheme, onHome, onVary, canVary, previousVersion, openExport, onExportOpenChange, onReopen = null, onOpenProject = null, onAddSection, session, closing, missing, setMissing, clipboard, mutedRef }: Props & Shared): React.JSX.Element {
  const { locale } = useT();
  const { project, preview } = session;
  const film = project.films[0]!;
  const plan = preview.plan;
  // The big photo editor draws its photo alone at the size it is looked at (`preview.detail`), not the film's 960 px preview stretched (R1-3).
  // Only with the preview it was made from: right after an edit the film's preview (with the change) shows until the new detail comes (R2-2).
  const [detail, setDetail] = useState<DetailPicture<RenderPlan> | null>(null);
  const [photoEdit, setPhotoEdit] = useState<string | null>(null);
  const shownPlan = useMemo(() => currentDetail(detail, photoEdit, session.version) ?? withNewLook(detail, photoEdit, plan) ?? plan, [detail, photoEdit, session.version, plan]);
  // the canvas and its graphics context outlive the players (one per plan drawn): only a lost context gets a new canvas (R2-1)
  const surfaceRef = useRef<PreviewSurface | null>(null);
  const lastPlayer = useRef<Player | null>(null);
  /** The mask overlay, divider and step compared shown over the preview (kept here so a new player gets them too). */
  const developView = useRef<Parameters<Player['setDevelopView']>[0]>({});
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const glowRef = useRef<HTMLCanvasElement>(null);
  const playerRef = useRef<Player | null>(null);
  const timeRef = useRef(0);
  const audioRef = useRef<string | null>(preview.audio);
  const rangeEnd = useRef<number | null>(null);
  // the playhead lives outside React state: while the film plays only the parts that draw it are drawn again (lib/playhead.ts)
  const [playhead] = useState(createClock);
  const setTime = playhead.set;
  const [playing, setPlaying] = useState(false);
  // the film and a song being listened to are never heard together
  useEffect(() => {
    if (playing) {
      stopSongPreview();
    }
  }, [playing]);
  const [hasPlayed, setHasPlayed] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [selection, setSelection] = useState<Selection>(null);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [excludedOpen, setExcludedOpen] = useState(false);
  const [audioOpen, setAudioOpen] = useState(false);
  const [audioTab, setAudioTab] = useState<AudioTab>('voice');
  const [audioClip, setAudioClip] = useState<string | null>(null);
  const [soundsRequest, setSoundsRequest] = useState<SoundsRequest | null>(null);
  const [dropping, setDropping] = useState(false);
  const [textRevision, setTextRevision] = useState(0);
  const [editingEnd, setEditingEnd] = useState(false);
  const [mapOffer, setMapOffer] = useState<{ places: string[]; km: number } | null>(null);
  const [offerDismissed, setOfferDismissed] = useState(false);
  const [panoOffer, setPanoOffer] = useState<string[] | null>(null);
  const [panoSkipped, setPanoSkipped] = useState<string[]>([]);
  // A film that was just made opens with its premiere (full window); one that was opened from disk goes straight to the editor.
  const emptyFilm = isEmptyFilm(project);
  const [isNewFilm] = useState(() => loaded.path === null && loaded.request !== null);
  const [view, setView] = useState<'normal' | 'full' | 'premiere'>(isNewFilm ? 'premiere' : 'normal');
  const [muted, setMuted] = useState(() => mutedRef.current);
  const [shortcutsOpen, setShortcutsOpen] = useState(false);
  const [mediaTotal, setMediaTotal] = useState(() => loaded.mediaTotal ?? 0);
  // a film that opens without some of its files says so in a dialog (after the one about its file, if there is one); the bar stays for later
  const [missingOpen, setMissingOpen] = useState(() => (loaded.missing ?? []).length > 0);
  const [lastSearch, setLastSearch] = useState<{ found: number; doubts: Record<string, RelinkDoubt> } | null>(null);
  const [relinkBusy, setRelinkBusy] = useState(false);
  const [canRelink, setCanRelink] = useState(true);
  const [lanesOpen, setLanesOpen] = useState(false);
  const [inlineSeen, setInlineSeen] = useState<string[]>([]);
  // Under 1400 px the less used buttons of the header keep only their icon; the ones used while editing keep their names down to 1100 px.
  const narrow = useNarrow(1400);
  const cramped = useNarrow(1180);
  // not `useJobs`: that draws the whole editor again with every step of the job that runs
  const { active: queued } = useJobsGlance();
  const planRef = useRef(plan);
  planRef.current = plan;
  const projectRef = useRef(project);
  projectRef.current = project;
  const pendingReveal = useRef<{ kind: 'text' | 'overlay'; id: string; at: number } | null>(null);
  const pendingMap = useRef<number | null>(null);
  const pendingCollage = useRef<{ id: string; at: number } | null>(null);
  const undoToast = useRef<{ id: string | number; project: Project | null } | null>(null);
  const premiereStarted = useRef(false);
  const [mode, setModeState] = useState<EditMode>(() => (readPref('muninn.editMode', 'board') === 'timeline' ? 'timeline' : 'board'));
  const [rippleOn, setRippleOnState] = useState(() => readPref('muninn.ripple', 'on') !== 'off');
  const timelineRef = useRef<TimelineHandle>(null);
  const jumpStep = useRef({ at: 0, step: 1 });
  const setMode = useCallback((m: EditMode) => {
    setModeState(m);
    writePref('muninn.editMode', m);
  }, []);
  const setRippleOn = useCallback((on: boolean) => {
    setRippleOnState(on);
    writePref('muninn.ripple', on ? 'on' : 'off');
  }, []);
  const lastGlow = useRef(0);
  // The last good frame stays over the preview while a new one is built after an edit (no black flash; see previewFreeze.ts).
  const freezeRef = useRef<HTMLCanvasElement>(null);
  // Zoomed into a photo, the canvas holds only the part on screen; the whole frame, as it was last drawn, stays behind it.
  const behindRef = useRef<HTMLCanvasElement>(null);
  const [sharpening, setSharpening] = useState(false);
  const photoStore = useRef<ZoomStore | null>(null);
  /** The part of the frame that the canvas and the frame kept over it hold. */
  const keptPart = useRef<PhotoView | null>(null);
  /** Moves the canvases with the zoom of the big editor (they are not in the box that scales: see `placeCanvas`). */
  const placeCanvases = useCallback(() => {
    const zoom = photoEditing.current ? (photoStore.current?.get() ?? null) : null;
    for (const [c, part] of [[behindRef.current, null], [canvasRef.current, drawnPart.current], [freezeRef.current, keptPart.current]] as const) {
      if (c) {
        placeCanvas(c, part, zoom);
      }
    }
  }, []);
  const drawnPart = useRef<PhotoView | null>(null);
  const photoParts = useRef<PhotoZoom | null>(null);
  useLayoutEffect(() => {
    const parts = new PhotoZoom(setSharpening, drawnBySoftware);
    photoParts.current = parts;
    return () => {
      parts.dispose();
      photoParts.current = null;
    };
  }, []);
  const freeze = useRef(new PreviewFreeze());
  const [frozen, setFrozen] = useState(false);
  const lastTick = useRef(0);
  const autoKenBurns = useRef(new Map<string, KenBurns | null | undefined>());
  const pairedBefore = useRef(new Map<string, boolean>());
  for (const c of film.tracks.visual) {
    // joining a scene with the next one or splitting a diptych frames the photo again (for half a frame or the whole one): that is its new automatic move
    if (!autoKenBurns.current.has(c.id) || pairedBefore.current.get(c.id) !== !!c.pair) {
      autoKenBurns.current.set(c.id, c.kenBurns ?? null);
    }
    pairedBefore.current.set(c.id, !!c.pair);
    // the right photo of a diptych is framed like a scene of its own
    if (c.pair && !autoKenBurns.current.has(companionId(c.id))) {
      autoKenBurns.current.set(companionId(c.id), c.pair.kenBurns ?? null);
    }
  }

  const fps = plan.fps.num / plan.fps.den;
  // Camera path being edited on the preview: the picture is shown whole with the frames of the points over it, until play is pressed.
  const [cameraTarget, setCameraTarget] = useState<CameraTarget | null>(null);
  const [cameraPlayed, setCameraPlayed] = useState(false);
  const cameraNonce = useRef(0);
  const setCamera = useCallback((clipId: string | null, index = 0) => {
    if (!clipId) {
      setCameraTarget(null);
      return;
    }
    cameraNonce.current += 1;
    setCameraPlayed(false);
    setCameraTarget({ clipId, index, nonce: cameraNonce.current });
  }, []);
  // In the big photo editor the photo stays whole with its camera points: a panel letting go of the camera (another tab) keeps it on the photo.
  const photoEditing = useRef<string | null>(null);
  const keepCameraOnPhoto = useCallback((clipId: string | null, index?: number) => setCamera(clipId ?? photoEditing.current, index), [setCamera]);
  const cameraEdit = useMemo<CameraEdit>(() => ({ target: cameraTarget, setTarget: keepCameraOnPhoto }), [cameraTarget, keepCameraOnPhoto]);
  const duration = plan.totalFrames / fps;
  const fit = useFit(plan.width / plan.height);
  const panelOpen = settingsOpen || selection !== null || audioOpen;

  const version = session.version;
  // The graphics card can drop the preview's drawing context (driver reset, suspend, too many contexts): the player is rebuilt on a new canvas.
  const [glEpoch, setGlEpoch] = useState(0);
  const [glLost, setGlLost] = useState<'recovering' | 'failed' | null>(null);
  const lostAt = useRef(0);
  // The film was playing when the card dropped the preview: it goes on from there when the preview is back, and meanwhile it has not ended.
  const [resuming, setResumingState] = useState(false);
  const resumeRef = useRef(false);
  const setResume = useCallback((on: boolean) => {
    resumeRef.current = on;
    setResumingState(on);
  }, []);
  const firstPlayer = useRef(true);
  // After a retry that did not help, the panel says the last way out (the graphics driver may refuse a new preview until Muninn starts again).
  const [retried, setRetried] = useState(false);
  // The last way out: Muninn starts again (the graphics driver gives a fresh process a new preview). The restart does not ask, so the film
  // is written first; if it cannot be saved the restart does not happen (the save error is already on screen).
  const [restarting, setRestarting] = useState(false);
  const restartMuninn = useCallback(async () => {
    setRestarting(true);
    if (await session.flush()) {
      await window.muninn.restart();
    } else {
      setRestarting(false);
    }
  }, [session]);
  const retryPreview = useCallback(() => {
    setRetried(true);
    lostAt.current = 0;
    setError(null);
    setGlLost(null);
    setGlEpoch((n) => n + 1);
  }, []);
  // Getting the preview back has a limit: after it the person gets a way out instead of a spinner that never ends.
  useEffect(() => {
    if (glLost !== 'recovering') {
      return;
    }
    const timer = window.setTimeout(() => setGlLost((g) => (g === 'recovering' ? 'failed' : g)), 10000);
    return () => window.clearTimeout(timer);
  }, [glLost, glEpoch]);
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) {
      return;
    }
    let player: Player;
    let isPlaying = false;
    // the photo alone of the big editor: no sound, and the playhead of the film stays where it was
    const alone = shownPlan !== plan;
    try {
      if (surfaceRef.current?.canvas !== canvas) {
        surfaceRef.current = new PreviewSurface(canvas);
        lastPlayer.current = null;
      }
      const surface = surfaceRef.current;
      player = new Player(surface, shownPlan, alone ? null : audioRef.current, {
        onError: (e) => {
          setError(e instanceof Error ? e.message : String(e));
          setGlLost((g) => (g === 'recovering' ? 'failed' : g));
        },
        onContextLost: (wasPlaying) => {
          setResume(wasPlaying);
          freeze.current.reset();
          setFrozen(false);
          const now = performance.now();
          const twice = lostAt.current > 0 && now - lostAt.current < 15000;
          lostAt.current = now;
          setPlaying(false);
          if (twice) {
            setGlLost('failed');
            return;
          }
          setGlLost('recovering');
          window.setTimeout(() => setGlEpoch((n) => n + 1), 300);
        },
        onTick: (t, p) => {
          if (alone) {
            return;
          }
          const now = performance.now();
          timeRef.current = t;
          if (rangeEnd.current !== null && t >= rangeEnd.current) {
            rangeEnd.current = null;
            player.pause();
          }
          if (now - lastTick.current > 40 || !p) {
            lastTick.current = now;
            setTime(t);
          }
          isPlaying = p;
          setPlaying((prev) => (prev === p ? prev : p));
          if (p) {
            setHasPlayed(true);
            setResume(false);
          }
        },
        onWhole: () => {
          const behind = behindRef.current;
          if (behind && photoEditing.current) {
            if (behind.width !== canvas.width || behind.height !== canvas.height) {
              behind.width = canvas.width;
              behind.height = canvas.height;
            }
            behind.getContext('2d')?.drawImage(canvas, 0, 0);
          }
        },
        onPart: (part) => {
          drawnPart.current = part;
          placeCanvases();
        },
        onFrame: (frame) => {
          prepareTiles(surface.gl);
          const glow = glowRef.current;
          const now = performance.now();
          if (glow && (now - lastGlow.current > 220 || frame === 0)) {
            lastGlow.current = now;
            glow.getContext('2d')?.drawImage(canvas, 0, 0, glow.width, glow.height);
          }
          // a new preview's first frame takes the kept one away; then this frame is kept for the next edit
          if (freeze.current.drawn()) {
            setFrozen(false);
          }
          const still = freezeRef.current;
          if (still && freeze.current.shouldCapture(now, isPlaying)) {
            if (still.width !== canvas.width || still.height !== canvas.height) {
              still.width = canvas.width;
              still.height = canvas.height;
            }
            keptPart.current = drawnPart.current;
            placeCanvases();
            still.getContext('2d')?.drawImage(canvas, 0, 0);
            freeze.current.markCaptured(now);
          }
        },
      }, lastPlayer.current);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      // a preview that cannot be rebuilt after a loss is not «recovering» any more
      setGlLost((g) => (g === 'recovering' ? 'failed' : g));
      return;
    }
    playerRef.current = player;
    lastPlayer.current = player;
    player.setMuted(mutedRef.current);
    player.setDevelopView(developView.current);
    photoParts.current?.attach(player, surfaceRef.current?.gl ?? null, alone);
    if (!freeze.current.planReady(shownPlan.clips.length)) {
      setFrozen(false);
    }
    setError(null);
    // a preview that came back (also after the panel gave up on it) hides the panel
    setGlLost(null);
    // First time: start on a frame with something to see (the very first one is the fade from black). After an edit: stay where the playhead was.
    player.seek(alone ? player.duration / 2 : firstPlayer.current ? Math.min(1.6, player.duration / 2) : Math.min(timeRef.current, player.duration - 0.05));
    firstPlayer.current = false;
    if (resumeRef.current && !alone) {
      player.play();
    }
    // Hooks for the e2e battery and the review scripts only (see `debugHooks` in the preload).
    const hooks = window.muninn.debugHooks
      ? {
          stats: () => player.stats,
          seek: (t: number) => player.seek(t),
          play: () => player.play(),
          pause: () => player.pause(),
          time: () => player.currentTime,
          duration: () => player.duration,
          debug: () => player.debugState(),
          part: () => drawnPart.current,
          plan: () => plan,
        }
      : null;
    if (hooks) {
      window.__muninn = hooks;
    }
    return () => {
      // the next preview starts empty: the last frame stays on screen until it draws
      if (freeze.current.replace(performance.now())) {
        setFrozen(true);
      }
      player.dispose();
      playerRef.current = null;
      photoParts.current?.attach(null, surfaceRef.current?.gl ?? null);
      if (hooks && window.__muninn === hooks) {
        delete window.__muninn;
      }
    };
  }, [plan, shownPlan, version, glEpoch]);

  // The graphics context goes back when its canvas does: the editor closes, or a lost context gets a new canvas.
  useEffect(() => {
    const canvas = canvasRef.current;
    return () => {
      const surface = surfaceRef.current;
      window.setTimeout(() => {
        if (surface && surface.canvas === canvas && !canvas.isConnected) {
          surface.dispose();
        }
      }, 0);
    };
  }, [glEpoch]);

  // A new preview that never draws does not keep the old frame on screen for ever.
  useEffect(() => {
    if (!frozen) {
      return;
    }
    const timer = window.setInterval(() => {
      if (freeze.current.expired(performance.now())) {
        freeze.current.reset();
        setFrozen(false);
      }
    }, 1000);
    return () => window.clearInterval(timer);
  }, [frozen]);

  // While a camera path is edited the photo is shown whole; pressing play shows the path itself.
  useEffect(() => {
    if (playing) {
      setCameraPlayed(true);
    }
  }, [playing]);
  const cameraClip = cameraTarget ? plan.clips.find((c) => c.id === cameraTarget.clipId) : undefined;
  const cameraEditing = !!cameraClip && view === 'normal' && !playing && !cameraPlayed;
  const cameraHold = cameraEditing ? cameraTarget!.clipId : null;
  useEffect(() => {
    playerRef.current?.setCameraHold(cameraHold);
  }, [cameraHold, plan, shownPlan, version, glEpoch]);
  const cameraKb = cameraTarget ? film.tracks.visual.find((c) => c.id === cameraTarget.clipId)?.kenBurns : null;
  const cameraShown = useClockValue(playhead, (time) => cameraEditing && !!cameraKb && !!cameraClip && time >= cameraClip.startFrame / fps - 0.001 && time < (cameraClip.startFrame + cameraClip.frames) / fps);
  const commitCamera = useCallback(
    (rect: Rect) => {
      const t = cameraTarget;
      const kb = t ? projectRef.current.films[0]?.tracks.visual.find((c) => c.id === t.clipId)?.kenBurns : null;
      if (!t || !kb) {
        return;
      }
      const points = pointsOf(kb).map((p, i) => (i === t.index ? { ...p, rect } : p));
      session.edit((p) => setKenBurns(p, t.clipId, withPoints(kb, points)), { kind: 'update' });
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [cameraTarget, session.edit],
  );

  // Text fonts: the boxes of the overlay are measured with them, so measure again once they are there.
  useEffect(() => {
    let alive = true;
    void ensureFontsFor((plan.texts ?? []).map((t) => t.item)).then(() => alive && setTextRevision((n) => n + 1));
    return () => {
      alive = false;
    };
  }, [plan]);

  /** Shows a change of a text in the preview straight away (sliders and dragging); saving happens when the gesture ends. */
  const liveText = useCallback((id: string, change: Partial<TextItem>) => {
    const entry = plan.texts?.find((t) => t.id === id);
    if (!entry) {
      return;
    }
    entry.item = { ...entry.item, ...change };
    playerRef.current?.refreshTexts();
    setTextRevision((n) => n + 1);
  }, [plan]);

  const commitText = useCallback((id: string, change: Partial<TextItem>) => session.edit((p) => patchText(p, id, change), { kind: 'none' }), [session]);

  /** Puts the playhead where a text can be read: once it has started and its entrance is over. */
  const revealText = useCallback(
    (id: string) => {
      const t: PlanText | undefined = planRef.current.texts?.find((x) => x.id === id);
      if (!t) {
        // Just created: the plan with the new text is still on its way. The effect below finishes the job when it arrives.
        pendingReveal.current = { kind: 'text', id, at: Date.now() };
        return;
      }
      rangeEnd.current = null;
      playerRef.current?.pause();
      const length = t.frames / fps;
      playerRef.current?.seek(t.startFrame / fps + Math.min(Math.max(0, t.item.animation.inSeconds) + 0.25, length * 0.6));
    },
    [fps],
  );

  // Shots of one view taken seconds apart (found by matching their features) are offered as one panorama.
  // Built once per scene list, not on every render (the preview renders about 25 times a second while playing).
  const photosKey = useMemo(() => film.tracks.visual.filter((c) => c.kind === 'photo').map((c) => c.id).join(','), [film.tracks.visual]);
  useEffect(() => {
    let alive = true;
    let handle: { cancel: () => void } | null = null;
    const timer = window.setTimeout(() => {
      const call = rpc<{ available: boolean; groups: { clipIds: string[] }[] }>('pano.detect', { project: session.current() }, undefined);
      handle = call;
      void call.promise
        .then((r) => {
          const group = r.groups.map((g) => g.clipIds).find((ids) => !panoSkipped.includes(ids.join(',')));
          if (alive) {
            setPanoOffer(group ?? null);
          }
        })
        .catch(() => undefined);
    }, 1500);
    return () => {
      alive = false;
      window.clearTimeout(timer);
      handle?.cancel();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [photosKey, panoSkipped]);

  // A map is offered when the pictures come from places far apart and the film has none.
  const placesKey = useMemo(() => film.tracks.visual.map((c) => c.id).join(','), [film.tracks.visual]);
  const hasMap = film.tracks.visual.some((c) => c.kind === 'map');
  useEffect(() => {
    if (hasMap || film.map?.mode === 'auto') {
      setMapOffer(null);
      return;
    }
    let alive = true;
    let handle: { cancel: () => void } | null = null;
    // Waits a moment, like the panorama check: reordering scenes quickly does not send the whole project each time.
    const timer = window.setTimeout(() => {
      const call = rpc<{ suggestion: { stops: { label: string }[] } | null; spreadKm: number }>('map.suggest', { project: session.current() }, undefined);
      handle = call;
      void call.promise
        .then((r) => alive && setMapOffer(r.suggestion ? { places: r.suggestion.stops.map((s) => s.label), km: r.spreadKm } : null))
        .catch(() => undefined);
    }, 800);
    return () => {
      alive = false;
      window.clearTimeout(timer);
      handle?.cancel();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [placesKey, hasMap, film.map?.mode]);

  // A new mix arrives later than the picture: swap it in without restarting the player.
  useEffect(() => {
    audioRef.current = preview.audio;
    playerRef.current?.setAudio(preview.audio);
  }, [preview.audio]);

  const transport = useMemo(
    () => ({
      time: () => playerRef.current?.currentTime ?? timeRef.current,
      play: () => playerRef.current?.play(),
      pause: () => playerRef.current?.pause(),
      seek: (t: number) => playerRef.current?.seek(t),
      duration,
      isPlaying: () => !!playerRef.current?.isPlaying,
    }),
    [duration],
  );
  const videoSpans = useMemo(
    () =>
      film.tracks.visual
        .map((c, i) => ({ c, p: plan.clips.find((x) => x.id === c.id), i }))
        .filter((x) => x.c.kind === 'video' && x.c.hasAudio && (x.c.volume ?? 1) > 0 && x.p)
        .map((x) => ({ id: x.c.id, start: x.p!.startFrame / fps, end: (x.p!.startFrame + x.p!.frames) / fps })),
    [film.tracks.visual, plan.clips, fps],
  );
  // Subtitles painted on the picture come in the plan like any other text; the HTML line is only the preview of the selectable track.
  const subtitle = useClockValue(playhead, (time) => (film.subtitles?.burn ? null : cueAt(film, time)));
  const openAudio = useCallback((tab: AudioTab, clip: string | null = null, sounds?: SoundsRequest['kind']) => {
    if (sounds) {
      setSoundsRequest((prev) => ({ kind: sounds, n: (prev?.n ?? 0) + 1 }));
    }
    setAudioTab(tab);
    setAudioClip(clip);
    setAudioOpen(true);
    setSelection(null);
    setSettingsOpen(false);
  }, []);

  const clipStarts = useMemo(() => plan.clips.map((c) => c.startFrame / fps), [plan, fps]);
  const visible = useMemo(() => film.tracks.visual.map((_, i) => visibleSeconds(film, i)), [film]);

  const currentId = useClockValue(playhead, (time) => sceneAt(plan.clips, fps, time));

  const currentOverlayIsBlur = selection?.type === 'overlay' && !!selection.id && overlayItems(film).find((o) => o.id === selection.id)?.kind === 'blur';
  const clipStartMap = useMemo(() => new Map(plan.clips.map((c) => [c.id, c.startFrame / fps])), [plan, fps]);
  const chapters = useMemo(() => filmChapters(film, clipStartMap), [film, clipStartMap]);
  const chapter = useClockValue(playhead, (time) => chapterAt(chapters, time));

  /** Shows a change of an overlay in the preview straight away (sliders and dragging); saving happens when the gesture ends. */
  const liveOverlay = useCallback(
    (id: string, change: Partial<OverlayItem>) => {
      const entry = plan.overlays?.find((o) => o.id === id);
      if (!entry) {
        return;
      }
      entry.item = { ...entry.item, ...change };
      playerRef.current?.refreshOverlays();
      setTextRevision((n) => n + 1);
    },
    [plan],
  );
  const commitOverlay = useCallback((id: string, change: Partial<OverlayItem>) => session.edit((p) => patchOverlay(p, id, change), { kind: 'none' }), [session]);

  /** Puts the playhead where the overlay can be seen: a moment after it starts, or at the end of its movement. */
  const revealOverlay = useCallback(
    (id: string, at: 'start' | 'end' | 'view' = 'view') => {
      const o = planRef.current.overlays?.find((x) => x.id === id);
      if (!o) {
        pendingReveal.current = { kind: 'overlay', id, at: Date.now() };
        return;
      }
      rangeEnd.current = null;
      playerRef.current?.pause();
      const start = o.startFrame / fps;
      const length = o.frames / fps;
      playerRef.current?.seek(at === 'end' ? start + length - 0.1 : at === 'start' ? start + 0.05 : start + Math.min(1.2, length / 2));
    },
    [fps],
  );

  // A text or layer that was just created shows up in the plan a moment later: move the playhead to it then.
  useEffect(() => {
    const pending = pendingReveal.current;
    if (!pending) {
      return;
    }
    if (Date.now() - pending.at > 5000) {
      pendingReveal.current = null;
      return;
    }
    if (pending.kind === 'text' ? plan.texts?.some((t) => t.id === pending.id) : plan.overlays?.some((o) => o.id === pending.id)) {
      pendingReveal.current = null;
      if (pending.kind === 'text') {
        revealText(pending.id);
      } else {
        revealOverlay(pending.id);
      }
    }
  }, [plan, revealText, revealOverlay]);

  /** A new overlay goes in, becomes the selection and the playhead moves to where it shows. */
  const insertOverlay = useCallback(
    (item: OverlayItem) => {
      session.edit((p) => addOverlay(p, item), { kind: 'none' });
      setSettingsOpen(false);
      setEditingEnd(false);
      setSelection({ type: 'overlay', id: item.id });
      pendingReveal.current = { kind: 'overlay', id: item.id, at: Date.now() };
      const at = overlayStartSeconds(item, film, clipStartMap, duration);
      if (at !== null) {
        rangeEnd.current = null;
        playerRef.current?.pause();
        playerRef.current?.seek(at + Math.min(1.2, item.duration / 2));
      }
    },
    [session, film, clipStartMap, duration],
  );

  /** Where a new overlay goes: on the scene under the playhead, a moment after it starts. */
  const whereNow = useCallback((): { clipId: string | null; start: number } => {
    const here = currentId && currentId !== 'intro' ? currentId : null;
    const time = playhead.get();
    if (!here) {
      return { clipId: null, start: Math.max(0, Math.round(time * 10) / 10) };
    }
    return { clipId: here, start: Math.max(0, Math.round((time - (clipStartMap.get(here) ?? 0)) * 10) / 10) };
  }, [currentId, playhead, clipStartMap]);

  const addSticker = useCallback(
    async (stickerId: string) => {
      try {
        const item = await createOverlay(session.project, `sticker:${stickerId}`, null, whereNow());
        insertOverlay(item);
      } catch (e) {
        toast.error(t('editor.overlay.stickerFailed'), { description: friendlyError(e) });
      }
    },
    [session.project, whereNow, insertOverlay],
  );

  const addBlur = useCallback(async () => {
    try {
      const item = await createOverlay(session.project, 'blur:soft', 'blur', whereNow());
      insertOverlay(item);
    } catch (e) {
      toast.error(t('editor.overlay.blurFailed'), { description: friendlyError(e) });
    }
  }, [session.project, whereNow, insertOverlay]);

  const addParticles = useCallback(async () => {
    try {
      const item = await createOverlay(session.project, 'particles:snow', 'particles', whereNow());
      insertOverlay(item);
    } catch (e) {
      toast.error(t('editor.overlay.particlesFailed'), { description: friendlyError(e) });
    }
  }, [session.project, whereNow, insertOverlay]);

  const addPictureOnTop = useCallback(async () => {
    const files = await window.muninn.pickPhotos();
    const first = files[0];
    if (!first) {
      return;
    }
    try {
      const item = await runWorking({ title: t('editor.overlay.placing') }, () => createOverlay(session.project, first, null, whereNow()));
      insertOverlay(item);
      toast.success(t('editor.overlay.placed'));
    } catch (e) {
      toast.error(t('editor.overlay.placeFailed'), { description: friendlyError(e) });
    }
  }, [session.project, whereNow, insertOverlay]);

  useEffect(() => {
    if (openExport || excludedOpen) {
      playerRef.current?.pause();
    }
  }, [openExport, excludedOpen]);

  const toggle = useCallback(() => {
    rangeEnd.current = null;
    if (resumeRef.current) {
      // the preview is being rebuilt: pressing pause means it stays paused when it is back
      setResume(false);
      return;
    }
    playerRef.current?.toggle();
  }, [setResume]);
  /** A moment when the clip is fully on screen: its start plus the transition that brings it in. */
  const shownAt = useCallback(
    (clipId: string): number | null => {
      const c = plan.clips.find((x) => x.id === clipId);
      if (!c) {
        return null;
      }
      if (clipId === 'intro') {
        // The text fades in after a beat: show the slide once it is readable.
        return Math.min(2.0, (c.startFrame + c.frames) / fps - 0.05);
      }
      const incoming = plan.transitions.find((t) => t.toClip === clipId);
      return (incoming ? (incoming.startFrame + incoming.frames) / fps : c.startFrame / fps) + 0.05;
    },
    [plan.clips, plan.transitions, fps],
  );

  const seekClip = useCallback(
    (dir: 1 | -1) => {
      const i = plan.clips.findIndex((it) => it.id === currentId);
      const here = plan.clips[i];
      const target = dir === 1 ? plan.clips[i + 1] : here && playhead.get() - here.startFrame / fps > 1 ? here : plan.clips[i - 1];
      const at = target ? shownAt(target.id) : null;
      if (at !== null) {
        playerRef.current?.seek(at);
      }
    },
    [plan.clips, currentId, playhead, fps, shownAt],
  );

  /** Plays a short stretch (the transition and a moment before and after) and stops. */
  const playAround = useCallback(
    (clipId: string) => {
      const t = plan.transitions.find((x) => x.fromClip === clipId);
      const p = playerRef.current;
      if (!t || !p) {
        return;
      }
      const start = t.startFrame / fps;
      p.pause();
      p.seek(Math.max(0, start - 1));
      rangeEnd.current = start + t.frames / fps + 0.8;
      p.play();
    },
    [plan.transitions, fps],
  );

  const select = useCallback(
    (sel: Selection, seek: { clipId: string } | null) => {
      setSelection(sel);
      setSettingsOpen(false);
      if (sel) {
        setAudioOpen(false);
      }
      if (seek) {
        const at = shownAt(seek.clipId);
        if (at !== null) {
          rangeEnd.current = null;
          // the editor's playhead too: the big editor's detail player does not report where the film is (R3-1)
          seekFilm(
            at,
            {
              set: (t) => {
                timeRef.current = t;
                setTime(t);
              },
            },
            playerRef.current,
          );
        }
      }
      if (sel?.type === 'transition') {
        playAround(sel.clipId);
      }
    },
    [shownAt, playAround],
  );

  // Pick another transition: play it where it sits.
  const lastTransition = useRef<string>('');
  useEffect(() => {
    if (selection?.type !== 'transition') {
      lastTransition.current = '';
      return;
    }
    const name = film.tracks.visual.find((c) => c.id === selection.clipId)?.transition?.name ?? '';
    if (lastTransition.current && lastTransition.current !== name) {
      playAround(selection.clipId);
    }
    lastTransition.current = name;
  }, [version, selection, film.tracks.visual, playAround]);

  const dismissUndoToast = useCallback(() => {
    if (undoToast.current) {
      toast.dismiss(undoToast.current.id);
      undoToast.current = null;
    }
  }, []);

  /** A notice with «Deshacer». It goes away by itself once the edit is undone or anything else is edited after it. */
  const undoableToast = useCallback(
    (message: string, settled = false) => {
      dismissUndoToast();
      // Undoes exactly this edit, even if something else was edited since.
      const undo = session.undoAction();
      const id = toast(message, {
        action: {
          label: t('common.undo'),
          onClick: () => {
            undoToast.current = null;
            undo();
          },
        },
      });
      // `settled`: the edit is already in the project on screen. Otherwise the next render brings it.
      undoToast.current = { id, project: settled ? projectRef.current : null };
    },
    [session, dismissUndoToast],
  );
  useEffect(() => {
    const current = undoToast.current;
    if (!current) {
      return;
    }
    if (current.project === null) {
      current.project = project;
    } else if (current.project !== project) {
      dismissUndoToast();
    }
  }, [project, dismissUndoToast]);

  // The map or the collage that was just made appears in the plan a moment later: select it, show it and say so.
  useEffect(() => {
    const mapAt = pendingMap.current;
    if (mapAt !== null) {
      const clip = film.tracks.visual.find((c) => c.kind === 'map');
      if (Date.now() - mapAt > 20000) {
        pendingMap.current = null;
      } else if (clip && plan.clips.some((c) => c.id === clip.id)) {
        pendingMap.current = null;
        select({ type: 'clips', ids: [clip.id] }, { clipId: clip.id });
        undoableToast(t('editor.toast.mapAdded'), true);
      }
    }
    const made = pendingCollage.current;
    if (made) {
      const clip = film.tracks.visual.find((c) => c.id === made.id);
      if (Date.now() - made.at > 20000) {
        pendingCollage.current = null;
      } else if (clip && plan.clips.some((c) => c.id === clip.id)) {
        pendingCollage.current = null;
        select({ type: 'clips', ids: [clip.id] }, { clipId: clip.id });
        const n = clip.collage?.cells.length ?? 0;
        undoableToast(n > 0 ? t('editor.toast.collageMade', { count: n }) : t('editor.toast.collageMadeEmpty'), true);
      }
    }
  }, [plan, film.tracks.visual, select, undoableToast]);

  const remove = useCallback(
    (ids: string[]) => {
      if (ids.length >= film.tracks.visual.length && !film.manual) {
        toast(t('editor.toast.needScene'));
        return;
      }
      const spans = ids
        .map((id) => {
          const c = plan.clips.find((x) => x.id === id);
          const i = film.tracks.visual.findIndex((x) => x.id === id);
          return c && i >= 0 ? { end: (c.startFrame + c.frames) / fps - (film.tracks.visual[i]?.transition?.duration ?? 0) / 2, seconds: visibleSeconds(film, i) } : null;
        })
        .filter((x): x is { end: number; seconds: number } => !!x)
        .sort((a, b) => b.end - a.end);
      session.edit((p) => {
        let next = removeClips(p, ids);
        if (rippleOn && next !== p) {
          for (const s of spans) {
            next = rippleProject(next, s.end, -s.seconds);
          }
        }
        return next;
      });
      setSelection(null);
      undoableToast(t('editor.toast.sceneRemoved', { count: ids.length }));
    },
    [session, film, plan.clips, fps, rippleOn, undoableToast],
  );

  const songs = useMemo(() => film.tracks.audio.find((a) => a.kind === 'music')?.songs ?? [], [film.tracks.audio]);

  /**
   * The notices of songs left out speak of one list: they go with the film, with any undo and with every other change of songs. Their button would bring back what
   * the person has taken away since. `turn` tells the one that was still being written (`writing`). What else a change of songs says is here too: one notice at a time.
   */
  const leftOutNotices = useRef({ turn: 0, writing: false, shown: new Set<string | number>() });
  const dropLeftOut = useCallback(() => {
    const notices = leftOutNotices.current;
    notices.turn++;
    notices.writing = false;
    notices.shown.forEach((id) => toast.dismiss(id));
    notices.shown.clear();
  }, []);
  const songList = withoutRepeats(songs).map((s) => `${s.file}|${s.in ?? 0}`).join('\n');
  useEffect(() => dropLeftOut, [songList, session.canRedo, dropLeftOut]);

  /** Songs asked for with the last change of the music, until the film made on them is on screen (see `askedSongs` below). */
  const askedSongs = useRef<Song[] | null>(null);
  /** Changes the songs of the film: in one step (one undo) the film is put together again on the new list. */
  const changeMusic = useCallback(
    (change: (songs: Song[]) => Song[]) => {
      const asked = changeMusicOf(session, change);
      if (asked) {
        askedSongs.current = asked;
        dropLeftOut();
      }
    },
    [session, dropLeftOut],
  );

  /** A song of the music track selected on the timeline: it shows the mix (where each song's volume and start are) and Supr, Alt+arrows and its menu act on it. */
  const selectSong = useCallback((index: number) => {
    setSelection({ type: 'song', index });
    setSettingsOpen(false);
    setAudioTab('mix');
    setAudioClip(null);
    setAudioOpen(true);
  }, []);

  // A song stays selected only while its mix shows and while it is still there (an undo, the panel closed from the header).
  useEffect(() => {
    if (selection?.type === 'song' && (!audioOpen || selection.index >= songs.length)) {
      setSelection(null);
    }
  }, [selection, audioOpen, songs.length]);

  // The selection is the song, not its place: it goes with it when the list changes (another song dragged, an undo). When both change at once, whoever moved
  // the song has selected its new place already.
  const songsWere = useRef({ songs, selection });
  useLayoutEffect(() => {
    const was = songsWere.current;
    songsWere.current = { songs, selection };
    if (was.songs === songs || was.selection !== selection || selection?.type !== 'song') {
      return;
    }
    const at = followSong(was.songs, songs, selection.index);
    if (at !== selection.index) {
      setSelection(at === null ? null : { type: 'song', index: at });
    }
  }, [songs, selection]);

  const removeSong = useCallback(
    (index: number) => {
      const song = songs[index];
      if (!song) {
        return;
      }
      if (withoutRepeats(songs).length <= 1) {
        toast(t('editor.toast.needSong'));
        return;
      }
      changeMusic((now) => now.filter((_, k) => k !== index));
      setSelection(null);
      undoableToast(t('editor.toast.songRemoved', { name: song.title?.trim() || songTitle(song.file) }));
    },
    [songs, changeMusic, undoableToast, t],
  );

  const move = useCallback(
    (dir: -1 | 1) => {
      if (selection?.type === 'song') {
        const to = selection.index + dir;
        const from = selection.index;
        if (moveSong(songs, from, to) !== songs && !songs[to]?.repeat) {
          changeMusic((now) => moveSong(now, from, to));
          setSelection({ type: 'song', index: to });
        }
        return;
      }
      if (selection?.type !== 'clips' || selection.ids.length !== 1) {
        return;
      }
      const ids = film.tracks.visual.map((c) => c.id);
      const from = ids.indexOf(selection.ids[0]!);
      const to = from + dir;
      if (from < 0 || to < 0 || to >= ids.length) {
        return;
      }
      [ids[from], ids[to]] = [ids[to]!, ids[from]!];
      session.edit((p) => orderClips(p, ids));
    },
    [selection, film.tracks.visual, session, songs],
  );

  /** Scenes the scene commands act on: the selected ones, or the one under the playhead. */
  const targetScenes = useCallback((): string[] => {
    if (selection?.type === 'clips' && selection.ids.length > 0) {
      const picked = new Set(selection.ids);
      return film.tracks.visual.filter((c) => picked.has(c.id)).map((c) => c.id);
    }
    return currentId && currentId !== 'intro' ? [currentId] : [];
  }, [selection, film.tracks.visual, currentId]);

  const splitHere = useCallback(() => {
    const at = playerRef.current?.currentTime ?? timeRef.current;
    const hit = plan.clips.find((c) => c.id !== 'intro' && c.startFrame / fps <= at + 0.001 && at < (c.startFrame + c.frames) / fps);
    const clip = film.tracks.visual.find((c) => c.id === hit?.id);
    if (!hit || !canSplit(clip)) {
      toast(t('editor.toast.cannotSplit'), { description: t('editor.toast.cannotSplitHint') });
      return;
    }
    const done = splitClip(session.current(), hit.id, at - hit.startFrame / fps);
    if (!done) {
      toast(t('editor.toast.tooShort'), { description: t('editor.toast.tooShortHint') });
      return;
    }
    const f = done.project.films[0]!;
    const durations = Object.fromEntries(done.ids.map((id) => [id, visibleSeconds(f, f.tracks.visual.findIndex((c) => c.id === id))]));
    session.edit(() => done.project, { kind: 'update', options: { durations } });
    setSelection({ type: 'clips', ids: [done.ids[1]] });
    undoableToast(t('editor.toast.sceneSplit'));
  }, [plan.clips, fps, film.tracks.visual, session, undoableToast]);

  const copyScenes = useCallback(() => {
    const ids = targetScenes();
    clipboard.current = { clips: film.tracks.visual.filter((c) => ids.includes(c.id)), items: sceneItems(film, ids) };
    if (clipboard.current.clips.length > 0) {
      toast(t('editor.toast.sceneCopied', { count: ids.length }));
    }
  }, [targetScenes, film, clipboard]);

  const pasteScenes = useCallback(() => {
    const { clips, items } = clipboard.current;
    if (clips.length === 0) {
      toast(t('editor.toast.nothingCopied'), { description: t('editor.toast.nothingCopiedHint') });
      return;
    }
    const ids = targetScenes();
    const done = pasteClips(session.current(), clips, ids[ids.length - 1] ?? null, items);
    session.edit(() => done.project);
    setSelection({ type: 'clips', ids: done.ids });
  }, [targetScenes, session, clipboard]);

  /** «Mover a otra sección»: one step to undo; the scenes go to the end of the other one, which stays off screen. */
  const moveToSection = useCallback(
    async (to: string, ids: string[]) => {
      const name = sectionName(session.currentDocument(), to, (number) => t('sections.defaultName', { number }));
      let moved = 0;
      await session.editSections((doc) => {
        const next = moveScenes(doc, session.section, ids, to);
        moved = next ? ids.length : 0;
        return next && { document: next, fit: [to] };
      });
      if (moved === 0) {
        toast(t('sections.cannotMoveAll'), { description: t('sections.cannotMoveAllHint') });
        return;
      }
      setSelection(null);
      undoableToast(t('sections.movedScenes', { count: moved, name }));
    },
    [session, undoableToast],
  );
  const { document: wholeFilm, section: shownSection } = session;
  const otherNames = JSON.stringify(wholeFilm.films.filter((x) => x.id !== shownSection).map((x) => ({ id: x.id, name: sectionName(wholeFilm, x.id, (number) => t('sections.defaultName', { number })) })));
  const otherSections = useMemo(() => JSON.parse(otherNames) as { id: string; name: string }[], [otherNames]);

  const duplicateScenes = useCallback(() => {
    const ids = targetScenes();
    if (ids.length === 0) {
      return;
    }
    const done = duplicateClips(session.current(), ids);
    session.edit(() => done.project);
    setSelection({ type: 'clips', ids: done.ids });
    undoableToast(t('editor.toast.sceneDuplicated', { count: ids.length }));
  }, [targetScenes, session, undoableToast]);

  /**
   * Adds photos and videos. A whole folder (`folder`) goes the tolerant way of «Empezar desde cero» (R1-15): files that cannot be read and the
   * short videos of Live Photos stay out and are listed; files picked one by one still fail on the first unreadable one. Both show how far they
   * are and can be stopped.
   */
  const addFiles = useCallback(
    async (sources: string[], folder = false) => {
      if (sources.length === 0) {
        return;
      }
      try {
        const base = session.current();
        const reply = await callWorking(t('editor.toast.adding'), (onProgress) => rpc<AddMediaReply>('project.addMedia', { project: base, sources, skipUnusable: folder }, onProgress), { cancel: true });
        session.adopt(reply.project, base);
        // what really went in: files already in the film and the ones left out are not counted
        const added = reply.added ?? sources.length;
        const skipped = reply.skipped ?? [];
        const toastId = toast.success(t('editor.toast.added', { count: added }), {
          description: skipped.length > 0 ? t('editor.toast.addedSkipped', { count: skipped.length }) : undefined,
        });
        void autoTrimAdded(session, base, reply.project, { signal: closing.current?.signal, toastId });
      } catch (e) {
        if (isCancelled(e)) {
          toast(t('editor.toast.addCancelled'));
        } else {
          toast.error(t('editor.toast.addFailed'), { description: friendlyError(e) });
        }
      }
    },
    [session],
  );
  const pickAndAdd = useCallback(async () => addFiles(await window.muninn.pickPhotos()), [addFiles]);
  /** A whole folder into a film made by hand: its photos and videos in date order, with no automatic editing. */
  const addFolder = useCallback(async (folder: string | null) => {
    if (folder === null) {
      return;
    }
    try {
      const sources = folderSources(await listFolder(folder));
      if (sources.length === 0) {
        toast(t('editor.empty.folderEmpty'));
        return;
      }
      await addFiles(sources, true);
    } catch (e) {
      toast.error(t('editor.toast.addFailed'), { description: friendlyError(e) });
    }
  }, [addFiles]);
  const pickFolderAndAdd = useCallback(async () => addFolder(await window.muninn.pickFolder()), [addFolder]);

  /** «Exportar» with nothing in the film says so instead of opening the export window. */
  const requestExport = useCallback(() => {
    if (!canExport(session.current())) {
      toast(t('editor.empty.nothingToExport'), { description: t('editor.empty.nothingToExportHint') });
      return;
    }
    onExportOpenChange(true);
  }, [session, onExportOpenChange]);
  // the export window asked from outside the editor (the app menu) with an empty film
  useEffect(() => {
    if (openExport && !canExport(project)) {
      onExportOpenChange(false);
      toast(t('editor.empty.nothingToExport'), { description: t('editor.empty.nothingToExportHint') });
    }
  }, [openExport, project, onExportOpenChange]);

  /** Puts songs at the end of the music track (chosen with the dialog or dropped on the window). */
  const addSongFiles = useCallback(async (files: string[]) => {
    if (files.length === 0) {
      return;
    }
    try {
      const { songs } = await rpc<{ songs: SongInfo[] }>('media.songs', { files }).promise;
      const added: Song[] = songs.map((s) => ({ file: s.file, in: 0, duration: 0, title: s.title, artist: s.artist }));
      changeMusic((now) => withAdded(now, added));
    } catch (e) {
      toast.error(t('editor.toast.addMusicFailed'), { description: friendlyError(e) });
    }
  }, [changeMusic]);
  const addSongs = useCallback(async () => addSongFiles(await window.muninn.pickSongs()), [addSongFiles]);

  /** The right-click menu of a scene (it has been selected by then). */
  const sceneAction = useCallback(
    (action: SceneAction, clipId: string) => {
      if (action === 'text') {
        setSettingsOpen(false);
        setSelection({ type: 'text', id: null, clipId });
      } else if (action === 'duplicate') {
        duplicateScenes();
      } else if (action === 'copy') {
        copyScenes();
      } else if (action === 'paste') {
        pasteScenes();
      } else if (action === 'before') {
        move(-1);
      } else if (action === 'after') {
        move(1);
      } else {
        const ids = targetScenes();
        remove(ids.includes(clipId) ? ids : [clipId]);
      }
    },
    [duplicateScenes, copyScenes, pasteScenes, move, remove, targetScenes],
  );

  // an edit, an undo or a disk that came back can change which files are missing: the last preview knows
  useEffect(() => {
    const now = preview.missing;
    if (version > 0 && now) {
      setMissing((old) => mergeMissing(old, now, session.current()));
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [preview, version]);

  /** Looks for the missing files in a folder the person picks; what is still missing shows in the dialog, to look in another one. */
  const relink = useCallback(async () => {
    const folder = await window.muninn.pickFolder();
    if (!folder) {
      return;
    }
    setRelinkBusy(true);
    try {
      const reply = await callWorking(t('misc.missingBanner.searching'), () => rpc<ProjectReply>('project.relink', { project: session.currentDocument(), folder, path: session.path, includePlan: false }), { cancel: true });
      const still = reply.missing ?? [];
      const found = missing.length - still.length;
      // also when none was found but some are back where they were (their disk was plugged in), or only the moving part of a live photo was
      if (found > 0 || Object.keys(reply.found ?? {}).length > 0) {
        session.relocate(reply.found ?? {});
      }
      setMissing(still);
      setMediaTotal((old) => reply.mediaTotal ?? old);
      setLastSearch({ found: Math.max(0, found), doubts: reply.doubts ?? {} });
      if (still.length > 0) {
        setMissingOpen(true);
      } else {
        setMissingOpen(false);
        toast.success(t('editor.toast.allFound'));
      }
    } catch (e) {
      if (isCancelledError(e)) {
        return;
      }
      if (/method not found|-32601/i.test(`${(e as { code?: unknown }).code ?? ''} ${e instanceof Error ? e.message : ''}`)) {
        setCanRelink(false);
      }
      toast.error(t('editor.toast.relinkFailed'), { description: friendlyError(e) });
    } finally {
      setRelinkBusy(false);
    }
  }, [session, missing, setMissing]);

  // The project was put back from its last saved copy: say so once, calmly. When the file stops carrying the photos the person put in it, or some
  // are only inside it, the notice waits for «Entendido» (it is the one time this is told; «Fichero del proyecto» keeps a line of it: R3-5).
  // One thing at a time: the dialog of the missing files comes after this one, and a notice that goes away by itself waits until that one is closed.
  const [packageNotice, setPackageNotice] = useState<string | null>(() => (loaded.notice && noticeMustStay(loaded.package) ? loaded.notice : null));
  const passingNotice = useRef(packageNotice === null && (loaded.notice || loaded.recoveredFrom) ? loaded.notice || t('editor.toast.recovered') : null);
  const tellPassingNotice = useCallback(() => {
    const text = passingNotice.current;
    passingNotice.current = null;
    if (text) {
      toast(text, { duration: 12000, action: { label: t('editor.toast.gotIt'), onClick: () => undefined } });
    }
  }, []);
  useEffect(() => {
    if (!missingOpen || missing.length === 0) {
      tellPassingNotice();
    }
  }, [missingOpen, missing, tellPassingNotice]);

  const goHome = useCallback(() => {
    // lets go of the project file (the server keeps it locked while it is open)
    void rpc('project.close', {}).promise.catch(() => undefined);
    onHome();
  }, [onHome]);

  const addMap = useCallback(() => {
    if (film.tracks.visual.some((c) => c.kind === 'map')) {
      toast(t('editor.toast.alreadyMap'));
      return;
    }
    pendingMap.current = Date.now();
    session.edit((p) => setMapSettings(p, { mode: 'auto' }), { kind: 'update' });
  }, [film.tracks.visual, session]);

  const addSection = useCallback(() => onAddSection(session.currentDocument().name || t('misc.app.defaultFilmName')), [onAddSection, session]);

  const onAdd = useCallback(
    (kind: AddKind) => {
      setSettingsOpen(false);
      if (kind === 'media') {
        void pickAndAdd();
      } else if (kind === 'music') {
        void addSongs();
      } else if (kind === 'library') {
        openAudio('sounds', null, 'music');
      } else if (kind === 'voice') {
        openAudio('voice');
      } else if (kind === 'map') {
        addMap();
      } else if (kind === 'section') {
        addSection();
      } else if (kind === 'particles') {
        void addParticles();
      } else if (kind === 'text') {
        setSelection({ type: 'text', id: null });
      } else if (kind === 'photo') {
        void addPictureOnTop();
      } else if (kind === 'blur') {
        void addBlur();
      } else if (kind === 'sticker') {
        setSelection({ type: 'overlay', id: null });
      } else {
        setSelection({ type: 'overlay', id: null, mode: 'collage', clipIds: collageSources(film, selection?.type === 'clips' ? selection.ids : [], currentId) });
      }
    },
    [addPictureOnTop, addBlur, addParticles, film, selection, currentId, pickAndAdd, addSongs, openAudio, addMap, addSection],
  );

  const rename = useCallback(
    (name: string) => {
      if (session.currentDocument().films.length > 1) {
        // the film and its sections have names of their own
        void session.editSections((doc) => ({ document: { ...doc, name } }));
        return;
      }
      const done = renameWithCover(session.current(), name);
      session.edit(() => done.project, done.cover ? { kind: 'update' } : { kind: 'none' });
      if (done.cover) {
        // a plain notice: the cover is re-planned by the server, which would close a notice that goes away on the next change
        toast(t('editor.toast.coverRenamed'), { duration: 8000, action: { label: t('common.undo'), onClick: session.undoAction() } });
      }
    },
    [session],
  );

  const viewRef = useRef(view);
  viewRef.current = view;
  const exitView = useCallback(() => {
    if (document.fullscreenElement) {
      void document.exitFullscreen().catch(() => undefined);
    }
    if (viewRef.current === 'premiere') {
      setResume(false);
      playerRef.current?.pause();
    }
    setView('normal');
  }, [setResume]);
  const toggleFull = useCallback(() => {
    if (viewRef.current === 'normal') {
      setView('full');
      void document.documentElement.requestFullscreen?.().catch(() => undefined);
    } else {
      exitView();
    }
  }, [exitView]);
  useEffect(() => {
    // Esc in real full screen is taken by the browser: follow it.
    const onChange = (): void => {
      if (!document.fullscreenElement && viewRef.current === 'full') {
        setView('normal');
      }
    };
    document.addEventListener('fullscreenchange', onChange);
    return () => document.removeEventListener('fullscreenchange', onChange);
  }, []);

  // The big photo editor: the preview and the scene's inspector take the whole window (same player, same panels), with zoom and pan,
  // the camera points over the photo and the before / after divider on it. It opens with a double click on a photo scene.
  const photoEditRef = useRef(photoEdit);
  photoEditRef.current = photoEdit;
  photoEditing.current = photoEdit;
  const photoClip = photoEdit ? film.tracks.visual.find((c) => c.id === photoEdit) : undefined;
  const openPhotoEditor = useCallback(
    (id: string) => {
      const clip = projectRef.current.films[0]?.tracks.visual.find((c) => c.id === id);
      if (!canEditPhoto(clip)) {
        return;
      }
      if (viewRef.current !== 'normal') {
        exitView();
      }
      playerRef.current?.pause();
      select({ type: 'clips', ids: [id] }, { clipId: id });
      // the photo is shown whole, with the frames of the camera points over it when it has a move
      setCamera(id, 0);
      setPhotoEdit(id);
    },
    [exitView, select, setCamera],
  );
  const closePhotoEditor = useCallback(() => {
    setPhotoEdit(null);
    setDetail(null);
    setCamera(null);
  }, [setCamera]);
  useEffect(() => {
    // the scene went away (removed, undone): back to the editor
    if (photoEdit && !photoClip) {
      closePhotoEditor();
    }
  }, [photoEdit, photoClip, closePhotoEditor]);
  // «100 %»: the frame width at which the photo shows one of its pixels on one pixel of the screen, with its crop and its place in the frame
  const planned = photoEdit ? shownPlan.clips.find((c) => c.id === photoEdit) : undefined;
  // without a graphics card the part of a photo takes the window with it while it is compiled and drawn (docs/rendimiento/fotos-grandes.md): there the photo is
  // made whole, as big as it is looked at and up to 5K, so zooming and moving it stay smooth
  const byParts = drawnByParts(planned) && (window.muninn.photoParts || !drawnBySoftware());
  const photoFrame = Math.floor(shownPlan.totalFrames / 2);
  const held = photoEdit !== null && cameraHold === photoEdit;
  const alone = shownPlan !== plan;
  const detailNatural = useMemo(() => {
    if (!photoClip || !planned || !(photoClip.sourceWidth > 0) || !(photoClip.sourceHeight > 0)) {
      return 0;
    }
    const photo = { width: photoClip.sourceWidth, height: photoClip.sourceHeight };
    // the film's plan is on another moment of its camera: there the photo counts as shown whole
    return byParts ? naturalWidthOf({ plan: shownPlan, frame: photoFrame, hold: held || !alone }, planned, photo) : plan.width / Math.min(plan.width / photo.width, plan.height / photo.height);
  }, [photoClip, planned, byParts, shownPlan, photoFrame, held, alone, plan]);
  const photoZoom = useZoomPan({
    aspect: plan.width / Math.max(1, plan.height),
    naturalWidth: detailNatural > 0 ? detailNatural : plan.width,
    // what is made whole (a 3D photo, two photos side by side) is at most 5K wide, and some effects need the whole photo at once: those cannot show all its
    // pixels, and the button says how far they go (R2-7)
    sharpWidth: !byParts ? DETAIL_MAX_WIDTH : photoClip && readsEverywhere(resolveLook(planned.look, shownPlan.look)) ? detailNatural * wholeShare(photoClip.sourceWidth, photoClip.sourceHeight) : undefined,
    enabled: !!photoEdit,
    plainDrag: true,
    resetKey: photoEdit,
  });
  photoStore.current = photoZoom.store;
  // The whole photo at the size of the screen; zoomed in, only the part on screen is drawn again, with the pixels of the full photo (`PhotoZoom`).
  // What cannot be drawn by parts is asked for bigger when the zoom settles.
  const [detailTarget, setDetailTarget] = useState(0);
  const photoShape = photoClip && drawnBySoftware() ? photoClip.sourceWidth / Math.max(1, photoClip.sourceHeight) : undefined;
  const { store: zoomStore } = photoZoom;
  useEffect(() => {
    const ask = (): void => setDetailTarget(photoEdit ? detailWidth(fit.width, window.devicePixelRatio || 1, byParts ? 1 : zoomStore.get().view.scale, detailNatural, photoShape) : 0);
    let timer = window.setTimeout(ask, 250);
    const stop = byParts
      ? undefined
      : zoomStore.subscribe(() => {
          window.clearTimeout(timer);
          timer = window.setTimeout(ask, 250);
        });
    return () => {
      window.clearTimeout(timer);
      stop?.();
    };
  }, [photoEdit, fit.width, byParts, detailNatural, photoShape, zoomStore]);
  useEffect(() => {
    const parts = photoParts.current;
    parts?.setZoom(zoomStore.get());
    return zoomStore.subscribe(() => {
      placeCanvases();
      parts?.setZoom(zoomStore.get());
    });
  }, [zoomStore, placeCanvases]);
  // opening and closing the big editor, and a canvas made again
  useLayoutEffect(placeCanvases, [photoEdit, glEpoch, placeCanvases]);
  useEffect(() => {
    photoParts.current?.setScene(photoEdit && byParts && alone && detail?.files ? { plan: shownPlan, clipId: photoEdit, frame: photoFrame, hold: held, files: detail.files } : null);
  }, [photoEdit, byParts, alone, shownPlan, photoFrame, held, detail]);
  // Asked once per edit, after the server fitted it (a new `version`), and again when the photos it processes are ready (also a new version).
  const detailKey = detailRequestKey(photoEdit, !!photoClip, detailTarget, version);
  useEffect(() => {
    if (!detailKey || !photoEdit) {
      setDetail(null);
      return;
    }
    let alive = true;
    const asked = { clipId: photoEdit, width: detailTarget, version, film: plan };
    const call = rpc<{ plan: RenderPlan; photos?: DetailPicture<RenderPlan>['files'] }>('preview.detail', { project: projectRef.current, clipId: photoEdit, width: detailTarget });
    call.promise
      .then((r) => alive && setDetail({ ...asked, plan: r.plan, files: r.photos }))
      .catch(() => {
        // the film's preview stays on screen: softer, but the editor works
      });
    return () => {
      alive = false;
      call.cancel();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [detailKey]);
  const viewport = useCallback(
    (el: HTMLDivElement | null) => {
      fit.ref.current = el;
      photoZoom.viewportRef.current = el;
    },
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [],
  );
  const [split, setSplitAt] = useSplitView();
  /** Double click on «Escenas» or on the timeline: a photo scene opens in the big editor. */
  const onStripDoubleClick = useCallback(
    (e: React.MouseEvent) => {
      const id = sceneIdFromTarget(e.target);
      if (id) {
        openPhotoEditor(id);
      }
    },
    [openPhotoEditor],
  );
  const toggleMuted = useCallback(() => {
    const next = !mutedRef.current;
    mutedRef.current = next;
    setMuted(next);
    playerRef.current?.setMuted(next);
  }, []);

  useEffect(() => {
    const onKey = (e: KeyboardEvent): void => {
      const target = e.target instanceof HTMLElement ? e.target : null;
      const typing = isTyping(target);
      const mod = e.ctrlKey || e.metaKey;
      // the strip still shows the section being left: a key pressed now was meant for the other one
      if (document.querySelector('[role=dialog]') || session.opening !== null) {
        return;
      }
      if (mod && e.key.toLowerCase() === 'z' && !typing) {
        e.preventDefault();
        dismissUndoToast();
        if (e.shiftKey) {
          session.redo();
        } else {
          session.undo();
        }
        return;
      }
      if (mod && e.key.toLowerCase() === 'y' && !typing) {
        e.preventDefault();
        dismissUndoToast();
        session.redo();
        return;
      }
      if (mod && e.key.toLowerCase() === 's') {
        e.preventDefault();
        void session.saveNow().then((ok) => ok && toast(t('editor.saveBadge.saved')));
        return;
      }
      if (mod && e.key.toLowerCase() === 'e') {
        e.preventDefault();
        requestExport();
        return;
      }
      // Single keys belong to the focused control when it uses them (a select, a slider, a tab, a button pressed with Space...).
      if (!mod && ownsKey(target, e.key)) {
        return;
      }
      if (typing) {
        return;
      }
      if (photoEditRef.current) {
        // The big photo editor: Esc goes back; Space and the arrows belong to the picture (Space + drag moves it), not to playback.
        if (e.key === 'Escape') {
          e.preventDefault();
          closePhotoEditor();
        } else if (e.key === '?') {
          e.preventDefault();
          setShortcutsOpen(true);
        } else if (e.key === ' ') {
          e.preventDefault();
        }
        return;
      }
      if (viewRef.current !== 'normal') {
        // Full window: only what makes sense there.
        if (e.key === 'Escape') {
          e.preventDefault();
          exitView();
        } else if (e.key === ' ') {
          e.preventDefault();
          toggle();
        } else if (!mod && !e.altKey && e.key.toLowerCase() === 'f') {
          e.preventDefault();
          toggleFull();
        } else if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
          e.preventDefault();
          playerRef.current?.seek((playerRef.current?.currentTime ?? 0) + (e.key === 'ArrowRight' ? 5 : -5));
        }
        return;
      }
      if (!mod && !e.altKey && e.key.toLowerCase() === 'f') {
        e.preventDefault();
        toggleFull();
      } else if (e.key === '?') {
        e.preventDefault();
        setShortcutsOpen(true);
      } else if (e.key === ' ') {
        e.preventDefault();
        (document.activeElement as HTMLElement | null)?.blur();
        toggle();
      } else if (mod && !e.shiftKey && !e.altKey && e.key.toLowerCase() === 'a') {
        e.preventDefault();
        const all = film.tracks.visual.map((c) => c.id);
        if (all.length > 0) {
          select({ type: 'clips', ids: all }, null);
        }
      } else if (mod && !e.shiftKey && ['c', 'v', 'd'].includes(e.key.toLowerCase())) {
        e.preventDefault();
        const k = e.key.toLowerCase();
        if (k === 'c') {
          copyScenes();
        } else if (k === 'v') {
          pasteScenes();
        } else {
          duplicateScenes();
        }
      } else if (!mod && !e.altKey && e.key.toLowerCase() === 's') {
        e.preventDefault();
        splitHere();
      } else if (mode === 'timeline' && !mod && !e.altKey && ['j', 'k', 'l'].includes(e.key.toLowerCase())) {
        e.preventDefault();
        const p = playerRef.current;
        const k = e.key.toLowerCase();
        if (k === 'k') {
          p?.pause();
        } else if (k === 'l') {
          rangeEnd.current = null;
          p?.play();
        } else {
          // J steps back a second; pressed again quickly it goes back further each time.
          const now = performance.now();
          jumpStep.current = { at: now, step: now - jumpStep.current.at < 700 ? Math.min(16, jumpStep.current.step * 2) : 1 };
          p?.pause();
          p?.seek(Math.max(0, (p?.currentTime ?? 0) - jumpStep.current.step));
        }
      } else if (mode === 'timeline' && !mod && !e.altKey && ['+', '=', '-', '_', '\\'].includes(e.key)) {
        e.preventDefault();
        if (e.key === '\\') {
          timelineRef.current?.fit();
        } else {
          timelineRef.current?.zoom(e.key === '-' || e.key === '_' ? 1 / 1.5 : 1.5);
        }
      } else if (mode === 'timeline' && !e.altKey && (e.key === 'ArrowRight' || e.key === 'ArrowLeft')) {
        e.preventDefault();
        const p = playerRef.current;
        const dir = e.key === 'ArrowRight' ? 1 : -1;
        if (e.shiftKey) {
          const cut = neighbourCut(plan.clips.slice(1).map((c) => c.startFrame / fps), p?.currentTime ?? 0, dir);
          if (cut !== null) {
            p?.seek(cut + 0.001);
          }
        } else {
          p?.pause();
          p?.seek(stepFrameTime(p?.currentTime ?? 0, fps, plan.totalFrames, dir));
        }
      } else if ((e.key === 'Delete' || e.key === 'Backspace') && selection?.type === 'overlay' && selection.id) {
        e.preventDefault();
        session.edit((p) => removeOverlay(p, selection.id as string), { kind: 'none' });
        setSelection(null);
      } else if ((e.key === 'Delete' || e.key === 'Backspace') && selection?.type === 'clips') {
        e.preventDefault();
        remove(selection.ids);
      } else if ((e.key === 'Delete' || e.key === 'Backspace') && selection?.type === 'song') {
        e.preventDefault();
        removeSong(selection.index);
      } else if (e.key === 'Escape' && (selection || settingsOpen)) {
        setSelection(null);
        setSettingsOpen(false);
      } else if (e.altKey && (e.key === 'ArrowRight' || e.key === 'ArrowLeft')) {
        e.preventDefault();
        move(e.key === 'ArrowRight' ? 1 : -1);
      } else if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
        e.preventDefault();
        if (e.shiftKey) {
          seekClip(e.key === 'ArrowRight' ? 1 : -1);
        } else {
          playerRef.current?.seek((playerRef.current?.currentTime ?? 0) + (e.key === 'ArrowRight' ? 5 : -5));
        }
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [toggle, seekClip, session, selection, settingsOpen, remove, removeSong, move, onExportOpenChange, requestExport, mode, plan.clips, fps, copyScenes, pasteScenes, duplicateScenes, splitHere, exitView, toggleFull, dismissUndoToast, film, select, closePhotoEditor]);

  // The premiere: a film that was just made plays from the start, full window.
  useEffect(() => {
    if (view !== 'premiere' || premiereStarted.current) {
      return;
    }
    const player = playerRef.current;
    if (!player) {
      return;
    }
    premiereStarted.current = true;
    rangeEnd.current = null;
    player.seek(0);
    player.play();
  }, [view, plan, version]);

  /** Says which songs did not fit in the film, with the way out: every song back and the film made as long as them. */
  const saySongsLeftOut = useStable((left: NotPlayed, libraryIds?: Record<string, string>) => {
    const missing = left.missing.map((s) => s.file);
    leftOutNotices.current.writing = true;
    const { turn } = leftOutNotices.current;
    const lengthen = async (): Promise<void> => {
      // (the songs of a new film are only files yet: here they get their length, and the credit of the ones of Muninn)
      const back = libraryIds ? await fullPlaylist(session.current(), missing, libraryIds).catch(() => null) : null;
      if (turn !== leftOutNotices.current.turn) {
        return;
      }
      changeMusicOf(session, (now) => withNotPlayed(now, back ? { ...left, missing: back } : left), NEW_MUSIC_FITTED);
    };
    const text = t('editor.toast.songsLeftOut', { count: missing.length, duration: clock(duration) });
    const say = (titles: string[], open = false, id?: string | number): void => {
      if (turn !== leftOutNotices.current.turn) {
        return;
      }
      if (id === undefined && otherNotices() === 'leaving') {
        // the one of the change before is still going
        window.setTimeout(() => say(titles, open), 60);
        return;
      }
      const gone = (): void => void leftOutNotices.current.shown.delete(shown);
      const close = (): void => {
        gone();
        toast.dismiss(shown);
      };
      const notice = (
        <LeftOutNotice
          text={text}
          titles={titles}
          open={open}
          onToggle={() => say(titles, !open, shown)}
          onLengthen={() => {
            close();
            void lengthen();
          }}
          onClose={close}
        />
      );
      // with the list unfolded it stays until it is closed
      const shown: string | number = toast(notice, { ...(id === undefined ? {} : { id }), onDismiss: gone, onAutoClose: gone, duration: open ? Infinity : 30000, className: '[&_[data-content]]:w-full [&_[data-title]]:w-full' });
      leftOutNotices.current.shown.add(shown);
      leftOutNotices.current.writing = false;
    };
    // The song's own title (its tag), as the music lane shows it; the file name only when it has none.
    rpc<{ songs: SongInfo[] }>('media.songs', { files: missing })
      .promise.then((r) => say(missing.map((m) => r.songs.find((x) => x.file === m)?.title?.trim() || songTitle(m))))
      .catch(() => say(missing.map((m) => songTitle(m))));
  });

  // When the film is made: said once, when the editor is in view (after the premiere, never over a dialog).
  const noticeShown = useRef(false);
  useEffect(() => {
    if (!isNewFilm || view !== 'normal' || openExport || noticeShown.current) {
      return;
    }
    noticeShown.current = true;
    const request = loaded.request;
    const left = notPlayed((request?.songs ?? []).map((file) => ({ file, in: 0, duration: 0 })), film);
    if (request && left.missing.length > 0) {
      saySongsLeftOut(left, request.libraryIds ?? {});
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [isNewFilm, view, openExport, film.tracks.audio, loaded.request, duration]);

  // Songs that could not be used, or a change that was cancelled: the film is the one before, so nothing has been left out of it.
  useEffect(() => {
    askedSongs.current = null;
  }, [session.wentBack]);

  /** The film of the last time, and what has been said of it already: each thing is said once, and never next to another notice. */
  const filmWas = useRef(film);
  const newLengths = useRef<'none' | 'due' | 'said'>('none');
  const atOnceSaid = useRef(voicesAtOnce(film));

  const waiting = useRef(0);
  useEffect(() => () => window.clearTimeout(waiting.current), []);
  /** Says what is still to be said of the film as it is now, when nothing else is on the screen: what cannot be said yet is tried again after the next change. */
  const sayOfSongs = useStable((): void => {
    window.clearTimeout(waiting.current);
    const notices = leftOutNotices.current;
    if (newLengths.current === 'due' && !photosFollowSongs(film)) {
      // a fixed time or a fit has been asked for since; or the change has been undone
      newLengths.current = film.timedTo?.arranged ? 'said' : 'none';
    }
    const atOnce = !atOnceSaid.current && voicesAtOnce(film);
    if (!atOnce && newLengths.current !== 'due') {
      return;
    }
    const others = otherNotices();
    if (notices.writing || others !== 'none') {
      if (!notices.writing && others === 'leaving') {
        waiting.current = window.setTimeout(sayOfSongs, 60);
      }
      return;
    }
    if (atOnce) {
      atOnceSaid.current = true;
    } else {
      newLengths.current = 'said';
    }
    const gone = (): void => void leftOutNotices.current.shown.delete(id);
    const id: string | number = toast(t(atOnce ? 'editor.toast.voicesAtOnce' : 'editor.toast.newLengths'), { description: t(atOnce ? 'editor.toast.voicesAtOnceHint' : 'editor.toast.newLengthsHint'), duration: 12000, onDismiss: gone, onAutoClose: gone });
    notices.shown.add(id);
  });

  // When the person changes the songs: once the film made on them is on screen (not after an undo, which takes the songs away on purpose).
  useEffect(() => {
    const asked = askedSongs.current;
    askedSongs.current = null;
    const left = asked && !session.canRedo ? notPlayed(asked, film) : null;
    const was = filmWas.current;
    filmWas.current = film;
    if (was.id !== film.id) {
      newLengths.current = 'none';
      atOnceSaid.current = voicesAtOnce(film);
    } else if (newLengths.current === 'none' && photosHaveNewLengths(was, film)) {
      newLengths.current = 'due';
    }
    atOnceSaid.current &&= voicesAtOnce(film);
    if (left && left.missing.length > 0) {
      saySongsLeftOut(left);
    } else {
      sayOfSongs();
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [version]);

  // Files of the folder that could not be used: said when the editor is in view too, because during the premiere the notice came and went over the film.
  const skippedShown = useRef(false);
  useEffect(() => {
    const list = loaded.skipped ?? [];
    if (list.length === 0 || view !== 'normal' || openExport || skippedShown.current) {
      return;
    }
    skippedShown.current = true;
    toast(t('misc.app.skipped', { count: list.length }), {
      duration: 20000,
      description: (
        <ul className="mt-1 max-h-32 space-y-1 overflow-y-auto break-words select-text text-xs">
          {list.map((s) => (
            <li key={s.file}>
              <span className="font-medium">{baseName(s.file)}</span>: {s.message}
            </li>
          ))}
        </ul>
      ),
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [view, openExport, loaded.skipped]);

  // What Muninn proposes: one place for all of it (a dot in the header), shown once in the row under the preview.
  const suggestions = useMemo(() => {
    const list: { id: 'map' | 'pano'; icon: React.ReactNode; text: string; action: string; run: () => void; dismiss: () => void }[] = [];
    if (mapOffer && !offerDismissed && !hasMap) {
      list.push({ id: 'map', icon: <MapPin />, text: t('editor.suggest.mapText'), action: t('editor.suggest.mapAction'), run: addMap, dismiss: () => setOfferDismissed(true) });
    }
    if (panoOffer) {
      const ids = panoOffer;
      list.push({
        id: 'pano',
        icon: <GalleryHorizontal />,
        text: t('editor.suggest.panoText', { count: ids.length }),
        action: t('editor.suggest.panoAction'),
        run: () => {
          setPanoOffer(null);
          void joinPanorama(session, ids);
        },
        dismiss: () => setPanoSkipped((prev) => [...prev, ids.join(',')]),
      });
    }
    return list;
    // locale: the texts are built here, so a language switch builds them again
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mapOffer, offerDismissed, hasMap, panoOffer, addMap, session, locale]);
  // With a side panel open the row under the preview is narrow: the offer waits in the header's «Sugerencias».
  const inlineSuggestion = panelOpen ? null : (suggestions.find((x) => !inlineSeen.includes(x.id)) ?? null);
  // The offer stays in the row under the preview for a while, then it only lives in the header's «Sugerencias».
  const inlineId = view === 'normal' ? (inlineSuggestion?.id ?? null) : null;
  useEffect(() => {
    if (!inlineId) {
      return;
    }
    const timer = window.setTimeout(() => setInlineSeen((prev) => [...new Set([...prev, inlineId])]), 25000);
    return () => window.clearTimeout(timer);
  }, [inlineId]);

  const dragDepth = useRef(0);
  const onDrop = async (e: React.DragEvent): Promise<void> => {
    e.preventDefault();
    dragDepth.current = 0;
    setDropping(false);
    const { paths, mimes } = droppedPaths(e.dataTransfer.files, (f) => window.muninn.pathForFile(f));
    if (paths.length === 0) {
      return;
    }
    const dropped = sortDrop(await window.muninn.classify(paths), mimes);
    if (dropped.media.length === 0 && dropped.audio.length === 0 && dropped.folder !== null && takesFolders(session.current())) {
      // a film made by hand takes a whole folder, as «Añadir una carpeta» does
      await addFolder(dropped.folder);
      return;
    }
    if (dropped.project && dropped.media.length === 0 && dropped.audio.length === 0 && onOpenProject) {
      // a project file dropped on the editor opens it, as on the start screen
      onOpenProject(dropped.project);
      return;
    }
    if (dropped.media.length === 0 && dropped.audio.length === 0) {
      toast(t('editor.toast.dropOnly'), { description: dropped.folder ? t('editor.toast.dropFolder') : t('editor.toast.dropUnknown') });
      return;
    }
    // Songs go to the music track, as «Mis canciones» does; photos and videos to the film.
    await addSongFiles(dropped.audio);
    await addFiles(dropped.media);
  };

  const live = useMemo(
    () => ({
      set: (o: Parameters<Player['setLookOverrides']>[0]) => {
        playerRef.current?.setLookOverrides(o);
        const id = photoEditing.current;
        photoParts.current?.setLook(id && o?.clips && id in o.clips ? o.clips[id] : undefined);
      },
      compare: (on: boolean) => playerRef.current?.setLooksEnabled(on),
      // The mask overlay, the divider and the step compared come from different panels: each one sends only its own keys (null takes one off),
      // and the preview gets them all together (R1-6).
      view: (v: Parameters<Player['setDevelopView']>[0]) => {
        developView.current = { ...developView.current, ...v };
        playerRef.current?.setDevelopView(developView.current);
      },
    }),
    [],
  );

  // actions that never change, for the parts of the screen that are only drawn again when what they show does
  const seekTo = useStable((t: number) => playerRef.current?.seek(t));
  const changeSongs = useStable((next: Song[]) => changeMusic(() => next));
  const pickSongs = useStable(() => void addSongs());
  const selectScene = useStable(select);
  const reorderScenes = useStable((ids: string[]) => session.edit((p) => orderClips(p, ids)));
  const pickScenes = useStable(() => void pickAndAdd());
  const onSceneAction = useStable(sceneAction);
  const moveSceneTo = useStable((to: string, clipId: string) => {
    const ids = targetScenes();
    void moveToSection(to, ids.includes(clipId) ? ids : [clipId]);
  });
  /** The panels that use the playhead: a text, something over the picture, and a video scene (where to cut it). */
  const panelNeedsTime = selection?.type === 'text' || selection?.type === 'overlay' || (selection?.type === 'clips' && selection.ids.length === 1 && film.tracks.visual.find((c) => c.id === selection.ids[0])?.kind === 'video');
  const excludedCount = film.excluded.length;
  const missingSet = useMemo(() => new Set(missing), [missing]);
  const voiceClips = trackOf(film, 'voice')?.clips ?? [];
  const effectClips = trackOf(film, 'effects')?.clips ?? [];
  const hasLayers = (plan.texts?.length ?? 0) + (plan.overlays?.length ?? 0) + voiceClips.length + effectClips.length > 0;
  /** The offer shown once in the row under the preview; afterwards it lives in the header's «Sugerencias». */
  const inlineOffer = inlineSuggestion ? (
    <div role="status" data-testid={inlineSuggestion.id === 'map' ? 'map-offer' : 'pano-offer'} className="flex min-w-0 flex-1 items-center gap-2 text-xs [&_svg]:size-4 [&_svg]:shrink-0 [&_svg]:text-accent-text">
      {inlineSuggestion.icon}
      <span className="line-clamp-2 leading-tight" title={mapOffer && inlineSuggestion.id === 'map' ? t('editor.suggest.places', { places: f.list(mapOffer.places) }) : undefined}>
        {inlineSuggestion.text}
      </span>
      <Button variant="primary" className="h-7 shrink-0 px-3 text-xs" data-testid={inlineSuggestion.id === 'pano' ? 'pano-offer-join' : undefined} onClick={inlineSuggestion.run}>
        {inlineSuggestion.action}
      </Button>
      <Button variant="ghost" className="h-7 shrink-0 px-2 text-xs" onClick={() => setInlineSeen((prev) => [...prev, inlineSuggestion.id])}>
        {t('editor.suggest.later')}
      </Button>
    </div>
  ) : null;

  return (
    <CameraEditContext.Provider value={cameraEdit}>
    <div
      className="screen-in flex h-full flex-col"
      onDragEnter={(e) => {
        if (e.dataTransfer.types.includes('Files')) {
          dragDepth.current++;
        }
      }}
      onDragOver={(e) => {
        if (e.dataTransfer.types.includes('Files')) {
          e.preventDefault();
          setDropping(true);
        }
      }}
      onDragLeave={() => {
        // Enter and leave fire for every child the pointer crosses: the hint goes when the drag has left the whole window.
        dragDepth.current = Math.max(0, dragDepth.current - 1);
        if (dragDepth.current === 0) {
          setDropping(false);
        }
      }}
      onDrop={(e) => void onDrop(e)}
    >
      <header inert={session.opening !== null} className="flex h-16 shrink-0 items-center justify-between gap-4 px-6">
        <div className="flex min-w-0 items-center gap-2">
          <Tip label={t('editor.header.home')}>
            <Button variant="ghost" size={narrow ? 'icon' : 'default'} className={narrow ? undefined : 'px-3'} onClick={goHome} aria-label={t('editor.header.home')}>
              <ArrowLeft />
              {narrow ? null : t('editor.header.homeShort')}
            </Button>
          </Tip>
          <TitleEditor name={wholeFilm.name} onRename={rename} />
          <div className="ml-1 flex shrink-0 items-center">
            <Tip label={t('common.undo')} shortcut="Ctrl+Z">
              <Button variant="ghost" size="icon" onClick={() => { dismissUndoToast(); session.undo(); }} disabled={!session.canUndo} aria-label={t('common.undo')} className="disabled:opacity-100 disabled:text-muted-foreground/60">
                <Undo2 />
              </Button>
            </Tip>
            <Tip label={t('common.redo')} shortcut={t('editor.header.redoKeys')}>
              <Button variant="ghost" size="icon" onClick={() => { dismissUndoToast(); session.redo(); }} disabled={!session.canRedo} aria-label={t('common.redo')} className="disabled:opacity-100 disabled:text-muted-foreground/60">
                <Redo2 />
              </Button>
            </Tip>
          </div>
          <SaveBadge state={session.saveState} audioUpdating={session.audioUpdating} photosProcessing={session.photosProcessing} />
          <ProjectFileButton path={session.path} name={wholeFilm.name || t('misc.app.defaultFilmName')} project={wholeFilm} saveCopy={session.saveCopy} packageState={loaded.package} />
        </div>
        <div className="flex shrink-0 items-center gap-2">
          <AddMenu compact={cramped} tight={narrow} active={selection?.type === 'text' ? 'text' : selection?.type === 'overlay' ? (selection.mode === 'collage' ? 'collage' : currentOverlayIsBlur ? 'blur' : 'sticker') : null} onPick={onAdd} />
          <HeaderButton
            label={t('editor.header.photos')}
            tip={excludedCount > 0 ? t('editor.header.photosTipOut', { count: excludedCount }) : t('editor.header.photosTip')}
            icon={<Images />}
            narrow={cramped}
            tight={narrow}
            badge={excludedCount > 0 ? <span aria-hidden="true" data-testid="excluded-count" className={cn('rounded-full bg-accent text-[11px] font-semibold leading-none text-accent-foreground tabular', cramped ? 'absolute right-1 top-1 size-2.5 text-transparent' : 'px-1.5 py-1')}>{excludedCount}</span> : null}
            onClick={() => setExcludedOpen(true)}
          />
          {suggestions.length > 0 ? (
            <Popover>
              <Tip label={t('editor.header.tipNamed', { name: t('editor.header.suggestionsShort'), tip: t('editor.header.suggestionsTip') })}>
                <PopoverTrigger asChild>
                  <Button variant="outline" size={narrow ? 'icon' : 'default'} aria-label={t('editor.header.suggestionsCount', { count: suggestions.length })} className="relative">
                    <Sparkles />
                    {narrow ? <span aria-hidden="true" className="absolute right-1 top-1 size-2.5 rounded-full bg-accent" /> : <>{t('editor.header.suggestionsShort')} <span className="rounded-full bg-accent px-1.5 py-1 text-[11px] font-semibold leading-none text-accent-foreground tabular">{suggestions.length}</span></>}
                  </Button>
                </PopoverTrigger>
              </Tip>
              <PopoverContent align="end" className="w-[360px] space-y-3 p-4" aria-label={t('editor.header.suggestions')}>
                {suggestions.map((x) => (
                  <div key={x.id} className="space-y-2">
                    <p className="flex items-start gap-2 text-sm [&_svg]:mt-0.5 [&_svg]:size-4 [&_svg]:shrink-0 [&_svg]:text-accent-text">
                      {x.icon}
                      {x.text}
                    </p>
                    <div className="flex items-center gap-2">
                      <Button variant="primary" onClick={x.run}>
                        {x.action}
                      </Button>
                      <Button variant="ghost" onClick={x.dismiss}>
                        {t('editor.suggest.noThanks')}
                      </Button>
                    </div>
                  </div>
                ))}
              </PopoverContent>
            </Popover>
          ) : null}
          <HeaderButton
            label={t('editor.header.sound')}
            tip={t('editor.header.soundTip')}
            icon={<AudioLines />}
            narrow={cramped}
            tight={narrow}
            pressed={audioOpen}
            onClick={() => {
              if (audioOpen) {
                setAudioOpen(false);
              } else {
                openAudio(audioTab, null);
              }
            }}
          />
          <HeaderButton
            label={t('editor.header.settings')}
            tip={t('editor.header.settingsTip')}
            icon={<SlidersHorizontal />}
            narrow={cramped}
            tight={narrow}
            pressed={settingsOpen}
            onClick={() => {
              setSettingsOpen((o) => !o);
              setSelection(null);
              setAudioOpen(false);
            }}
          />
          {/* The covers and the queue live in «Exportar»; the count on it says that jobs are waiting there. */}
          <HeaderButton
            label={t('editor.header.export')}
            ariaLabel={queued > 0 ? t('editor.header.exportQueued', { count: queued }) : undefined}
            tip={t('editor.header.exportTip')}
            shortcut="Ctrl+E"
            icon={<Download />}
            narrow={narrow}
            tight={narrow}
            variant="primary"
            badge={queued > 0 ? <span aria-hidden="true" data-testid="export-queue-count" className="absolute -right-1.5 -top-1.5 grid h-5 min-w-5 place-items-center rounded-full bg-foreground px-1 text-[11px] font-semibold leading-none text-background tabular">{queued}</span> : null}
            onClick={requestExport}
          />
          <ThemeToggle theme={theme} toggle={toggleTheme} />
        </div>
      </header>

      <SectionTabs session={session} onAdd={addSection} />
      <MissingBanner missing={missing} busy={relinkBusy} canRelink={canRelink} onRelink={() => void relink()} />

      <div inert={session.opening !== null} className={cn('flex min-h-0 flex-1 transition-opacity', session.opening !== null && 'opacity-60', photoEdit && 'fixed inset-0 z-40 bg-background')} role={photoEdit ? 'region' : undefined} aria-label={photoEdit ? t('editor.photo.title') : undefined} data-testid={photoEdit ? 'photo-editor' : undefined}>
        <div className="flex min-w-0 flex-1 flex-col">
          {photoEdit && photoClip ? (
            <PhotoEditorBar
              subtitle={t('inspector.clip.sceneOf', { index: film.tracks.visual.indexOf(photoClip) + 1, total: film.tracks.visual.length })}
              canUndo={session.canUndo}
              canRedo={session.canRedo}
              onUndo={() => {
                dismissUndoToast();
                session.undo();
              }}
              onRedo={() => {
                dismissUndoToast();
                session.redo();
              }}
              onPrev={((id) => (id ? () => openPhotoEditor(id) : null))(neighbourPhoto(film.tracks.visual, photoClip.id, -1))}
              onNext={((id) => (id ? () => openPhotoEditor(id) : null))(neighbourPhoto(film.tracks.visual, photoClip.id, 1))}
              onClose={closePhotoEditor}
            />
          ) : null}
          <main className={cn('relative flex min-h-0 flex-1 flex-col items-center', photoEdit ? 'px-4 pb-4' : 'px-8')}>
            <div
              ref={viewport}
              className={cn('relative flex min-h-0 items-center justify-center', view === 'normal' ? 'w-full flex-1' : 'fixed inset-0 z-50 bg-black', photoEdit && 'overflow-hidden rounded-2xl bg-black/90', photoEdit && 'data-[pan=grabbing]:cursor-grabbing data-[pan=space]:cursor-grab data-[pan=zoomed]:cursor-grab')}
            >
              <div className="group relative" style={photoEdit ? { ...photoZoom.boxStyle, width: fit.width, height: fit.height } : { width: fit.width, height: fit.height }}>
                <canvas ref={glowRef} width={32} height={18} aria-hidden="true" className={cn('pointer-events-none absolute -inset-[8%] -z-10 h-[116%] w-[116%] rounded-[48px] blur-[56px] saturate-150 transition-opacity', (view !== 'normal' || photoEdit) && 'hidden')} style={{ opacity: 'var(--glow-opacity)' }} />
                {/* React sets no place on the canvases: a part of a photo is put where it goes in the same task that draws it (`placePart`) */}
                <canvas ref={behindRef} aria-hidden="true" data-testid="photo-behind" className={cn('pointer-events-none absolute inset-0 size-full bg-black', !photoEdit && 'hidden')} />
                <canvas
                  key={glEpoch}
                  ref={canvasRef}
                  onClick={photoEdit ? undefined : toggle}
                  onDoubleClick={() => {
                    // In the big editor a double click fits the photo again; on a photo scene it opens the big editor, elsewhere full screen
                    if (photoEditRef.current) {
                      photoZoom.fit();
                    } else if (currentId && canEditPhoto(film.tracks.visual.find((c) => c.id === currentId))) {
                      openPhotoEditor(currentId);
                    } else {
                      toggleFull();
                    }
                  }}
                  aria-label={t('editor.preview.label')} className={cn('absolute inset-0 size-full bg-black', !photoEdit && 'cursor-pointer', view === 'normal' && !photoEdit ? 'rounded-2xl shadow-2xl ring-1 ring-white/10' : 'rounded-none')} />
                <canvas
                  ref={freezeRef}
                  aria-hidden="true"
                  data-testid="preview-freeze"
                  className={cn('pointer-events-none absolute inset-0 size-full', !frozen && 'invisible', view === 'normal' && !photoEdit ? 'rounded-2xl' : 'rounded-none')}
                />
                {frozen && session.photosProcessing === 0 ? (
                  <span role="status" data-testid="preview-updating" className="pointer-events-none absolute left-3 top-3 flex items-center gap-1.5 rounded-full bg-black/65 px-2.5 py-1 text-[11px] text-white">
                    <Spinner className="size-3" /> {t('editor.preview.updating')}
                  </span>
                ) : null}
                {emptyFilm ? (
                  <div data-testid="editor-empty" className="absolute inset-0 z-20 flex flex-col items-center justify-center gap-4 rounded-2xl bg-black/80 p-6 text-center text-white">
                    <p className="font-display text-2xl font-semibold">{t(session.document.films.length > 1 ? 'sections.emptyTitle' : 'editor.empty.title')}</p>
                    <p className="max-w-md text-sm text-white/75">{t('editor.empty.hint')}</p>
                    <div className="flex flex-wrap justify-center gap-2">
                      <Button variant="primary" data-testid="editor-empty-photos" onClick={() => void pickAndAdd()}>
                        <ImagePlus /> {t('editor.empty.addPhotos')}
                      </Button>
                      <Button variant="outline" className="border-white/40 text-white hover:bg-white/15" data-testid="editor-empty-folder" onClick={() => void pickFolderAndAdd()}>
                        <FolderOpen /> {t('editor.empty.addFolder')}
                      </Button>
                      <Button variant="outline" className="border-white/40 text-white hover:bg-white/15" data-testid="editor-empty-music" onClick={() => void addSongs()}>
                        <Music /> {t('editor.empty.addMusic')}
                      </Button>
                    </div>
                  </div>
                ) : null}
                {view === 'normal' && !photoEdit && !emptyFilm ? (
                  <Tip label={t('editor.preview.fullscreen')} shortcut="F">
                    <button type="button" onClick={toggleFull} aria-label={t('editor.preview.fullscreen')} className="absolute right-3 top-3 z-10 grid size-8 place-items-center rounded-lg bg-black/55 text-white opacity-0 backdrop-blur-md transition-opacity hover:bg-black/75 focus-visible:opacity-100 group-hover:opacity-100">
                      <Maximize2 className="size-4" />
                    </button>
                  </Tip>
                ) : null}
                {session.photosProcessing > 0 ? (
                  <span role="status" data-testid="photos-processing" className="pointer-events-none absolute left-3 top-3 flex items-center gap-1.5 rounded-full bg-black/65 px-2.5 py-1 text-[11px] text-white">
                    <Spinner className="size-3" /> {t('editor.saveBadge.processing')}
                  </span>
                ) : null}
                {/* what is marked on the photo scales with it; the pointer goes through to the canvas */}
                <div ref={photoZoom.contentRef} data-testid="photo-zoomed" className="pointer-events-none absolute inset-0 z-10" style={{ transformOrigin: 'center' }}>
                {split !== null && view === 'normal' ? <SplitHandle value={split} onChange={(v) => setSplitAt(v)} className="pointer-events-auto" /> : null}
                {cameraShown && cameraKb && cameraTarget ? (
                  <CameraLayer rects={pointsOf(cameraKb).map((p) => p.rect)} selected={Math.min(cameraTarget.index, pointsOf(cameraKb).length - 1)} onSelect={(i) => setCamera(cameraTarget.clipId, i)} onCommit={commitCamera} wheelOnFrame={!!photoEdit} />
                ) : null}
                </div>
                <AtTime clock={playhead} follow={view === 'normal' && !photoEdit}>
                  {(time) => (
                    <>
                    <OverlayLayer
                      overlays={view === 'normal' && !photoEdit ? (plan.overlays ?? []) : []}
                      frame={{ width: plan.width, height: plan.height }}
                      fps={fps}
                      time={time}
                      selectedId={selection?.type === 'overlay' ? selection.id : null}
                      editingEnd={editingEnd}
                      onSelect={(id) => {
                        setSettingsOpen(false);
                        setEditingEnd(false);
                        setSelection({ type: 'overlay', id });
                      }}
                      onLive={liveOverlay}
                      onCommit={commitOverlay}
                    />
                    <TextOverlay
                      texts={view === 'normal' && !photoEdit ? (plan.texts ?? []) : []}
                      frame={{ width: plan.width, height: plan.height }}
                      fps={fps}
                      time={time}
                      shownWidth={fit.width}
                      selectedId={selection?.type === 'text' ? selection.id : null}
                      revision={textRevision}
                      onSelect={(id) => {
                        setSettingsOpen(false);
                        setSelection({ type: 'text', id });
                      }}
                      onLive={liveText}
                      onCommit={commitText}
                    />
                    </>
                  )}
                </AtTime>
                {subtitle && !photoEdit ? (
                  <p className="pointer-events-none absolute inset-x-[6%] bottom-[7%] z-10 text-center font-medium leading-snug text-white" style={{ fontSize: `${Math.max(11, fit.height * ((film.subtitles?.style?.size ?? 5.2) / 100))}px`, [film.subtitles?.style?.position === 'top' ? 'top' : 'bottom']: '7%', ...(film.subtitles?.style?.position === 'top' ? { bottom: 'auto' } : {}) }}>
                    <span className={cn('whitespace-pre-line rounded-md px-2.5 py-0.5 [box-decoration-break:clone]', film.subtitles?.style?.background === false ? '[text-shadow:0_1px_6px_rgba(0,0,0,.9)]' : 'bg-black/55')}>{subtitle.text}</span>
                  </p>
                ) : null}
                {!playing && !error && !glLost && !photoEdit && !emptyFilm ? (
                  <button
                    type="button"
                    onClick={toggle}
                    aria-label={t('common.play')}
                    className={`absolute left-1/2 grid size-14 -translate-x-1/2 place-items-center ${view === 'normal' ? 'bottom-6' : 'top-1/2 -translate-y-1/2'} rounded-full bg-black/55 text-white backdrop-blur-md transition-[transform,opacity] hover:scale-105 focus-visible:opacity-100 ${hasPlayed ? 'opacity-0 group-hover:opacity-100' : 'pop-in'}`}
                  >
                    <Play className="ml-0.5 size-6 fill-current" />
                  </button>
                ) : null}
                {error || glLost ? (
                  <div role="alert" data-testid="preview-problem" className={cn('absolute inset-0 z-30 grid place-items-center bg-black/70 p-6 text-center text-sm', view === 'normal' && 'rounded-2xl')}>
                    {glLost === 'recovering' ? (
                      <p className="flex items-center justify-center gap-2 text-white">
                        <Spinner /> {t('editor.preview.recovering')}
                      </p>
                    ) : (
                      <div className="w-full max-w-[420px] space-y-4 rounded-xl border border-border bg-surface p-5 text-foreground shadow-xl">
                        <p className="font-medium">{t('editor.preview.stopped')}</p>
                        <div className="flex flex-wrap items-center justify-center gap-2">
                          <Button variant="primary" onClick={retryPreview}>
                            {t('editor.preview.tryAgain')}
                          </Button>
                          {onReopen ? (
                            <Button variant="secondary" onClick={onReopen}>
                              {t('editor.preview.reopen')}
                            </Button>
                          ) : null}
                          <Button variant="secondary" disabled={restarting} onClick={() => void restartMuninn()}>
                            {restarting ? <Spinner /> : null}
                            {t('editor.preview.restart')}
                          </Button>
                        </div>
                        {retried ? <p className="text-xs text-muted-foreground">{t('editor.preview.restartHint')}</p> : null}
                        <details className="text-left text-xs text-muted-foreground">
                          <summary className="mx-auto w-fit cursor-pointer rounded-md px-2 py-1 hover:text-foreground">{t('misc.app.viewDetails')}</summary>
                          <p className="mt-2 max-h-28 overflow-y-auto break-words rounded-lg bg-raised p-2.5 font-mono select-text">{glLost === 'failed' ? t('editor.preview.gpuFailed') : t('editor.preview.cannotShow', { error: error ?? '' })}</p>
                        </details>
                      </div>
                    )}
                  </div>
                ) : null}
              </div>
              {photoEdit ? <ZoomBar zoom={photoZoom} className="absolute bottom-3 right-3" /> : null}
              {photoEdit ? <SharpeningNote active={sharpening && session.photosProcessing === 0} className="absolute bottom-3 left-3" /> : null}
              {view !== 'normal' ? (
                <AtTime clock={playhead}>
                  {(time) => (
                    <FullOverlay
                      mode={view === 'premiere' ? 'premiere' : 'full'}
                      playing={playing}
                      time={time}
                      duration={duration}
                      chapters={chapters}
                      clipStarts={clipStarts}
                      muted={muted}
                      showEnd={view === 'premiere' && hasPlayed && !playing && !resuming}
                      onToggle={toggle}
                      onSeek={seekTo}
                      onMute={toggleMuted}
                      onExit={exitView}
                      onSave={() => {
                        exitView();
                        requestExport();
                      }}
                    />
                  )}
                </AtTime>
              ) : null}
            </div>

            {photoEdit ? null : mode === 'timeline' ? (
              <div className="mt-2 flex max-h-[clamp(250px,54vh,460px)] w-full shrink-0 flex-col" onDoubleClick={onStripDoubleClick}>
                <div className="flex h-10 shrink-0 items-center gap-2">
                  <Tip label={playing ? t('common.pause') : t('common.play')} shortcut={t('editor.shortcuts.playKeys')}>
                    <Button variant="secondary" size="icon" className="size-8" onClick={toggle} aria-label={playing ? t('common.pause') : t('common.play')}>
                      {playing ? <Pause className="fill-current" /> : <Play className="fill-current" />}
                    </Button>
                  </Tip>
                  <PlayTime clock={playhead} duration={duration} />
                  <FitToMusic session={session} onAddSongs={() => void addSongs()} />
                  {inlineSuggestion ? inlineOffer : <p className="min-w-0 flex-1 truncate px-2 text-xs text-muted-foreground" aria-live="off">{chapter ? t('editor.scrubber.chapter', { title: chapter }) : ''}</p>}
                  <MuteButton muted={muted} onClick={toggleMuted} />
                  <ModeToggle mode={mode} onChange={setMode} />
                </div>
                <Timeline
                  ref={timelineRef}
                  session={session}
                  film={film}
                  plan={plan}
                  thumbnails={preview.thumbnails}
                  fps={fps}
                  duration={duration}
                  clock={playhead}
                  playing={playing}
                  selection={selection}
                  clipStarts={clipStartMap}
                  ripple={rippleOn}
                  onRipple={setRippleOn}
                  select={select}
                  onSeek={(t) => {
                    rangeEnd.current = null;
                    playerRef.current?.seek(t);
                  }}
                  onReveal={(kind, id) => (kind === 'text' ? revealText(id) : revealOverlay(id))}
                  onAudio={(tab, id) => openAudio(tab, id)}
                  onSong={selectSong}
                  onSongs={changeMusic}
                  onRemoveSong={removeSong}
                  onSplit={splitHere}
                  onDuplicate={duplicateScenes}
                  canSplit={currentId !== null && currentId !== 'intro' && canSplit(film.tracks.visual.find((c) => c.id === currentId))}
                  canDuplicate={targetScenes().length > 0}
                  onAddText={() => onAdd('text')}
                />
              </div>
            ) : (
            <div className="mt-2 grid w-full max-w-[1100px] shrink-0 grid-cols-[196px_minmax(0,1fr)] gap-x-4 gap-y-1">
              <div />
              <div className="flex h-8 items-center justify-between gap-3">
                {inlineSuggestion ? inlineOffer : <p className="min-w-0 truncate text-xs text-muted-foreground" aria-live="off">{chapter ? t('editor.scrubber.chapter', { title: chapter }) : ''}</p>}
                <div className="flex shrink-0 items-center gap-2">
                  <FitToMusic session={session} onAddSongs={() => void addSongs()} />
                  <ModeToggle mode={mode} onChange={setMode} />
                </div>
              </div>
              <div className="flex h-10 items-center gap-2">
                <Tip label={playing ? t('common.pause') : t('common.play')} shortcut={t('editor.shortcuts.playKeys')}>
                  <Button variant="secondary" size="icon" onClick={toggle} aria-label={playing ? t('common.pause') : t('common.play')}>
                    {playing ? <Pause className="fill-current" /> : <Play className="fill-current" />}
                  </Button>
                </Tip>
                <PlayTime clock={playhead} duration={duration} />
                <MuteButton muted={muted} onClick={toggleMuted} />
              </div>
              <AtTime clock={playhead}>{(time) => <Scrubber duration={duration} time={time} chapters={chapters} clipStarts={clipStarts} onSeek={seekTo} />}</AtTime>
              <MusicLabel count={withoutRepeats(songs).length} pressed={audioOpen && audioTab === 'sounds'} onOpen={() => openAudio('sounds', null, 'music')} />
              <MusicLane compact film={film} duration={duration} clock={playhead} onChange={changeSongs} onRemove={removeSong} onAdd={pickSongs} />
              {hasLayers ? (
                <>
                  <div className="flex h-6 items-center gap-1.5 text-xs text-muted-foreground">
                    <Layers className="size-3.5" />
                    {t('editor.lanes.textsAndLayers')}
                    {voiceClips.length + effectClips.length > 0 ? (
                      <Tip label={lanesOpen ? t('editor.lanes.hide') : t('editor.lanes.show')}>
                        <button type="button" aria-label={t('editor.lanes.voiceAndSounds')} aria-expanded={lanesOpen} onClick={() => setLanesOpen((o) => !o)} className="ml-auto grid size-6 place-items-center rounded text-muted-foreground transition-colors hover:text-foreground">
                          <ChevronDown className={cn('size-4 transition-transform', !lanesOpen && '-rotate-90')} />
                        </button>
                      </Tip>
                    ) : null}
                  </div>
                  <CombinedLane
                    texts={plan.texts ?? []}
                    overlays={plan.overlays ?? []}
                    voice={voiceClips}
                    effects={effectClips}
                    fps={fps}
                    duration={duration}
                    clock={playhead}
                    selectedText={selection?.type === 'text' ? selection.id : null}
                    selectedOverlay={selection?.type === 'overlay' ? selection.id : null}
                    selectedAudio={audioOpen ? audioClip : null}
                    onText={(id) => {
                      setSettingsOpen(false);
                      setSelection({ type: 'text', id });
                      revealText(id);
                    }}
                    onOverlay={(id) => {
                      setSettingsOpen(false);
                      setEditingEnd(false);
                      setSelection({ type: 'overlay', id });
                      revealOverlay(id);
                    }}
                    onAudio={(tab, id) => openAudio(tab, id)}
                  />
                </>
              ) : null}
              {lanesOpen && voiceClips.length + effectClips.length > 0 ? (
                <AudioLanes film={film} duration={duration} clock={playhead} session={session} videoSpans={videoSpans} selectedClip={audioOpen ? audioClip : null} onSelectClip={(id) => openAudio(audioTab, id)} />
              ) : null}
            </div>
            )}
          </main>

          {mode === 'board' && !photoEdit ? (
          <footer className="mt-2 h-[112px] shrink-0 px-6" onDoubleClick={onStripDoubleClick}>
            <Storyboard
              film={film}
              visible={visible}
              thumbnails={preview.thumbnails}
              currentId={currentId}
              selection={selection}
              onSelect={selectScene}
              onReorder={reorderScenes}
              onAdd={pickScenes}
              onAction={onSceneAction}
              missing={missingSet}
              sections={otherSections}
              onMoveTo={moveSceneTo}
            />
          </footer>
          ) : null}
        </div>

        {panelOpen ? (
          <div className="animate-in slide-in-from-right-6 fade-in-0 duration-200">
            {audioOpen ? (
              <AudioPanel session={session} transport={transport} clock={playhead} tab={audioTab} onTab={setAudioTab} clipId={audioClip} onClip={setAudioClip} onClose={() => setAudioOpen(false)} onSongs={changeMusic} onAddSongs={pickSongs} onRemoveSong={removeSong} soundsRequest={soundsRequest} />
            ) : (
              <AtTime clock={playhead} follow={panelNeedsTime} step={playing ? 0.25 : 0}>
                {(time) => (
                  <Inspector
                    session={session}
                    selection={selection}
                    settingsOpen={settingsOpen}
                    autoKenBurns={autoKenBurns.current}
                    onClose={() => {
                      if (photoEditRef.current) {
                        closePhotoEditor();
                        return;
                      }
                      setSelection(null);
                      setSettingsOpen(false);
                    }}
                    onOpenPhotoEditor={openPhotoEditor}
                    photoMode={!!photoEdit}
                    onSelect={(s) => select(s, s?.type === 'intro' ? { clipId: 'intro' } : null)}
                    onRemove={remove}
                    onMoveToSection={(to, ids) => void moveToSection(to, ids)}
                    onVary={onVary}
                    projectName={wholeFilm.name}
                    previousVersion={previousVersion ?? null}
                    text={{
                      frame: { width: plan.width, height: plan.height },
                      clipStarts: clipStartMap,
                      time,
                      backdropSrc: preview.thumbnails[currentId ?? ''] ?? null,
                      onLive: liveText,
                      onReveal: revealText,
                    }}
                    overlay={{
                      clipStarts: clipStartMap,
                      filmSeconds: duration,
                      time,
                      editingEnd,
                      onEditingEnd: setEditingEnd,
                      onLive: liveOverlay,
                      onReveal: revealOverlay,
                      onAddSticker: (id) => void addSticker(id),
                      onCollageCreated: (clipId) => {
                        setSelection({ type: 'clips', ids: [clipId] });
                        pendingCollage.current = { id: clipId, at: Date.now() };
                      },
                    }}
                    live={live}
                    onSeek={seekTo}
                  />
                )}
              </AtTime>
            )}
          </div>
        ) : null}
      </div>

      {dropping ? (
        <div className="pointer-events-none absolute inset-3 z-30 grid place-items-center rounded-2xl border-2 border-dashed border-accent bg-background/70 backdrop-blur-sm">
          <p className="font-display text-2xl font-semibold">{t('editor.drop.hint')}</p>
        </div>
      ) : null}

      <ShortcutsSheet open={shortcutsOpen} onOpenChange={setShortcutsOpen} />
      <ExportDialog
        open={openExport}
        onOpenChange={onExportOpenChange}
        project={project}
        whole={wholeFilm}
        projectPath={loaded.path}
        playhead={openExport ? playhead.get() : 0}
        onUseCanvas={(aspect, reframe) => applyCanvas(session, aspect, reframe)}
      />
      <ExcludedDrawer
        open={excludedOpen}
        onOpenChange={setExcludedOpen}
        project={project}
        onAdded={(p, n, base) => {
          session.adopt(p, base);
          const toastId = toast.success(n === 1 ? t('editor.toast.addedInPlace') : t('editor.toast.added', { count: n }));
          void autoTrimAdded(session, base, p, { signal: closing.current?.signal, toastId });
        }}
        onAddFiles={() => {
          setExcludedOpen(false);
          void pickAndAdd();
        }}
        onShowClip={(id) => {
          setSettingsOpen(false);
          setSelection({ type: 'clips', ids: [id] });
          const at = shownAt(id);
          if (at !== null) {
            seekFilm(
              at,
              {
                set: (t) => {
                  timeRef.current = t;
                  setTime(t);
                },
              },
              playerRef.current,
            );
          }
        }}
      />
      <MissingDialog
        open={missingOpen && missing.length > 0 && packageNotice === null}
        missing={missing}
        total={Math.max(mediaTotal, missing.length)}
        lastPlaces={loaded.lastPlaces ?? NO_PLACES}
        doubts={lastSearch?.doubts ?? NO_DOUBTS}
        found={lastSearch?.found ?? null}
        busy={relinkBusy}
        canRelink={canRelink}
        onRelink={() => void relink()}
        onClose={() => setMissingOpen(false)}
      />
      <Dialog open={packageNotice !== null} onOpenChange={(open) => (open ? undefined : setPackageNotice(null))}>
        <DialogContent role="alertdialog" title={t('editor.toast.packageTitle')} description={packageNotice ?? ''} closable className="w-[min(520px,calc(100vw-48px))]" data-testid="package-notice">
          <div className="flex justify-end">
            <Button variant="primary" autoFocus onClick={() => setPackageNotice(null)}>
              {t('editor.toast.understood')}
            </Button>
          </div>
        </DialogContent>
      </Dialog>
    </div>
    </CameraEditContext.Provider>
  );
}

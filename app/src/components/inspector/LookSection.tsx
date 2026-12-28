import type { Look } from 'muninn-renderer';
import * as React from 'react';
import { useEffect, useState } from 'react';
import { toast } from 'sonner';
import { LookEditor, type FaceInfo } from '@/components/inspector/LookEditor';
import type { ColorInfo } from '@/components/inspector/ColorizePanel';
import type { RestorePair } from '@/components/inspector/RestorePanel';
import { sceneClips } from '@/lib/pair';
import { applyLookChange, patchLook, setClipLooks, setFilmLook } from '@/lib/look';
import type { RestoreMode } from 'muninn-renderer';
import { friendlyError } from '@/lib/errors';
import { cancellable, changeProject, progressOf } from '@/lib/projectWork';
import { isCancelled, rpc } from '@/lib/rpc';
import type { ProjectReply } from '@/lib/types';
import type { Session } from '@/lib/session';
import { useT } from '@/lib/i18n';
import { useModelsRevision } from '@/lib/modelFeatures';

/** What the editor screen gives the inspector to preview looks on the live player without waiting for the server. */
export interface LiveLook {
  set: (overrides: { film?: Look | null; clips?: Record<string, Look | null> } | null) => void;
  compare: (on: boolean) => void;
  /** Editor-only view helpers: mask overlay (mask id), before / after divider (0..1, null off) and, with it, the before / after of one retouch step. */
  view?: (v: { maskOverlay?: string | null; split?: number | null; step?: { clip: string; before: Look | null; after: Look | null } | null }) => void;
}

interface UpscaleInfo {
  available: boolean;
  items: { clipId: string; width: number; height: number; scale: number }[];
}

/** A photo that could not be looked at: the panel says that no face was seen instead of looking for ever. */
const NO_FACES: FaceInfo = { available: true, faces: 0, eyes: [], spots: [] };

const faceCache = new Map<string, Promise<FaceInfo>>();

/** What the server sees in a photo (faces, eyes, red pupils), asked once per file. */
function photoFaces(source: string): Promise<FaceInfo> {
  let p = faceCache.get(source);
  if (!p) {
    p = rpc<FaceInfo>('look.faces', { source }).promise;
    faceCache.set(source, p);
    p.catch(() => faceCache.delete(source));
  }
  return p;
}

const colorCache = new Map<string, Promise<ColorInfo>>();

/** Whether a photo is black and white or sepia (so "Colorear" is suggested), asked once per file. */
function photoColor(source: string): Promise<ColorInfo> {
  let p = colorCache.get(source);
  if (!p) {
    p = rpc<ColorInfo>('look.colorInfo', { source }).promise;
    colorCache.set(source, p);
    p.catch(() => colorCache.delete(source));
  }
  return p;
}

interface LookSectionProps {
  session: Session;
  ids: string[] | null;
  live: LiveLook;
  part?: 'all' | 'aspect' | 'crop' | 'more';
}

/**
 * "Aspecto" of one photo, several photos (`ids`) or the whole film (`ids` null): reads and writes the project through the session. While the film
 * plays the panel is drawn again with each tick of the clock: this part, with dozens of tiles and sliders, has nothing to do with the clock.
 */
export const LookSection = React.memo(LookSectionView, (a, b) => a.session === b.session && a.live === b.live && a.part === b.part && a.ids?.join() === b.ids?.join());

function LookSectionView({ session, ids, live, part = 'all' }: LookSectionProps): React.JSX.Element | null {
  const { t } = useT();
  const { project, preview, edit } = session;
  const film = project.films[0];
  const [upscale, setUpscale] = useState<UpscaleInfo | null>(null);
  const [faces, setFaces] = useState<{ source: string; info: FaceInfo } | null>(null);
  const [color, setColor] = useState<{ source: string; info: ColorInfo } | null>(null);
  const models = useModelsRevision();
  // the right photo of a diptych is listed as a scene of its own, so its look is edited like any photo's
  const clips = film ? sceneClips(film) : [];
  const targets = ids ? clips.filter((c) => ids.includes(c.id) && (c.kind === 'photo' || c.kind === 'video')) : [];
  const video = targets.length > 0 && targets.every((c) => c.kind === 'video');
  const photos = clips.filter((c) => c.kind === 'photo');
  // The film-wide panel shows its filters on a photo from the middle of the film (the first one is often a dark or empty shot).
  const first = ids ? targets[0] : (photos[Math.min(4, photos.length - 1)] ?? undefined);
  const outputKey = `${project.output.width}x${project.output.height}`;

  useEffect(() => {
    if (!ids) {
      return;
    }
    let alive = true;
    void rpc<UpscaleInfo>('look.upscaleInfo', { project }).promise.then((r) => alive && setUpscale(r)).catch(() => undefined);
    return () => {
      alive = false;
    };
    // The answer depends on the clips, the output size and the models on disk, not on every look tweak.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ids?.join(','), outputKey, clips.length, models]);

  const singleSource = ids && targets.length === 1 && !video ? targets[0]?.source : undefined;
  useEffect(() => {
    if (!singleSource) {
      return;
    }
    let alive = true;
    if (models > 0) {
      // a download just ended: what the photo shows may be known now
      faceCache.delete(singleSource);
    }
    void photoFaces(singleSource).then((info) => alive && setFaces({ source: singleSource, info })).catch(() => alive && setFaces({ source: singleSource, info: NO_FACES }));
    return () => {
      alive = false;
    };
  }, [singleSource, models]);

  useEffect(() => {
    if (!singleSource) {
      return;
    }
    let alive = true;
    if (models > 0) {
      colorCache.delete(singleSource);
    }
    void photoColor(singleSource).then((info) => alive && setColor({ source: singleSource, info })).catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [singleSource, models]);

  if (!film || (ids && targets.length === 0)) {
    return null;
  }
  const targetIds = targets.map((c) => c.id);
  const look: Look | null = ids ? (first?.look ?? null) : (film.look ?? null);
  const thumb = first ? (preview.thumbnails[first.id] ?? null) : null;
  const small = ids && targets.length === 1 ? (upscale?.items.find((i) => i.clipId === first?.id) ?? null) : null;

  const apply = (next: Look | null, chosen: Partial<Look>): void => {
    // Several photos: each keeps its own per-picture data; only what the user changed reaches it.
    edit((p) => (ids ? setClipLooks(p, targetIds, (own) => (targets.length > 1 ? applyLookChange(own, look, next, chosen) : next)) : setFilmLook(p, next)), { kind: 'none' });
  };
  const onLive = (next: Look | null, chosen: Partial<Look>): void => {
    const own = new Map(targets.map((c) => [c.id, c.look ?? null]));
    live.set(ids ? { clips: Object.fromEntries(targetIds.map((id) => [id, targets.length > 1 ? applyLookChange(own.get(id), look, next, chosen) : next])) } : { film: next });
  };
  const auto = async (): Promise<void> => {
    try {
      await changeProject(session, { title: t('inspector.lookSection.looking') }, async (base, notice) => (await cancellable(notice, rpc<ProjectReply>('look.autoAll', { project: base, clipIds: ids ? targetIds : null }, progressOf(notice)))).project);
      toast.success(ids ? t('inspector.lookSection.autoDoneClips') : t('inspector.lookSection.autoDoneAll'), { action: { label: t('common.undo'), onClick: session.undoAction() } });
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error(t('inspector.lookSection.autoFailed'), { description: friendlyError(e) });
      }
    }
  };
  const matchTones = async (): Promise<void> => {
    try {
      await changeProject(session, { title: t('inspector.lookSection.matching') }, async (base, notice) => (await cancellable(notice, rpc<ProjectReply>('look.match', { project: base, clipIds: ids ? targetIds : null, mode: ids ? 'group' : 'neighbours' }, progressOf(notice)))).project);
      toast.success(t('inspector.lookSection.matchDone'), { action: { label: t('common.undo'), onClick: session.undoAction() } });
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error(t('inspector.lookSection.matchFailed'), { description: friendlyError(e) });
      }
    }
  };
  const importLut = async (): Promise<void> => {
    const file = await window.muninn.pickLut();
    if (!file) {
      return;
    }
    try {
      const info = await rpc<{ path: string; name: string }>('look.importLut', { path: file }).promise;
      const chosen = { lut: info.path, lutIntensity: null };
      apply(patchLook(look, chosen), chosen);
      toast.success(t('inspector.lookSection.filterReady', { name: info.name }));
    } catch (e) {
      toast.error(t('inspector.lookSection.filterFailed'), { description: friendlyError(e) });
    }
  };

  const restorePreview = async (mode: RestoreMode, amount: number): Promise<RestorePair> => {
    return rpc<RestorePair>('look.restorePreview', { source: singleSource, mode, amount }).promise;
  };

  // The colour step is shown after the restoration the clip asks for, as the export does it.
  const colorPreview = async (amount: number): Promise<RestorePair> => {
    return rpc<RestorePair>('look.restorePreview', { source: singleSource, mode: first?.look?.restore ?? 'off', amount: first?.look?.restoreAmount ?? 1, colorize: true, colorizeAmount: amount }).promise;
  };

  return (
    <LookEditor
      key={ids ? targetIds.join(',') : 'film'}
      scope={ids ? 'clip' : 'film'}
      part={part}
      video={video}
      onMatch={(ids ? targets.length : photos.length) >= 2 ? () => void matchTones() : undefined}
      look={look}
      thumb={thumb}
      luts={preview.plan.luts}
      aspect={first && first.sourceWidth > 0 ? first.sourceWidth / first.sourceHeight : 4 / 3}
      onCommit={apply}
      onLive={onLive}
      onCompare={live.compare}
      onView={live.view}
      onAuto={() => void auto()}
      onImportLut={() => void importLut()}
      source={singleSource}
      output={project.output}
      filmLook={ids ? (film.look ?? null) : null}
      faces={singleSource && faces?.source === singleSource ? faces.info : null}
      onRestorePreview={singleSource ? restorePreview : undefined}
      colorInfo={singleSource && color?.source === singleSource ? color.info : null}
      onColorPreview={singleSource ? colorPreview : undefined}
      smallPhoto={small ? { width: small.width, height: small.height, available: upscale?.available ?? false } : null}
    />
  );
}

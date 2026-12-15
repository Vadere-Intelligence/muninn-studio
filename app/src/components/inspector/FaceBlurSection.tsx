import { useModelFeature } from '@/lib/modelFeatures';
import { ScanFace, User, Wand2, X } from 'lucide-react';
import * as React from 'react';
import { useEffect, useRef, useState } from 'react';
import { toast } from 'sonner';
import { FaceBlurDialog } from '@/components/inspector/FaceBlurDialog';
import { choiceClass, Section } from '@/components/inspector/parts';
import { SliderRow } from '@/components/text/TextPanel';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { Segmented } from '@/components/ui/segmented';
import { Switch } from '@/components/ui/switch';
import { hiddenCount, SCOPE_LABELS, setFaceBlur, specOf, STYLE_LABELS, togglePerson, withScope } from '@/lib/faceBlur';
import { friendlyError } from '@/lib/errors';
import { useT } from '@/lib/i18n';
import { isCancelled, rpc, type CallHandle } from '@/lib/rpc';
import { beginWorking } from '@/lib/working';
import type { Session } from '@/lib/session';
import type { Clip, FaceBlurScope, FaceBlurSpec, FaceBlurStyle, Progress } from '@/lib/types';
import { cn } from '@/lib/utils';
import { ModelOffer } from '@/components/ModelOffer';

interface PersonTile {
  id: string;
  kind: 'person' | 'manual';
  sightings: number;
  thumb: string | null;
}

export interface FaceBlurSectionProps {
  session: Session;
  clip: Clip;
  /** Seconds of the scene on the film. */
  visible: number;
  /** Where the playhead is inside the scene, in seconds (null when it is elsewhere). */
  playhead: number | null;
}

/** «Difuminar caras»: hide the faces of a photo or a video with a blur that follows each of them, choose which people and how. */
export function FaceBlurSection({ session, clip, visible, playhead }: FaceBlurSectionProps): React.JSX.Element {
  const { t, f } = useT();
  const pct = (v: number): string => f.percent(v, 0);
  const facesReady = useModelFeature('faces') !== false;
  const video = clip.kind === 'video';
  const spec = clip.faceBlur ? specOf(clip) : null;
  const on = !!spec && spec.enabled;
  const [busy, setBusy] = useState(false);
  const [tilesKnown, setTilesKnown] = useState(false);
  const [tiles, setTiles] = useState<PersonTile[]>([]);
  const [fixing, setFixing] = useState(false);
  const call = useRef<CallHandle<unknown> | null>(null);
  const known = spec?.analysis ? `${spec.analysis.tracks.length}|${spec.manual.length}|${spec.analysis.from}|${spec.analysis.seconds}` : '';

  const edit = (next: FaceBlurSpec): void => session.edit((p) => setFaceBlur(p, clip.id, next), { kind: 'update' });

  /** Looks for the faces (the server caches by file) and puts the result on the scene. */
  const search = async (seed: FaceBlurSpec, announce: boolean): Promise<void> => {
    setBusy(true);
    const notice = beginWorking({ title: t('tools.faceBlur.searching'), onCancel: () => call.current?.cancel() });
    const handle = rpc<{ spec: FaceBlurSpec; people: PersonTile[] }>('faceblur.analyze', { project: setFaceBlur(session.current(), clip.id, seed), clipId: clip.id }, (p: Progress) => {
      if (typeof p.done === 'number' && typeof p.total === 'number' && p.total > 0) {
        notice.update({ done: p.done, total: p.total });
      }
    });
    call.current = handle;
    try {
      const reply = await handle.promise;
      setTiles(reply.people);
      edit(reply.spec);
      const n = reply.spec.analysis?.tracks.length ?? 0;
      if (announce) {
        if (n === 0) {
          toast(t('tools.faceBlur.noneFound'), { description: t('tools.faceBlur.noneFoundHint') });
        } else {
          toast.success(t('tools.faceBlur.blurred', { count: n }), { description: t('tools.faceBlur.blurredHint') });
        }
      }
    } catch (e) {
      if (!isCancelled(e)) {
        toast.error(t('tools.faceBlur.searchFailed'), { description: friendlyError(e) });
      }
    } finally {
      setBusy(false);
      call.current = null;
      notice.end();
    }
  };

  // The thumbnails of the people are not saved in the project: they come back from the server (cached) when the scene is shown.
  useEffect(() => {
    if (!on || !spec?.analysis) {
      setTiles([]);
      return;
    }
    let alive = true;
    void rpc<{ people: PersonTile[] }>('faceblur.analyze', { project: session.current(), clipId: clip.id, search: false })
      .promise.then((r) => alive && setTiles(r.people))
      .catch(() => undefined)
      .finally(() => alive && setTilesKnown(true));
    return () => {
      alive = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [clip.id, on, known]);

  useEffect(() => () => call.current?.cancel(), []);

  const toggle = (enabled: boolean): void => {
    if (!enabled) {
      if (spec) {
        edit({ ...spec, enabled: false });
      }
      return;
    }
    const seed = { ...specOf(clip), enabled: true };
    if (seed.analysis) {
      edit(seed);
    } else {
      void search(seed, true);
    }
  };

  const persons = spec?.analysis?.persons ?? [];
  const hidden = spec ? hiddenCount(spec) : 0;
  const tileFor = (id: string): PersonTile | undefined => tiles.find((x) => x.id === id);

  const summary = !on ? t('tools.faceBlur.summaryOff') : hidden === 0 ? t('tools.faceBlur.summaryNone') : t('tools.faceBlur.blurred', { count: hidden });

  return (
    <Section title={t('tools.faceBlur.title')} hint={video ? t('tools.faceBlur.hintVideo') : t('tools.faceBlur.hintPhoto')}>
      <label className="flex min-h-10 items-center justify-between gap-4" data-testid="faceblur-toggle-row">
        {/* the switch says what it does; what is happening now goes underneath */}
        <span className="flex items-center gap-2 text-sm">
          <ScanFace className="size-4 shrink-0 text-muted-foreground" />
          <span className="flex flex-col">
            <span className="font-medium">{t('tools.faceBlur.action')}</span>
            <span className="text-xs text-muted-foreground">{summary}</span>
          </span>
        </span>
          <Switch checked={on} disabled={busy || (!on && !facesReady)} onCheckedChange={toggle} aria-label={t('tools.faceBlur.title')} data-testid="faceblur-toggle" />
      </label>
      {!facesReady ? <ModelOffer pack="faces" className="space-y-2 rounded-lg bg-raised p-2.5" testId="faceblur-no-model" /> : null}

      {on && spec ? (
        <div className="space-y-4" data-testid="faceblur-panel">
          {persons.length > 1 ? (
            <div className="space-y-2">
              <Segmented<FaceBlurScope>
                label={t('tools.faceBlur.whoLabel')}
                className="w-full [&>button]:flex-1 [&>button]:px-1 [&>button]:text-xs"
                value={spec.scope}
                onChange={(scope) => edit(withScope(spec, scope))}
                options={(['all', 'only', 'except'] as const).map((value) => ({ value, label: SCOPE_LABELS[value] }))}
              />
              <p className="text-xs text-muted-foreground">
                {spec.scope === 'all' ? t('tools.faceBlur.whoAll') : spec.scope === 'only' ? t('tools.faceBlur.whoOnly') : t('tools.faceBlur.whoExcept')}
              </p>
            </div>
          ) : null}

          {persons.length > 0 || spec.manual.length > 0 ? (
            <ul className="grid grid-cols-4 gap-2" aria-label={t('tools.faceBlur.people')} data-testid="faceblur-people">
              {persons.map((p, i) => {
                const tile = tileFor(p.id);
                const listed = spec.people.includes(p.id);
                const picking = spec.scope !== 'all';
                const hiding = spec.scope === 'all' || (spec.scope === 'only' ? listed : !listed);
                return (
                  <li key={p.id}>
                    <button
                      type="button"
                      disabled={!picking}
                      aria-pressed={picking ? listed : undefined}
                      aria-label={hiding ? t('tools.faceBlur.personBlurred', { n: i + 1 }) : t('tools.faceBlur.personVisible', { n: i + 1 })}
                      data-testid={`faceblur-person-${p.id}`}
                      data-hidden={hiding}
                      onClick={() => edit(togglePerson(spec, p.id))}
                      className={cn('relative aspect-square w-full overflow-hidden rounded-lg', picking ? choiceClass(listed) : 'border-2 border-transparent bg-raised/60')}
                    >
                      {tile?.thumb ? <img src={tile.thumb} alt="" className="size-full object-cover" draggable={false} /> : tilesKnown ? <User className="mx-auto size-6 text-muted-foreground" /> : <Skeleton className="size-full" />}
                      <span className={cn('absolute inset-x-0 bottom-0 truncate px-1 py-0.5 text-[10px] font-medium', hiding ? 'bg-accent/80 text-accent-foreground' : 'bg-black/60 text-white')}>{hiding ? t('tools.faceBlur.tagBlurred') : t('tools.faceBlur.tagVisible')}</span>
                    </button>
                  </li>
                );
              })}
              {spec.manual.map((m, i) => {
                const tile = tileFor(m.id);
                const removed = spec.removed.includes(m.id);
                return (
                  <li key={m.id} className="relative">
                    <div className={cn('relative aspect-square w-full overflow-hidden rounded-lg border-2 border-transparent bg-raised/60', removed && 'opacity-50')} data-testid={`faceblur-manual-${m.id}`}>
                      {tile?.thumb ? <img src={tile.thumb} alt="" className="size-full object-cover" draggable={false} /> : tilesKnown ? <User className="mx-auto size-6 text-muted-foreground" /> : <Skeleton className="size-full" />}
                      <span className="absolute inset-x-0 bottom-0 truncate bg-accent/80 px-1 py-0.5 text-[10px] font-medium text-accent-foreground">{t('tools.faceBlur.zone', { n: i + 1 })}</span>
                    </div>
                    <button
                      type="button"
                      aria-label={t('tools.faceBlur.removeZone', { n: i + 1 })}
                      onClick={() => edit({ ...spec, manual: spec.manual.filter((x) => x.id !== m.id), removed: spec.removed.filter((id) => id !== m.id) })}
                      className="absolute -right-1 -top-1 grid size-5 place-items-center rounded-full bg-background text-foreground shadow ring-1 ring-border"
                    >
                      <X className="size-3" />
                    </button>
                  </li>
                );
              })}
            </ul>
          ) : (
            <p className="text-xs text-muted-foreground">{t('tools.faceBlur.noFaces')}</p>
          )}

          <Segmented<FaceBlurStyle>
            label={t('tools.faceBlur.howLabel')}
            className="w-full [&>button]:flex-1 [&>button]:px-1"
            value={spec.style}
            onChange={(style) => edit({ ...spec, style })}
            options={(['blur', 'pixelate', 'block'] as const).map((value) => ({ value, label: STYLE_LABELS[value] }))}
          />
          <SliderRow label={t('tools.faceBlur.strength')} value={spec.strength} min={0.1} max={1} step={0.05} format={pct} onCommit={(v) => edit({ ...spec, strength: v })} />
          <SliderRow label={t('tools.faceBlur.margin')} value={spec.margin} min={0} max={1} step={0.05} format={pct} onCommit={(v) => edit({ ...spec, margin: v })} />

          <div className="grid grid-cols-2 gap-2">
            <Button variant="secondary" onClick={() => setFixing(true)} data-testid="faceblur-fix">
              <Wand2 /> {t('tools.faceBlur.correct')}
            </Button>
            <Button variant="ghost" disabled={busy} onClick={() => void search(spec, true)} data-testid="faceblur-search">
              {t('tools.faceBlur.searchAgain')}
            </Button>
          </div>
          <FaceBlurDialog
            open={fixing}
            onOpenChange={setFixing}
            project={session.project}
            clip={clip}
            spec={spec}
            visible={visible}
            startAt={playhead ?? 0}
            onChange={edit}
          />
        </div>
      ) : null}
    </Section>
  );
}

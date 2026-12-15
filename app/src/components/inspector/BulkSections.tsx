import { CircleOff, Clapperboard, ScanFace, Scissors, Wand2 } from 'lucide-react';
import * as React from 'react';
import { useRef, useState } from 'react';
import { toast } from 'sonner';
import { RandomButton, TransitionPicker, useTransitions } from '@/components/inspector/TransitionPicker';
import { Section, SecondsLock } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { cutTransitions, randomizeTransitions, setCameraBulk, setTransitionSeconds, setTransitions, transitionSummary, unlockTransitions, type CameraChoice } from '@/lib/bulk';
import { facesMove } from '@/lib/camera';
import { type CallHandle, rpc } from '@/lib/rpc';
import type { Session } from '@/lib/session';
import type { KenBurns, Rect, Style } from '@/lib/types';
import { useT } from '@/lib/i18n';
import { beginWorking } from '@/lib/working';

/** «Transición» and «Cámara» sections of the panel for several scenes: each change is one undo step. */
export function BulkSections({ session, ids, autoKenBurns }: { session: Session; ids: string[]; autoKenBurns: Map<string, KenBurns | null | undefined> }): React.JSX.Element {
  const { t } = useT();
  const { project, preview, edit } = session;
  const film = project.films[0]!;
  const list = useTransitions();
  const [picking, setPicking] = useState(false);
  const style = (['soft', 'travel', 'energetic'].includes(project.style) ? project.style : 'soft') as Style;
  const sum = transitionSummary(film, ids);
  const clips = film.tracks.visual;
  const chosen = clips.filter((c) => ids.includes(c.id));
  const photos = chosen.filter((c) => c.kind === 'photo');
  const from = chosen[0];
  const to = chosen[1] ?? chosen[0];
  const fromThumb = preview.thumbnails[from?.id ?? ''] ?? null;
  const toThumb = preview.thumbnails[to?.id ?? ''] ?? fromThumb;

  const searching = useRef(false);
  const camera = async (choice: CameraChoice): Promise<void> => {
    if (searching.current) {
      return;
    }
    let faces = new Map<string, KenBurns | null>();
    if (choice === 'faces') {
      searching.current = true;
      let stopped = false;
      const calls: CallHandle<{ faces: Rect[] }>[] = [];
      const stop = (): void => {
        stopped = true;
        calls.forEach((c) => c.cancel());
      };
      const notice = beginWorking({ title: t('inspector.bulk.searching'), done: 0, total: photos.length, onCancel: stop });
      let looked = 0;
      const found = await Promise.all(
        photos.map(async (c) => {
          try {
            const call = rpc<{ faces: Rect[] }>('photo.faces', { path: c.source, sourceWidth: c.sourceWidth, sourceHeight: c.sourceHeight, outputWidth: project.output.width, outputHeight: project.output.height, fit: c.fit });
            calls.push(call);
            return [c.id, facesMove((await call.promise).faces)] as const;
          } catch {
            return [c.id, null] as const;
          } finally {
            notice.update({ done: ++looked });
          }
        }),
      );
      searching.current = false;
      if (stopped) {
        notice.end();
        return;
      }
      // the change that follows takes the notice over
      window.setTimeout(() => notice.end(), 0);
      faces = new Map(found);
      const without = found.filter(([, move]) => !move).length;
      if (without > 0) {
        toast(without === photos.length ? t('inspector.bulk.noFaces') : t('inspector.bulk.someNoFaces', { count: without }), { description: t('inspector.bulk.noFacesHint') });
      }
    }
    edit((p) => setCameraBulk(p, ids, choice, autoKenBurns, faces), { kind: 'update' });
  };

  return (
    <>
      <Section title={t('inspector.bulk.transition')} hint={sum.count > 0 ? t('inspector.bulk.summary', { transitions: t('inspector.bulk.transitionsCount', { count: sum.count }), distinct: t('inspector.bulk.distinct', { count: sum.distinct }) }) : t('inspector.bulk.noTransitions')}>
        {sum.count > 0 ? (
          <>
            <div className="grid grid-cols-2 gap-2">
              <Button variant="secondary" onClick={() => setPicking((v) => !v)} aria-expanded={picking}>
                <Clapperboard /> {t('inspector.bulk.pickOne')}
              </Button>
              <RandomButton label={t('inspector.bulk.random')} onClick={() => edit((p) => randomizeTransitions(p, ids, list, style), { kind: 'update' })} />
            </div>
            <SecondsLock
              label={t('inspector.bulk.duration')}
              value={sum.seconds ?? 1}
              locked={sum.locked && sum.seconds !== null}
              min={0}
              max={3}
              step={0.1}
              onCommit={(s) => edit((p) => setTransitionSeconds(p, ids, s), { kind: 'update' })}
              onUnlock={() => edit((p) => unlockTransitions(p, ids), { kind: 'update' })}
            />
            <Button variant="outline" className="w-full" onClick={() => edit((p) => cutTransitions(p, ids), { kind: 'update' })}>
              <Scissors /> {t('inspector.bulk.cut')}
            </Button>
            {picking && fromThumb && toThumb ? <TransitionPicker current="" style={style} fromThumb={fromThumb} toThumb={toThumb} onPick={(name) => edit((p) => setTransitions(p, ids, { name }), { kind: 'update' })} /> : null}
          </>
        ) : null}
      </Section>
      {photos.length > 0 ? (
        <Section title={t('inspector.bulk.camera')} hint={photos.length === 1 ? t('inspector.bulk.cameraForOne') : t('inspector.bulk.cameraForMany', { count: photos.length })}>
          <div className="grid grid-cols-2 gap-2">
            <Button variant="outline" onClick={() => void camera('auto')}>
              <Wand2 /> {t('inspector.bulk.automatic')}
            </Button>
            <Button variant="outline" onClick={() => void camera('off')}>
              <CircleOff /> {t('inspector.bulk.noMovement')}
            </Button>
            <Button variant="outline" className="col-span-2" onClick={() => void camera('faces')}>
              <ScanFace /> {t('inspector.bulk.goToFaces')}
            </Button>
          </div>
        </Section>
      ) : null}
    </>
  );
}

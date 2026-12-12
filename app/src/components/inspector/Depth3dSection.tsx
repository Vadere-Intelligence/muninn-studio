import { Box } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { Section } from '@/components/inspector/parts';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { DEPTH3D_MOTIONS, depth3dAmount, depth3dBlock, depth3dMotion, depth3dOn, setDepth3d, type Depth3dMotion } from '@/lib/depth3d';
import { WorkingNote } from '@/components/WorkingNote';
import { useEditBusy } from '@/lib/editBusy';
import { useT } from '@/lib/i18n';
import { useModelFeature } from '@/lib/modelFeatures';
import type { Session } from '@/lib/session';
import type { Clip } from '@/lib/types';
import { ModelOffer } from '@/components/ModelOffer';

/** Icon of the effect, for the film setting too. */
export const Depth3dIcon = Box;

/**
 * «Foto en 3D»: the camera moves a little and the foreground moves against the background. A switch, how far the camera travels and how it moves. A scene that cannot have it
 * (two photos side by side, a collage, a video, a panorama) shows the switch off and says why. Without the depth model the effect is not drawn and the section says so;
 * without the model that fills what the camera uncovers it says the edges are simpler.
 */
export function Depth3dSection({ session, clip }: { session: Session; clip: Clip }): React.JSX.Element | null {
  const { t } = useT();
  const hasDepth = useModelFeature('depth');
  const hasFill = useModelFeature('erase');
  const [draft, setDraft] = useState<number | null>(null);
  const work = useEditBusy(session.saveState);
  const block = depth3dBlock(clip);
  // a video can never be a 3D photo: no switch that can never be turned on
  if (clip.kind === 'map' || clip.kind === 'video') {
    return null;
  }
  const on = !block && depth3dOn(clip);
  const amount = draft ?? depth3dAmount(clip);
  const edit = (change: Parameters<typeof setDepth3d>[2]): void => session.edit((p) => setDepth3d(p, clip.id, change), { kind: 'update' });
  const motionLabel: Record<Depth3dMotion, string> = { orbit: t('inspector.depth3d.orbit'), slide: t('inspector.depth3d.slide'), dolly: t('inspector.depth3d.dolly') };
  return (
    <Section title={t('inspector.depth3d.title')} hint={block ? t(`inspector.depth3d.blocked.${block}`) : t('inspector.depth3d.hint')}>
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="flex items-center gap-2 text-sm font-medium">
          <Depth3dIcon className="size-4 text-accent-text" /> {t('inspector.depth3d.switch')}
        </span>
        <Switch checked={on} disabled={!!block} onCheckedChange={(v) => {
            if (v) {
              work.start();
            }
            edit(v ? { enabled: true } : null);
          }} aria-label={t('inspector.depth3d.switch')} data-testid="depth3d-switch" />
      </label>
      {on && work.busy ? <WorkingNote text={t('inspector.depth3d.working')} /> : null}
      {on && clip.depth3d?.auto ? <p className="text-xs text-muted-foreground">{t('inspector.depth3d.auto')}</p> : null}
      {on && hasDepth === false ? <ModelOffer pack="depth" note={t('inspector.depth3d.noModel')} className="space-y-2 rounded-lg bg-raised p-2.5" testId="depth3d-model-missing" /> : null}
      {on && hasDepth !== false && hasFill === false ? <p className="text-xs text-muted-foreground" data-testid="depth3d-simple-fill">{t('inspector.depth3d.simpleFill')}</p> : null}
      {on ? (
        <>
          <div className="space-y-1.5">
            <div className="flex items-baseline justify-between gap-2 text-sm">
              <span>{t('inspector.depth3d.amount')}</span>
              <span className="tabular text-muted-foreground">{Math.round(amount * 100)} %</span>
            </div>
            <Slider aria-label={t('inspector.depth3d.amount')} min={0.1} max={1} step={0.05} value={[amount]} onValueChange={([v]) => v !== undefined && setDraft(v)} onValueCommit={([v]) => { setDraft(null); if (v !== undefined) { edit({ amount: v }); } }} />
          </div>
          <Segmented<Depth3dMotion> label={t('inspector.depth3d.motion')} className="w-full [&>button]:flex-1" value={depth3dMotion(clip)} onChange={(m) => edit({ motion: m })} options={DEPTH3D_MOTIONS.map((m) => ({ value: m, label: motionLabel[m] }))} />
        </>
      ) : null}
    </Section>
  );
}

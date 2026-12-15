import { AudioWaveform } from 'lucide-react';
import * as React from 'react';
import { useState } from 'react';
import { toast } from 'sonner';
import { Switch } from '@/components/ui/switch';
import { friendlyError } from '@/lib/errors';
import { changeProject } from '@/lib/projectWork';
import { useT } from '@/lib/i18n';
import type { Session } from '@/lib/session';
import { applyStructure, structureApplies, structureOn } from '@/lib/structure';

/** «Seguir la estructura de la canción»: the switch of the film. On, the cuts follow the sections of the music; off, they follow only the beat. */
export function StructureSetting({ session }: { session: Session }): React.JSX.Element {
  const { t } = useT();
  const [busy, setBusy] = useState(false);
  const film = session.project.films[0];
  const on = structureOn(film);
  const applies = structureApplies(film);
  const change = async (enabled: boolean): Promise<void> => {
    if (busy) {
      return;
    }
    setBusy(true);
    try {
      await changeProject(session, { title: enabled ? t('inspector.settings.structureWorking') : t('common.applyingChange') }, (base) => applyStructure(base, enabled));
      toast.success(enabled ? t('inspector.settings.structureOnDone') : t('inspector.settings.structureOffDone'), { action: { label: t('common.undo'), onClick: session.undoAction() } });
    } catch (e) {
      toast.error(t('inspector.settings.structureFailed'), { description: friendlyError(e) });
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="space-y-2">
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span className="flex items-center gap-2 text-sm font-medium">
          <AudioWaveform className="size-4 text-accent-text" /> {t('inspector.settings.structureSwitch')}
        </span>
        <Switch checked={on} disabled={busy} onCheckedChange={(v) => void change(v)} aria-label={t('inspector.settings.structureSwitch')} data-testid="structure-switch" />
      </label>
      <p className="text-xs text-muted-foreground">{on && !applies ? t('inspector.settings.structureNeedsAuto') : t('inspector.settings.structureHint')}</p>
    </div>
  );
}

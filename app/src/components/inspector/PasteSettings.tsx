import { ClipboardPaste } from 'lucide-react';
import * as React from 'react';
import { useState, useSyncExternalStore } from 'react';
import { toast } from 'sonner';
import { Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { Switch } from '@/components/ui/switch';
import { availableParts, copySettings, PASTE_PARTS, pasteSettings, setSettingsClipboard, settingsClipboard, subscribeSettingsClipboard, type PastePart } from '@/lib/pasteSettings';
import type { Session } from '@/lib/session';
import type { Clip } from '@/lib/types';

/** Copies the look, framing, effects and transition of one scene (the «Copiar ajustes» button of the scene panel). */
export function copyClipSettings(clip: Clip): void {
  if (clip.kind !== 'photo' && clip.kind !== 'video') {
    return;
  }
  setSettingsClipboard(copySettings(clip));
  toast.success('Ajustes copiados', { description: 'Elige otras escenas y pégalos desde «Más».' });
}

/**
 * "Copiar a otras escenas": paste the settings copied from a scene (look, framing, effects, transition) on one or many scenes at once.
 * The copy stays in the window until something else is copied.
 */
export function PasteSettings({ session, ids }: { session: Session; ids: string[] }): React.JSX.Element | null {
  const snapshot = useSyncExternalStore(subscribeSettingsClipboard, settingsClipboard);
  const clips = session.project.films[0]?.tracks.visual ?? [];
  const single = ids.length === 1 ? clips.find((c) => c.id === ids[0]) : undefined;
  const [picked, setPicked] = useState<PastePart[] | null>(null);
  const parts = snapshot ? availableParts(snapshot) : [];
  const chosen = (picked ?? parts).filter((p) => parts.includes(p));
  const targets = ids.filter((id) => id !== snapshot?.sourceId);
  const sourceIndex = snapshot ? clips.findIndex((c) => c.id === snapshot.sourceId) : -1;

  const paste = (): void => {
    if (!snapshot || chosen.length === 0) {
      return;
    }
    const result = pasteSettings(session.project, targets, snapshot, chosen);
    if (result.changed === 0) {
      toast('No había nada que cambiar', { description: 'Esas escenas ya lo tienen igual.' });
      return;
    }
    const needsRefit = chosen.includes('transition');
    session.edit(() => result.project, needsRefit ? { kind: 'update' } : { kind: 'none' });
    toast.success(result.changed === 1 ? 'Ajustes pegados en 1 escena' : `Ajustes pegados en ${result.changed} escenas`, { action: { label: 'Deshacer', onClick: () => session.undo() } });
  };

  const canCopy = single !== undefined && (single.kind === 'photo' || single.kind === 'video');
  if (!canCopy && !snapshot) {
    return null;
  }
  return (
    <Section title="Copiar a otras escenas" hint={snapshot ? `Ajustes copiados de la escena ${sourceIndex >= 0 ? sourceIndex + 1 : '…'}.` : 'Pulsa «Copiar ajustes» abajo, elige otras escenas y pégalos aquí.'} className="space-y-3">
      {snapshot && targets.length > 0 ? (
        <div className="space-y-2.5 rounded-lg border border-border p-3" data-testid="settings-paste">
          <fieldset className="space-y-1">
            <legend className="sr-only">Qué pegar</legend>
            {PASTE_PARTS.filter((p) => parts.includes(p.id)).map((p) => (
              <label key={p.id} className="flex min-h-10 cursor-pointer items-center justify-between gap-3 rounded-md px-1 py-1 hover:bg-raised/60">
                <span className="min-w-0">
                  <span className="block text-sm font-medium leading-tight">{p.label}</span>
                  <span className="block text-xs text-muted-foreground">{p.hint}</span>
                </span>
                <Switch checked={chosen.includes(p.id)} onCheckedChange={(on) => setPicked(on ? [...chosen, p.id] : chosen.filter((x) => x !== p.id))} aria-label={p.label} data-testid={`paste-${p.id}`} />
              </label>
            ))}
          </fieldset>
          <Button variant="primary" className="w-full" disabled={chosen.length === 0} onClick={paste} data-testid="settings-paste-go">
            <ClipboardPaste /> Pegar en {targets.length === 1 ? 'esta escena' : `${targets.length} escenas`}
          </Button>
        </div>
      ) : null}
    </Section>
  );
}

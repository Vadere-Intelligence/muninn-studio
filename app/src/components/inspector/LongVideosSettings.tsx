import * as React from 'react';
import { Segmented } from '@/components/ui/segmented';
import { Slider } from '@/components/ui/slider';
import { Switch } from '@/components/ui/switch';
import { AUTO_MIN_SOURCE_SECONDS, highlightSettings, MAX_TARGET_SECONDS, MIN_TARGET_SECONDS, setHighlightSettings } from '@/lib/highlights';
import { t as tt, useT } from '@/lib/i18n';
import type { Session } from '@/lib/session';
import type { Film } from '@/lib/types';

/** The text under the title of the settings fold: what happens to a long video that is added. */
export function longVideosSummary(film: Film): string {
  const h = highlightSettings(film);
  return h.auto ? tt('highlights.settings.on', { seconds: String(h.seconds) }) : tt('highlights.settings.off');
}

/** «Recortar los vídeos largos automáticamente»: on or off, how much is kept and in how many pieces. */
export function LongVideosSettings({ session, film }: { session: Session; film: Film }): React.JSX.Element {
  const { t, f } = useT();
  const h = highlightSettings(film);
  const [draft, setDraft] = React.useState<number | null>(null);
  const seconds = draft ?? h.seconds;
  // A change of this setting touches no scene and no timing: nothing to refit and nothing to show again, it is only saved.
  const change = (c: Partial<typeof h>): void => session.edit((p) => setHighlightSettings(p, c), { kind: 'none', quiet: true });
  return (
    <div className="space-y-3" data-testid="long-videos-settings">
      <label className="flex min-h-10 items-center justify-between gap-4">
        <span>
          <span className="block text-sm font-medium">{t('highlights.settings.auto')}</span>
          <span className="block text-xs text-muted-foreground">{t('highlights.settings.autoHint')}</span>
        </span>
        <Switch checked={h.auto} onCheckedChange={(on) => change({ auto: on })} aria-label={t('highlights.settings.auto')} />
      </label>
      <div className="space-y-1">
        <div className="flex items-center justify-between text-sm">
          <span className="font-medium">{t('highlights.settings.length')}</span>
          <span className="tabular text-muted-foreground">{t('common.seconds_short', { value: f.number(seconds, 0) })}</span>
        </div>
        <Slider
          aria-label={t('highlights.settings.length')}
          min={MIN_TARGET_SECONDS}
          max={MAX_TARGET_SECONDS}
          step={1}
          value={[seconds]}
          onValueChange={([v]) => setDraft(v ?? null)}
          onValueCommit={([v]) => {
            setDraft(null);
            if (v !== undefined) {
              change({ seconds: v });
            }
          }}
        />
      </div>
      <div className="space-y-1">
        <span className="text-sm font-medium">{t('highlights.pieces')}</span>
        <Segmented
          label={t('highlights.pieces')}
          className="w-full [&>button]:flex-1"
          value={String(h.pieces) as '1' | '2' | '3'}
          onChange={(v) => change({ pieces: Number(v) })}
          options={[
            { value: '1', label: t('highlights.pieces1') },
            { value: '2', label: t('highlights.pieces2') },
            { value: '3', label: t('highlights.pieces3') },
          ]}
        />
      </div>
      <p className="text-xs text-muted-foreground">{t('highlights.settings.note', { length: f.number(AUTO_MIN_SOURCE_SECONDS, 0) })}</p>
    </div>
  );
}

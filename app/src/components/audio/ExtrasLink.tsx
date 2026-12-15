import * as React from 'react';
import { canInstallHere, extrasDocUrl } from '@shared/extras';
import { useT } from '@/lib/i18n';

/**
 * «Cómo instalarlo»: the page that explains how to install an extra Muninn cannot download by itself yet (docs/EXTRAS.md). `extra` is its id in
 * «Comprobar el equipo»: on a system the page has no way for yet (voices and subtitles outside Linux), it says so instead (R2-13).
 */
export function ExtrasLink({ label, extra }: { label?: string; extra?: string }): React.JSX.Element {
  const { t, locale } = useT();
  if (extra && !canInstallHere(extra)) {
    return <span data-testid="extras-not-here">{t('audio.extras.notHere')}</span>;
  }
  return (
    <button type="button" className="underline underline-offset-2 hover:text-foreground" data-testid="extras-how-to" onClick={() => window.muninn.openExternal(extrasDocUrl(locale))}>
      {label ?? t('audio.extras.howTo')}
    </button>
  );
}

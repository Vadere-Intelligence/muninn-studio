import * as React from 'react';
import { extrasDocUrl } from '@shared/extras';
import { useT } from '@/lib/i18n';

/** «Cómo instalarlo»: the page that explains how to install an extra Muninn cannot download by itself yet (docs/EXTRAS.md). */
export function ExtrasLink({ label }: { label?: string }): React.JSX.Element {
  const { t, locale } = useT();
  return (
    <button type="button" className="underline underline-offset-2 hover:text-foreground" data-testid="extras-how-to" onClick={() => window.muninn.openExternal(extrasDocUrl(locale))}>
      {label ?? t('audio.extras.howTo')}
    </button>
  );
}

import { Moon, Sun } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import { useT } from '@/lib/i18n';
import type { Theme } from '@/lib/theme';
import { AppSettingsButton } from '@/components/AppSettings';

/** The light/dark switch of every screen's header, followed by the gear of «Ajustes de Muninn» (where «como el sistema» also is). */
export function ThemeToggle({ theme, toggle }: { theme: Theme; toggle: () => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <>
      <Tip label={theme === 'dark' ? t('misc.themeToggle.light') : t('misc.themeToggle.dark')}>
        <Button variant="ghost" size="icon" onClick={toggle} aria-label={theme === 'dark' ? t('misc.themeToggle.toLight') : t('misc.themeToggle.toDark')}>
          {theme === 'dark' ? <Sun /> : <Moon />}
        </Button>
      </Tip>
      <AppSettingsButton />
    </>
  );
}

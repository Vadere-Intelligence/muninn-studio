import { Moon, Sun } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import { useT } from '@/lib/i18n';
import type { Theme } from '@/lib/theme';

export function ThemeToggle({ theme, toggle }: { theme: Theme; toggle: () => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <Tip label={theme === 'dark' ? t('misc.themeToggle.light') : t('misc.themeToggle.dark')}>
      <Button variant="ghost" size="icon" onClick={toggle} aria-label={theme === 'dark' ? t('misc.themeToggle.toLight') : t('misc.themeToggle.toDark')}>
        {theme === 'dark' ? <Sun /> : <Moon />}
      </Button>
    </Tip>
  );
}

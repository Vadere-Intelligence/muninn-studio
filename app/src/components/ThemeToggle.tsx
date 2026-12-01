import { Moon, Sun } from 'lucide-react';
import * as React from 'react';
import { Button } from '@/components/ui/button';
import { Tip } from '@/components/ui/tooltip';
import type { Theme } from '@/lib/theme';

export function ThemeToggle({ theme, toggle }: { theme: Theme; toggle: () => void }): React.JSX.Element {
  return (
    <Tip label={theme === 'dark' ? 'Tema claro' : 'Tema oscuro'}>
      <Button variant="ghost" size="icon" onClick={toggle} aria-label={theme === 'dark' ? 'Cambiar a tema claro' : 'Cambiar a tema oscuro'}>
        {theme === 'dark' ? <Sun /> : <Moon />}
      </Button>
    </Tip>
  );
}

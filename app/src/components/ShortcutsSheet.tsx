import * as React from 'react';
import { Dialog, DialogContent } from '@/components/ui/dialog';

const GROUPS: { title: string; rows: [string, string][] }[] = [
  {
    title: 'Ver la película',
    rows: [
      ['Espacio', 'Reproducir o pausar'],
      ['← →', 'Saltar 5 segundos'],
      ['Mayús + ← →', 'Ir a la escena anterior o siguiente'],
      ['F', 'Pantalla completa (Esc para salir)'],
    ],
  },
  {
    title: 'Editar',
    rows: [
      ['Ctrl + Z', 'Deshacer'],
      ['Ctrl + Mayús + Z', 'Rehacer'],
      ['S', 'Dividir la escena en el cursor'],
      ['Ctrl + C, V, D', 'Copiar, pegar y duplicar escenas'],
      ['Ctrl + A', 'Seleccionar todas las escenas'],
      ['Supr', 'Quitar lo elegido'],
      ['Alt + ← →', 'Mover la escena elegida'],
    ],
  },
  {
    title: 'En general',
    rows: [
      ['Ctrl + S', 'Guardar'],
      ['Ctrl + E', 'Exportar'],
      ['?', 'Ver esta lista'],
    ],
  },
];

/** The keyboard shortcuts of the editor, opened with the question mark key. */
export function ShortcutsSheet({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }): React.JSX.Element {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent title="Atajos de teclado" description="Lo que puedes hacer sin el ratón" className="w-[min(560px,calc(100vw-48px))]">
        <div className="space-y-5">
          {GROUPS.map((g) => (
            <section key={g.title}>
              <h3 className="mb-1.5 text-sm font-medium">{g.title}</h3>
              <dl className="space-y-1">
                {g.rows.map(([keys, what]) => (
                  <div key={keys} className="flex items-center justify-between gap-4 text-sm">
                    <dt className="text-muted-foreground">{what}</dt>
                    <dd>
                      <kbd className="rounded bg-raised px-2 py-0.5 font-sans text-xs text-foreground">{keys}</kbd>
                    </dd>
                  </div>
                ))}
              </dl>
            </section>
          ))}
        </div>
      </DialogContent>
    </Dialog>
  );
}

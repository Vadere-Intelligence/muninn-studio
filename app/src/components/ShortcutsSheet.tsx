import * as React from 'react';
import { Dialog, DialogContent } from '@/components/ui/dialog';
import { useT } from '@/lib/i18n';
import type { TKey } from '@/locales';

/** Each row is a pair of catalogue keys: the keys to press (their names change with the language) and what they do. */
const GROUPS: { key: TKey; rows: [TKey, TKey][] }[] = [
  {
    key: 'editor.shortcuts.groupWatch',
    rows: [
      ['editor.shortcuts.playKeys', 'editor.shortcuts.play'],
      ['editor.shortcuts.skipKeys', 'editor.shortcuts.skip'],
      ['editor.shortcuts.sceneKeys', 'editor.shortcuts.scene'],
      ['editor.shortcuts.fullKeys', 'editor.shortcuts.full'],
    ],
  },
  {
    key: 'editor.shortcuts.groupEdit',
    rows: [
      ['editor.shortcuts.undoKeys', 'editor.shortcuts.undo'],
      ['editor.shortcuts.redoKeys', 'editor.shortcuts.redo'],
      ['editor.shortcuts.splitKeys', 'editor.shortcuts.split'],
      ['editor.shortcuts.copyKeys', 'editor.shortcuts.copy'],
      ['editor.shortcuts.selectAllKeys', 'editor.shortcuts.selectAll'],
      ['editor.shortcuts.removeKeys', 'editor.shortcuts.remove'],
      ['editor.shortcuts.moveKeys', 'editor.shortcuts.move'],
    ],
  },
  {
    key: 'editor.shortcuts.groupGeneral',
    rows: [
      ['editor.shortcuts.saveKeys', 'editor.shortcuts.save'],
      ['editor.shortcuts.exportKeys', 'editor.shortcuts.export'],
      ['editor.shortcuts.helpKeys', 'editor.shortcuts.help'],
    ],
  },
];

/** The keyboard shortcuts of the editor, opened with the question mark key. */
export function ShortcutsSheet({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }): React.JSX.Element {
  const { t } = useT();
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent title={t('editor.shortcuts.title')} description={t('editor.shortcuts.description')} className="w-[min(560px,calc(100vw-48px))]">
        <div className="space-y-5">
          {GROUPS.map((g) => (
            <section key={g.key}>
              <h3 className="mb-1.5 text-sm font-medium">{t(g.key)}</h3>
              <dl className="space-y-1">
                {g.rows.map(([keys, what]) => (
                  <div key={keys} className="flex items-center justify-between gap-4 text-sm">
                    <dt className="text-muted-foreground">{t(what)}</dt>
                    <dd>
                      <kbd className="rounded bg-raised px-2 py-0.5 font-sans text-xs text-foreground">{t(keys)}</kbd>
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

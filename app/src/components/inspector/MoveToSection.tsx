import { ArrowRightLeft } from 'lucide-react';
import * as React from 'react';
import { Section } from '@/components/inspector/parts';
import { Button } from '@/components/ui/button';
import { useT } from '@/lib/i18n';
import { sectionName } from '@/lib/sections';
import type { Session } from '@/lib/session';

/** «Mover a otra sección» in the panel of the scenes: one button for each of the other sections. Nothing with a single one. */
export function MoveToSection({ session, onMove }: { session: Session; onMove: (section: string) => void }): React.JSX.Element | null {
  const { t } = useT();
  const others = session.document.films.filter((f) => f.id !== session.section);
  if (others.length === 0) {
    return null;
  }
  return (
    <Section title={t('sections.moveScenes')}>
      <div className="grid gap-2">
        {others.map((f) => (
          <Button key={f.id} variant="outline" className="w-full justify-start" onClick={() => onMove(f.id)}>
            <ArrowRightLeft /> <span className="truncate">{sectionName(session.document, f.id, (number) => t('sections.defaultName', { number }))}</span>
          </Button>
        ))}
      </div>
    </Section>
  );
}

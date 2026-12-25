import * as React from 'react';
import { Segmented } from '@/components/ui/segmented';
import { useT } from '@/lib/i18n';
import { filledViews } from '@/lib/sections';
import type { Project } from '@/lib/types';

/** What a film with sections gives: all of it in one video, only the section on screen, or one video for each. */
export type ExportScope = 'all' | 'section' | 'each';

/** The project an export is made of. «Each» is measured as the whole film. */
export function scopedProject(whole: Project, section: Project, scope: ExportScope): Project {
  return scope === 'section' ? section : whole;
}

/** The choice of what to export. Nothing when there is only one section to choose. */
export function ExportScopePicker({ whole, section, value, onChange, each = false }: { whole: Project; section: Project; value: ExportScope; onChange: (scope: ExportScope) => void; /** Offers one video for each section. */ each?: boolean }): React.JSX.Element | null {
  const { t } = useT();
  const count = filledViews(whole).length;
  if (whole.films.length < 2 || count === 0) {
    return null;
  }
  const options: { value: ExportScope; label: string }[] = [
    { value: 'all', label: t('sections.export.all') },
    ...(section.films[0]?.tracks.visual.length ? [{ value: 'section' as const, label: t('sections.export.one') }] : []),
    ...(each && count > 1 ? [{ value: 'each' as const, label: t('sections.export.each') }] : []),
  ];
  const hint = value === 'all' ? t('sections.export.allHint') : value === 'section' ? t('sections.export.oneHint', { name: section.name }) : t('sections.export.eachHint', { count });
  return (
    <div className="space-y-1.5" data-testid="export-scope">
      <div className="text-sm font-medium">{t('sections.export.label')}</div>
      <Segmented<ExportScope> label={t('sections.export.label')} fill value={value} onChange={onChange} options={options} />
      <p className="text-xs text-muted-foreground">{hint}</p>
    </div>
  );
}

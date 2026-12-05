import * as React from 'react';
import { Select } from '@/components/ui/select';
import { useT } from '@/lib/i18n';
import { changeLanguage, useLanguage } from '@/lib/language';

/** The app language: Automatic (the system's), English or Español. Applies at once. Used by the start screen and by the film settings. */
export function LanguageSelect(): React.JSX.Element {
  const { t } = useT();
  const language = useLanguage();
  const languageName = (code: 'en' | 'es'): string => (code === 'en' ? t('settings.language.english') : t('settings.language.spanish'));
  return (
    <Select<'auto' | 'en' | 'es'>
      label={t('settings.language.label')}
      className="w-full"
      value={language.pref}
      onChange={(pref) => void changeLanguage(pref)}
      options={[
        { value: 'auto', label: t('settings.language.auto', { language: languageName(language.system) }) },
        { value: 'en', label: t('settings.language.english') },
        { value: 'es', label: t('settings.language.spanish') },
      ]}
    />
  );
}

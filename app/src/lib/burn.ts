import { INTL_TAG } from '@shared/i18n';
import { getLocale, t } from './i18n';

export interface Drive {
  path: string;
  name: string;
  writesBluRay: boolean;
  media: { kind: string | null; state: string; capacityBytes: number | null; capacityIsNominal: boolean; blank: boolean; rewritable: boolean } | null;
}

export function gigabytes(bytes: number): string {
  const value = new Intl.NumberFormat(INTL_TAG[getLocale()], { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(bytes / 1e9);
  return t('export.gigabytes', { value });
}

/** Why this disc cannot take the image, in plain words; null when it can. Mirrors the server's check so the button explains itself. */
export function mediaProblem(drive: Drive | undefined, isoBytes: number | null): string | null {
  if (!drive) {
    return t('export.burn.problem.noDrive');
  }
  if (!drive.writesBluRay) {
    return t('export.burn.problem.noBluRay');
  }
  const m = drive.media;
  if (!m) {
    return t('export.burn.problem.noDisc');
  }
  if (!m.kind?.startsWith('BD')) {
    return t('export.burn.problem.notBluRay', { kind: m.kind ?? t('export.burn.problem.unknownKind') });
  }
  if (m.kind === 'BD-ROM') {
    return t('export.burn.problem.pressed');
  }
  if (!m.blank && !m.rewritable) {
    return t('export.burn.problem.hasData');
  }
  if (isoBytes !== null && m.capacityBytes !== null && isoBytes > m.capacityBytes) {
    return t('export.burn.problem.tooBig', { image: gigabytes(isoBytes), capacity: gigabytes(m.capacityBytes) });
  }
  return null;
}


import { INTL_TAG } from '@shared/i18n';
import { getLocale, t } from './i18n';

export interface Drive {
  path: string;
  name: string;
  writesBluRay: boolean;
  media: { kind: string | null; state: string; capacityBytes: number | null; capacityIsNominal: boolean; blank: boolean; rewritable: boolean } | null;
}

/** What a disc copy holds: a Blu-ray (Full HD or 4K), a DVD-Video or an AVCHD disc. It decides which blank disc it needs. */
export type DiscImageKind = 'bluray' | 'dvd' | 'avchd';

export function gigabytes(bytes: number): string {
  const value = new Intl.NumberFormat(INTL_TAG[getLocale()], { minimumFractionDigits: 1, maximumFractionDigits: 1 }).format(bytes / 1e9);
  return t('export.gigabytes', { value });
}

/**
 * Why this disc cannot take the copy, in plain words; null when it can. Mirrors the server's check (`DiscBurner.CheckMedia`) so the button
 * explains itself: a Blu-ray needs a BD-R or BD-RE, a DVD a recordable DVD (DVD players cannot read it from a Blu-ray disc), AVCHD either.
 */
export function mediaProblem(drive: Drive | undefined, isoBytes: number | null, kind: DiscImageKind = 'bluray'): string | null {
  if (!drive) {
    return t('export.burn.problem.noDrive');
  }
  if (kind === 'bluray' && !drive.writesBluRay) {
    return t('export.burn.problem.noBluRay');
  }
  const m = drive.media;
  if (!m) {
    return kind === 'bluray' ? t('export.burn.problem.noDisc') : kind === 'dvd' ? t('export.burn.problem.noDiscDvd') : t('export.burn.problem.noDiscAny');
  }
  const isBluRay = m.kind?.startsWith('BD') === true;
  const isDvd = m.kind?.startsWith('DVD') === true;
  const kindName = m.kind ?? t('export.burn.problem.unknownKind');
  if (kind === 'bluray' && !isBluRay) {
    return t('export.burn.problem.notBluRay', { kind: kindName });
  }
  if (kind === 'dvd' && isBluRay) {
    return t('export.burn.problem.dvdOnBluRay');
  }
  if (kind === 'dvd' && !isDvd) {
    return t('export.burn.problem.notDvd', { kind: kindName });
  }
  if (kind === 'avchd' && isBluRay && !drive.writesBluRay) {
    return t('export.burn.problem.noBluRay');
  }
  if (kind === 'avchd' && !isBluRay && !isDvd) {
    return t('export.burn.problem.notDvdOrBluRay', { kind: kindName });
  }
  if (m.kind === 'BD-ROM') {
    return t('export.burn.problem.pressed');
  }
  if (m.kind === 'DVD-ROM') {
    return t('export.burn.problem.pressedDvd');
  }
  if (!m.blank && !m.rewritable) {
    return isBluRay ? t('export.burn.problem.hasData') : t('export.burn.problem.hasDataDvd');
  }
  if (isoBytes !== null && m.capacityBytes !== null && isoBytes > m.capacityBytes) {
    return t('export.burn.problem.tooBig', { image: gigabytes(isoBytes), capacity: gigabytes(m.capacityBytes) });
  }
  return null;
}

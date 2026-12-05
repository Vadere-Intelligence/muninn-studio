import { f, t, tDynamic } from './i18n';

export interface CheckItem {
  id: string;
  label: string;
  required: boolean;
  ok: boolean;
  detail: string | null;
  hint: string | null;
}

export interface CheckReply {
  ok: boolean;
  items: CheckItem[];
}

/** Required things first, then the optional ones; inside each group the missing ones go first so they are not missed. */
export function sortItems(items: CheckItem[]): CheckItem[] {
  return [...items].sort((a, b) => Number(b.required) - Number(a.required) || Number(a.ok) - Number(b.ok));
}

/** One line for the head of the screen. */
export function summary(reply: CheckReply): string {
  const missingRequired = reply.items.filter((i) => i.required && !i.ok).length;
  const missingOptional = reply.items.filter((i) => !i.required && !i.ok).length;
  if (missingRequired > 0) {
    return missingRequired === 1 ? t('start.check.summary.oneMissing') : t('start.check.summary.manyMissing', { count: missingRequired });
  }
  if (missingOptional > 0) {
    return t('start.check.summary.optional');
  }
  return t('start.check.summary.allGood');
}

/** The name a person reads for a check (without «(ffmpeg)», «(CUDA)»...): the app's own wording by id, the engine's label otherwise. */
export function plainLabel(item: CheckItem): string {
  return tDynamic(`start.check.item.${item.id}.label`, item.label.replace(/\s*\([^)]*\)\s*$/, ''));
}

/** One sentence for a required thing that is missing. */
export function missingSentence(item: CheckItem): string {
  return tDynamic(`start.check.item.${item.id}.missing`, t('start.check.missingOther', { name: plainLabel(item).toLowerCase() }));
}

/** What Muninn can make with this machine, for the «Todo listo» card. */
export function readyLine(reply: CheckReply): string {
  const ok = (id: string): boolean => reply.items.find((i) => i.id === id)?.ok ?? false;
  const makes = [t('start.check.makes.films')];
  if (ok('disc-tools')) {
    makes.push(t('start.check.makes.blurayDiscs'));
  }
  if (ok('dvd-tools')) {
    makes.push(t('start.check.makes.dvd'));
  }
  return t('start.check.ready', { list: f.list(makes) });
}

/** The check screen shows itself the first time, and again whenever something required is missing. */
export function shouldShow(reply: CheckReply, seenBefore: boolean, forced: boolean): boolean {
  return forced || !seenBefore || !reply.ok;
}

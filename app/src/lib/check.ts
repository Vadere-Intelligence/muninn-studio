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
    return missingRequired === 1 ? 'Falta una cosa para poder empezar.' : `Faltan ${missingRequired} cosas para poder empezar.`;
  }
  if (missingOptional > 0) {
    return 'Todo lo necesario está. Hay algo opcional que puedes añadir.';
  }
  return 'Todo está listo.';
}

/** The check screen shows itself the first time, and again whenever something required is missing. */
export function shouldShow(reply: CheckReply, seenBefore: boolean, forced: boolean): boolean {
  return forced || !seenBefore || !reply.ok;
}

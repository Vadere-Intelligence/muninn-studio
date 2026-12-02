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

/** Plain names for the checks; the technical name goes to the details line. */
const PLAIN: Record<string, { label: string; missing?: string }> = {
  ffmpeg: { label: 'Vídeo y sonido', missing: 'Falta el programa que lee y escribe vídeo y sonido.' },
  ffprobe: { label: 'Lectura de fotos y vídeos', missing: 'Falta el programa que lee las fotos y los vídeos.' },
  renderer: { label: 'Dibujo de la película', missing: 'Falta una parte de Muninn. Vuelve a instalarlo.' },
  models: { label: 'Modelos de IA', missing: 'Faltan los modelos de IA. Sin ellos Muninn no puede elegir las mejores fotos.' },
  'gpu-encode': { label: 'Tarjeta gráfica para guardar más rápido' },
  'gpu-ai': { label: 'Tarjeta gráfica para la IA' },
  places: { label: 'Nombres de lugares sin conexión' },
  'heif-convert': { label: 'Fotos del iPhone' },
  'disc-tools': { label: 'Discos Blu-ray' },
  'dvd-tools': { label: 'DVD con menús' },
  burn: { label: 'Grabar discos desde Muninn' },
};

/** The name a person reads for a check (without «(ffmpeg)», «(CUDA)»...). */
export function plainLabel(item: CheckItem): string {
  return PLAIN[item.id]?.label ?? item.label.replace(/\s*\([^)]*\)\s*$/, '');
}

/** One sentence for a required thing that is missing. */
export function missingSentence(item: CheckItem): string {
  return PLAIN[item.id]?.missing ?? `Falta algo necesario: ${plainLabel(item).toLowerCase()}.`;
}

/** What Muninn can make with this machine, for the «Todo listo» card. */
export function readyLine(reply: CheckReply): string {
  const ok = (id: string): boolean => reply.items.find((i) => i.id === id)?.ok ?? false;
  const makes = ['películas'];
  if (ok('disc-tools')) {
    makes.push('discos Blu-ray');
  }
  if (ok('dvd-tools')) {
    makes.push('DVD');
  }
  const list = makes.length === 1 ? makes[0]! : `${makes.slice(0, -1).join(', ')} y ${makes[makes.length - 1]}`;
  return `Muninn puede crear ${list}.`;
}

/** The check screen shows itself the first time, and again whenever something required is missing. */
export function shouldShow(reply: CheckReply, seenBefore: boolean, forced: boolean): boolean {
  return forced || !seenBefore || !reply.ok;
}

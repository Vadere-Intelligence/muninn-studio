export interface Drive {
  path: string;
  name: string;
  writesBluRay: boolean;
  media: { kind: string | null; state: string; capacityBytes: number | null; capacityIsNominal: boolean; blank: boolean; rewritable: boolean } | null;
}

export function gigabytes(bytes: number): string {
  return `${(bytes / 1e9).toFixed(1).replace('.', ',')} GB`;
}

/** Why this disc cannot take the image, in plain Spanish; null when it can. Mirrors the server's check so the button explains itself. */
export function mediaProblem(drive: Drive | undefined, isoBytes: number | null): string | null {
  if (!drive) {
    return 'No hay ninguna grabadora conectada.';
  }
  if (!drive.writesBluRay) {
    return 'Esta grabadora no graba Blu-ray.';
  }
  const m = drive.media;
  if (!m) {
    return 'Pon un Blu-ray virgen en la grabadora.';
  }
  if (!m.kind?.startsWith('BD')) {
    return `El disco que hay (${m.kind ?? 'desconocido'}) no es un Blu-ray grabable. Pon un BD-R o un BD-RE.`;
  }
  if (m.kind === 'BD-ROM') {
    return 'Ese Blu-ray ya viene grabado de fábrica. Pon uno virgen.';
  }
  if (!m.blank && !m.rewritable) {
    return 'Ese disco ya tiene datos y no se puede borrar. Pon un BD-R virgen o un BD-RE.';
  }
  if (isoBytes !== null && m.capacityBytes !== null && isoBytes > m.capacityBytes) {
    return `La imagen ocupa ${gigabytes(isoBytes)} y al disco le caben ${gigabytes(m.capacityBytes)}.`;
  }
  return null;
}


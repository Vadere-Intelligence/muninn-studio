/** Longest proposed file name, in UTF-8 bytes (file systems allow 255; room is left for the extension and a « 2»). */
export const MAX_NAME_BYTES = 120;

/**
 * A film title turned into a file name the system accepts: no path separators or characters Windows refuses, no leading dots (`../../etc/passwd`
 * becomes `etc passwd`), no reserved names, and at most {@link MAX_NAME_BYTES} bytes without cutting a letter or an emoji in half.
 */
export function safeFileName(name: string, fallback = 'Mi película'): string {
  let base = String(name ?? '')
    .replace(/[\u0000-\u001f\u007f]+/g, ' ')
    .replace(/[\\/:*?"<>|]+/g, ' ')
    .replace(/\s+/g, ' ')
    .trim()
    .replace(/^[.\s]+/, '')
    .replace(/[.\s]+$/, '');
  if (/^(con|prn|aux|nul|com\d|lpt\d)$/i.test(base)) {
    base = `${base} película`;
  }
  if (base === '') {
    base = fallback;
  }
  const encoder = new TextEncoder();
  if (encoder.encode(base).length <= MAX_NAME_BYTES) {
    return base;
  }
  let out = '';
  for (const ch of base) {
    if (encoder.encode(out + ch).length > MAX_NAME_BYTES) {
      break;
    }
    out += ch;
  }
  return out.trim() || fallback;
}

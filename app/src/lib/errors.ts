import { errorMessage } from './rpc';

/** A known server message (matched on its English text, or on its stable code when the error carries one) and what to tell the person. */
interface Known {
  /** Matches the message, or the code (`code: folder-empty`) of the error. */
  match: RegExp;
  text: string;
}

const KNOWN: Known[] = [
  { match: /No photos or videos found|folder-empty/i, text: 'En esa carpeta no hay fotos ni vídeos. Elige otra.' },
  { match: /media folder does not exist|folder does not exist|folder-missing/i, text: 'No encuentro esa carpeta. Puede que se haya movido o borrado.' },
  { match: /Song not found/i, text: 'No encuentro una de las canciones. Puede que se haya movido o borrado.' },
  { match: /project file does not exist/i, text: 'No encuentro ese proyecto. Puede que se haya movido o borrado.' },
  { match: /not a valid Muninn project/i, text: 'Ese fichero no es un proyecto de Muninn, o está dañado.' },
  { match: /file does not exist|Not a photo or video/i, text: 'No encuentro uno de los ficheros. Puede que se haya movido o borrado.' },
  { match: /rejected every photo/i, text: 'Muninn ha descartado todas las fotos. Prueba con otra carpeta.' },
  { match: /Cancelled/i, text: 'Se ha cancelado.' },
  { match: /server stopped|server is not running|ECONNRESET|EPIPE/i, text: 'Muninn se ha cerrado sin avisar. Cierra la aplicación y vuelve a abrirla.' },
  { match: /render is already running/i, text: 'Ya se está creando un vídeo. Espera a que termine.' },
  { match: /disc is already being created/i, text: 'Ya se está creando un disco. Espera a que termine.' },
  { match: /replaced by a newer one/i, text: 'Se ha hecho otro cambio antes de terminar. Inténtalo de nuevo.' },
  { match: /mix is not available/i, text: 'El sonido todavía no está listo. Inténtalo de nuevo en un momento.' },
  { match: /project has no film|film has no clips|projects contain no film/i, text: 'La película no tiene escenas.' },
  { match: /scene is not in the film/i, text: 'Esa escena ya no está en la película.' },
  { match: /Only videos can be tracked/i, text: 'El seguimiento solo funciona en vídeos.' },
  { match: /box is not inside the picture/i, text: 'La zona elegida se sale de la imagen.' },
  { match: /sound is not in the library/i, text: 'Ese sonido ya no está en la biblioteca.' },
  { match: /recording has to be in the app folder/i, text: 'No puedo usar esa grabación. Vuelve a grabarla.' },
  { match: /Unknown (codec|resolution|frame rate|loudness|canvas|scope|mode|kind|audio format|subtitle format|disc format)/i, text: 'Esa opción no es válida. Prueba con otra.' },
  { match: /Invalid params|Missing params|Empty params/i, text: 'Algo no ha ido bien dentro de Muninn. Prueba de nuevo.' },
  { match: /ffmpeg|ffprobe/i, text: 'No he podido procesar el vídeo. Comprueba que el fichero no esté dañado.' },
  { match: /out of memory|OutOfMemory|No space left|ENOSPC/i, text: 'Se ha acabado la memoria o el espacio en disco. Libera algo y prueba otra vez.' },
  { match: /EACCES|permission denied|UnauthorizedAccess/i, text: 'Muninn no tiene permiso para usar ese fichero o esa carpeta.' },
];

/** Whether the text is already readable Spanish written for people (several server messages are). */
function looksSpanish(text: string): boolean {
  return /[áéíóúñ¿¡«»]/i.test(text) || /^(No |Falta|Faltan|Hacen|Elige|Escribe|Este |Esta |Esa |Ese |El |La |Ya |Hay )/.test(text);
}

/** The text a person should read for an error: natural Spanish, never the raw English message. */
export function friendlyError(e: unknown): string {
  const raw = errorMessage(e).trim();
  const code = typeof e === 'object' && e !== null && 'code' in e ? String((e as { code: unknown }).code) : '';
  const hit = KNOWN.find((k) => k.match.test(raw) || (code !== '' && k.match.test(`code: ${code}`)));
  if (hit) {
    return hit.text;
  }
  if (raw !== '' && looksSpanish(raw) && raw.length <= 220) {
    return raw;
  }
  return 'Algo ha fallado. Prueba de nuevo y, si sigue igual, cierra Muninn y vuelve a abrirla.';
}

/** The original message, for the folded «Detalles» of the error screen. Empty when it says nothing more than the friendly text. */
export function errorDetails(e: unknown): string {
  const raw = errorMessage(e).trim();
  return raw === friendlyError(e) ? '' : raw;
}

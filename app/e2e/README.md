# Batería e2e de Muninn

Una sola batería que prueba **toda la app como lo haría una persona**: abre la app de Electron de verdad (Playwright `_electron`), pulsa, arrastra y escribe, y comprueba tanto lo que se ve en pantalla como lo que sale de la app (ffprobe de los vídeos exportados, volumen EBU R128, fotogramas extraídos con comprobaciones de píxeles, ISOs de disco abiertas con libbluray / isoinfo).

Es lo que hay que lanzar **después de cada cambio** y al final de cada ronda.

## Cómo se lanza

```bash
export PATH=/path/to/node/bin:$PATH   # si no hay node en el sistema
npm run app:build                      # una vez, y cada vez que cambie el código (renderer, servidor .NET, app)

cd app
npm run e2e                            # la batería completa
npm run e2e:smoke                      # el recorrido principal, unos 5 minutos
npm run e2e -- --grep "travel map"     # una zona (cualquier parte del título del test o del fichero)
npm run e2e -- e2e/specs/05-overlays.spec.ts
npm run e2e:report                     # abre el informe HTML de la última pasada
npm run e2e:clean                      # borra las pasadas antiguas y deja solo la última
```

Variables útiles: `E2E_WORKERS` (por defecto 3 especificaciones en paralelo), `E2E_RUN` (nombre de la carpeta de la pasada), `E2E_OUT` (por defecto `~/projects/photostory/out/e2e`), `E2E_LIBRARY` (por defecto `~/projects/photostory-media`), `E2E_ELECTRON_ARGS` (opciones de Chromium para esa máquina, separadas por espacios; la CI pasa `--disable-gpu-watchdog`).

Necesita pantalla (usa la GPU real para WebGL2), `ffmpeg`/`ffprobe`, `exiv2` (mapa del viaje), `bd_info`/`bd_list_titles` e `isoinfo` (discos). Si falta alguna, el test que la usa falla con un mensaje claro.

## Cómo está montada

| Pieza | Para qué |
|---|---|
| `playwright.config.ts` | Dos fases: `create` (la especificación `00-*`, que crea la película base) y `journeys` (el resto, en paralelo, depende de `create`). Las que cargan modelos grandes en la gráfica (`26-erase`, `29-face-blur`, `32-video-erase`) van en el proyecto `gpu`, de una en una, a la vez que el resto: dos juntas agotan una gráfica de 8 GB. |
| `global-setup.ts` | Crea la carpeta de la pasada, genera el material de prueba y deja el enlace `out/e2e/latest`. |
| `lib/media.ts` | Genera con ffmpeg el material (una sola vez, en `out/e2e/_media`, para que la caché de análisis siga valiendo): carpeta corta (7 fotos + un vídeo de 6 s con voz), dos canciones, viaje con GPS, fotos en gris/sepia/color, pantalla verde y clip tembloroso. |
| `lib/app.ts` | `Muninn`: lanza la app con perfil, caché y proyectos aislados, sustituye los diálogos nativos, hace capturas, espera al «Guardado», lee el proyecto del disco y el plan de render. `journey()` monta el `beforeAll/afterEach/afterAll` de cada especificación. |
| `lib/media-tools.ts` | `probe`, `loudness`, `frameAt`, `frameDiff`, `fractionNear`, `saturation`. |

Cada especificación es un **recorrido de usuario**: una app por fichero, tests en serie que comparten estado (como una persona editando una película). Las especificaciones corren en paralelo entre sí, cada una con su perfil (`out/e2e/<pasada>/<spec>/profile`), su carpeta de proyectos y su micrófono falso (`--use-fake-device-for-media-stream`). La caché de miniaturas y la de análisis se comparten.

| Fichero | Zona |
|---|---|
| `00-create` | pantalla de comprobación, inicio, elegir carpeta y canciones, análisis, editor, reproducción (fps), película base |
| `01-editor` | título, inspector (duración con candado, encuadre, «¿por qué esta foto?»), multiselección, reordenar (arrastrar y Alt+flechas), borrar y deshacer, transiciones (buscar, familia, elegir), portada, ajustes (ritmo, tiempo de transición, variar), «Fuera», añadir fotos, vídeo (recorte), deshacer/rehacer, autoguardado y reabrir |
| `02-look` | filtros, ajustes finos, comparar, efectos, marcos, recorte, Auto, aspecto de toda la película; el MP4 demuestra que los píxeles cambian |
| `03-text` | plantillas, edición en la vista previa, arrastrar y redimensionar, estilo, rótulos de capítulo, créditos; el MP4 demuestra que el texto se dibuja |
| `04-map` | oferta de mapa, añadir, estilos, paradas, vehículos, exportación con la ruta |
| `05-overlays` | pegatina, foto sobre foto (formas, movimiento, mezcla), croma (sin verde en el MP4), collage, carril de capas |
| `06-sound` | grabar voz con micrófono falso, voz sintética, efecto de la biblioteca, subtítulos, mezcla, carriles, deshacer, volumen del MP4 |
| `07-exports` | MP4 (H.264, HEVC, vertical, personalizado, YouTube 4K), GIF, foto, secuencia, solo sonido, etiqueta y carátula |
| `08-discs` | Blu-ray Full HD con menú y simulador, grabar (simulado), grabar ISO existente, UHD, DVD, AVCHD; cada ISO se abre con libbluray / isoinfo |
| `09-restore-colour` | sugerencia de colorear, antes/después, ojos rojos a mano, restaurar; el MP4 demuestra el color |
| `10-start` | arrastrar carpeta y canciones, escuchar una canción de la lista (también una ALAC, que hay que convertir), 29 canciones con pocas fotos en una ventana pequeña (la lista, los estilos y los botones siguen a mano), tema claro/oscuro, selector de temas (si existe), pantalla de comprobación con piezas que faltan |
| `11-layout` | 1280x720 y 1920x1080, oscuro y claro, cada vista principal: sin scroll lateral y con lo importante a la vista |
| `14-style` | «Estilo artístico»: el selector enseña tu foto en cada estilo, elegir escribe el aspecto, la intensidad, «Quitar» y el MP4 pintado (se salta solo si faltan los modelos de estilo) |
| `15-effects` | efectos de imagen (familias, elegir, cantidad), partículas desde Añadir, transiciones 3D, importar efecto y transición propios («Mis efectos») con un fichero roto rechazado; el MP4 muestra el cubo, las partículas y el efecto importado |
| `12-new-features` | herramientas de vídeo (velocidad, estabilizar, congelar, al revés) y vista de línea de tiempo (dividir y deshacer); si falta un control, el test falla (estabilizar se salta solo si el ffmpeg de la máquina no trae vid.stab) |
| `13-library` | biblioteca persistente (carpeta vigilada, búsqueda por fecha y lugar, estrellas, etiquetas, álbumes y álbumes inteligentes, «Nueva película» desde una selección) e importación desde una cámara falsa (`MUNINN_FAKE_CAMERA`): copia a una carpeta con fecha, no repite, la añade a la biblioteca; tarjeta del escáner; 1280x720 y 1920x1080, oscuro y claro. Cada spec tiene su propia biblioteca (`MUNINN_LIBRARY`) y su carpeta de importación (`MUNINN_IMPORT_DEST`). Con `E2E_REVIEW_DIR` copia las capturas allí. La parte de personas se salta sola si las fotos no tienen caras agrupables |
| `16-robustness` | lo que pasa cuando la persona va más rápido que la app o el equipo falla: dos ediciones seguidas, salir o cerrar justo después de editar, editar mientras se añaden fotos, «Variar las transiciones», atajos con un desplegable enfocado, doble clic en grabar, Ctrl+S sin permiso, contexto WebGL perdido, abrir dos proyectos seguidos, el motor que no arranca, rutas de escritura no elegidas y `muninn-file://` |
| `29-face-blur` | «Difuminar caras»: se buscan las caras de una foto y de un vídeo (personas con miniaturas, «Todas / Solo estas / Todas menos estas», estilo), el diálogo «Corregir» (quitar y volver a poner una caja, añadir una zona a mano) y el MP4 con la cara de la foto de verdad tapada (el detalle dentro de la cara baja a menos de la mitad). El vídeo de caras es `E2E_FACE_VIDEO` (por defecto `~/projects/muninn-review/face-test/haaland-360.mp4`; sin él se salta esa parte) |
| `30-smart-vertical` | la película vertical: «Recorte inteligente» (el recorte de la foto ancha va a la cara, el del vídeo se desliza sin saltos y el recurso guarda la imagen entera), «Centro», «Con bandas»; el MP4 «Para el móvil» sin el magenta vacío de la foto; el cuadro de exportar ofrece la elección desde una película horizontal y «Ver cómo queda en la vista previa». Vídeo ancho: `E2E_WIDE_VIDEO` (por defecto `harris-biden-480.mp4` de la misma carpeta) |
| `37-motion-photos` | fotos en movimiento (Samsung, Pixel, Live Photo hechas por el spec, con un bloque cian en el clip que la foto no tiene): la biblioteca las marca y las cuenta, el inspector da «Foto fija», «Movimiento» y «Movimiento y foto» a cada escena, la película tiene un valor por defecto y la escena puede volver a seguirlo, el clip suena solo si se pide, la escena nunca dura menos que el clip, y la vista previa y el MP4 enseñan el clip y luego la foto (el bloque cian dice cuál de las dos se ve) |
| `38-memories` / `39-memories-en` | «Recuerdos»: una biblioteca de JPEG pequeños con fecha y GPS en EXIF (casa, un viaje a Lisboa, un gran día, un verano y esta semana del año pasado; `lib/memories-media.ts`). Las tarjetas de la biblioteca y de la pantalla de inicio (fila en ventana alta, botón «Recuerdos» en la corta), claro y oscuro, ancho y estrecho, la boda por etiqueta, «No me interesa» que sobrevive a un nuevo escaneo y «Crear película», que lleva la carpeta y el tema a la pantalla de inicio (el tema se puede cambiar) y sigue con el montaje de siempre. `39` lo repite en inglés. Con `E2E_REVIEW_DIR` copia las capturas allí |
| `41-multi-device` | «Fotos de varios móviles»: un viaje de tres móviles con la hora desajustada (iPhone bien, Pixel dos horas atrás, Galaxy una hora adelantada; `lib/multi-device-media.ts`, JPEG con marca, modelo y fecha en EXIF). El aviso de la biblioteca (revisar / alineadas), el cuadro de revisión (desfase de cada móvil en horas y minutos, parejas de fotos que lo prueban, grupos de la misma escena con la que se queda), editar un desfase y ver cómo cambian los grupos, guardar (la biblioteca ordena con la hora corregida) y la película hecha desde la selección, que lleva los relojes en `devices` y deja fuera las repetidas de otros móviles. Claro y oscuro, 1920x1080 y 1280x720. Con `E2E_REVIEW_DIR` copia las capturas allí |
| `44-music-lane` | carril de música de la línea de tiempo (seleccionar, arrastrar, menú, borrar y deshacer); la lista del panel de sonido con 29 canciones: escuchar de verdad, mover con el ratón y con las flechas, quitar y deshacer, añadir, y la película montada de nuevo sobre la música nueva (acaba con ella, y un solo deshacer lo devuelve todo); salir justo después de mover una canción, sin perder el cambio ni ninguna canción, y justo después de quitar escenas, con lo que va sobre las demás en su sitio (también si el archivo quedó a medias); con tiempo fijo por foto, el aviso de la canción que no cabe y «Alargar la película», y la que se repite para llenar la película, que no cuenta como canción |
| `33-english` | la aplicación en inglés (`MUNINN_LANG=en`): comprobación, inicio, carpeta y canciones, ajustes con el selector «Idioma / Language» (cambia al momento a Español y vuelve), análisis, editor y cuadro de exportar con textos en inglés y sin español suelto; un error del motor llega en inglés. El resto de la batería fuerza `MUNINN_LANG=es` en el arranque (`Muninn.launch`, opción `lang`) |

## Cómo se lee el resultado

* En la terminal: una línea por test (`✓` pasa, `✘` falla, `-` saltado). Un `✘` en un test marcado como **BUG CONOCIDO** (`test.fail`) cuenta como correcto: significa que el fallo sigue ahí; cuando se arregle el test «pasará de forma inesperada» y habrá que quitar la marca.
* Todo en `out/e2e/<pasada>/` (la última, también en `out/e2e/latest`):
  * `report/index.html`: informe HTML con cada paso y sus capturas (`npm run e2e:report`);
  * `<spec>/shots/NNN-paso.png`: captura de cada paso, en orden;
  * `<spec>/frames/*.png`: fotogramas extraídos de los vídeos exportados;
  * `<spec>/exports/`, `<spec>/discs/`, `<spec>/extras/`: lo que ha exportado la app;
  * `results.json`: resultado en bruto.
* **Cualquier `console.error`, error de GL, `pageerror` o rechazo sin tratar de la app hace fallar el test** en el que ocurre (se adjunta como `console-problems`). Los ruidos conocidos e inofensivos están en la lista `IGNORED_CONSOLE` de `lib/app.ts`.
* Cuando un test falla se guarda también una captura `FAILED-…`.

## Escribir o arreglar un test

* Los selectores son por rol y nombre accesible (como los ve una persona); se añade un `data-testid` solo cuando no hay otra forma estable.
* Tras una acción que edita la película se espera con `await m.settle()` (la insignia «Guardado») y, para comprobar el fichero del proyecto, con `expect.poll(...)`: la insignia puede seguir en «Guardado» unos milisegundos antes de pasar a «Guardando».
* Las comprobaciones sobre el proyecto deben ser estrictas (`map.transport === 'car'`, no un `toMatch(/car/)`, que casa con «Barcelona»).
* Las funciones que aún no existen se escriben con `test.skip(<no hay botón>, 'motivo')` para que se enciendan solas.
* Un fallo real de la app que se quiere dejar anotado sin romper la pasada: `test.fail(true, 'BUG REAL: …')`.
* Nada de ficheros grandes en `/tmp`: todo va a `out/e2e/`.

# Rendimiento: 5.000 fotos y películas de 2 horas

Fase 6 del plan. Objetivo: que Muninn siga siendo ágil con una fototeca de más de 5.000 fotos y una película de 2 horas (unas 1.600 escenas).
Este documento recoge cómo se mide, los números de antes y de después, lo que se cambió y lo que sigue limitando.

## Cómo se mide

Todo sale de scripts del repositorio; las fotos de prueba se generan fuera del repositorio (`~/projects/photostory-scale/`) y se borran al terminar.

| Qué | Cómo |
|---|---|
| Fototeca sintética | `python3 scripts/make-scale-fixtures.py 5000` (también 500 y 2000). Cada foto es un recorte, espejo y cambio de color de una de las fotos reales de `photostory-media`, con tamaño de cámara (el 70 % de 12 MP, el 18 % de 24 MP, el 4 % de 48 MP, algunas verticales), fecha y GPS EXIF repartidos en eventos de varios días y 6 ciudades, un 5 % de ráfagas y casi duplicados, un vídeo cada 100 fotos y HEIC (1 %). 5.000 fotos son unos 9 GB. |
| Análisis | `scripts/perf-analyze.sh <carpeta> <caché> [cli]` (tiempo, pico de memoria, uso de GPU y de swap) y `scripts/perf-analysis-matrix.sh` (en frío y en caliente). `muninn analyze` imprime ahora el tiempo de cada etapa. |
| Servidor | `node scripts/perf-server.mjs <carpeta> <caché> --photo-seconds 4.5` habla JSON-RPC con el servidor: arranque, `project.new`, `update`, `retime`, `excluded`, `preview.prepare`, tamaños de respuesta y memoria. |
| App | `node app/scripts/perf-scale.mjs --open proyecto.json` abre el proyecto en la app real (Playwright + Electron, 1920x1080, oscuro) y mide apertura, tarjetas montadas, nodos del DOM, fluidez al desplazar, selección, arrastrar y deshacer. |
| Exportación | `node scripts/perf-render.mjs plan.json <fotogramas> salida.mp4 --hw nvenc`: fotogramas por segundo y memoria del exportador cada 10 s. |
| Arranque | `node scripts/perf-startup.mjs` |

Máquina: portátil de 20 hilos, RTX 4060 Laptop (8 GB), 31 GB de RAM, NVMe. **Estaba compartida con otros agentes trabajando a la vez** (carga media de 17 a 20), así que los números absolutos son pesimistas y varían un 10-20 % entre ejecuciones; lo fiable son las proporciones antes/después, medidas con la misma carga. «Antes» es el commit `c3956c3` compilado tal cual.

## Resultados

### Análisis (CLIP, calidad, caras, duplicados, vídeos)

| Fototeca | | Antes | Después |
|---|---|---|---|
| 500 (505 fotos + 5 vídeos) | en frío | 61,3 s | 35,9 s |
| | en caliente (caché completa) | 8,2 s | 3,6 s |
| 2.000 (2.020 + 20 vídeos) | en frío | 235,4 s | 99,8 s |
| | en caliente | 12,2 s | 2,3 s |
| 5.000 (5.050 + 50 vídeos) | en frío | 496,2 s | 234,0 s |
| | en caliente | 29,0 s | 5,2 s |
| Fotos por segundo (etapa de fotos) | | 15,7 a 21 | 36 a 47 |
| Uso medio de la GPU | | 24 a 28 % | 45 a 54 % |
| Memoria máxima del proceso | | 3,9 a 4,1 GB | 4,1 a 4,3 GB (igual: la memoria está acotada) |

Etapas con 5.000 fotos en frío después de los cambios: hash 13,1 s, fotos 107,8 s, vídeos 107,9 s, personas 2,3 s, duplicados 0,1 s. En caliente: hash 0 s (por tamaño y fecha), personas 0,7 s, vídeos 1,2 s.
Los resultados son los mismos: mismas fotos, mismas decisiones, mismos grupos y mismas personas (en una comparación de 5.050 fotos sólo difieren las milésimas de puntuación de dos fotos casi idénticas que empatan, por el orden de los lotes de la GPU).

Dentro de la etapa de fotos (500 fotos, suma de tiempo de todos los hilos): decodificar 33,9 s, caras 49,1 s, calidad 11,3 s, foco 4,0 s, preproceso CLIP 5,7 s, metadatos 0,6 s; el modelo CLIP en la GPU tarda 9,1 s de los 10,4 s que dura la etapa. **Con esto la etapa ya está limitada por la GPU** (CLIP ViT-L/14 en fp32 da unas 50 fotos/s en esta tarjeta); bajar de ahí exigiría otro modelo o fp16, que cambiaría las incrustaciones guardadas en las cachés.

### Servidor, con 5.000 fotos y una película de 2 horas (1.610 escenas, 3.490 fotos fuera)

| Operación | Antes | Después |
|---|---|---|
| Arranque del servidor hasta `server.info` | 0,4 a 1,2 s | 0,33 a 0,7 s (JIT; sin ReadyToRun disponible sin conexión) |
| `system.check` (primera pantalla) | 0,35 a 0,45 s | 0,3 s (las pruebas se hacen a la vez) |
| `project.new` con el análisis en caché | 105,4 s | 36,7 s (lectura de las 5.100 fotos: de 72,5 a 31,6 s) |
| `project.update` (cambiar una duración / reordenar / mezclar transiciones) | 520 / 389 / 407 ms | 106 / 92 / 143 ms |
| `project.retime` | 319 ms | 93 ms |
| `project.excluded` (3.490 fotos fuera) | **138,9 s** | **0,10 s** |
| `preview.prepare` en frío (1.610 escenas) | 252,5 s | 100,0 s |
| `preview.prepare` en caliente | 0,66 s | 0,42 s |
| `preview.audio` en frío (mezcla de 2 h) | 81,9 s | 71,9 s en reposo; 258 s en la versión final con la máquina cargada (límite de `loudnorm` de ffmpeg; no se ha separado cuánto es carga y cuánto los cambios de sonido de otros lotes) |
| Memoria máxima del servidor durante la vista previa | 2,6 GB | 2,4 GB |
| JSON: petición de un cambio | 1.778 KB | 1.778 KB |
| JSON: respuesta de un cambio | 2.468 KB (proyecto + plan) | ~1.780 KB (la app pide `includePlan: false`) |

El proyecto de 1.610 escenas pesa 1,8 MB de JSON y una edición cuesta ~100 ms de servidor: con esos tiempos no hace falta un protocolo de parches (no se ha hecho).

### App con 5.000 fotos (1.610 escenas, 1920x1080, oscuro)

| Medida | Antes | Después |
|---|---|---|
| Abrir el proyecto hasta ver el editor | 121,2 s | 1,6 s (con la mezcla de audio todavía por hacer: llega después) |
| Tarjetas montadas en el guion gráfico | 1.610 | 18 (28 al desplazar) |
| Nodos del DOM | 17.080 | 2.295 |
| Seleccionar una escena | 622 ms | 128 a 226 ms |
| Ctrl+clic / rango con Mayús | 287 / 300 ms | 81 a 144 / 117 a 150 ms |
| Desplazar el guion de punta a punta (120 pasos) | mediana 16,7 ms | mediana 16,7 ms (60 fps), p95 17 ms |
| Tarea más larga del hilo principal | 788 ms | 184 a 463 ms |
| Memoria de la app tras abrir | 1.298 MB | 990 a 1.091 MB |
| Deshacer | 184 ms | 78 a 155 ms |

(Los rangos son la medida con la máquina en reposo y la de la versión final con otros procesos y la mezcla de audio trabajando a la vez.)

Capturas en `out/review/perf/` (`before-*` y `after-*`).

### Exportación de una película larga

| Medida | Antes | Después |
|---|---|---|
| Preparar las entradas de 1.610 escenas (fotos a PNG, vídeos normalizados) | 3,1 fotos/s (468 en 150 s) | unas 7 fotos/s; 1.560 fotos + 50 vídeos + 12 fotogramas de comprobación en 278 s |
| Tamaño de cada PNG intermedio | 11 MB (lado largo de 3.840) | 8,3 MB (3.072 en 1080p; 3.840 sólo para 4K y HEIC) |
| Dibujado con NVENC, 1080p a 25 fps | – | 101 fps con 80 escenas (9.000 fotogramas), 96 fps con las 1.611 escenas en el plan |
| Memoria del exportador (Electron) | – | 1,18 a 1,33 GB estable en 9.000 fotogramas, sin crecer |
| Estimación para 2 h (181.901 fotogramas) | – | unos 30 min de dibujado + 4 min de preparación + 6 min de mezcla de audio (dos pasadas de `loudnorm`) |

Un fotograma del minuto 70 (nº 106.108) sale bien: el acceso a cualquier punto de una película de 2 h no depende de la longitud.

## Qué se cambió

**Análisis (`Muninn.Analysis`)**
* La etapa de fotos es una tubería con memoria acotada: los hilos de CPU decodifican y analizan y alimentan por un canal limitado a la GPU, que codifica lotes de 16 (un lote incompleto sale a los 250 ms para que el progreso no se pare). Antes se esperaba a que acabara cada bloque de 32.
* `FileHashIndex`: el hash de contenido de cada fichero se guarda por ruta + tamaño + fecha (`hash-index.tsv` en la caché). Un segundo análisis, o el mismo más unas fotos nuevas, no lee las fotos otra vez (9 GB en 13 s por vez en la primera pasada). Un fichero movido sigue usando su análisis por el hash de contenido.
* Lectura de la caché de fotos en paralelo.
* `DuplicateGrouper`: ya no calcula el producto escalar de 768 valores para los 12,5 millones de pares. Cada regla exige o un pHash a 20 bits como máximo o una diferencia de tiempo de 120 s como máximo; sólo esos pares (barrido XOR + popcount en paralelo y ventana por tiempo) pasan por la comparación completa. Mismo resultado que el algoritmo antiguo (`GroupBruteForce`, que queda como referencia de las pruebas).
* `FaceClustering`: la agrupación jerárquica ya no recorre toda la matriz en cada fusión (O(n³)); cada fila recuerda su mejor pareja. Mismas fusiones en el mismo orden (`ClusterReference`).
* Vídeos: el movimiento, el audio y las muestras de calidad se leen a la vez; las muestras se procesan en bloques de 32 en todos los núcleos y se pasan a la GPU sin guardar todos los tensores de un vídeo (antes hasta 360 MB por vídeo). Hasta 2 vídeos a la vez.

**Servidor y núcleo (`Muninn.Core`, `Muninn.Server`)**
* `SkiaPhotoResizer`: las fotos corrientes (JPEG, PNG, WebP, BMP) se reducen dentro del proceso: el decodificador JPEG reduce por 1/2, 1/4 o 1/8 al leer, se aplica la orientación EXIF y se escribe el JPEG del editor y la miniatura de 240 px con **una sola lectura**. Antes eran dos procesos `ffmpeg` por foto (lectura completa de 12 a 48 MP cada uno). HEIC y lo que Skia no lee siguen yendo por libheif/ffmpeg.
* Las dimensiones de una foto se leen de la cabecera (Skia) y no con un `ffprobe` por foto; los resultados de la sonda se guardan durante la sesión.
* `project.excluded` calculaba la fecha de cada foto descartada con un `ffprobe` secuencial: ahora en paralelo, sin procesos y con las búsquedas por nombre en tablas.
* Las canciones (etiquetas, duración y compases) se guardan en memoria durante la sesión: cada edición volvía a calcular el hash y a leer los compases de todas.
* `project.update` y `project.retime` aceptan `includePlan: false`; la app lo usa porque toma el plan de `preview.prepare`.
* `system.check` hace a la vez las comprobaciones que lanzan programas.
* Exportación: lado de los PNG intermedios según el tamaño de salida (`ExportPhotoSide`), más hilos para prepararlos.

**App (`app/`) y dibujado (`renderer/`)**
* Guion gráfico por ventanas (`lib/virtual.ts`): sólo se montan las tarjetas cercanas a lo que se ve (unas 25-35 de 1.610); el resto es espacio vacío del ancho justo, y las miniaturas se piden por tanto sólo para lo visible. Arrastrar sigue funcionando dentro de la ventana y se detiene el recálculo de la ventana mientras se arrastra.
* La app abre y crea proyectos con `deferAudio`: ve el editor en cuanto está la imagen y el sonido llega cuando la mezcla está hecha (antes la primera apertura esperaba la mezcla entera, minutos en una película de 2 h).
* El cajón «Fuera» (3.490 filas) pide la miniatura sólo cuando la fila se acerca a lo visible (`IntersectionObserver`) y usa `content-visibility`.
* Las peticiones de miniaturas pasan por un limitador de 6 a la vez, la más reciente primero (`lib/limit.ts`).
* El dibujado tiene un tope de memoria de GPU para las texturas de fotos (640 MB, menos usadas recientemente primero, `renderer/src/lru.ts`) como red de seguridad; además de que ya liberaba las fotos ya pasadas.

## Pruebas nuevas

* `ScaleTests`: el agrupador rápido de duplicados da lo mismo que el antiguo en bibliotecas aleatorias de 40 a 1.500 fotos (con ráfagas, recortes y fotos sin fecha) y aguanta 20.000; la agrupación de caras da lo mismo que la de referencia y 3.000 caras tardan segundos; el índice de hashes lee una vez y vuelve a leer si cambia el fichero; el análisis incremental sólo trabaja con lo nuevo y da las mismas decisiones que uno nuevo (con los modelos).
* `PhotoProxyTests`: tamaño máximo, nunca ampliar, orientación EXIF, fallo limpio con un fichero que no es imagen, caché; tamaño de los PNG de exportación.
* Servidor: `includePlan`.
* App: `virtual.test.ts` (ventana, centrado, reordenar un tramo), `limit.test.ts`. Dibujado: `lru.test.ts`.

## Lo que sigue limitando

* **Vídeos**: desde 2026-12-24 una sola descodificación da el movimiento y las muestras, en la tarjeta si el vídeo es largo: ver [rendimiento/cargas-grandes.md](rendimiento/cargas-grandes.md).
* **CLIP en la GPU** es el tope de las fotos (~50/s). Sólo cambiaría con un modelo más pequeño o fp16.
* **Primera apertura de un proyecto grande**: `preview.prepare` en frío tarda 100 s con 1.610 escenas (se guarda en caché y las siguientes son de 0,4 s). Generar los proxies de forma perezosa alrededor del cursor no está hecho.
* **Mezcla de audio** (la vista previa ya no espera esto desde 2026-12-15: ver [rendimiento/pelicula-y-sonido.md](rendimiento/pelicula-y-sonido.md); la exportación, sí) de 2 h: `loudnorm` de ffmpeg va a unas 40 veces el tiempo real (3 min por pasada, de 72 a 260 s según la carga de la máquina). Ya no bloquea la apertura, pero hasta que acaba el preescucha no tiene música.
* Leer las 5.100 fotos para sus fechas y tamaños tarda 32 s en `project.new` (la primera vez); HEIC, además, se convierte a PNG para conocer su tamaño.
* La agrupación de caras usa una matriz de n² números (15.000 caras = 1,8 GB).
* En el guion gráfico no se puede arrastrar una escena más allá de las tarjetas montadas (unas 30); para moverla lejos hay que arrastrarla por tramos (el guion se desplaza entre arrastres).
* Los PNG intermedios de una película de 2 h ocupan unos 13 GB en la caché de exportación.

## Interfaz: todo lo que se pulsa, se arrastra o se abre (2026-12-15)

Revisión de toda la app interacción por interacción, con los tiempos de la 1.1.0 y los de después, el indicador de cada espera y las causas:

- [Inspector y editor de fotos](rendimiento/editor-de-fotos.md)
- [Película y sonido](rendimiento/pelicula-y-sonido.md)
- [Proyecto, biblioteca, exportación y proceso principal](rendimiento/proyecto-y-biblioteca.md)
- [Muchas fotos y vídeos de varios GB](rendimiento/cargas-grandes.md)

Se mide sobre la app real con `app/scripts/perf-ui.mjs`, `perf-photo.mjs`, `perf-film.mjs`, `perf-project.mjs` y `perf-start.mjs` (los cuatro primeros usan `perf-lib.mjs`).
`MUNINN_PERF_APP` mide otra versión compilada con el mismo guion.

Para una espera nueva: `Skeleton` si se carga contenido, `runWorking` (aviso que bloquea la ventana) si cambia el proyecto o sus ficheros, `Spinner` o `WorkingNote` si es
algo local. Ninguno debe verse por debajo de 300 ms (`useSlow`).

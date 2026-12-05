# Muninn frente a MAGIX Photostory: matriz de paridad y lista de tareas

Fecha: 01/12/2026. Investigado en la web de MAGIX y contrastado con el repo (`docs/PLAN.md`, `docs/APP_API.md`, el código).

## Decisión y orden de los lotes

**01/12/2026, Pedro: «todo lo de MAGIX dentro».** Esta matriz es la lista de comprobación: cada fila se pone en ✅ al terminarla, con su lote. Los lotes van en este orden y cada uno va detrás del anterior (la capa de texto y las pistas son la base de los lotes 2, 4 y 6).

| Lote | Contenido | Estado |
|---|---|---|
| 1 | Cerrar la app y la infraestructura: arreglos de la revisión del paso 2, loudnorm en dos pasadas, perfiles de exportación (HEVC, vertical 9:16, YouTube 4K), grabar el disco desde la app, AppImage y comprobación del primer arranque | **hecho 01/12/2026** (falta probar la grabación en una grabadora real y el AppImage en otra máquina) |
| 2 | Texto y mapa: capa de texto con plantillas y animación, rótulo «lugar · fecha», créditos finales, mapa animado del viaje | **hecho 01/12/2026** (el mapa en línea con teselas está probado una vez contra el servicio real; falta ver cómo se comporta con rutas muy largas o por el antimeridiano) |
| 3 | Aspecto de las fotos: corrección de color, filtros y LUT, auto-niveles, ampliar con Real-ESRGAN, marcos y pegatinas, recorte libre | **hecho 02/12/2026** (pegatinas pasan al lote 6); ojos rojos (detección + editor con zoom) y restauración de caras / foto antigua hechos en el lote 3b (02/12/2026); colorear fotos en blanco y negro hecho en el lote 3c (02/12/2026) |
| 4 | Sonido y voz: pistas de audio paralelas, voz en off, voz sintética, subtítulos con Whisper, reducción de ruido, biblioteca de música CC0 | **hecho 02/12/2026**; ecualización libre y subtítulos por la capa de texto hechos en la tanda de pendientes (02/12/2026) |
| 5 | Discos y salida: plantillas de menú, personalizar menús, fondo animado, editor visual, DVD y AVCHD, subida a YouTube | **hecho 02/12/2026** (DVD verificado con libdvdnav; AVCHD sin probar en reproductor; ninguno grabado en un disco real) |
| 6 | Edición avanzada: línea de tiempo multipista, superposiciones y collage, máscaras, chroma key, velocidad, estabilización, seguimiento, biblioteca y búsqueda, panoramas | 6b (capas y composición) **hecho 02/12/2026**; 6d (línea de tiempo multipista, seguimiento de objetos, sonido de las capas, velocidad, congelar, estabilizar, dividir, copiar y pegar, pantalla dividida, movimientos de cámara) **hecho 02/12/2026**; difuminar caras con seguimiento **hecho 05/12/2026**; pendiente: biblioteca y búsqueda, panoramas Además **6a hecho 02/12/2026** (herramientas de vídeo unificadas con las de 6d: velocidad 0,25–16×, al revés, estabilizar, girar y voltear, quitar ruido, desentrelazado, dividir, congelar y fotograma como foto). |

**Tiempos reales de agente (calibrados el 01/12/2026):** una función son 10–30 min de agente y una fase entera 1–3 h. Los «S/M/L/XL» de las tablas son más pesimistas que eso; sirven para ordenar, no para prometer plazos.

## Alcance y fuentes

- **Ediciones reales:** no existe «Photostory Premium». Hoy hay **Photostory deluxe 2027** y **Photostory deluxe Plus** (deluxe + Photo Manager Deluxe + proDAD Heroglyph V5), más la suscripción **365** (mismas funciones + créditos Hub/nube). Versión anterior: deluxe 2026 (IA para ordenar material, subtítulos resaltados, gestión de medios con IA); antes, 2025 (mejora de imagen con IA, voz en off IA en más de 100 idiomas, voz a texto). Fuente de la tabla deluxe/Plus: <https://www.magix.com/us/sem/photostory-deluxe/version-comparison>.
- **Otras fuentes:** especificaciones <https://www.magix.com/us/sem/photostory-deluxe/specifications>; novedades 2027 <https://magix.com/us/sem/photostory-deluxe/whats-new>; producto <https://www.magix.com/us/sem/photostory-deluxe>; historial <https://www.magix.com/ie/photo-graphic/photostory/update-history>; nota de prensa de una versión antigua (2016) <https://magix.com/ie/press/detail/news/the-new-version-of-magix-photostory-deluxe>; foro de MAGIX (2024: seguimiento de objetos, chroma key, interfaz nueva; actualización 23.0.1.x) <https://www.magix.info/us/forum/release-of-photostory-deluxe-2024--1329406/>; discos y menús: manual antiguo <https://manualmachine.com/xara/photostoryondvdmx/2842234-instruction-manual> y foro <https://www.magix.info/us/forum/how-to-add-a-second-slideshow-so-you-can-burn-to-same-disk--1197969>.
- **Límites:** `help.magix.com` y las reseñas independientes no se pudieron leer (no salieron en la búsqueda o piden verificación). Los números de transiciones, plantillas de menú y pistas de la versión actual **no los publica MAGIX** en las páginas leídas (solo «más de 1.500 efectos, sonidos y rutas»). Lo que viene de la nota de 2016 o del foro se marca como `histórico` o `⚠️ sin confirmar`: probablemente sigue en el producto, pero no está en la ficha 2027.
- **Muninn:** leídos README, `docs/PLAN.md`, `docs/APP_API.md`, `bluray/UHD.md` y el código. Estado a 01/12/2026, tras el lote 2: la ronda de edición del paso 2 está hecha y las filas marcadas «lote 1» se han terminado en este repo.
- **Leyenda Muninn:** ✅ tiene · 🟡 en curso o parcial · ❌ falta. **Esfuerzo agente:** tiempo efectivo de agente; S = 10–30 min, M = 30–60 min, L = 1–2 h (XL = más de 2 h, se indica). Medido el 01/12/2026, una función real son 10–30 min y una fase entera 1–3 h: estas letras son una cota alta. Uso personal: GPL y similares valen.
- **Edición:** D = deluxe (y Plus), P = solo Plus, 365 = solo suscripción/créditos, «(n)» = novedad de esa versión.

## 1. Importación y gestión de medios

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Importar fotos JPEG/PNG/BMP/GIF/TIF/TGA | D | ✅ (JPEG/PNG; el resto vía ffmpeg) | Ya normaliza con ffmpeg; probar GIF/TIF/TGA | S |
| Importar RAW (formatos nuevos, caché) | D (2027) | ✅ (lote 6f: CR2, CR3, NEF, ARW, DNG, ORF, RW2, RAF, PEF y más; `dcraw_emu` de LibRaw con balance de blancos de cámara, brillo automático y luces recuperadas, JPEG en caché; la fecha y el GPS se leen del RAW; probado con cinco RAW reales CC0 de raw.pixls.us) | libraw (`dcraw_emu`); `rawtherapee-cli` y `darktable-cli` si faltara | S |
| Importar HEIC/HEIF | D | ✅ | `heif-convert` ya integrado | – |
| Importar vídeo (MP4, MOV, MKV, AVI, M2TS, AV1, WMV, VOB, HEVC) | D | ✅ | ffmpeg normaliza todo; añadir AV1/VOB a las pruebas | S |
| Vídeo de móvil vertical, fps variable, HDR a SDR | D | ✅ | Ya hecho (zscale/tonemap) | – |
| Importar audio MP3/OGG/WAV/WMA | D | ✅ | ffmpeg lee todo, más FLAC/AAC | – |
| Importar desde cámara o escáner (Photo Manager) | P | ✅ (lote 6g: «Importar» en el inicio y en la biblioteca; detecta cámaras, móviles (MTP/PTP de gvfs) y tarjetas con DCIM montadas en `/run/media`, `/media`, `/mnt`; enseña lo nuevo desde la última importación, copia a `~/Pictures/Muninn/AAAA-MM-DD` (configurable) sin repetir por nombre, tamaño, fecha ni contenido y añade la carpeta a la biblioteca; escáner con SANE si hay `scanimage`, y si no lo dice; sin `gphoto2`) | `MUNINN_FAKE_CAMERA` para pruebas | M |
| Biblioteca / pool de medios con miniaturas | D | ✅ (lote 6g: pantalla «Biblioteca» con SQLite persistente en `~/.local/share/muninn/library.db` (`MUNINN_LIBRARY` / `--library`), carpetas vigiladas con reescaneo incremental al arrancar y a petición, rejilla virtualizada de miles de fotos, filtros por fecha, lugar, persona, etiqueta y estrellas, álbumes y álbumes inteligentes, y «Nueva película» desde una selección o un álbum) | Índice SQLite y vista de biblioteca | L |
| Etiquetas propias (categorías, personas) | D (2027) | ✅ (lote 6g: etiquetas propias, valoración de 1 a 5 estrellas y personas con nombre: se nombra un grupo de caras una vez y se reconoce en todas sus fotos, también en las que se añadan después, con el centroide de cada persona) | Tabla de etiquetas en el índice | M |
| Búsqueda inteligente (etiquetas, personas, lugares) | D (2027) | ✅ (lote 6f: «Fuera» pasa a «Buscar y lo que quedó fuera»; texto en castellano contra los embeddings CLIP guardados con el codificador de texto de CLIP ViT-L/14, por fecha, por lugar (GPS sin conexión) y por persona (grupos de caras); lote 6g: la misma búsqueda en la biblioteca persistente, con los nombres de personas y las etiquetas propias como filtros exactos) | Embeddings CLIP guardados + consulta de texto; filtros por lugar GPS | M |
| Reconocimiento y agrupación de caras | D (2027) | ✅ (YuNet + SFace, agrupa personas; lote 6g: se les pone nombre en la biblioteca y se reconocen en las fotos nuevas) | – | – |
| Gestión de medios con IA (ordenar material) | D (2026) | ✅ (cribado, duplicados, capítulos) | – | – |
| Asistente de selección: borrosas y duplicadas | P | ✅ (y lo explica en «Fuera») | – | – |
| Selección automática de fotos | P | ✅ (director) | – | – |
| Organización inteligente de la fototeca | P | 🟡 (agrupa por día/lugar al montar, no gestiona la fototeca) | No es el objetivo; solo exponer la biblioteca | – |
| Creación de panoramas | P | ✅ (lote 6f: detecta ráfagas que se solapan y ofrece «Unir en panorámica»; OpenCV stitcher en `stitch-env`, sin Hugin; las originales quedan en «Fuera») | OpenCV stitcher (`tools/stitch/stitch.py`) | L |
| Protección y recuperación de ficheros | P | ❌ | Fuera de alcance (copias con `restic`/`borg`) | – |
| Proxies y caché para fluidez | D | ✅ (proxies, miniaturas, audio de preview) | – | – |
| Contenido incluido (90 descargas: fotos, vídeos, música, sonidos) | D (365 más) | 🟡 (lote 4: biblioteca local opcional de música y sonidos CC0/CC-BY con créditos automáticos; sin fotos ni vídeos de muestra) | `tools/setup-audio-library.sh` | – |
| Almacenamiento en la nube / Hub | 365 | ❌ | No aplica (local y privado por diseño) | – |

## 2. Funciones automáticas y de IA

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Asistente de pase de fotos (música, intensidad de efectos, cortes, duración) | D | ✅ (`auto`: estilo suave/viaje/enérgico, semilla, «Variar») | – | – |
| Cortes sincronizados con la música | D (histórico) | ✅ (beat_this ONNX, ajuste al pulso) | – | – |
| Efectos y transiciones aleatorios | D | ✅ (123 transiciones con pesos por estilo) | – | – |
| Mejora de imagen con IA (nitidez, bruma, niebla, humo) | D (2025) | ✅ (lote 3: Real-ESRGAN x4 offline al exportar las fotos pequeñas, quitar bruma, suavizar ruido y nitidez en el shader) | Real-ESRGAN `realesr-general-x4v3` ONNX (BSD-3) con caché; `dehaze` por canal oscuro, nitidez y ruido en el shader | L |
| Colorear blanco y negro (AI Colorize) | D | ✅ (lote 3c: DDColor-T en ONNX, detección de fotos en blanco y negro o sepia con sugerencia, intensidad, antes y después, caché por foto y ajustes; la vista previa del editor muestra la foto ya coloreada) | DDColor en ONNX, color transferido a la luminancia original | L |
| Transferencia de estilo artístico | D | ✅ (lote 6g: «Estilo artístico» en el aspecto de cada foto: Mosaico, Caramelo, Abstracto, Princesa de la lluvia y Puntillismo con redes de estilo rápido en ONNX (modelo zoo de ONNX, BSD-3-Clause), cada estilo visto sobre tu propia foto antes de elegir, intensidad y «Quitar»; el servidor la pinta al preparar la foto, así que la vista previa y la exportación coinciden; solo fotos, no vídeo; caché por foto, estilo y fuerza) | Redes de estilo rápido ONNX (Johnson et al.) a 768 px y detalle de la foto devuelto a tamaño completo | L |
| Retoque: enmascarar imperfecciones, suavizar luces altas | D | 🟡 (lote 3: luces altas, sombras y brillo; sin inpainting de imperfecciones) | Auto-niveles + recuperación de luces; inpainting LaMa para imperfecciones | L |
| Voz en off por IA (texto a voz) | D (2025; 10.000 caracteres en la nube) | ✅ (lote 4: Piper local, 3 voces en castellano, sin límite de texto; se puede editar y volver a decir) | – | – |
| Voz en off y subtítulos sin conexión, sin créditos | D (2027) | ✅ (lote 4: Piper + whisper.cpp, todo local) | – | – |
| Subtítulos desde la voz, editables | D (2025) | ✅ (lote 4: Whisper small/medium; lista editable, pista activable en el MP4, `.srt` al lado; pendientes: pegados en la imagen **por la capa de texto** con 4 estilos Clásico, Caja, Karaoke y Cine, dentro de la zona segura también en 9:16; Whisper en la tarjeta gráfica, 12 a 23 veces más rápido, con elección small / medium en Ajustes) | – | – |
| Subtítulos con palabra resaltada | D (2026) | ✅ (tiempos por palabra de Whisper; estilo Karaoke de la capa de texto, la palabra que suena en otro color) | – | – |
| Seguimiento de objetos (pegar texto/efecto a una persona) | D (2024) | ✅ (lote 6d: se dibuja un cuadro sobre un fotograma y se sigue hacia delante y hacia atrás con un seguidor propio por correlación de color, sin modelos ni conexión; el texto, la pegatina o la foto se quedan pegados con suavizado, distancia al objeto y puntos corregibles a mano) | OpenCV CSRT o un tracker ONNX; guardar trayectoria en el proyecto | L |
| Difuminar caras con seguimiento | D (2024) | ✅ (lote 6e: parche de desenfoque o mosaico pegado a un objeto o a las caras de un vídeo; 05/12/2026: «Difuminar caras» en el panel de cada foto y vídeo: YuNet cada 0,2 s + SFace para saber quién es quién, seguimiento con predicción que aguanta oclusiones breves sin parpadeo, lista de personas con miniaturas («todas / solo estas / todas menos estas»), desenfoque, pixelado o bloque, fuerza y margen, zonas añadidas a mano que se siguen hacia delante y hacia atrás, falsos positivos que se quitan; no destructivo y el sombreador lo aplica igual en la vista previa y en la exportación; análisis en caché por huella del fichero) | Caras (YuNet + SFace) + seguimiento propio + elipses en el sombreador | M |
| Mejora de fotos con ajuste automático de tono | D | ✅ (lote 3: botón «Auto» por foto y para toda la película, histograma → luz, contraste, sombras, luces y balance de blancos) | Auto-niveles/CLAHE en el normalizador | S |
| Coincidencia de tono entre dos fotos (Shot Match) | D (histórico) | ✅ (lote 6f: «Igualar tonos» en la selección o en toda la película; transferencia de media y dispersión en Lab entre vecinas, escrita como luz, contraste, calidez, matiz y color) | Transferencia de histograma entre vecinas | S |
| Elección de música según las fotos | – | ❌ (MAGIX no lo tiene) | Embeddings de ambiente + etiquetas de las canciones | L |

## 3. Guion gráfico y línea de tiempo

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Guion gráfico (tarjetas) con reordenar arrastrando | D | ✅ (paso 2, 01/12/2026) | – | – |
| Línea de tiempo multipista (8 pistas: foto, vídeo, texto, audio) | D (histórico) | ✅ (lote 6d: modo «Línea de tiempo» junto al guion con escenas, capas, textos y pistas de música, sonido, voz y efectos con onda, zoom con Ctrl+rueda, recorte arrastrando los bordes, imanes, mover lo de después, S para dividir, J/K/L; el guion gráfico sigue siendo lo normal) | Añadir pistas de texto/audio/superposición al modelo y a la UI | XL (3–4 h) |
| Selección múltiple, copiar/pegar, borrar con aviso | D | ✅ (lote 6d: Ctrl+C, Ctrl+V y Ctrl+D con escenas; lote 6e: también copia sus textos y capas, y el seguimiento de un objeto sigue en la copia) | Copiar/pegar clips en `edit.ts` | S |
| Deshacer/rehacer y autoguardado | D | ✅ (paso 2) | – | – |
| Duración por foto con bloqueo | D | ✅ (paso 2) | – | – |
| Recorte de vídeo (entrada/salida) y volumen | D | ✅ (paso 2) | – | – |
| Dividir un clip de vídeo en dos | D | ✅ (lote 6d: S en la línea de tiempo, también para fotos; los textos y capas se quedan en su mitad) | `split` en el modelo y botón en el inspector | S |
| Velocidad del vídeo: cámara lenta/rápida | D | ✅ (lotes 6a y 6d, un solo campo `clips[].video.speed`: de 0,25× a 16×, al revés, cámara lenta con mezcla de fotogramas o interpolación por flujo óptico, el sonido estirado o acelerado entre 0,25× y 4× y quitado por encima; rampas de velocidad con curva de 2–4 puntos y tres ajustes; cámara lenta «IA (RIFE)» con el modelo opcional `rife_v425lite.onnx`, que es la calidad automática por debajo de 0,75×, y «Suavizar movimiento al subir los fotogramas» en la exportación personalizada) | – | – |
| Congelar fotograma | D | ✅ (lote 6d: «Congelar la imagen» deja el fotograma del principio del recorte, sin sonido; lote 6a: «Congelar este fotograma» lo inserta como foto en el cursor y «Guardar fotograma como foto») | Extraer fotograma como foto con duración | S |
| Estabilización de vídeo | D | ✅ (lotes 6a y 6d, un solo código: vid.stab en dos pasadas con la primera en caché, Suave/Normal/Fuerte, también para vídeos HDR, sugerida cuando se detecta temblor) | – | – |
| Zoom y encuadre sobre el vídeo (recorte/Ken Burns en vídeo) | D | ✅ (lote 6d: «Acercar o mover» en el panel del vídeo, con los mismos movimientos de cámara que las fotos) | Reutilizar el rectángulo de encuadre del renderizador también para vídeo | M |
| Rotar/voltear clips | D | ✅ (lote 6a: giro de 90°, volteo horizontal y vertical por vídeo; las fotos llevan lo suyo en el lote 3) | – | – |
| Vista previa en tiempo real | D | ✅ (mismo renderizador WebGL2 que la exportación) | – | – |
| Pegar efectos a varias escenas a la vez | D | ✅ (lote 6f: «Copiar los ajustes de esta escena» y «Pegar en N escenas» con casillas Aspecto, Encuadre, Efectos y Transición, un solo paso de deshacer; la velocidad de los vídeos es de otro lote) | Aplicar propiedades a la selección múltiple | S |
| Tamaño de proyecto y relación de aspecto (16:9, 9:16, 1:1) | D | ✅ (lote 6f: 16:9, 9:16, 1:1, 4:5, 4:3 y 21:9 en «Ajustes» > «Formato de la película»; la vista previa, el zoom con caras, la zona segura de los textos y la exportación siguen el lienzo; los tamaños 720p, 1080p, 4K y 8K cuentan el lado corto) | Parámetro de lienzo en el plan y el renderizador | M |

## 4. Transiciones

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Biblioteca de transiciones (fundidos, cortinillas, disoluciones animadas) | D | ✅ (123 con GLSL de gl-transitions y 24 propias de estilo xfade de FFmpeg —diagonales, tiras, tapar/destapar, barridos difuminados, encoger, fundidos rápido y lento—; 196 en total; MAGIX no publica el número) | – | – |
| Cortinillas con máscara (luma) | D | ✅ (38 máscaras propias en la familia «Cortinillas» —Reloj, Espiral, Persiana diagonal, Rombos, Corazón, Estrella…— más `luma` y `displacement` de gl-transitions; pesan como una transición normal en el sorteo; «Importar transición…» acepta también un PNG o JPG como máscara propia; `tools/gen-lumas.mjs`) | – | – |
| Transiciones 3D | D (introducción 3D) | ✅ (lote 6g: 9 propias con perspectiva real, un rayo por píxel contra paneles en 3D: Cubo 3D, Giro 3D, Rizo de página, Puerta 3D, Globo, Persiana 3D, Carrusel, Atravesar la foto y Tapa; familia «3D» con vista previa viva; `renderer/scripts/transitions-3d.mjs`) | – | – |
| Duración de transición configurable | D | ✅ | – | – |
| Elegir transición por escena | D | ✅ (rejilla con vista previa viva, nombres en castellano, familias y buscador; lote 1) | – | – |
| Aleatorio con estilo, sin repetir seguidas, fijar lo que gusta | D | ✅ (y semilla) | MAGIX no deja fijar el resto | – |
| Intros y finales («outros») animados | D | ✅ (diapositiva de apertura con población y fecha; cierre con «Fin» y créditos de la música, en pantalla fija o en rodillo, con 3 plantillas; lote 2) | – | – |
| Transiciones personalizadas | D | ✅ (lote 6g: «Importar…» un `.glsl` en formato gl-transitions o un efecto de imagen; se comprueba en el servidor (sin directivas, sin muestreadores propios, bucles acotados) y compilándolo en WebGL; aparece en «Mis efectos»; `~/.local/share/muninn/shaders`) | – | – |

## 5. Efectos, color y estilo

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Cámara: zoom, giro y barrido (Ken Burns) | D | ✅ (manual y automático hacia caras; lote 6d: 8 movimientos listos (acercar, alejar, derecha, izquierda, subir, bajar, latido, recorrido) y un punto intermedio por el que pasa la cámara) | Ya mejor que MAGIX | – |
| Corrección de color y brillo/contraste/saturación manual | D | ✅ (lote 3: luz, brillo, contraste, luces altas, sombras, color, viveza, calidez, matiz, nitidez; por foto y por película) | Uniformes en el shader (exposición, contraste, saturación, temperatura) | M |
| Filtros y LUT de color (estilos, blanco y negro, sepia) | D | ✅ (lote 3: 15 filtros con nombre en castellano, intensidad y LUT .cube importable) | Soporte `.cube` en WebGL2 y paquete de filtros | M |
| Optimización de imagen automática | D | ✅ (lote 3: «Auto») | Auto-niveles al normalizar | S |
| Recorte y cuadro de foto | D | ✅ (lote 3: recorte libre o 16:9 / 4:3 / 3:2 / 1:1 / 9:16, giro y enderezado no destructivos) | Rectángulo de recorte fijo en el inspector | S |
| Desenfoque y ambiente de fondo para bandas negras | D (histórico) | ✅ (fondo desenfocado para verticales) | – | – |
| Máscaras y recortes con forma | D | ✅ (lote 6b: círculo, redondeada, corazón, estrella, borde suave y degradado, sobre fotos y vídeos encima) | Máscaras alfa en el compositor (círculo, corazón, degradado) | L |
| Chroma key (pantalla verde) | D (2024) | ✅ (lote 6b: pantalla verde o azul con tolerancia, suavizado y reflejo; clave por luminosidad) | Shader de clave de color en la capa de vídeo | M |
| Foto sobre foto, imagen en imagen y collage | D | ✅ (lote 6b: foto o vídeo encima con posición, tamaño, giro, borde, sombra, recorrido y mezcla; collage de 2, 3, 4 y 6 fotos en 12 plantillas; lote 6d: pantalla dividida en mitades y sonido propio del vídeo de encima) | Capas de superposición con posición y tamaño; plantillas de collage de 2–6 fotos | L |
| Marcos, adornos y pegatinas | D | 🟡 (lote 3: marcos Borde fino, Marco blanco, Polaroid, Esquinas redondeadas y Con sombra; pegatinas: lote 6b, 45 propias CC0, movimiento rebotar/flotar/girar/latir/balancear) | Capa PNG/SVG con paquete libre (OpenMoji, Twemoji) | M |
| Efectos de partículas y luz (brillo, nieve, destellos) | D | ✅ (lote 3: destellos y luces suaves; lote 6g: capa «Partículas» en el menú Añadir con nieve, lluvia, confeti, chispas, burbujas, pétalos, motas de polvo y corazones; cantidad, velocidad, tamaño y color; deterministas por semilla, igual en la vista previa y en el vídeo) | – | – |
| Efectos de vídeo (desenfoque, viñeta, grano, glow) | D | ✅ (lote 3: viñeta, grano de película y resplandor suave; lote 6e: desenfoque suave de toda la imagen) | Pasadas de shader por clip | M |
| Más de 1.500 efectos, sonidos y rutas | D | 🟡 (lote 6g: 46 efectos de imagen en cinco familias con miniaturas vivas, más 132 transiciones, más los que importes; los sonidos van en la biblioteca de audio; el valor está en los más usados, no en el número) | – | – |
| Mapa animado del viaje (Travel Maps) | D | ✅ (escena de mapa con línea animada y marcador; lote 6c: 15 vehículos dibujados en vectores —coche, clásico, 4x4, furgoneta, autocaravana, autobús, moto, bici, tren, a pie, velero, crucero, avión, helicóptero, punto—, color a elegir (paleta y libre), vehículo distinto por tramo, 3 aspectos, dibujada sin conexión; teselas en línea solo si el proyecto lo activa) | – | – |
| Superposición de datos GPS / ruta en vídeo | – | ✅ (lote 6c: carga de GPX, simplificado Douglas-Peucker a 400 puntos, el mapa sigue el recorrido real, las fotos sin GPS se colocan por su hora y minimapa en una esquina de cualquier foto o vídeo con el punto donde se hizo) | – | – |
| Temas y plantillas de estilo completas | D | ✅ (lote 6c: 8 temas —Viaje, Familia, Boda, Cumpleaños, Navidad, Aventura, Elegante, Retro— con ritmo, familias de transiciones, rótulos, créditos, portada, filtro y mapa; se eligen en la pantalla de inicio con miniaturas animadas y en Ajustes; falta la plantilla de menú del disco) | – | – |
| Fotos antiguas: ampliar y restaurar | – (MAGIX lo da por IA) | ✅ (lote 3b: ampliar con Real-ESRGAN, limpiar polvo y rayas, restaurar caras con GFPGAN; colorear, lote 3c; la vista previa del editor ya muestra la restauración y el color) | Real-ESRGAN + restauración de caras GFPGAN | L |
| Borrar personas, coches u objetos de una foto | – (MAGIX no lo tiene; sí los editores de foto con IA) | ✅ (12/2026: clic en el objeto, SAM 2 saca la máscara, LaMa rellena en una ventana de contexto y pega solo lo borrado con borde suave y grano igualado; varios borrados por foto, no destructivo; sin vídeo todavía) | SAM 2 + LaMa (ONNX Runtime, GPU o CPU); la interfaz `IInpainter` deja sitio a un motor de difusión y al borrado en vídeo | L |

## 6. Títulos y texto

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Títulos y rótulos sobre cualquier escena | D | ✅ (cualquier número de textos sobre una escena o un tramo de tiempo; 9 fuentes, contorno, sombra, fondo, posición en 9 sitios y arrastrando en la vista previa, márgenes seguros también en vertical; lote 2) | – | – |
| Plantillas de título (rótulos, esquinas, tercio inferior) | D | ✅ (24 estilos en castellano agrupados en Viaje, Familia, Celebración, Minimal, Cine y Créditos, con vista previa viva; lote 2) | – | – |
| Animaciones de texto profesionales | P (Heroglyph V5) | ✅ (aparecer, deslizar en 4 direcciones, máquina de escribir, rebote, desenfoque, letra a letra, palabra a palabra, zoom, zoom lento y flotar; mismo código en la vista previa y la exportación; lote 2) | – | – |
| Créditos finales con desplazamiento | P (Heroglyph) | ✅ (rodillo o pantalla fija, con la música sacada de las etiquetas de las canciones y líneas propias; lote 2) | – | – |
| Título de apertura con lugar y fecha automáticos | – (MAGIX no lo hace solo) | ✅ (diapositiva de apertura, GPS sin conexión, editable) | – | – |
| Fechas y lugares automáticos por escena | – | ✅ (rótulo «lugar · fecha» al empezar cada capítulo, con la población más frecuente y el rango de fechas reales; editable; lote 2) | – | – |
| Subtítulos con palabra resaltada | D (2026) | ✅ (lote 4: ver sección 2) | – | – |
| Texto pegado a un objeto en movimiento | D (2024) | ✅ (lote 6d: «Pegar a un objeto» en el panel del texto y de cualquier capa) | Ver seguimiento de objetos | L |

## 7. Audio

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Música de fondo con varias canciones y fundido cruzado | D | ✅ (lista de canciones, acrossfade) | – | – |
| Carril de música con onda, reordenar canciones | D | ✅ (paso 2; lote 1: los capítulos siguen a las fotos al reordenar o quitar canciones) | – | – |
| Ajustar música a la duración de la película | D | ✅ (recorta en tiempo fuerte con fundido) | – | – |
| Bajar música cuando hay voz (ducking) | D | ✅ (sidechaincompress) | – | – |
| Normalización de volumen | D | ✅ (EBU R128 en dos pasadas en los ficheros finales: -16 LUFS MP4, -14 YouTube, -23 disco; lote 1) | – | – |
| Fundidos por pista y volumen por clip | D | ✅ (lote 4: volumen, fundidos y curva de volumen por canción y por clip; volumen y curva por pista) | – | – |
| Varias pistas de audio paralelas (música, original, voz, efectos) | D | ✅ (lote 4: música, sonido de los vídeos, voz y sonidos, con silenciar y solo; el ducking elige qué lo activa) | – | – |
| Grabar voz en off con el micrófono | D | ✅ (lote 4: cuenta atrás, medidor de nivel, se graba mientras suena la película, grabar otra vez) | – | – |
| Biblioteca de música y sonidos incluidos | D | ✅ (lote 4: biblioteca opcional con buscador y escucha previa; créditos CC BY automáticos) | – | – |
| Efectos de sonido (clics, aplausos, ambientes) | D | ✅ (lote 4: pista de sonidos con la biblioteca) | – | – |
| Reducción de ruido de la voz/vídeo | – (no en la ficha) | ✅ (lote 4: RNNoise con `arnndn`, por clip o para el sonido de los vídeos; vídeo en el lote 6a con hqdn3d, Poco/Mucho) | – | – |
| Ecualizador y efectos de audio | D | ✅ (presets «Voz clara» y «Voz cálida» con EQ y compresor; ecualizador libre por clip y por pista: graves, 3 bandas y agudos con curva dibujada y arrastrable; presets Más graves, Menos graves, Radio, Teléfono y Brillo; la vista previa usa la misma mezcla) | – | – |
| Mezcla con sonido original del vídeo | D | ✅ (lote 6d: también el sonido de los vídeos puestos encima, con volumen, silenciar y la música baja como con cualquier otro vídeo) | – | – |

## 8. Salida

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Exportar MP4 H.264 hasta 4K | D | ✅ (1080p/4K, VAAPI/NVENC) | – | – |
| Exportar HEVC | D (con tarifa) | ✅ (perfil «Más pequeño», x265 / NVENC / VAAPI; lote 1) | – | – |
| Exportar AVI, MKV, MOV, WMV, MPEG-2 | D | ✅ (MP4, MKV, MOV, MOV ProRes 422 HQ, WebM VP9 y AV1, MPEG-2 `.mpg`, AVI Xvid / MJPEG y, desde el lote 6f, WMV con `wmv2` y `wmav2` en «Personalizado») | WMV con `wmv2` | S |
| Perfiles para móvil, TV y tableta | D | ✅ (Alta calidad, Más pequeño, Para el móvil, YouTube 4K, Personalizado; lote 1) | – | – |
| Vídeo vertical 9:16 para móvil | D | ✅ (reencuadre de cada foto con zoom a las caras y textos con márgenes seguros; lote 1; 05/12/2026: «Recorte inteligente» / «Centro» / «Con bandas»: el recorte de cada vídeo sigue a las personas con un movimiento suave (zona muerta, límite de velocidad y de aceleración, sin saltos) y el de cada foto se centra en sus caras; se elige en «Formato» y al exportar «Para el móvil») | – | – |
| Subida a YouTube y redes | D | ✅ (exporta con el perfil YouTube 4K y abre la página de subida; sin claves ni cuenta; lote 5) | Hecho sin API: el vídeo se sube a mano desde su web | M |
| Media Share (compartir en línea) | D | ❌ | Fuera de alcance (local y privado); enlace por servidor propio si hace falta | – |
| Exportar fotogramas sueltos (JPEG, BMP) | D | ✅ («Más»: foto de un momento en JPEG/PNG y secuencia de imágenes; también GIF y solo sonido; lote 5) | Hecho | S |
| Blu-ray con menú | D | ✅ (ISO con HDMV) | – | – |
| Blu-ray Ultra HD 4K | – (MAGIX no lo da) | ✅ (UHD sin cifrar, sin probar en reproductor) | – | – |
| DVD con menú | D | ✅ (MPEG-2 PAL/NTSC 16:9 con dvdauthor + spumux, mismo menú que el Blu-ray, comprobado con libdvdnav; lote 5) | Hecho | L |
| AVCHD | D | 🟡 (carpeta AVCHD con tsMuxeR en un DVD o BD-R, sin menús; comprobada con ffprobe, sin probar en reproductor; lote 5) | Hecho salvo prueba en un reproductor AVCHD real | M |
| Grabar disco directamente | D | ✅ (desde la app: comprobación del disco, velocidad, progreso y verificación; probado solo en simulación, nunca en una grabadora real; lote 1) | – | – |
| Reproducción en TV desde USB/NAS | D | ✅ (MP4) | – | – |
| Varias películas en un disco | D | ✅ | – | – |
| Disco con HDR10 | – | ❌ (lote 6f: hecha la exportación HDR10 a MP4 / MKV / MOV, comprobada con ffprobe; el disco UHD sigue en SDR BT.709 a propósito) | El disco necesita fuentes HDR de verdad (la línea de montaje es SDR de 8 bits), los datos de mastering y un reproductor UHD real para probarlo; las marcas del disco están en `bluray/UHD.md` y `uhd_patch.py`. No se hace sin poder verlo en hardware | L |
| Salida 8K | D (recomendado) | ✅ (lote 6f: 7680x4320 en HEVC con NVENC o x265; avisa antes de empezar si falta memoria o si el codificador no admite el tamaño; H.264 no llega a 8K; medido: 7 s de película en 35 s) | `render.limits` | – |

## 9. Menús de disco

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Plantillas de menú animadas | D | ✅ (8 plantillas propias: Cine, Viaje, Familia, Boda, Navidad, Minimal, Elegante, Verano; lote 5) | Hecho | M |
| Menú de capítulos con miniaturas | D | ✅ | – | – |
| Menú de audio (varias pistas) | D | ✅ | – | – |
| Fondo de menú animado con música | D | ✅ (bucle de la película o Ken Burns de una foto, con la canción elegida; Blu-ray 1080; lote 5) | Hecho con el soporte de vídeo de fondo de OpenBDAuth (.264 + AC-3) | L |
| Personalizar textos, botones y colores | D | ✅ (textos, botones, foto de fondo, música e imagen de cada capítulo; colores y letra por plantilla; lote 5) | Hecho | M |
| Editor visual de menú | D | ✅ (paso «Menú» al exportar: plantillas, vista previa y simulador con las flechas del teclado; lote 5) | Hecho | L |
| Simulador del menú antes de grabar | – | ✅ (simulador de OpenBDAuth) | – | – |
| Vista previa del disco dentro de la app | D | ✅ (el mismo dibujo del disco y los mismos enlaces del mando; lote 5) | Hecho | M |

## 10. Rendimiento y plataforma

| Función de MAGIX | Edición | Muninn | Cómo lo haríamos | Esfuerzo |
|---|---|---|---|---|
| Aceleración por GPU en la exportación | D | ✅ (NVENC/VAAPI) | – | – |
| Vista previa fluida con proxies | D | ✅ (miniaturas y proxies en proceso, una sola lectura por foto; 02/12/2026) | – | – |
| Proyecto de miles de fotos | D | ✅ (medido con 5.000 fotos y una película de 2 h: análisis 234 s en frío y 5 s en caliente, editor abierto en 1,5 s, exportación a ~100 fps; ver `docs/PERFORMANCE.md`) | – | – |
| Película larga (2 horas) | D | ✅ (guion gráfico por ventanas, tope de memoria de texturas, memoria del exportador estable) | – | – |
| Análisis incremental (solo lo nuevo) | – | ✅ (hash por ruta + tamaño + fecha; un análisis repetido no lee las fotos) | – | – |
| Instalador | D | ✅ (AppImage con `npm run app:dist`, servidor .NET dentro; falta probarlo en otra máquina; lote 1) | – | – |
| Windows y macOS | D (solo Windows) | ❌ (solo Linux, decisión) | No aplica | – |
| Requiere internet y licencia | D | ✅ no la necesita | – | – |

## Añadido por el lote 5 (no está en MAGIX)

- **Etiqueta redonda y carátula de la caja** (Blu-ray y DVD) en PNG y PDF a tamaño real, con las fotos y el título de la película.
- **Simulador del mando** en la app con las mismas flechas que llevará el disco, y comprobación del DVD con un reproductor de software (libdvdnav).

## Dónde Muninn ya supera a MAGIX

- **Montaje automático de verdad:** carpeta y canciones, y sale una película. MAGIX tiene asistente, pero la selección de fotos (cribado, duplicados, ráfagas) es de Plus y no explica sus decisiones. Muninn lo hace todo y dice por qué («¿Por qué esta foto?», cajón «Fuera» con el motivo).
- **Cortes al pulso de verdad:** beat_this ONNX con ajuste a tiempos fuertes; la duración de la película se adapta a la música.
- **Ken Burns inteligente:** el zoom va hacia las caras y nunca corta cabezas, con encuadre manual si se quiere.
- **Diapositiva de apertura automática** con población (GPS sin conexión) y fecha. En MAGIX hay que escribirla.
- **Aleatorio con control:** semilla, «Variar» y fijar escenas o transiciones que gustan para regenerar solo el resto.
- **IA local y privada** sin créditos ni límites (MAGIX cobra o limita caracteres/horas y exige nube para varias funciones).
- **Blu-ray Ultra HD 4K con menú**, varias películas y varias pistas de audio; MAGIX llega a Blu-ray 1080 y AVCHD.
- **Vista previa idéntica a la salida** (mismo renderizador WebGL2) y proyecto en JSON legible.
- **Vídeos HDR de iPhone a SDR** bien mapeados.
- **Sin suscripción, sin cuenta, funciona en Linux.**

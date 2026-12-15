# Plan — Muninn: vídeos con fotos, vídeos y música

Fecha: 01/12/2026 · Estado: **fase 0 hecha** (prototipo CLI de extremo a extremo; ver §10) · Uso: **personal de Pedro** (no es producto de Vadere)

## 0. Decisiones tomadas

| Fecha | Decisión |
|---|---|
| 01/12/2026 | **Uso personal.** Sin restricciones de licencia comercial: GPL (x264, vid.stab, MLT) y OpenBDAuth (Commons Clause) son válidos. |
| 01/12/2026 | Repositorio: `github.com/drheavymetal/photostory` (privado). |
| 06/12/2026 | Repositorio trasladado a `github.com/Vadere-Intelligence/muninn-studio` (privado); la app sigue llamándose Muninn. |
| 01/12/2026 | **Solo Linux de momento.** Empaquetado AppImage/Flatpak; aceleración VAAPI (Intel/AMD) y NVENC. Windows/macOS fuera de alcance hasta nueva decisión. |
| 01/12/2026 | **Stack de siempre: .NET 10 (C#) + TypeScript.** Núcleo en .NET (modelo de proyecto, director automático, línea de tiempo → plan de render, normalización de medios, audio, FFmpeg, Blu-ray, IA con ONNX Runtime). TypeScript solo para lo gráfico: renderizador WebGL2 (gl-transitions) y, más adelante, interfaz Vite + React 19 + Tailwind v4 + shadcn dentro de Electron. El JSON del proyecto y del plan de render es el contrato entre ambos. Python solo como herramienta puntual si un modelo no se puede pasar a ONNX. |
| 01/12/2026 | **Blu-ray de destino: Ultra HD 4K** (decidido por Pedro). El 1080p se mantiene como opción. |
| 01/12/2026 | **Interfaz: Electron** (decidido por Pedro; Tauri descartado). |
| 01/12/2026 | **Nombre: Muninn** (el cuervo de la memoria de Odín; decidido por Pedro). El repositorio y la carpeta local siguen llamándose `photostory`. |
| 01/12/2026 | **Requisito: varias pistas y menú.** El montaje admite varias pistas de música (y de audio) y el disco lleva menú. Ver §3.6. |

## 1. Objetivo

El mejor programa que exista para convertir fotos y vídeos personales en una película con música:

- **Automático de verdad:** le das una carpeta (un viaje, una boda, un año) y en un minuto tienes una película buena, sin tocar nada.
- **Editable a fondo:** todo lo automático se puede retocar (orden, duración, transición, encuadre, textos, música).
- **Lo que ves es lo que sale:** la vista previa en tiempo real es exactamente el vídeo final.
- **Hasta el disco:** exporta a MP4 (1080p/4K) y a **Blu-ray con menús** (ISO o grabación directa).
- **Local y privado:** la IA corre en el equipo, sin subir fotos a ningún sitio.

## 2. Con quién competimos y dónde ganamos

| Programa | Qué hace bien | Dónde falla |
|---|---|---|
| MAGIX Photostory | Muchos efectos, Ken Burns, salida a disco con menú | Solo Windows; montaje manual; IA flojita |
| AquaSoft SlideShow | Muy completo (cientos de efectos, línea de tiempo potente) | Solo Windows; curva de aprendizaje alta |
| Ashampoo / Movavi / Wondershare | Sencillos, plantillas | Resultado «de plantilla»; poco control fino |
| Google Fotos / Apple Fotos («Recuerdos») | Automático y rápido | Casi no se puede editar; sin disco; en la nube (Google) |
| CapCut | Plantillas con cortes al ritmo | Pensado para redes y vídeos cortos; nube; sin disco |

**Hueco:** nadie junta (1) montaje automático con IA local de calidad, (2) edición fina tipo Photostory/AquaSoft, (3) vista previa idéntica al resultado y (4) Blu-ray con menús. Y casi nada de esto existe en Linux.

## 3. Funciones que lo harían «el mejor»

### 3.1 Montaje automático (lo que diferencia)
- **Selección de las mejores fotos:** descarta borrosas, ojos cerrados, duplicados y ráfagas, y puntúa la estética (CLIP + modelo de estética).
- **Historia:** ordena por fecha y lugar (EXIF/GPS) y agrupa en **capítulos** (día, lugar, evento). Los capítulos luego son los del Blu-ray.
- **Al ritmo de la música:** detecta pulsos y compases (`beat_this`) y cambia de foto en el pulso. En las partes tranquilas, planos más largos.
- **Ken Burns inteligente:** el zoom y el barrido van hacia las caras o el sujeto principal, nunca cortan cabezas.
- **Vídeos:** recorta los mejores momentos (detección de escenas + puntuación), estabiliza si tiembla y baja la música cuando hay voz (ducking).
- **Duración ajustada a la canción:** el montaje termina con la música, no a mitad.

### 3.1 bis IA local: detalle (requisito de Pedro, 01/12/2026)

Todo en el equipo, con **ONNX Runtime en .NET** (GPU NVIDIA con CUDA, o CPU si no hay). Resultados cacheados por hash de fichero: analizar miles de fotos se hace una vez.

| Función | Qué hace | Cómo (modelo o técnica) |
|---|---|---|
| **Cribar fotos** | Puntúa cada foto y propone qué entra y qué no; el usuario solo revisa | Nitidez (varianza del laplaciano), exposición (histograma), ruido, estética (CLIP + predictor estético LAION), caras y ojos |
| **Duplicados y ráfagas** | Agrupa casi iguales (ráfagas, la misma foto en dos móviles, capturas de WhatsApp) y se queda con la mejor de cada grupo | Hash perceptual (pHash/dHash) + similitud de embeddings CLIP + cercanía en tiempo |
| **Mejor escena de cada vídeo** | Corta el vídeo en planos y elige los mejores segundos | Detección de cambios de plano, nitidez, temblor, caras, estética CLIP por fotograma, sonido (voz, risas, aplausos) |
| **Personas** | Detecta caras, agrupa por persona y prioriza fotos con gente (y que no falte nadie) | YuNet (detección) + SFace (reconocimiento), de opencv_zoo |
| **Ojos cerrados y caras cortadas** | Penaliza esas fotos dentro de su grupo | Puntos de la cara (landmarks) |
| **Encuadre inteligente** | Ken Burns y recorte hacia caras y sujeto; nunca corta cabezas | Cajas de caras + mapa de prominencia |
| **Temas y capítulos** | Etiqueta (playa, montaña, comida, ciudad, fiesta…) y agrupa por día, lugar (GPS) y tema; propone títulos de capítulo | CLIP zero-shot, agrupación GPS (DBSCAN), geocodificación inversa sin conexión (GeoNames) |
| **Búsqueda** | «Fotos de la playa con Marta» | Embeddings CLIP + personas |
| **Música** | Pulsos, compases, energía y secciones para cortar al ritmo | beat_this exportado a ONNX + energía RMS |
| **Voz en vídeos** | Detecta voz para bajar la música automáticamente | Silero VAD (ONNX) |
| **Mejorar** | Ampliar fotos pequeñas o antiguas, estabilizar vídeos temblorosos, corrección automática de tono | Real-ESRGAN (ONNX), vid.stab (FFmpeg), auto-niveles |
| **Más adelante** | Títulos y textos sugeridos, elegir música según el ambiente de las fotos, narración | Modelo de visión local (Ollama) |

El director automático usa estas puntuaciones para elegir, ordenar y montar. Todo lo que decide la IA se puede ver y cambiar en la app («¿por qué ha quitado esta foto?»).

### 3.2 Transiciones aleatorias, pero con gusto
- Más de 100 transiciones GLSL (gl-transitions) más las propias.
- **Aleatorio con estilo:** paquetes («suave», «viaje», «boda», «enérgico») con pesos, sin repetir seguidas y con la duración ligada al tempo.
- **Semilla:** «otra versión» regenera el montaje entero; puedes **fijar** lo que te gusta y regenerar solo el resto.

### 3.3 Edición
- Vista de **guion gráfico** (tarjetas) y de **línea de tiempo** (pistas de vídeo, texto y audio).
- Títulos y textos animados, fechas y lugares automáticos y **mapa animado del viaje** (MapLibre con teselas libres).
- Fotos verticales sobre fondo desenfocado de sí mismas; mezcla de formatos sin bandas negras feas.
- Temas completos (tipografía, colores, transiciones, música) y plantillas reutilizables.
- Deshacer y rehacer ilimitados; proyecto en un fichero JSON legible.

### 3.4 Formatos de entrada
- JPEG, PNG, **HEIC/HEIF**, RAW (vía libraw), Live Photos, rotación EXIF.
- Vídeos de móvil: verticales, fps variable y **HDR (HLG/Dolby Vision de iPhone) → SDR** bien mapeado. Este fallo es muy habitual en la competencia.
- Música: MP3, AAC, FLAC u OGG; normalización de volumen EBU R128.

### 3.5 Salida
- MP4 H.264/H.265/AV1 en 1080p y 4K, con perfiles para TV, móvil y redes.
- **Blu-ray:** H.264 conforme (1080p23,976 o 1080i50), audio AC3/LPCM, **menú HDMV generado solo** (fondo animado, botón «Reproducir», menú de capítulos con miniaturas), simulador del menú antes de grabar, ISO UDF y grabación directa.
- Opcional: DVD-Video (menú) y AVCHD.
- Aceleración por hardware (VAAPI/NVENC/QSV) para MP4. Para Blu-ray se usa x264, por conformidad.

### 3.6 Varias pistas y menú (requisito de Pedro, 01/12/2026)

**Varias pistas de audio en el montaje:**
- **Lista de canciones:** varias canciones seguidas, con fundido cruzado automático. Cada canción puede marcar un capítulo, y el montaje automático reparte las fotos por canción (ritmo y energía de cada una).
- **Pistas paralelas** en la línea de tiempo: música, sonido original de los vídeos, voz en off o narración, efectos. Cada pista tiene volumen, fundidos y ducking automático (la música baja cuando hay voz).
- En el Blu-ray, opcionalmente, **varias pistas de audio seleccionables** (por ejemplo «con música» y «solo sonido original», o un comentario grabado), elegibles desde el menú.

**Menú del disco:**
- **Varias películas (títulos) en un mismo disco**, por ejemplo «Viaje a Japón», «Boda» y «Resumen del año», cada una con sus capítulos.
- Menú principal con fondo animado (un fragmento del propio montaje) y música en bucle: «Reproducir todo», una entrada por película, «Capítulos» y «Audio».
- Submenú de capítulos con **miniaturas** generadas solas, y submenú de audio si hay varias pistas.
- Temas de menú coherentes con el tema del montaje; editor visual para mover los botones; **simulador** con mando virtual antes de grabar.
- Todo en HDMV nativo (sin BD-J/Java), que es lo que funciona en más reproductores.

Consecuencia: **el menú deja de ser opcional**. Al ser uso personal, OpenBDAuth (el más probado en hardware) pasa a ser candidato principal junto a bdmvauthor (ver §4.3).

## 4. De qué código abierto partimos

Revisado el 01/12/2026 (estrellas en GitHub y fecha del último commit entre paréntesis).

### 4.1 Se usa tal cual (librerías y herramientas)

| Pieza | Para qué | Licencia | Estado |
|---|---|---|---|
| **FFmpeg** | Decodificar y codificar todo | LGPL (GPL con x264) | Referencia |
| **gl-transitions** | 100+ transiciones GLSL | MIT por transición (revisar cada una) | Activo (2,3k, 12/2026) |
| **beat_this** (CPJKU) | Pulsos y compases de la música, estado del arte | MIT | Activo (500, 05/2026) |
| **librosa** | Análisis de audio (energía, secciones) | ISC | Activo (9,3k) |
| **MediaPipe** | Caras y sujeto para el Ken Burns | Apache-2.0 | Activo |
| **OpenCLIP** | Puntuación estética, duplicados, búsqueda | MIT (comprobar pesos) | Activo |
| **PySceneDetect** | Escenas y mejores momentos de los vídeos | BSD-3 | Activo (5,7k) |
| **vid.stab** (en FFmpeg) | Estabilizar vídeos | GPL-2 | Activo |
| **libheif / libraw** | HEIC y RAW | LGPL | Activo |
| **Real-ESRGAN** | Mejorar fotos antiguas o pequeñas | BSD-3 | Estable, sin cambios desde 2024 |
| **tsMuxer** (fork teaching-droid) | Multiplexar BDMV e ISO UDF | Apache-2.0 | Activo (11/2026). El original justdan96 está archivado |

### 4.2 Proyectos parecidos: inspiración, no base

| Proyecto | Qué aporta | Por qué no lo usamos de base |
|---|---|---|
| **editly** (mifi) | Edición declarativa JSON + ffmpeg + gl-transitions. Es el modelo más cercano al motor que queremos | Sin commits desde 05/2025; sin vista previa en tiempo real; Node + headless-gl, delicado en Linux. **Sirve para el prototipo y como referencia de diseño** |
| **kburns-slideshow** | Python + ffmpeg + aubio, cortes al ritmo | Pequeño (77★); solo CLI |
| **PhotoFilmStrip** | Ken Burns clásico, maduro | GPL-2, poco activo, interfaz antigua |
| **MLT** (motor de Kdenlive/Shotcut) | Motor NLE maduro, LGPL | Pensado para editores generales; las transiciones GL personalizadas y una vista previa idéntica cuestan más que hacerlo propio |
| **Kdenlive / Shotcut / OpenShot** | Editores completos | GPL y generalistas: adaptarlos a un «Photostory» cuesta más que empezar con un motor enfocado |
| **Remotion / Motion Canvas / Revideo** | Vídeo programático con web | Remotion exige licencia de empresa a partir de 4 personas; los otros dos están orientados a animación por código, no a fotos del usuario |

### 4.3 Blu-ray con menús (la pieza más escasa)

| Proyecto | Qué es | Licencia | Valoración |
|---|---|---|---|
| **bdmvauthor** (blenheimears) | Autoría BD/UHD/DVD con menús HDMV nativos, CLI + Qt6, capítulos, ISO | Apache-2.0 | **Mejor candidato a integrar** (tiene CLI). Muy nuevo (1★) y «experimental»: hay que probarlo en reproductores reales |
| **OpenBDAuth** | Autoría BD 2D/3D con menús HDMV, simulador de disco, probado en Sony/Panasonic/PS3 | Apache-2.0 **+ Commons Clause** (no se puede vender) | El más probado en hardware. Bueno como referencia o si el uso es personal; **no** para un producto de pago |
| **auto-bluray-tui** | Menú a partir de un .pptx | MIT | Incompleto por admisión propia |

**Plan para el disco (actualizado: uso personal y menú obligatorio):** en la fase 0 se prueban **los dos**, OpenBDAuth y bdmvauthor, con un disco de 2 títulos + menú + capítulos + 2 pistas de audio en BD-RE y en el reproductor de Pedro, y se queda el que funcione. Nuestro programa genera el proyecto de autoría (títulos, capítulos, pistas, miniaturas, fondo del menú) y llama a esa herramienta. Si ninguna convence, plan B: generador propio de menús HDMV (IG stream + MovieObject) usando ambas como referencia de formato.

## 5. Arquitectura propuesta

```
┌──────────── App de escritorio (Electron + TypeScript + React) ────────────┐
│  Guion gráfico · Línea de tiempo · Inspector · Biblioteca · Exportar       │
│                                                                            │
│  Motor de composición (WebGL2)  ◀── MISMO motor para vista previa y salida │
│   · Ken Burns, transiciones GLSL, textos, fondos desenfocados, LUT/tono    │
│   · Decodificación con WebCodecs (vista previa) / FFmpeg (salida)         │
└───────────────┬───────────────────────────────┬────────────────────────────┘
                │ fotogramas RGBA               │ trabajos
        ┌───────▼────────┐             ┌────────▼─────────────────────────┐
        │ FFmpeg (proceso│             │ Servicio IA local (Python/ONNX)  │
        │ aparte): MP4,  │             │ beat_this, CLIP, MediaPipe,      │
        │ BD H.264+AC3   │             │ PySceneDetect, nitidez, duplic.  │
        └───────┬────────┘             └──────────────────────────────────┘
        ┌───────▼────────────────────┐
        │ Blu-ray: bdmvauthor/tsMuxer│ → BDMV → ISO UDF → xorriso/growisofs
        └────────────────────────────┘
```

**Actualización 01/12/2026 — stack de siempre (.NET 10 + TypeScript):**

```
Electron (TypeScript)                         .NET 10 (C#)
┌───────────────────────────────┐   JSON     ┌──────────────────────────────────┐
│ UI: Vite + React 19 + Tailwind│◀─────────▶ │ Muninn.Core                  │
│     v4 + shadcn (fase 2)      │  proyecto  │  · modelo de proyecto            │
│ Renderizador WebGL2           │  y plan de │  · director (montaje automático) │
│  · gl-transitions, Ken Burns, │  render    │  · línea de tiempo → plan render │
│    fondo desenfocado, títulos │            │  · normalización (HEIC, EXIF,    │
│  · vista previa = exportación │            │    HDR→SDR, fps) con FFmpeg      │
│  · exportación headless →     │            │  · audio (pistas, ducking, R128) │
│    FFmpeg                     │            │  · Blu-ray (menús, ISO)          │
└───────────────────────────────┘            │  · IA local con ONNX Runtime     │
                                             │ Muninn.Cli · (fase 2) host   │
                                             │ local para la app                │
                                             └──────────────────────────────────┘
```

Decisiones clave (para confirmar en la fase 0):

1. **Un solo renderizador WebGL2 (TypeScript)** para la vista previa y la salida final; consume el *plan de render* que calcula .NET. Nada de lógica de montaje en TypeScript.
2. **Electron frente a Tauri:** Electron (Chromium igual en todo Linux; WebGL2/WebCodecs fiables).
3. **Núcleo en .NET 10**: CLI ahora; en la fase 2, el mismo núcleo como proceso local que habla con la UI.
4. **IA en .NET con ONNX Runtime** (CLIP, detección de caras, beat_this exportado a ONNX). Si un modelo no se deja exportar, herramienta Python aparte como excepción.
5. **Proyecto = JSON versionado**, renderizado determinista con semilla.
6. **FFmpeg como proceso aparte**, no enlazado.

## 6. Fases

Estimaciones: **Persona** = un dev de Vadere a mano · **Agente** = agentes con supervisión (tiempo efectivo de trabajo, sin contar esperas).

**Calibración real (01/12/2026).** Las cifras de agente que había aquí (días y semanas) estaban muy infladas. Lo medido hasta hoy: **una función son 10–30 min de agente y una fase entera 1–3 h**; un lote de varias funciones, de 2 a 5 h repartidas en rondas. Lo que alarga el calendario no es programar, sino las rondas de revisión, el orden entre fases y lo que depende de Pedro. La columna «Agente» da ahora esa cifra; la de «Persona» no cambia.

| Fase | Contenido | Entregable | Persona | Agente |
|---|---|---|---|---|
| **0. Prototipo** | CLI: carpeta + **lista de canciones** → MP4 con gl-transitions aleatorias, Ken Burns, cortes al ritmo, fondos desenfocados en verticales. **Prueba de autoría con menú**: OpenBDAuth y bdmvauthor, 2 títulos + capítulos + 2 pistas de audio → ISO. Prueba del motor WebGL fuera de pantalla → FFmpeg | Vídeo y disco con menú reales que ver en la TV | 3–4 semanas | 2–3 h (hecha) |
| **1. Motor** | Modelo de proyecto JSON, motor WebGL2 determinista, caché, normalización de entradas (HEIC, EXIF, HDR→SDR, fps), audio (ducking, EBU R128, fades) | Librería `engine` con pruebas de fotograma de referencia | 6–8 semanas | 1–2 h |
| **2. App básica** | Electron: importar, guion gráfico, vista previa en tiempo real, música, transición aleatoria con semilla y fijar, exportar MP4 | Primera versión usable | 6–8 semanas | 2–3 h (hecha) |
| **3. Montaje con IA** | Selección de mejores fotos, capítulos por fecha y lugar, Ken Burns a caras, mejores momentos de vídeo, estilos de transición ligados al tempo | «Carpeta → película» en un clic | 6–10 semanas | 2–3 h (hecha) |
| **4. Blu-ray completo** | Codificación conforme, disco con **varias películas**, menú HDMV automático (principal, capítulos con miniaturas, audio), editor visual de menú, simulador, varias pistas de audio seleccionables, ISO y grabación, pruebas en reproductores | Disco con menú que funciona en PS4/PS5 y sobremesa | 5–9 semanas | 2–3 h (sin el editor visual ni las pruebas en reproductor) |
| **5. Edición avanzada** | Línea de tiempo, textos animados, mapas de viaje, temas y plantillas, deshacer, Real-ESRGAN | Paridad con Photostory/AquaSoft | 8–12 semanas | 5–10 h en varios lotes (ver `docs/MAGIX_PARITY.md`) |
| **6. Producto** | Instaladores Linux (AppImage/Flatpak), aceleración VAAPI/NVENC, rendimiento con más de 5000 fotos | Versión 1.0 | 3–4 semanas | 1–2 h (AppImage hecho en el lote 1) |
| **Total** | | | **10–14 meses** | **unas 20–35 h de agente, 1–2 semanas naturales con revisiones** |

**Qué alarga el plazo**, además de programar: rondas de revisión visual (gusto: duraciones, ritmo, transiciones), fases que van en orden (motor → app → IA), pruebas en reproductores de Blu-ray reales y grabadora, renderizados largos para comparar, presupuesto de uso semanal de agentes y lo que depende de Pedro (OK de cada fase, probar con sus fotos, decidir licencia).

## 7. Riesgos

| Riesgo | Mitigación |
|---|---|
| Menús Blu-ray: herramientas libres jóvenes y poco probadas | Fase 0 ya graba un disco sin menú; menús en la fase 4 con BD-RE y varios reproductores; plan B: generador propio de menús estáticos |
| Licencias: x264 y vid.stab son GPL; OpenBDAuth con Commons Clause; algunos pesos de modelos no comerciales | Decidir pronto si es uso personal, código abierto GPL o producto de pago. FFmpeg como proceso aparte. Auditar cada modelo y cada transición |
| HDR de iPhone, fps variable, HEIC | Batería de ficheros de prueba reales desde la fase 1 |
| Rendimiento con miles de fotos y 4K | Miniaturas y proxies, caché de análisis, render por tramos en paralelo |
| La vista previa y la salida se desvían | Un solo motor; pruebas de fotograma de referencia (comparación de píxeles) |
| Música con derechos | El usuario pone su música; opcional, catálogo libre (CC0/CC-BY) con créditos automáticos |

## 8. Decisiones pendientes (de Pedro)

1. ~~¿Uso personal, código abierto o producto de Vadere?~~ → **Personal** (01/12/2026).
2. ~~Plataformas~~ → **Solo Linux de momento** (01/12/2026).
3. ~~¿Ultra HD Blu-ray (4K HDR) o basta Blu-ray 1080?~~ → **Ultra HD 4K**, con 1080p como opción (01/12/2026).
4. **¿Hay grabadora de Blu-ray y reproductor para probar?** (BD-RE recomendado.)
5. ~~Electron o Tauri/Rust~~ → **Electron** (01/12/2026).
6. ~~Nombre~~ → **Muninn** (01/12/2026).

## 9. Siguiente paso propuesto

Fase 0 (2–3 días de agente): prototipo CLI con fotos reales de Pedro → MP4 + ISO Blu-ray **con menú, 2 títulos y 2 pistas de audio**, para verlo en la TV y decidir con algo delante.

## Fuentes consultadas (01/12/2026)

- editly: https://github.com/mifi/editly
- gl-transitions: https://github.com/gl-transitions/gl-transitions
- tsMuxer (fork activo): https://github.com/teaching-droid/tsMuxer · original archivado: https://github.com/justdan96/tsMuxer
- bdmvauthor: https://github.com/blenheimears/bdmvauthor
- OpenBDAuth: https://github.com/ZClassified/OpenBDAuth
- auto-bluray-tui: https://github.com/cheeseb1234/auto-bluray-tui
- Herramientas de autoría BD: https://www.videohelp.com/software/sections/authoring-bd-hd-dvd
- kburns-slideshow: https://github.com/Trekky12/kburns-slideshow
- MLT: https://github.com/mltframework/mlt · Kdenlive: https://github.com/KDE/kdenlive · libopenshot: https://github.com/OpenShot/libopenshot
- beat_this: https://github.com/CPJKU/beat_this · librosa: https://github.com/librosa/librosa
- MediaPipe: https://github.com/google-ai-edge/mediapipe · OpenCLIP: https://github.com/mlfoundations/open_clip · PySceneDetect: https://github.com/Breakthrough/PySceneDetect
- Licencia de Remotion: https://www.remotion.dev/docs/license
- Comparativas de programas de pases de fotos: https://wnsoft.com/en/blog/best-photo-slideshow-software/

## 10. Estado (01/12/2026)

**Fase 0 terminada** (sin probar en reproductor físico):

- `muninn auto`: análisis IA local (calidad, duplicados, personas, mejores segmentos, pulsos ONNX) → montaje automático con transiciones aleatorias por estilo, Ken Burns hacia caras, capítulos con título por contenido → MP4 1080p (≈109 fps de render con NVENC).
- `muninn disc`: varias películas → ISO Blu-ray con menús HDMV en español (Reproducir todo, películas, capítulos con miniaturas, audio con 2 pistas), con OpenBDAuth + tsMuxer y simulador sin ventana.
- Evaluación de autoría en `bluray/EVALUATION.md`.
- **Diapositiva inicial automática (01/12/2026):** la película abre con una diapositiva propia (4,5 s aprox.) con la población y la fecha (p. ej. «Gijón» / «12–15 de agosto de 2025») sobre la primera foto muy desenfocada y oscurecida, y transición aleatoria a la primera foto. La población sale del GPS con geocodificación inversa **sin conexión** (GeoNames `cities1000`, CC-BY 4.0); la fecha solo de fechas reales (nunca mtime). Termina en un tiempo fuerte, así que los cortes siguen al pulso y el capítulo 1 empieza en 0. Está en `films[].intro` del JSON del proyecto (editable a mano, `locked` la conserva) y se controla con `--intro auto|off`, `--intro-place`, `--intro-date`.

**Siguiente (fase 1–2):** probar el disco en reproductor real; normalizar loudnorm en dos pasadas y perfiles ICC; interfaz gráfica (Electron + Vite + React 19 + Tailwind v4 + shadcn) con guion gráfico, vista previa en tiempo real y edición de lo decidido por la IA.

- **Tiempos de foto y de transición (01/12/2026):** `films[].timing` (`photoSeconds` auto o segundos, `snapToBeat`, `transitionSeconds` auto o segundos, 0 = corte). En auto la película se ajusta a la música como antes; con tiempo fijo mandan las fotos: la música se recorta en un tiempo fuerte o se repite con fundido, y cada corte se acerca al pulso sin acumular error. `--target-duration` gana sobre la duración de las fotos. Por clip: `durationLocked` y `transition.locked` se conservan y el resto se reajusta a la música. `muninn retime` aplica los cambios del JSON sin repetir el montaje; `render` avisa si película y música no coinciden. Opciones: `--photo-seconds`, `--transition-seconds`, `--no-snap-to-beat`.

**Disco 4K (01/12/2026):** el objetivo de disco pasa a ser **Ultra HD Blu-ray**, con el Blu-ray 1080p como opción. `muninn disc --format uhd` ya genera una ISO UHD sin cifrar (2160p HEVC Main 10 SDR BT.709, 2 pistas AC-3) **con menús HDMV** (Reproducir todo, películas, capítulos con miniaturas, audio): tsMuxer (fork) escribe las películas en BD-ROM v3 y `bluray/openbdauth/uhd_patch.py` convierte los ficheros de menú de OpenBDAuth (que solo sabe v2/H.264). Pasa simulador (0 errores), libbluray, mpv y las comprobaciones propias; `render`/`auto` aceptan `--resolution 2160p` (render ~21 fps, x265 ~7 fps). El valor por defecto sigue siendo `bd` hasta probar en reproductor real. Detalle, límites y fuentes: `bluray/UHD.md`. Pendiente: probar en un UHD físico (BD-R sin AACS, BT.709, IG 1080 sobre 4K), PS5/Xbox, y decidir si `uhd` pasa a ser el predeterminado.

**Fase 2, paso 1: app de escritorio (01/12/2026).** `app/` (Electron + Vite + React 19 + Tailwind v4 + shadcn) con el servidor `src/Muninn.Server` (JSON-RPC por stdio, contrato en `docs/APP_API.md`). Flujo en tres pasos (carpeta, música, «Crear película»), pantalla de análisis con progreso real, editor con vista previa en tiempo real con el mismo renderizador WebGL2 de la exportación (25 fps estables a 960x540, audio como reloj), línea de tiempo con capítulos y cortes, tira de escenas, guardar/abrir proyecto y exportar MP4 (Full HD o 4K). Pendiente (paso 2): editar el guion gráfico (reordenar, quitar, cambiar duración y transición por clip), inspector, exportación de disco desde la app, deshacer/rehacer, empaquetado.

**Fase 2, paso 2: edición en la app (01/12/2026).** Guion gráfico editable (arrastrar para reordenar con animación, selección múltiple, Suprimir con aviso para deshacer, duración por escena y chips de transición), panel lateral (duración con candado, encuadre automático / quieto / a mano arrastrando recuadros, recorte de vídeo con tira de fotogramas y sonido, «¿Por qué esta foto?», rejilla de transiciones con vista previa real con los shaders gl-transitions, portada editable, ajustes de la película y «Variar»), carril de música con onda y compases (reordenar, añadir, quitar), cajón «Fuera» con las fotos descartadas y el motivo (se añaden en su sitio por fecha; también se arrastran o se eligen más fotos), deshacer/rehacer con Ctrl+Z / Ctrl+Mayús+Z y guardado automático en el fichero del proyecto, nombre de la película editable (por defecto el texto de la portada), canciones con título y artista de las etiquetas, y exportación a MP4 o a disco Blu-ray (Full HD o 4K Ultra HD) con estimación de tamaño. El director en automático elige ahora un ritmo agradable según el estilo (suave ≈ 5,5 s por foto, viaje ≈ 4,5 s, enérgico ≈ 3 s): si la música sobra, quita canciones enteras del final y recorta la última en un tiempo fuerte con fundido; si falta, se comporta como antes. Pendiente: empaquetado (AppImage), probar el disco en reproductor real, análisis IA de las fotos añadidas a mano (llevan un encuadre aleatorio).

**Lote 1 de «todo lo de MAGIX dentro» (01/12/2026).** Pedro decide meter en Muninn todo lo que tiene MAGIX Photostory deluxe y más; la lista de comprobación está en [docs/MAGIX_PARITY.md](MAGIX_PARITY.md), con seis lotes en orden. El lote 1 cierra la app y la infraestructura:

- **Arreglos de la revisión del paso 2:** el nombre de la película sale del mismo texto que la diapositiva de apertura (`IntroText.Title` en .NET, `introTitle` en la app) y la sigue mientras no lo cambies a mano; nombres de transición en castellano, agrupadas por familia y con buscador; las fotos añadidas a mano pasan por el mismo análisis de caras (con caché) y los vídeos añadidos conservan su sonido; al reordenar o quitar canciones los capítulos y sus rótulos se reparten según las fotos que suenan en cada canción; en modo automático, tras editar, se recalcula el ritmo (se recortan o quitan las canciones del final como al crear); la mezcla de música se hace en segundo plano y la vista previa sigue con la anterior.
- **Sonido:** loudnorm EBU R128 en dos pasadas para los ficheros finales (-16 LUFS el MP4, -14 YouTube, -23 el disco); también en la vista previa, que mide con `ebur128` (desde 2026-12-15; antes una pasada dinámica).
- **Exportación:** perfiles (alta calidad, HEVC, vertical 9:16, YouTube 4K, personalizado) con NVENC/VAAPI cuando de verdad funcionan y vuelta a la CPU si no.
- **Disco:** grabación directa desde la app con comprobación del disco, velocidad, progreso y lectura de verificación. Probada solo en simulación: nunca se ha escrito en un disco real.
- **Empaquetado:** `npm run app:dist` genera un AppImage con el servidor .NET dentro; ffmpeg, modelos, CUDA y OpenBDAuth se buscan en el equipo, con una pantalla de comprobación al empezar.

**Lote 2: texto y mapa (01/12/2026).**

- **Capa de texto:** `films[].textItems[]` con cualquier número de textos, anclados a una escena (siguen a la escena al reordenar o ajustar tiempos), a un instante o al final de la película. Tipografía (9 fuentes libres OFL incluidas en `renderer/fonts/`), tamaño, color, contorno, sombra, fondo, barra, oscurecer la imagen, alineación, posición en 9 sitios o arrastrando, siempre dentro del área segura (también en vertical 9:16). El mismo código (`renderer/src/text.ts`) dibuja la vista previa, la exportación y las miniaturas del selector, y es una función pura del tiempo: el mismo fotograma da los mismos píxeles.
- **Animaciones:** entrada, salida y movimiento continuo (aparecer, deslizar, máquina de escribir, rebote, desenfoque, letra a letra, palabra a palabra, zoom, rodillo de créditos, zoom lento, flotar) con duración y curva.
- **Estilos:** 24 plantillas en castellano (Viaje, Familia, Celebración, Minimal, Cine, Créditos) en `renderer/src/text-templates.json`, compartidas por la app y por .NET (recurso incrustado). Selector con vista previa viva que se anima al pasar el ratón.
- **Rótulos automáticos:** «lugar · fecha» al empezar cada capítulo (población más frecuente de sus fotos y rango de fechas reales; no repite la portada) y créditos finales («Fin», la música desde las etiquetas y líneas propias). Lo que el usuario edita se marca `locked` y no se pisa al refrescar. `--chapter-captions`, `--credits`.
- **Mapa del viaje:** escena `kind: "map"` con la ruta entre los lugares de las fotos (paradas en orden cronológico, agrupadas a 12 km), línea animada, marcador (coche, avión, tren, barco, a pie, punto), cámara que ensancha la vista a medida que crece la ruta y 3 aspectos (Clásico, Oscuro, Papel antiguo). Se dibuja sin conexión con Natural Earth (dominio público) y las ciudades de GeoNames (CC BY 4.0), ~5 MB en `renderer/geo/`. Se sugiere cuando hay dos lugares a más de 30 km (`--map auto`). **Privacidad:** las coordenadas de las fotos no salen del equipo; el mapa detallado con teselas en línea solo existe con una casilla por proyecto, pide como máximo 36 teselas de la zona del mapa, con `User-Agent: Muninn`, caché en disco de 30 días y la atribución de OpenStreetMap dibujada.
- **App:** botón «Texto», edición directa en la vista previa (clic para seleccionar, arrastrar para mover con imanes a los 9 sitios, tirador para el tamaño, segundo clic o doble clic para escribir), carril de textos, tarjetas de mapa con miniatura, panel del mapa (lugares, orden, transporte, aspecto, título, duración) y ajustes de rótulos, créditos y mapa. Todo pasa por deshacer/rehacer y el autoguardado de siempre.
- **Pendiente de este lote:** el mapa no cruza bien el antimeridiano (rutas por el Pacífico), las fotos añadidas a mano no traen lugar hasta que se refresca, no hay minimapa sobre un vídeo ni lectura de GPX.

- **Lote 3, aspecto de las fotos (02/12/2026):** `Clip.look` y `Film.look` (`Look`, camelCase en el JSON del proyecto): ajustes de color, filtro con intensidad, LUT `.cube`, viñeta, grano, resplandor, destellos, marco, recorte, giro, enderezado, ojos rojos y ampliación con IA. Todo se dibuja en el shader de capa de `renderer/src/renderer.ts` (la vista previa y la exportación son el mismo código; la vista previa admite arrastrar un deslizador sin pasar por el servidor). `look.ts` guarda los filtros, la fusión película + foto y `gradeColor`, el gemelo en CPU que usan los tests. Real-ESRGAN `realesr-general-x4v3` (ONNX, 4,9 MB, BSD-3) amplía al exportar las fotos que no llegan al tamaño del encuadre (`UpscalePolicy`) con caché en `photos-sr/`. Métodos del servidor: `look.auto`, `look.autoAll`, `look.importLut`, `look.upscaleInfo`.

- **Sonido y voz, lote 4 (02/12/2026):** pistas paralelas (música, sonido de los vídeos, voz, sonidos) con silenciar/solo, volumen, fundidos y curva de volumen por elemento; el ducking elige qué lo activa y ya no corta la música donde acaba la voz; grabación con micrófono (cuenta atrás, medidor), voz sintética local (Piper, es_ES), subtítulos locales (whisper.cpp) editables, activables en el MP4 o pegados con palabra resaltada, reducción de ruido (RNNoise) y presets de voz, biblioteca opcional CC0/CC-BY con créditos, música recortable y con trozo en bucle, exportación solo de audio (WAV/MP3/FLAC). Instalación: `tools/setup-audio.sh` y `tools/setup-audio-library.sh`. API en `docs/APP_API.md`.

- **Pendientes de MAGIX, tanda de cierre (02/12/2026):** ecualizador libre por clip y por pista (`AudioEq`: graves, 3 bandas, agudos; `bass` / `equalizer` / `treble` en la mezcla; curva arrastrable en la app; presets Más graves, Menos graves, Radio, Teléfono y Brillo); contenedores MKV, MOV, ProRes 422 HQ, WebM (VP9, AV1), MPEG-2 y AVI en la exportación personalizada (`OutputFormats`, `export.formats`); Whisper con CUDA sin root (`tools/setup-whisper-gpu.sh`; 2 min de voz: small 47 s en CPU a 3,9 s en GPU, medium 163 s a 7 s; vuelve a la CPU si falla; small / medium a elegir en Ajustes); subtítulos pegados por la capa de texto (`SubtitleLayer`: Clásico, Caja, Karaoke con palabra iluminada y Cine, zona segura también en vertical) en lugar de libass. Revisión visual con `app/scripts/review-leftovers.mjs`.


**Lote 5 de «todo lo de MAGIX dentro» (02/12/2026): discos y salida.** 8 plantillas de menú propias (Cine, Viaje, Familia, Boda, Navidad, Minimal, Elegante, Verano: diseño, letra, colores, forma del cursor y fondo de foto, desenfoque, collage o degradado, todo dibujado con Skia), fondo animado con música en bucle (un trozo de la película con fundido cruzado, o un zoom suave de una foto; OpenBDAuth lo admite como vídeo `.264` + `.ac3` de fondo), editor visual en la app (paso «Menú» al exportar: plantillas, vista previa idéntica a la del disco y simulador con flechas, textos, foto de fondo, música, imagen de cada capítulo, orden de las películas), **DVD-Video** con dvdauthor + spumux (comprobado con libdvdnav pulsando todos los botones), **AVCHD** con tsMuxeR (sin menús, sin probar en reproductor), etiqueta redonda y carátula para imprimir (PNG y PDF), GIF, secuencia de imágenes, solo sonido, foto de un momento y «subir a YouTube» (exporta y abre su página, sin claves). Contrato en `docs/APP_API.md`; CLI `muninn disc --template/--animated/--menu-music/--format dvd|avchd` y `muninn disc-art`. Pendiente: probar discos en reproductores reales; fondo animado en DVD y UHD.
- **Lote 3b, ojos rojos y restauración (02/12/2026):** detección de ojos rojos con los puntos de YuNet (`RedEyeDetector`, sugerencia «Quitar ojos rojos» y editor con zoom para marcar a mano, hasta 16 marcas, deshacer dentro y fuera del editor); el shader convierte el rojo en un neutro oscuro según lo rojo que sea cada píxel. `Look.restore` (`faces`, `old`) y `restoreAmount`: GFPGAN v1.4 (ONNX, 325 MB, Apache-2.0) restaura las caras alineadas a la plantilla FFHQ 512 y las pega con máscara suave; «Foto antigua» limpia polvo y rayas (`DustCleaner`), amplía con Real-ESRGAN y restaura las caras, con caché por archivo en `photos-clean/` y `photos-faces/`. Métodos del servidor: `look.faces`, `look.restoreInfo`, `look.restorePreview` (antes y después en el inspector). Sin colorear (DDColor / DeOldify pedían una exportación y un tamaño que no compensaban).
- **02/12/2026, lote 6b (capas y composición):** capa de superposiciones (foto, vídeo, pegatina, logotipo) con máscaras, chroma/luma key, mezclas, recorrido y animaciones; escena de collage (12 plantillas); 45 pegatinas propias CC0; menú «Añadir» y manipulación directa en la vista previa.
- **Lote 3c, colorear fotos en blanco y negro (02/12/2026):** DDColor-T (`ddcolor_tiny.onnx`, Apache-2.0, 258 MB, ONNX Runtime GPU, paridad con torch 2e-3 sobre un rango de ±150) colorea fotos en blanco y negro o sepia: el modelo ve la luminancia a 512×512 y el color (Lab a, b) se pasa a la luminancia original a tamaño completo (`ChromaTransfer`), con intensidad (0,8 por defecto), freno suave del croma por encima de 42 y caché del color aparte de la intensidad. `ColorDetector` reconoce gris y tonos únicos (sepia, cianotipo) por croma, concentración de matiz y porque la luminancia explica el color, y el inspector sugiere «Colorear». `PhotoPipeline` une limpiar, ampliar, caras y colorear (en ese orden) para la exportación y para la vista previa: el editor muestra ya la foto restaurada o coloreada en cuanto el trabajo en segundo plano la termina (insignia «Procesando…», `preview.photos`), con las mismas cachés que la exportación. Métodos: `look.colorInfo`, `look.restorePreview` con `colorize`, `preview.photos`. Revisión de calidad con 12 fotos en gris y sepia en `out/lot3c`.
- **02/12/2026, lote 6d (línea de tiempo, seguimiento y más):** modo «Línea de tiempo» multipista junto al guion gráfico (zoom, recorte, imanes, mover lo de después, dividir, copiar y pegar), seguimiento de objetos con un seguidor propio (correlación de color, sin modelos) para pegar textos y capas a algo que se mueve, sonido propio de los vídeos puestos encima en la mezcla, velocidad 0,25× a 4×, congelar imagen, estabilizar con vid.stab, encuadre sobre vídeo, movimientos de cámara con punto intermedio y pantalla dividida. Pendiente: rampas de velocidad, difuminar caras con seguimiento, biblioteca y búsqueda, panoramas.
- **Lote 6c: vehículos, GPX, temas y panorámicas (02/12/2026).** Mapa con 15 vehículos vectoriales (`renderer/src/map/vehicles.ts`: vistas «desde arriba» que giran y «de lado» que se voltean según el rumbo), color del vehículo y vehículo por tramo (`map.color`, `map.vehicles[]`). GPX: `gpx.import` lee el recorrido, lo simplifica (Douglas-Peucker, 400 puntos), lo guarda en `films[].map.track`, coloca por hora las fotos sin GPS y el mapa lo sigue; `clips[].miniMap` pone un minimapa en una esquina (`PlanClip.miniMap`). Temas: `FilmThemes` (8, `films[].theme`, `theme.list`, `project.update { theme }`) cambian ritmo, pesos de familias de transiciones, plantillas de rótulos y créditos, estilo de portada (`intro.style`), filtro y estilo de mapa. Panorámicas: `Panoramas` (relación ≥ 2,2 o equirectangular con metadatos GPano) llena el cuadro y recorre la foto con un movimiento suave (`clips[].panorama`: `pan`, `sweep`, `off`). La portada de un viaje dice «De Gijón a Barcelona» (primer y último lugar por hora; en un circuito, la región o el país) y los capítulos ya no dicen «(lugar N)». **Pendiente:** el «planeta pequeño» de las fotos 360° (solo hay barrido), la plantilla de menú del disco por tema y dar más tiempo en pantalla a las panorámicas (hoy duran lo mismo que una foto).

**Fase 6: rendimiento con 5.000 fotos y películas de 2 horas (02/12/2026).** Medido con fototecas sintéticas de 500, 2.000 y 5.000 fotos (`scripts/make-scale-fixtures.py`): el análisis de 5.000 fotos pasa de 496 s a 234 s en frío y de 29 s a 5 s en caliente (hash por tamaño y fecha, tubería de CPU a GPU con memoria acotada, duplicados y caras sin recorrer todos los pares), abrir un proyecto de 1.610 escenas pasa de 121 s a 1,5 s (guion gráfico por ventanas), `project.excluded` de 139 s a 0,1 s, las ediciones de ~400 ms a ~100 ms y la vista previa en frío de 252 s a 100 s; la exportación dibuja a ~100 fps con memoria estable. Números, método y límites que quedan en [docs/PERFORMANCE.md](PERFORMANCE.md).
- **Lote 6e (02/12/2026, cierre de filas pequeñas):** panorámicas con más tiempo en pantalla (1,6x a 2,5x según el ancho, 2x las 360°), «pequeño planeta» para fotos 360° (girando o que se abre a vista normal, proyección estereográfica en el shader), cada tema propone su plantilla de menú de disco, parche «Difuminar» (desenfoque o mosaico) a mano, pegado a un objeto o a todas las caras de un vídeo, desenfoque suave en Efectos, y copiar o duplicar una escena trae sus textos y capas. Pendiente: el parche no sigue la cámara de una foto con movimiento; Shot Match, importar RAW (hay que conservar el EXIF al convertir), 1:1, búsqueda inteligente y pegar el encuadre a varias escenas siguen abiertos.
- **Lote 6g (02/12/2026, últimas filas de MAGIX):** 46 efectos de imagen en cinco familias con miniaturas vivas del Aspecto (`effects.ts`, mismo shader en vista previa y exportación), capa de partículas deterministas en el menú Añadir, nueve transiciones 3D con rayos contra paneles, «Mis efectos» (importar `.glsl` de transición o de efecto, validado en servidor y compilado en WebGL, `shaders.*`), transferencia de estilo artístico con modelos ONNX y, en otras entregas del lote, biblioteca persistente e importación de cámara. Disco con HDR10 sigue sin hacerse: no se puede verificar sin un reproductor UHD real.
- **Lote 6f (02/12/2026, cierre de filas grandes de MAGIX):** RAW (`RawDeveloper`, `dcraw_emu`, caché, fecha y GPS del RAW), lienzo 16:9 / 9:16 / 1:1 / 4:5 / 4:3 / 21:9 (`canvas.set`, tamaños con nombre por el lado corto, zona segura por forma), «Igualar tonos» (`ShotMatch`, Lab), «Pegar ajustes» en varias escenas, búsqueda inteligente (CLIP de texto + léxico en castellano + fecha, lugar y persona), panorámicas (OpenCV en `stitch-env`, detección de ráfagas que se solapan), salida 8K con comprobación de memoria y codificador (`render.limits`), HDR10 en HEVC (zscale a PQ BT.2020 con el blanco SDR a 203 nits, SEI de mastering con x265, comprobado con ffprobe) y WMV. Pendiente a propósito: HDR10 en el disco UHD y paso real de fuentes HDR (la línea de montaje es SDR de 8 bits), importar de cámara/escáner, etiquetas propias, estilo artístico, partículas libres, transiciones 3D y shaders del usuario. Detalle en `docs/APP_API.md` y `docs/MAGIX_PARITY.md`.


**Lote 6a: herramientas de vídeo (02/12/2026).** Cada vídeo lleva `clips[].video` (velocidad 0,25–16× con cámara lenta por fusión o flujo óptico, al revés, estabilización vid.stab en dos pasadas con caché del análisis, giro y volteo, quitar ruido, desentrelazado automático) y se puede dividir en el cursor, congelar un fotograma o guardarlo como foto. La vista previa usa los mismos filtros en un proxy cacheado; el sonido sigue a la velocidad (`atempo`, y se quita por debajo de 0,5× y por encima de 4×); el zoom sobre el vídeo reutiliza el `kenBurns`. En la app: grupo «Herramientas de vídeo» del inspector, con sugerencia de estabilizar cuando el análisis (o `video.shake`) detecta temblor. CLI: `muninn video`, `muninn shake`, `muninn still`. Detalle en [APP_API.md](APP_API.md). Pendiente: interpolación con RIFE, encuadre libre sobre el vídeo, vídeo vertical estabilizado con recorte inteligente.

## 11. Windows y macOS (base compartida, 04/12/2026)

La base multiplataforma está hecha; cada sistema solo rellena sus huecos y no toca los ficheros del otro.

**Piezas comunes (ya hechas, no tocar salvo bug):**

- `src/Muninn.Core/Platforms/Platform.cs`: detección de SO, sufijo `.exe`, carpeta `linux-x64` / `win-x64` / `mac-arm64`.
- `src/Muninn.Core/Platforms/PlatformPaths.cs`: carpetas por SO. Linux sigue en XDG; Windows `%LOCALAPPDATA%\Muninn` (caché) y `%APPDATA%\Muninn` (datos); macOS `~/Library/Caches/Muninn` y `~/Library/Application Support/Muninn`. Las variables `MUNINN_*` siguen mandando.
- `src/Muninn.Core/Platforms/ToolLocator.cs`: todo ejecutable externo se resuelve aquí (lo hacen `ProcessRunner` y `ChildProcesses`). Orden: `MUNINN_<NOMBRE>` (p. ej. `MUNINN_FFMPEG`) → `MUNINN_BIN` (carpeta `<resources>/bin/<so>-<arq>` que pasa Electron) → `MUNINN_TOOLS` (`bin/` y raíz) → `PATH`; `.exe` en Windows.
- `app/electron/platformPaths.ts`: lo mismo para Electron (caché, shaders, `MUNINN_BIN`, `muninn-server.exe`, rutas de `muninn-file://` con letra de unidad).
- `app/electron-builder.config.cjs`: secciones `linux`, `win` (nsis) y `mac` (dmg x64+arm64, sin firma) y `extraResources` `bin/${os}-${arch}`. Los binarios van en `app/bin/<so>-<arq>/` (no se versionan). `scripts/dist.mjs` genera el instalador del SO en el que corre.
- CI: `.github/workflows/ci.yml` (Linux y Windows en cada push; macOS solo en `main` y a mano).

**Huecos para el agente de Windows:**

- `src/Muninn.Disc/Burning/WindowsDiscBurner.cs` y `WindowsDriveProbe.cs` (grabación y listado de grabadoras; hoy devuelven el error `disc-burning-unavailable`).
- `src/Muninn.Core/Processing/WindowsHardwareEncoders.cs` (NVENC ya vale; añadir QSV y AMF).
- `CameraImport.DefaultMountRoots` (rama Windows: unidades extraíbles), `AudioTools.WhisperGpu` (variable de librerías CUDA en Windows), `scripts/dist.mjs` (fuentes, binarios de ffmpeg/tsMuxeR a `app/bin/win-x64/`).

**Huecos para el agente de macOS:**

- `src/Muninn.Disc/Burning/MacDiscBurner.cs` y `MacDriveProbe.cs`.
- `src/Muninn.Core/Processing/MacHardwareEncoders.cs` (VideoToolbox).
- `CameraImport.DefaultMountRoots` (rama macOS: `/Volumes`), `scripts/dist.mjs` (fuentes, binarios a `app/bin/mac-x64/` y `mac-arm64/`), firma y notarización si Pedro las quiere (hoy `identity: null`).

**Contratos:** `IDiscBurner` (`Muninn.Disc/Burning/IDiscBurner.cs`, con `DiscPlatform.Create` como fábrica) agrupa listado de unidades (`IDriveProbe`), detección de programas, grabación, lectura de verificación y expulsión; `HardwareEncoderPlatform` hace lo propio con los codificadores. Linux queda en `LinuxDiscBurner` y `LinuxHardwareEncoders`.

### Windows: estado (04/12/2026, rama `port/windows`)

**Hecho y comprobado en CI (windows-latest):** los 12 tests que fallaban, arreglados (suite .NET, renderer y app en verde en Windows). Código real: las rutas en filtros de ffmpeg (`vidstab`…) van entre comillas simples con `/` y los dos puntos de la unidad escapados (`VideoFx.EscapeFilterPath`); Whisper CUDA usa `PATH` y `CUDA_PATH\bin` en Windows; las unidades extraíbles (`DriveType.Removable`) son ellas mismas el punto de montaje, con su etiqueta de volumen como nombre. Tests portables: rutas con `Path`, lecturas por ruta completa, JSON con barras escapadas. `[UnixFact]` (se omite en Windows con motivo): scripts de shell como herramientas falsas y el ISO escaso de 40 GB. Los DVD con menús (dvdauthor) son opcionales: no hay build para Windows.

**Grabación (IMAPI2), sin probar con grabadora real:** `WindowsDriveProbe` (MsftDiscMaster2/MsftDiscRecorder2: unidad por letra `E:`, tipo de disco, estado, capacidad real, Blu-ray si el perfil MMC es BD-R/BD-RE), `ImapiBurnRunner` (MsftDiscFormat2Data.Write con un `IStream` del ISO, progreso por eventos `DDiscFormat2DataEvents`, cancelación con `CancelWrite`, disco cerrado, velocidad en sectores/s), lectura de verificación por `\\.\E:` y expulsión con `EjectMedia`. Herramienta `imapi` en `BurnTools`. Lo comprobable sin hardware está en `ImapiMapping` (tipos de medio, estados, perfiles, códigos de error en castellano) y en `DiscPlatformTests`.

**Cadena Blu-ray/UHD en Windows:** la imagen UDF 2.50 la crea OpenBDAuth con su propio escritor en Python (`modules/udf250_writer.py`), sin xorriso ni IMAPI2FS; solo hacen falta Python (con Pillow), OpenBDAuth y tsMuxeR (hay build para Windows). AVCHD: si no hay genisoimage/mkisofs/xorriso, la imagen UDF la crea IMAPI2FS (`WindowsIsoImage`).

**Codificadores:** NVENC, QSV (`h264_qsv`/`hevc_qsv`, ICQ) y AMF (`h264_amf`/`hevc_amf`, QP constante): cada uno cuenta si `ffmpeg -encoders` lo lista y la codificación de prueba funciona (`WindowsHardwareEncoders`, `renderer/src/host/encoder.ts`). Sin probar en tarjetas reales.

**Instalador:** `node scripts/dist.mjs` en Windows descarga los programas fijados en `scripts/win-deps.json` (URL y SHA-256; no se versionan): ffmpeg/ffprobe (BtbN GPL 8.1.4), tsMuxeR 4.0.0, whisper-cli b5907 (CPU), Piper 2023.11.14-2, fuentes Noto Sans, OpenBDAuth 1.40.1 como programa aparte (con LICENSE/NOTICE/THIRD_PARTY_LICENSES.md sin tocar y el parche `--demux`) y CPython 3.12.8 embebido con Pillow, en `app/bin/win-x64/`. El servidor los encuentra por `MUNINN_BIN` (`openbdauth/`, `python/python.exe`, `tsMuxeR.exe`). NSIS: instalación por usuario, instalador en español, acceso directo en el escritorio, icono `app/build/icon.png`. Job `installer (windows)` en `ci.yml` (solo en `main` y a mano): sube `muninn-windows-installer`.

**Pendiente:** probar grabación y codificadores en hardware real, firma del instalador (hoy sin firmar: SmartScreen avisará), icono definitivo, modelos de IA (no van en el instalador, igual que en Linux).

**Comprobado en CI (04/12/2026):** suite en Windows y Linux en verde; el job `installer (windows)` (lanzado a mano) genera el instalador NSIS y lo sube como `muninn-windows-installer` (~433 MB). Arreglos de la ronda: el redimensionador de fotos lee los bytes en vez de dejar abierto el fichero (carrera al borrar en Windows) y los zip se extraen con el bsdtar del sistema (el tar de Git Bash toma `D:` por un host). El job de macOS falla por `setup-ffmpeg` (solo x64): fuera de este alcance. Instalador, grabación IMAPI2, QSV/AMF: sin probar en Windows real.

### 11.1 macOS: lo hecho (04/12/2026, rama `port/mac`)

- **Grabación**: `MacDiscBurner` usa `drutil` (viene con el sistema): `drutil list`, `status -drive N` (tipo de disco, estado, bloques libres reales), `info` (línea `BD-Write:` para saber si graba Blu-ray), `eject`, y `drutil -drive N burn -noverify <imagen>` para grabar; el progreso sale de las líneas `Burning Track 1: [===] 45%`. La verificación la hace Muninn leyendo `/dev/rdiskN` (el nombre BSD sale de `drutil status`). La ruta de una grabadora es su número de drutil (`"1"`). Parsers probados con salidas de ejemplo (`MacDrutilTests`); **sin probar con grabadora real**.
- **Imagen UDF**: sin genisoimage/xorriso, AVCHD y DVD usan `hdiutil makehybrid -iso -udf -udf-version 2.50|1.02` (`MacIso`). Es la vía más simple y sin dependencias. La imagen de Blu-ray la hace OpenBDAuth con sus propias herramientas.
- **Codificadores**: `videotoolbox` (`h264_videotoolbox`, `hevc_videotoolbox`, HDR10 con `p010le` + `-profile:v main10`, `-allow_sw 0`). Apple Silicon: `-q:v` (crf 18 = 62, 2,5 puntos por paso de crf); Intel: bitrate calculado del tamaño de imagen. Los discos (Blu-ray, UHD, DVD) siguen siempre con x264/x265/mpeg2video, que respetan VBV/HRD; VideoToolbox solo sirve para el render intermedio y las exportaciones normales.
- **ONNX Runtime**: CPU (sin CoreML: no es trivial). **Unidades extraíbles**: `/Volumes`. **Carpetas**: `~/Library/...` (ya estaban).
- **Paquete**: `npm run app:dist` en un Mac genera el DMG de la arquitectura de la máquina (`MUNINN_DIST_ARCH=x64|arm64` para la otra). `scripts/dist-mac.mjs` descarga, con SHA-256 comprobado (`scripts/mac-bundle.json`), ffmpeg/ffprobe (martin-riedl.de 9.1), tsMuxeR 2.7.0, piper, OpenBDAuth 1.40.1 (programa aparte, con su LICENSE y THIRD_PARTY_LICENSES.md intactos) y CPython 3.12 relocatable con Pillow, compila whisper-cli desde su código fijado y firma ad hoc los binarios; todo a `app/bin/mac-<arch>/` (no se versiona). El servidor los encuentra con `MUNINN_BIN` (`openbdauth/`, `python/bin/python3`, `tsMuxeR`). El parche `--demux` se aplica en ejecución como en Linux. Fuentes: se usa la del sistema (sin Noto empaquetada).
- **CI**: job `dmg (macOS)` (solo en `main` y a mano) sube los DMG como artefacto `muninn-macos-dmg`.
- **Limitación conocida**: el ffmpeg estático de macOS (martin-riedl.de) no trae libvidstab; la estabilización se omite en el Mac (sin error) hasta que se fije otra compilación. ONNX Runtime usa el paquete CPU en macOS (el paquete Gpu no trae librerías de Mac).
- **Abrir una app sin firmar**: clic derecho sobre Muninn → Abrir → Abrir (la primera vez), o `xattr -dr com.apple.quarantine /Applications/Muninn.app`.

## 12. Dos fotos verticales en una escena (07/12/2026, rama `feat/vertical-pairs`)

Casi todas las fotos del móvil son verticales y en una película apaisada cada una llenaba el cuadro sobre una copia desenfocada de sí misma. Ahora el director junta dos fotos verticales consecutivas que van juntas en **una escena** (un díptico), cada una a media pantalla.

- **Modelo:** un clip de foto lleva `pair` (la foto de la derecha; los campos del clip son la izquierda) y la película `pairPortraits`. Elegido frente a un collage de dos celdas porque así cada mitad conserva el Ken Burns que sigue las caras, el aspecto, el recorte y la miniatura de una foto normal, y el renderizador no necesita otro camino: dibuja cada mitad con el código de una foto en media pantalla. Los proyectos antiguos no tienen ni `pair` ni `pairPortraits` y se abren igual.
- **Regla** (`PortraitPairs`): solo lienzos apaisados; fotos de verdad (ni vídeos, ni panorámicas, ni fotos con movimiento que se reproduce); retrato (proporción ≤ 0,85 tras recorte y giro); mismo capítulo, hechas con ≤ 15 min de diferencia (relojes de los dispositivos corregidos) y, con embeddings CLIP, parecidas (coseno ≥ 0,70); sin modelos, solo el tiempo. Nunca a través de un capítulo ni de una escena fijada. Como mucho dos parejas seguidas; la sobrante queda sola.
- **Tiempo y aspecto:** la escena dura ×1,3 y su corte cae en el pulso; la segunda foto entra 0,3 s después (fundido y un pequeño deslizamiento); franja fina entre mitades (0,8 % del ancho) sobre el fondo difuminado de la foto izquierda.
- **Edición:** Separar, Juntar con la siguiente, Intercambiar lados, interruptor «Juntar fotos verticales» en los ajustes de la película, encuadre y aspecto de cada mitad por separado, miniaturas dobles en el guion gráfico y la línea de tiempo, deshacer y rehacer. Pasar a un lienzo vertical o cuadrado separa todas las parejas.
- **Pendiente / dudas:** el movimiento de cámara manual (el que se dibuja sobre la vista previa) no está disponible dentro de un díptico (la cámara se dibuja sobre el cuadro entero); «Difuminar caras» y «Panorama» solo para la foto izquierda; los pares hechos con el interruptor en una película ya montada conservan las duraciones (no se reajustan al ×1,3).


# Muchas fotos y vídeos de varios GB

Medido el 2026-12-24 en un PC de 16 hilos, 31 GB de RAM, RTX 3080 y disco SSD SATA (Arch, ffmpeg 9.0.2), con el motor en Release. «Antes» es la 1.1.2 (`3eaabb4`).
Los medios son sintéticos: 600 fotos JPEG de 12 y 24 Mpx (6,2 GB) y vídeos de 3,8 a 7,3 GB. La caché de Muninn se vacía en cada pasada. Las versiones se
alternan y se da la **mediana de 3 (mínimo–máximo)**, salvo donde dice que es una sola pasada. La máquina estaba compartida y a ratos muy cargada: valen más las
proporciones que los segundos.

En esa máquina faltan las librerías CUDA 13 opcionales, así que los modelos van en el procesador. «Con CUDA» es la misma prueba con ellas.

## Resultados

| | Antes | Después |
| --- | --- | --- |
| Empezar desde cero con 600 fotos | 651 s (538–710) | 30,5 s (18,9–32,7) |
| Empezar desde cero con 100 fotos | 54,6 s (53,3–66,2) | 3,7 s (3,7–3,8) |
| Lo mismo, con CUDA | 26,5 s (23,6–34,9) | 4,4 s (4,1–4,7) |
| Primer avance visible al añadir 100 fotos (una pasada) | 85 s | 1 s |
| Memoria máxima del motor al empezar con 20 fotos (una pasada) | 2,3 GB | 0,6 GB |
| Mejores momentos: 4K H.264, 1 min | 64 s (59–74) | 53 s (47–53) |
| Mejores momentos: 4K HEVC de 10 bits, 2 min | 149 s (148–149) | 99 s (89–103) |
| Lo mismo, con CUDA | 90 s (83–114) | 24 s (23–34) |
| Mejores momentos: 1080p, 15 min | 212 s (199–234) | 173 s (166–179) |
| Lo mismo, con CUDA | 60 s (54–85) | 47 s (44–47) |
| 4K H.264, 5 min, 3,8 GB (una pasada) | 319 s | 174 s |
| 4K HEVC, 10 min, 4,6 GB (una pasada) | 535 s | 362 s |
| 1080p, 90 min, 7,3 GB (una pasada) | 530 s, 3,9 GB de memoria | 298 s, 2,7 GB de memoria |
| Película automática, 20 fotos y 4 vídeos | 308 s (265–322) | 269 s (198–291) |
| Identificar un vídeo de 3,8 GB que no está en la caché del sistema | 8,2 s (8,2–8,3) | 0,08 s (0,07–0,09) |

Solo la descodificación, sin modelos (40 s de vídeo 4K, 120 s de 1080p), tiempo y procesador gastado:

| | Dos ffmpeg (antes) | Uno | Uno con CUDA |
| --- | --- | --- | --- |
| 4K H.264 | 16,6 s, 168 s de CPU | 16,2 s, 76 s | 9,4 s, 9 s |
| 4K HEVC de 10 bits | 26,0 s, 259 s | 14,9 s, 114 s | 11,4 s, 21 s |
| 1080p H.264 | 8,3 s, 70 s | 6,7 s, 34 s | 5,3 s, 6 s |

**El resultado no cambia.** Los proyectos de 100 fotos y de la película automática salen idénticos byte a byte; las medidas de los vídeos y los fotogramas que
las alimentan, también, en el procesador y en la tarjeta. Con clips cortos se ha comprobado además, byte a byte, HEVC de 10 bits (normal y HDR), vídeo girado
por metadatos (también HEVC de 10 bits HDR), rango completo, entrelazado y tamaños que no son múltiplo de 16. El 4:2:2 de 10 bits no lo hace esta tarjeta: lo
descodifica el procesador, con los mismos fotogramas.

## Causas y cambios

- **Las fotos añadidas a mano pasaban de una en una por el análisis entero** (`PhotoFocusService.Analyze`), con el modelo CLIP (medio segundo por foto en el
  procesador), sin decir por dónde iba y con todas en memoria hasta el final. El encuadre solo usa las caras y el sujeto. Ahora se leen y encuadran en paralelo,
  con progreso, y se guardan aparte (`<hash>.framing.json`) para que nadie tome ese análisis por uno entero.
- **Lo que se ve en esas fotos se calcula cuando alguien puede buscarlo.** Al abrir el cajón de fotos, `media.prepareSearch` lo completa con un cuarto de los
  núcleos, sin bloquear. Cerrar el cajón lo para; al volver sigue donde estaba.
- **Cada vídeo se descodificaba dos veces**, una para el movimiento y otra para las muestras (`VideoAnalyzer`, `HighlightAnalyzer`). Ahora un solo ffmpeg da las dos
  series (`Ffmpeg.ReadTwoSeries`). Los vídeos largos se descodifican en la tarjeta NVIDIA, de uno en uno; si no hay, o si falla a medias, sigue el procesador.
  `MUNINN_HW_DECODE=0` lo desactiva. La segunda serie sale por stderr: si una biblioteca escribe ahí por su cuenta, sobra un trozo de fotograma al final, y entonces
  esa serie se tira y se lee otra vez sola, como antes.
- **El sonido entero de un vídeo se guardaba en memoria.** Ahora se mide según llega.
- **Los vídeos se leían enteros para identificarlos** (`AnalysisCache.HashFile`), y en el desenfoque de caras y el reencuadre, en cada llamada. Por encima de 64 MB
  basta con el tamaño y dieciséis muestras de 1 MB (`AnalysisCache.HashVideo`).

## Qué empeora

- **La primera búsqueda por contenido en una película hecha a mano ya no está lista de antemano**: 88 s (67–108) para 100 fotos sin CUDA. Mientras tanto se busca por
  fecha, sitio y persona, y el cajón dice cuántas fotos faltan. Encuentra lo mismo que antes. También la primera vez que se activa «Juntar fotos verticales» en
  esas películas hay que esperar el análisis, ahora con progreso.
- **Un vídeo de más de 64 MB cambiado sin variar su tamaño, y solo entre las muestras, pasaría por el de antes.** Volver a exportarlo o a copiarlo no da ese caso.
- El desenfoque de caras y el reencuadre de vídeos de más de 64 MB guardados en la caché se calculan otra vez, una sola vez.

## Qué sigue limitando

- **CLIP en el procesador** es casi todo el tiempo que queda en los vídeos: hasta 240 imágenes por vídeo en los mejores momentos y 600 en la película automática.
  Las librerías CUDA lo quitan (tabla de arriba); hoy hay que instalarlas a mano.
- **Los proxies de la vista previa** se descodifican en el procesador. Con CUDA, un trozo de 8 s baja de 6,8 a 4,0 s en 4K H.264 y de 8,8 a 5,0 s en HEVC; en 1080p no
  cambia. Está medido con una cadena de filtros simplificada y no está hecho.
- Un clip alargado a todo un vídeo de varias horas necesita un proxy de esa duración antes de verse. Visto en el código, sin medir.

## Mirado y descartado

- Insertar por fecha (`ProjectEditor.InsertByDate`) es cuadrático, pero 5.000 fotos sin IA tardan 3 s en total.
- VAAPI no arranca en esta máquina. Vulkan da los mismos fotogramas en H.264, pero se quedó sin memoria con HEVC.

## Sin comprobar

- Windows y macOS: la descodificación en la tarjeta solo se ha probado en Linux. En macOS no hay CUDA y se usa el procesador.
- Vídeos reales de cámara o móvil, y ficheros dañados descodificados en la tarjeta.
- La exportación de películas con vídeos largos y la fototeca con miles de fotos: no se han medido ni cambiado.

## Cómo repetirlo

```bash
node scripts/perf-imports.mjs --work /ruta/con/sitio --runs 3 --drop-cache \
  --server antes=/ruta/servidor-antiguo --server despues=src/Muninn.Server/bin/Release/net10.0 \
  --scenario blank=/ruta/fotos --scenario add=/ruta/fotos --scenario auto=/ruta/mezcla --scenario bigvideo=/ruta/videos
```

Alterna las versiones y da mediana, mínimo y máximo, memoria y procesos de ffmpeg a la vez. Los tiempos de «mejores momentos» se tomaron llamando a `video.highlights`
con la caché vacía. Las librerías CUDA se señalan con `MUNINN_CUDA_LIBS`.

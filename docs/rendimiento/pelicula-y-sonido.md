# Rendimiento: película y sonido (2026-12-15)

Revisión de la pantalla del editor fuera del inspector: escenas, línea de tiempo, reproducción, música, sonido, textos, mapas, capas, transiciones, temas y extras.
«Antes» es la versión 1.1.0; «después», la rama `rend/pelicula` (que incluye la base `drheavymetal/rendimiento-muninn`).

**Cómo leer los números.** Salen de la app real (Electron y servidor .NET) en un contenedor Linux **sin tarjeta gráfica** (dibuja el procesador), con 200 fotos de
12 a 24 MP, 13 minutos de película y cuatro canciones. No son los tiempos del ordenador de Pedro: sirven para comparar una versión con otra. Los fotogramas por segundo y
cualquier espera de dibujo están dominados por la falta de tarjeta. Cuando hay dos valores son dos pasadas.

Guion: `app/scripts/perf-film.mjs` (vale para las dos versiones; `--only`, `--library` y `--fonts` en su cabecera). «Aplicado» es el tiempo desde el gesto hasta que la
vista previa dibuja la película con el cambio.

## Ediciones de la película

| Interacción | Antes (ms) | Después (ms) | Indicador | Cómo se ha medido |
| --- | --- | --- | --- | --- |
| Soltar una escena en otro sitio (Escenas) | 2.488 · 1.049 | 288 · 400 | aviso «Aplicando el cambio…» si pasa de 300 ms | guion, `boardDrop` |
| Deshacer | 1.114 · 898 | 160 · 196 | el mismo | `undo` |
| Rehacer | 896 · 870 | 162 · 229 | el mismo | `redo` |
| Duplicar una escena | 1.193 · 1.094 | 180 · 221 | el mismo | `duplicate` |
| Quitar una escena | 1.726 · 868 | 136 · 169 | el mismo | `remove` |
| Recortar en la línea de tiempo | 1.026 · 882 | 177 · 159 | el mismo; el borde se queda donde se suelta | `trimDrop` |
| Mover una escena en la línea de tiempo | 955 · 1.114 | 138 · 200 | el mismo; el hueco de destino sigue marcado | `timelineDrop` |
| Añadir un texto | 1.574 · 1.140 | 223 · 410 | el mismo | `textAdd` |
| Añadir partículas | 1.342 · 1.478 | 538 · 450 | el mismo | `particles` |
| Cambiar el tema de la película | 1.291 · 1.233 | 462 · 364 | el mismo, y la nota junto al tema | `theme` |
| Deshacer el tema | 1.013 · 995 | 185 · 222 | el mismo | `themeUndo` |
| «Bajar la música» (Mezcla) | 1.040 · 1.588 | 219 · 209 | el mismo | `mixSwitch` |
| Volumen de una canción | 1.192 · 1.335 | 147 · 175 | el mismo | `mixVolume` |
| Ajustar a la música | 1.328 · 1.544 | 515 · 470 | el mismo, y spinner en el botón | `fitApply` |
| Añadir varias fotos o una carpeta | sin medir | sin medir | aviso modal con progreso y Cancelar | revisado en código, sin medir |
| Recolocar ficheros que faltan, foto encima, collage, GPX | sin medir | sin medir | aviso modal | revisado en código, sin medir |

La página dejó de pararse en todas: el bloqueo más largo por edición pasa de 620–1.290 ms a 0 (137 ms la peor, al añadir partículas).

### La música nueva, en segundo plano

Si un cambio altera la duración o el sonido, la imagen se aplica en el tiempo de arriba y la mezcla se rehace sin bloquear nada. Mientras tanto suena la anterior y el indicador de
guardado dice «Actualizando música». Caché de sonido vacía en las dos versiones (`--cache`):

| Operación | Antes (s) | Después (s) | Cómo se ha medido |
| --- | --- | --- | --- |
| Duplicar, hasta que suena la mezcla nueva | 20,8 | 8,7 | `duplicate`, la app entera |
| Quitar | 20,5 | 9,2 | `remove` |
| Recortar | 20,7 | 9,2 | `trimDrop` |
| Solo las órdenes de ffmpeg, con la máquina libre | 9,8 | 3,5 | ffmpeg 7.1 del contenedor: medir 2,0 s y mezclar 1,5 s |

Si la mezcla no admite una ganancia fija (picos o rango de volumen demasiado altos), ffmpeg vuelve a la pasada lenta, como en la exportación: entonces tarda lo de antes más los 2 s de medir.

## Reproducción y salto

| Interacción | Antes | Después | Indicador | Cómo se ha medido |
| --- | --- | --- | --- | --- |
| Reproducir (Escenas): trabajo de la página | 139 · 124 ms/s | 38 · 55 ms/s | – | `playBoard`, tiempo ocupado del hilo por segundo |
| Reproducir con el inspector abierto | 143 ms/s | 41 · 53 ms/s | – | `playWithInspector` |
| Reproducir con el panel de sonido | 143 ms/s | 41 · 58 ms/s | – | `playWithSound` |
| Reproducir en la línea de tiempo | 88 ms/s | 42 · 44 ms/s | – | `playTimeline` |
| Saltar con un clic (mediana) | 141 ms | 95 · 125 ms | – | `seekClick` |
| Arrastrar por la barra, cada paso (mediana) | 165 ms | 117 · 155 ms | – | `seekDrag` |
| Flechas (mediana) | 82 ms | 77 · 79 ms | – | `seekKeys` |

## Moverse por la película

| Interacción | Antes (ms) | Después (ms) | Indicador | Cómo se ha medido |
| --- | --- | --- | --- | --- |
| Desplazar las escenas | 29 fps | 31 · 25 fps | – | `boardScroll`: igual, lo limita el dibujo por software |
| Saltar lejos y ver las miniaturas | 78 | 70 · 144 | esqueleto en la escena que aún no tiene miniatura | `boardJump`: igual |
| Elegir una escena (mediana) | 107 · 175 | 156 · 201 | – | `select`: igual dentro del ruido |
| Elegir todas | 417 · 419 | 487 · 483 | – | `selectAll`; la página ya no se para (168 → 0) |
| Quitar la selección justo después, la primera vez | 9.208 · 7.863 | 8.294 · 9.311 | esqueletos en los filtros | `selectNone`: ver «Lo que queda» |
| Elegir todas y quitar, la segunda vez | 274 y 111 | 101 y 91 | – | `selectAllAgain`, `selectNoneAgain` |
| Arrastrar una escena, cada paso (mediana) | 135 · 66 | 68 · 89 | – | `boardDrag`: igual dentro del ruido |
| Abrir la línea de tiempo con 200 escenas | 649 · 626 | 628 · 809 | – | `timelineOpen` aislado (`--only timeline`): igual dentro del ruido; casi todo es espera de dibujo (el código de la página baja de 80–99 a 42–61 ms por segundo) |
| Zoom de la línea de tiempo (mediana) | 100 · 100 | 84 · 134 | – | `timelineZoom`: igual |
| Desplazar la línea de tiempo | 59 · 60 fps | 58 · 49 fps | – | `timelineScroll`: igual |
| Recortar o mover, cada paso (mediana) | 51 y 65 | 51 y 71 · 52 y 95 | – | `trimDrag`, `timelineDrag`: igual dentro del ruido |

## Paneles, sonido y extras

| Interacción | Antes (ms) | Después (ms) | Indicador | Cómo se ha medido |
| --- | --- | --- | --- | --- |
| Abrir el panel de una transición | 2.914 · 2.838 | 189 · 295 | esqueleto en cada transición, que se rellenan una a una | `transitionPanel` |
| Abrir «Pegatina» | 1.267 · 1.415 | 532 · 697 | – | `stickers` |
| Abrir los estilos de texto | 400 · 530 | 358 · 290 | – | `textPicker` |
| Escribir un texto, cada tecla (mediana) | 34 · 33 | 35 · 47 | – | `textType`: igual |
| Abrir Ajustes | 165 · 167 | 199 · 197 | – | `settingsOpen`: igual |
| Pestañas de Sonido | 112–202 | 63–203 | – | `soundTab:*` |
| Lista de la música (250 canciones) | 366 | 113 | esqueletos de fila | `libraryList`, biblioteca simulada |
| Lista de efectos (500) | 376 | 158 | esqueletos de fila | `librarySounds`, simulada |
| Buscar un sonido, cada tecla (mediana) | 82 | 52 | – | `librarySearch`, simulada; trabajo de la página 452 → 138 ms/s |
| Escuchar una canción de la biblioteca | sin medir | sin medir | spinner en el botón si tarda | revisado en código, sin medir |
| Sugerencias de música | sin medir | sin medir | cinco filas de esqueleto | revisado en código (no hay modelo en el contenedor) |
| Onda de una canción | sin medir | sin medir | esqueleto; línea tenue en la línea de tiempo | revisado en código |
| Crear voz, subtítulos, buscar caras, importar audio | sin medir | sin medir | aviso modal; con Cancelar, salvo importar audio | revisado en código (no hay modelos) |
| Guardar una grabación de voz | sin medir | sin medir | aviso modal | revisado en código: el fichero ya no se escribe en síncrono en el proceso principal |
| Descargar la biblioteca de sonidos | sin medir | sin medir | barra con porcentaje y Cancelar (ya estaba) | revisado en código |
| Foto de un momento | 1.745 · 2.627 | 2.355 · 2.088 | esqueleto | `extraFrame`: igual |
| GIF: primer y último fotograma | **el último no llega nunca** | 4.128 · 3.737 | esqueletos | `extraGif` |
| Carátulas: primera propuesta dibujada | 2.465 · 2.560 | 2.622 · 2.346 | rejilla de esqueletos | `covers`: igual |
| Fotolibro: primera doble página | 617 · 718 | 1.070 · 704 | esqueleto por doble página | `photobook`: igual dentro del ruido |
| Menú de disco, primera vez · segunda | 1.586 · 890 | 875 · 895 | esqueleto | `discMenu`; la diferencia de la primera puede ser la caché: cuenta como igual |

## Película con vídeos

60 vídeos cortos y 20 fotos. El servidor lanzaba un `ffprobe` por vídeo en cada edición: preparar la vista previa baja de 1.190–1.404 ms a 45–104 ms.

| Interacción | Antes (ms) | Después (ms) | Indicador | Cómo se ha medido |
| --- | --- | --- | --- | --- |
| Primera edición (mide los vídeos y la música) | 5.709 | 3.380 | aviso «Aplicando el cambio…», visto en la medida | `boardDrop` |
| Deshacer · rehacer · deshacer | 2.079 · 2.220 · 2.139 | 1.080 · 184 · 193 | el mismo si pasa de 300 ms | `undo`, `redo`, `undoAgain` |
| Recortar | 2.725 | 271 | el mismo | `trimDrop` |
| Mover una escena | 2.654 | 209 | el mismo | `timelineDrop` |
| Mezcla nueva, en segundo plano | 11,1–14,7 s | 7,7–10,9 s | «Actualizando música» | hasta «Guardado» |

## Causas encontradas

1. **El reloj de la reproducción volvía a dibujar el editor entero** unas 25 veces por segundo (todas las escenas, pistas y paneles). Ahora el tiempo vive fuera del estado
   de React (`lib/playhead.ts`) y solo se redibuja lo que lo enseña. La línea de tiempo ya lo intentaba, pero una función nueva en cada dibujo (`onAddText`) anulaba su memoria.
2. **Cada edición reconstruía el reproductor y sus shaders** (lo arregla la base). Es la mayor parte de la mejora de la primera tabla.
3. **`loudnorm` se llevaba casi todo el tiempo de la mezcla**: en el Mac, 10,3 s con el filtro y 0,37 s sin él, para los mismos 13 minutos. La vista previa usaba una pasada
   dinámica, que convierte todo a 192 kHz. Ahora mide con `ebur128` y aplica la ganancia, el método de dos pasadas de la exportación.
4. **El panel de transiciones abría un contexto gráfico propio** por cada corte, recompilaba todo y dibujaba sin esperar a la tarjeta. Ahora comparte contexto, cola y caché con los filtros.
5. **En la línea de tiempo, lo que se soltaba volvía a su sitio** hasta que contestaba el servidor, y luego saltaba otra vez.
6. **El GIF pedía dos fotogramas a la vez** y el servidor solo dibuja uno: el segundo se rechazaba. Ahora van en cola.
7. **Trabajo repetido en el servidor por cada edición:** un `ffprobe` por vídeo y abrir dos JPEG por foto. Los tamaños se recuerdan. Al añadir ficheros se leen hasta ocho a la vez.
8. **La biblioteca de sonidos se leía entera**, comprobando cada fichero, dos veces por tecla de la búsqueda.
9. **Carátulas, menú de disco y fotogramas seguían dibujándose** aunque ya se hubiera pedido otro cambio. Ahora se cancelan.
10. Los deslizadores de sonido y textos movidos con el teclado se quedaban parados al deshacer.

## Cambios que conviene conocer

* **La vista previa puede sonar a un volumen algo distinto** que en la 1.1.0: ahora coincide con la exportación. La exportación no cambia.
* **Añadir fotos bloquea la ventana** mientras dura (con progreso y Cancelar); antes se podía seguir editando. Lo pide el encargo. La prueba e2e FE-03 se ha adaptado, pero no se ha ejecutado.

## Lo que queda

* **El diagnóstico de gráficos puede parar la ventana al abrir una película** (no es de esta zona): `graphicsInfo` en `electron/main.ts` abre un contexto WebGL nuevo en la página para
  leer el nombre de la tarjeta. Si coincide con la compilación de los shaders, la página espera: 9,1 s en una de las cuatro aperturas miradas en el contenedor; las otras tres, menos de 0,8 s.

* **La primera vez que se eligen varias escenas** la ventana tarda de 8 a 9 s en dibujar en el contenedor: se compilan los shaders de los filtros. La página ya no se bloquea, pero
  sin tarjeta gráfica el dibujo espera. La segunda vez son unos 100 ms. En un ordenador con tarjeta no está medido; es de la zona de fotos.
* **Si a la máquina le falta la tipografía del menú de disco**, Muninn dice «Falta una foto o un vídeo de la película». El mensaje es engañoso; no se ha tocado.
* Sin medir: modelos de IA, grabadora, descargas reales, tarjeta gráfica de verdad y bibliotecas de miles de fotos.

# Rendimiento del inspector y del editor de fotos

Medido el 2026-12-15 con `app/scripts/perf-photo.mjs` sobre la app real: 1.1.0 («antes») y la rama `rend/editor-fotos` («después»), que incluye lo
ya arreglado en `drheavymetal/rendimiento-muninn`. Las mejoras de bloqueo tras cada ajuste vienen sobre todo de esa base.

**Cómo leer los números.** Son de un contenedor Linux de 4 núcleos **sin tarjeta gráfica** (todo lo dibuja el procesador), con 200 fotos de 12 a
24 MP. Sirven para comparar las dos versiones entre sí; no son los tiempos de un equipo concreto. Casi todo se midió una sola vez por versión.
«Paso» es la mediana desde que se mueve el ratón hasta el segundo fotograma siguiente. «Nítida» es lo que tarda en verse la foto a su tamaño con el
cambio puesto. «Bloqueo» es la suma de las paradas de la página.

## Medido en las dos versiones

| Interacción | Antes (ms) | Después (ms) | Indicador | Cómo |
| --- | --- | --- | --- | --- |
| Cambiar de foto (inspector) | 150-160 | 165-272 (ruido: sin cambios propios) | ninguno | clic → 2.º fotograma, 5 cambios |
| Pestañas del inspector, mediana | 33-55 | 30-32 | esqueletos por miniatura | 9 cambios |
| Pestañas, la primera vez que se dibuja un filtro | bloqueo 8591-28991 | bloqueo 183-235 (8,9-9,0 s hasta pintar, sin parar la página) | esqueletos | compila sombreadores |
| Panel de transición: aparece la lista | 384-1855 | 99-155 | 27 esqueletos | clic → lista |
| Panel de transición: primera miniatura | 543-1986 | 1178-1225 | esqueletos | se lee el lienzo |
| Panel de transición: **las 27 miniaturas** | 789-2162 | **4750 (peor)** | esqueletos, una a una | ver «Lo que empeora» |
| Panel de transición de otra escena | 1524-2971 | 86-115 | esqueletos | clic → lista |
| Elegir 20 fotos | 434-505 | 238-345 | esqueletos | Mayús + clic |
| Deslizador con 20 fotos: paso | 94-123 | 84-127 | ninguno | 30 pasos |
| Deslizador con 20 fotos: al soltar | bloqueo 874-1092 | 0 | ninguno | paradas de la página |
| Auto, 20 fotos | bloqueo 923-934 | 0 | modal si pasa de 300 ms (no llegó) | ídem |
| Igualar tonos, 20 fotos | bloqueo 875-1028 | 0 | modal si pasa de 300 ms | ídem |
| Ir a las caras, 20 fotos | bloqueo 907-1183 | 0 | modal con progreso | respuesta simulada de 250 ms |
| Sin movimiento / transiciones al azar, 20 fotos | bloqueo 759-908 | 0 | modal si pasa de 300 ms | ídem |
| Pegar ajustes en 20 escenas | bloqueo 791-2439 | 0 | modal si pasa de 1 s | ídem |
| Auto, toda la película (200 fotos) | 4760 (4773 en la medida final) | 1763 (1642) | modal, progreso y «Cancelar» | clic → vista con el cambio |
| Igualar tonos, toda la película | 11181 (5349 en la medida final) | 2334 (2239) | modal, progreso y «Cancelar» | ídem |
| Abrir el editor grande: primer fotograma | 216 | 57 | vista de la película mientras llega la nítida | clic → 2.º fotograma |
| Abrir el editor grande: nítida (después del anterior) | 375 | 273 | ídem | ídem |
| Foto siguiente | 583 | 164 | vista de la película | 4 cambios, mediana |
| Foto anterior: nítida | 916 | 104 | ídem | ídem |
| Cerrar el editor grande | 469 | 279 | ninguno | clic → 2.º fotograma |
| Ajuste fino: paso | 51-146 | 72-85 | ninguno | 30 pasos |
| Ajuste fino: nítida al soltar | 2041-2247, y 921-953 borrosa | 163-196, nunca borrosa | ninguno | tamaño del lienzo, fotograma a fotograma |
| Elegir un filtro: nítida | 2034, 886 borrosa | 299, nunca borrosa | ninguno | ídem |
| Histograma: se rellena | 480 | 628 | 4 esqueletos | la página se bloquea 87 en vez de 327 |
| Ajuste con el histograma abierto: paso | 141 | 97 | ninguno | 30 pasos |
| Curva: abrir / paso / nítida | 93 / 153 / 2209 | 16 / 105 / 210 | ninguno | ídem |
| Color (HSL): paso | 166 | 116 | ninguno | ídem |
| Ajuste dirigido: la foto | 49 y bloqueo 354 | 312 y bloqueo 0 | esqueleto | se lee el lienzo |
| Máscara con pincel: la foto / paso / nítida | 79 / 218 / 2448 | 434 / 152 / 260 | esqueleto | 60 pasos |
| Efectos: abrir / paso | 134 / 170 | 69 / 134 | ninguno | ídem |
| Efectos de imagen: abrir la sección | 70 | 65 (12 miniaturas en 1217) | esqueletos | en 1.1.0 no se midió el relleno |
| Antes / después: poner / paso | 275 / 151 | 91 / 133 | ninguno | ídem |
| Historial: abrir | 185 | 25 | ninguno | clic → 2.º fotograma |
| Historial: ir a un paso / rehacer | 2053 / 1878 | 271 / 188 | ninguno | nítida |
| Deshacer en el editor grande | 1893 | 230 | ninguno | nítida |
| Recortar: abrir / foto | 246 / 65 | 28 / 543 | esqueleto | bloqueo 234 → 0 |
| Enderezar: paso / nítida | 103 / 1895 | 93 / 256 | ninguno | ídem |
| Girar: nítida | 1006 | 208 | ninguno | ídem |
| Perspectiva: paso | 121 | 88 | ninguno | ídem |
| Perspectiva automática | menos de 700 | menos de 700 | spinner en el botón | 700 es el mínimo que mide el guion |
| Reproducir con el panel abierto | 15 fps | 17 fps | ninguno | 5 s |

## Herramientas de IA: qué se ve mientras trabajan

El contenedor no tiene los modelos. Se midió con respuestas simuladas de 0,6 a 2,5 s: la espera es inventada, lo que se comprueba es el indicador.

| Interacción | Antes | Después |
| --- | --- | --- |
| Ojos rojos, mientras mira la foto | decía «No se ven caras en esta foto» | spinner y «Mirando la foto…» |
| Marcar ojos rojos: abrir | texto, 198-678 ms | esqueleto, 124-312 ms |
| Borrar objetos: abrir | **visor en negro: la foto no se veía** | la foto, 93-229 ms, con esqueleto |
| Borrar objetos: buscar personas | spinner | spinner |
| Borrar objetos: pincel y quitar | no se podía usar (sin foto) | spinner si pasa de 300 ms |
| Pincel corrector: abrir | sin medir | 170 ms, esqueleto |
| Pincel corrector: un trazo (servidor real) | sin medir | 11,6 s en el contenedor, «Procesando…» |
| Desenfoque de fondo | sin medir | spinner y «Buscando al sujeto…» |
| Restaurar: antes y después | sin medir | hueco con la forma de la foto y spinner |

## Revisado en código, sin medir

- **Con aviso modal:** formato de la película, panorámica, juntar fotos verticales, fotos en 3D automáticas, estructura de la canción, juntar,
  intercambiar o separar dos fotos, difuminar caras (con progreso y «Cancelar»).
- **Con esqueleto o spinner:** colorear, estilo artístico, retoque de retrato, caras del difuminado, corrección de caras, tira del recorte de vídeo,
  mejores momentos, selección inteligente de máscaras, congelar o guardar un fotograma.
- **Borrado en vídeo:** conserva su barra de progreso y «Parar» dentro del panel, sin modal. Puede durar muchos minutos y deja seguir editando.

## Causas encontradas

1. **La foto se quedaba borrosa tras cada ajuste.** El editor grande volvía a la vista de 960 px hasta que el servidor mandaba otra vez la nítida. Si
   solo cambia el aspecto, se sigue dibujando la nítida con el aspecto nuevo (`withNewLook`); si cambia la imagen, la cámara o la duración, no.
2. **«Borrar objetos» salía en negro.** `useZoomPan` medía el visor una sola vez, antes de que el diálogo lo montara: tamaño 0×0 y sin rueda.
3. **Las transiciones creaban un contexto WebGL en cada apertura.** Usan ya el de las miniaturas de filtros y guardan las dibujadas.
4. **«Auto» e «Igualar tonos» miraban las fotos de una en una** y no decían por dónde iban. Ahora van hasta cuatro a la vez y cuentan.
5. **El aviso modal habría parpadeado** entre la respuesta del servidor y la vista con el cambio. Pasa de un trabajo al siguiente sin esconderse.
6. **Un deslizador podía volver atrás** si la respuesta del servidor llegaba a mitad del arrastre con el mismo aspecto en un objeto nuevo.
7. **El panel de aspecto se volvía a dibujar con cada tic del reloj** durante la reproducción.

## Decisiones

- En los cambios de solo aspecto el modal espera 1 s, no 300 ms. Preparar la vista lleva 68-285 ms con 200 fotos; con una película más larga, el aviso
  habría saltado y bloqueado la ventana al soltar cada deslizador, aunque la foto ya muestre el cambio.
- No se prepara por adelantado la foto siguiente: sin nada en caché tarda unos 220 ms.

## Lo que empeora

- Rellenar las 27 miniaturas de transiciones tarda más en total (4,8 s frente a 0,8-2,2 s) al dibujarse una a una por turnos. A cambio la lista aparece
  antes. Corregido en parte después de la 1.1.1, y medido con tarjeta gráfica: ver [Primer uso](primer-uso.md).
- El histograma, el recorte y las fotos de máscaras tardan algo más en rellenarse, sin bloquear la página.

## Sin verificar

- Un equipo con tarjeta gráfica, y en particular el de Pedro.
- Los modelos de IA reales y los vídeos.
- El primer trazo de una máscara con pincel tarda 18-19 s en las dos versiones en el contenedor: el procesador compila otra vez el sombreador. La causa y
  el arreglo, en [Primer uso](primer-uso.md).
- `SearchHandlesAnEmptyLibraryAndRejectsAnUnknownScope` (servidor) falla en este Mac: necesita el modelo de texto CLIP y la CI la excluye.

# Fotos muy grandes (200 Mpx), 1.1.2

Medido el 2026-12-15 con `app/scripts/perf-big-photo.mjs` y una foto JPEG de 16320 × 12240 (72 MB, con líneas de un píxel hechas por
`app/scripts/make-big-photo.mjs`): la 1.1.1 («antes») y la rama en `23ae0b2` («después»), 3 veces cada una y con la caché vacía en cada vez. Es la página de la
aplicación en un Chromium sin ventana en un Mac mini M4 de 16 GB, con su tarjeta gráfica (`perf-bridge.mjs`), a 1920 × 1080 y densidad 1. No hay
proceso principal de Electron ni pantalla de verdad. «Detalle» es lo que queda del contraste de las líneas de un píxel en la captura: 1 es todo, 0 nada.

| | Antes | Después |
| --- | --- | --- |
| Editor grande: botón de tamaño real | «Máx. 24 %» | «100 %» |
| Editor grande: detalle al máximo del botón | 0 | 1 |
| Editor grande: hasta verla nítida al 100 %, la primera vez | nunca | 1,02-1,21 s |
| Editor grande: lo que se dibuja al 100 % | 5120 × 2880 (toda la foto) | 2233 × 1513 (lo visible y un margen) |
| Desplazarse: fotogramas por segundo / el más lento | 59 / 67 ms | 60 / 17 ms |
| Desplazarse: paradas de la página | 85-143 ms | 0 |
| Desplazarse: nítida otra vez al soltar | nunca | en la primera captura (menos de 52 ms) |
| Ampliar y reducir: fotogramas por segundo / el más lento | 60 / 17 ms | 60 / 17 ms |
| «Borrar objetos»: imagen que se ve | 1600 × 1200 (10 % de la foto) | la foto, por trozos |
| «Borrar objetos»: el «100 %» | un 10 % real | un 100 % real |
| «Borrar objetos»: detalle / hasta verla nítida | 0 / nunca | 1 / 0,18-0,19 s (la foto ya estaba en trozos) |
| «Borrar objetos»: desplazarse y pintar, fotogramas por segundo / el más lento | 60 / 17 ms | 60 / 17 ms |
| Pincel: del movimiento al segundo fotograma, mediana / máximo | 50 / 57-58 ms | 50-51 / 55-85 ms |
| Memoria máxima de la página | 540-641 MB | 337-401 MB |
| Memoria máxima del proceso de la tarjeta | 277-297 MB | 138-159 MB |
| Memoria máxima del motor, editor grande | 481-543 MB | 332-340 MB |
| Memoria máxima del motor, «Borrar objetos» | 234-242 MB | 268-408 MB |
| Trozos de esta foto en disco | — | 61 MB |

Lo que no podía empeorar, con 200 fotos corrientes y las dos versiones por turnos, 3 veces cada una en el mismo equipo (`perf-first-use.mjs`; la rama, en `f2105cc`, anterior a los últimos cambios):

| | 1.1.1 | Esta rama |
| --- | --- | --- |
| Cambiar la duración de 20 fotos: hasta ver la película con el cambio | 161, 163, 166 ms | 159, 161, 210 ms |
| Abrir la pestaña Aspecto en el editor grande | 23, 26, 39 ms | 17, 26, 35 ms |

Los 50 ms del pincel son el paso de la sonda (dos fotogramas más la llamada), iguales en las dos versiones: no miden lo que se siente por debajo de eso.
La memoria del proceso de la tarjeta es la residente del proceso; en un Mac la memoria de la tarjeta es la misma del equipo. El motor guarda la memoria
de cortar la foto hasta que el sistema la pide: por eso sigue alta al pasar a «Borrar objetos».

## Sin tarjeta gráfica

**Sin tarjeta gráfica el editor grande no dibuja por trozos:** hace la foto entera, hasta 5120 píxeles de ancho, como la 1.1.1, y el botón dice «Máx.». «Borrar
objetos», el pincel corrector y los ojos rojos sí enseñan los píxeles de la foto, porque no usan ese sombreador.

Medido el 2026-12-16 con la aplicación de Electron en servidores de GitHub de 4 núcleos, donde todo lo dibuja el procesador (Mesa llvmpipe), a 1920 × 1080 y con
la misma foto. Los sombreadores se compilan de cero en cada pasada de la primera tabla. Tres pasadas de cada una; las versiones, en equipos distintos del mismo tipo:

| Ampliar nada más abrir el editor | 1.1.1 | Por trozos (`51c86c8`) | Por trozos, preparado en reposo | Sin trozos (lo que queda) |
| --- | --- | --- | --- | --- |
| Primer zoom: la parada más larga | 500-833 ms | 2550-2767 ms | **19,7-20,5 s** | 500-633 ms |
| Desplazarse después: la parada más larga | 483-500 ms | **18,0-19,7 s** | 67-83 ms | 500-533 ms |
| Desplazarse: fotogramas por segundo | 28-29 | 8-9 | 35-39 | 27-29 |

- La parada es el procesador compilando el sombreador que dibuja una zona. «Preparado en reposo» lo hace dibujar una vez al abrir el editor, con un suplente de
  la misma clase que el trozo: la quita del desplazamiento, pero si se amplía antes de que acabe se nota igual. Entre nitidez y fluidez, gana la fluidez.
- Una medida anterior (`23ae0b2`) daba 49 fotogramas por segundo al desplazarse por trozos: empezaba cuando la foto ya estaba nítida, después de la parada.
- `MUNINN_PHOTO_PARTS=1` dibuja por trozos aunque no haya tarjeta. Es para las pruebas (`50-big-photo.spec.ts`), que en la CI no tienen otra.

La 1.1.1 y la rama `cierre/ronda-1` en `e9e46c2`, por turnos en el mismo equipo, 2 veces cada una:

| | 1.1.1 | Rama |
| --- | --- | --- |
| Editor grande: botón de tamaño real | «Máx. 24 %» | «Máx. 24 %» |
| Desplazarse: fotogramas por segundo / el más lento | 28-29 / 483-500 ms | 27-28 / 533-683 ms |
| Ampliar y reducir: fotogramas por segundo / el más lento | 60 / 17-33 ms | 60 / 17-33 ms |
| «Borrar objetos»: detalle al 100 % / hasta verla nítida | 0 / nunca | **1 / 4,1 s** |
| «Borrar objetos»: desplazarse, fotogramas por segundo / el más lento | 14-15 / 100 ms | 11-12 / 200-217 ms |
| «Borrar objetos»: pintar, fotogramas por segundo / el más lento | 14-15 / 100 ms | 14 / 100 ms |
| Pincel: del movimiento al segundo fotograma, mediana / máximo | 100 / 162-171 ms | 99-100 / 108-174 ms |
| Memoria máxima de la aplicación sin el motor, editor grande | 2010-2040 MB | 2005-2038 MB |
| Memoria máxima del motor, editor grande | 621-630 MB | 607-613 MB |

- La memoria de la aplicación es la suma de la residente de sus procesos: lo que comparten se cuenta varias veces.

### Abrir el editor grande

Tiempo hasta que la ventana responde al primer clic, con `app/scripts/perf-open-editor.mjs` en un servidor de GitHub sin tarjeta, versiones alternadas y 3 veces cada una:

| Ventana y foto | 1.1.1 | `26d00a3` | `cierre/ronda-1` |
| --- | --- | --- | --- |
| 1920 × 1080, foto 3:2 | 12,1-12,9 s | 12,0-13,3 s | 0,07-0,08 s |
| 1920 × 1080, foto 4:3 | 0,06-0,07 s | 0,06-0,07 s | 0,07 s |
| 1280 × 720, foto 3:2 | 13,4-14,2 s | 13,5-14,6 s | 0,06 s |
| 1280 × 720, foto 4:3 | 13,4-13,6 s | 13,6-14,0 s | 0,06-0,08 s |

Pasaba en cada apertura, también con los sombreadores ya guardados en el disco. Mesa compila el sombreador otra vez cuando un lado de una textura es potencia de dos: la
foto 3:2 reducida a 1536 × 1024, o el fondo desenfocado de un fotograma de 1024 (64 de ancho). Sin tarjeta se pide un ancho que no da ninguna (`detailWidth`).

Una foto que no se reduce y ya tiene un lado así (2048 × 1536) paraba la ventana al ampliar: 14,3-15,0 s en la 1.1.1 y en `fcab822`. Sin tarjeta se lee con un píxel menos en
ese lado (`unevenSize` en `Player.ts`): 0,27-0,28 s. Tres veces cada versión, alternadas en el mismo equipo.

### Mover la foto en «Borrar objetos»

Sin tarjeta, mientras se desplaza o se amplía solo se mueve la foto reducida, en una capa propia, y los trozos nítidos vuelven al parar (`PictureTiles`; también el pincel
corrector y los ojos rojos, que no se han medido aparte). Foto de 4608 × 3072 a tamaño real, 6 pasadas de cada versión alternadas en dos equipos:

| | 1.1.1 | Rama |
| --- | --- | --- |
| Desplazarse: fotogramas por segundo | 9,6-10,7 | 8,7-9,9 |
| Desplazarse: el más lento | 150-167 ms | 150 ms |
| Desplazarse: fotogramas de más de 150 ms | 4-13 | 0-1 |
| Ampliar y reducir: fotogramas por segundo | 21,2-21,8 | 22,0-22,3 |
| Ampliar y reducir: el más lento | 167 ms | 133-150 ms |
| Nítida al parar | no | sí |

- Antes de este cambio (`fcab822`), en otro equipo: desplazarse 11,8-13,0 frente a 13,7-14,1 de la 1.1.1, y ampliar 16,8-18,8 frente a 29,5-31,1.
- Al desplazarse queda cerca de un 8 % menos de fotogramas. No son los trozos: quitándolos del todo la diferencia es parecida. ⚠️ La causa está sin averiguar; la rama mueve la
  foto a su tamaño real y la 1.1.1, al 90 %.

## Repetir las medidas

Con tarjeta, en un Mac, con `dotnet`, `cjpeg` y el Chromium de Playwright, y la versión ya compilada (`npm run app:build`):

```bash
node app/scripts/make-big-photo.mjs ~/grande.jpg
MUNINN_PERF_APP=/ruta/a/la/version/app node app/scripts/perf-big-photo.mjs --host chromium --photo ~/grande.jpg --cache /tmp/cache-fotos --out out/medidas --tag final-1
```

`--cache` se borra al empezar. Sin tarjeta, en Linux, la misma orden sin `--host`, dentro de `xvfb-run -a -s "-screen 0 1920x1080x24"` y con
`LIBGL_ALWAYS_SOFTWARE=1`. En GitHub lo hace entero la rama temporal `cierre/fotos-medidas-tmp`: se cambia el `ref` de `nueva` en
`.github/workflows/medidas.yml` por el SHA completo de la versión y se empuja. Ese flujo añade a la sonda el interruptor `--disable-gpu-watchdog`, 45 s de
paciencia en vez de 5 y la memoria de todos los procesos de Electron.

## Cómo funciona

1. **El servidor corta la foto una vez** (`photo.tiles`, `PhotoPyramid`): la lee en franjas de 512 filas y escribe trozos de 512 píxeles a tamaño real,
   a la mitad y a la cuarta parte. Nunca está entera en memoria y solo se corta una foto a la vez. Los trozos van en la caché `photo-tiles`, dentro de la
   limpieza de siempre, y nunca pasan de 3 GB ni de 60 fotos. Cada trozo se puede usar en cuanto está escrito.
2. **El editor grande dibuja solo lo visible y un margen**, como un recorte de un fotograma tan grande como la foto necesite: la viñeta, los marcos, el grano
   o el divisor salen donde saldrían en el fotograma entero. Debajo sigue la foto entera reducida, que es la que leen los efectos que miran lejos
   (claridad, resplandor, fondo desenfocado).
3. **Ampliar, desplazarse y pintar no pasan por React ni vuelven a dibujar nada:** solo mueven lo que ya está dibujado. La zona nueva se dibuja al parar o
   al salirse del margen, y sus trozos suben a la tarjeta de dos en dos por fotograma. Lo anterior se queda hasta que lo nuevo está completo.
4. **Las fotos con objetos borrados o retoques** salen igual de nítidas, con lo que entrega `PhotoPipeline.FullRegionAsync`. En los diálogos se ve antes el
   resultado reducido y luego el completo.

## Trampas encontradas

- Un lienzo WebGL dentro de una caja con `transform: scale`, con otro lienzo debajo, lo remuestrea Chromium aunque el resultado sea 1:1: las líneas de un
  píxel pasaban del 100 % al 37 % de contraste. El lienzo va fuera de la caja y en píxeles enteros (`placeCanvas`).
- Al 100 % hay que cuadrar los píxeles de la foto con los de la pantalla: medio píxel de desfase borra las líneas (`alignToPhoto`).

## Límites

- Las fotos en 3D, las de 360° y dos fotos juntas se siguen dibujando enteras, hasta 5K. Los efectos que deforman o repiten la foto (espejos,
  caleidoscopios, ondas…) necesitan la foto entera: en una de 200 Mpx llegan al 25 %. En todos estos casos el botón dice «Máx. N %».
- Los recuadros pequeños de recortar y de las máscaras con pincel no se amplían: siguen con su imagen reducida.

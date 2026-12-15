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

# Rendimiento: proyecto y biblioteca

Revisión de todo lo que hay fuera del editor: arranque, pantalla de inicio, biblioteca, importar, crear, abrir, guardar y cerrar una película, su
fichero `.muninn`, fotos que faltan, exportar, cola, grabar disco, extras (modelos) y el proceso principal de Electron. «Antes» es la versión 1.1.0;
«después», la rama `rend/proyecto`.

## Cómo se ha medido

- La app real (Electron + motor .NET) en el contenedor `muninn-perf`, con `app/scripts/perf-project.mjs`: las dos versiones por turnos (antes,
  después, antes, después) con el mismo guion. La tabla da la segunda pareja, con las cachés ya calientes (las filas de «Nueva película» y de volver al inicio con un guardado lento salen de una pareja posterior). El proyecto tiene 200 fotos de 12 a 24 MP;
  la biblioteca, 4.000 fotos de tres móviles.
- **Los números son del contenedor**, que dibuja sin tarjeta gráfica (llvmpipe) y en un Mac compartido con otras tareas. Valen para comparar una
  versión con la otra; no son los del ordenador de Pedro.
- Los tiempos cuentan desde que la página recibe la pulsación hasta que el resultado está en pantalla.
- **Simulado** quiere decir que el proceso principal contesta en lugar del motor, o retrasa su respuesta, para ver qué se enseña mientras tanto: el
  tiempo total lo pone la simulación y lo que se mide es cuándo aparece el aviso.
- «Parada del proceso principal» es lo que tarda de más un temporizador de 10 ms. Mientras dura, la ventana no contesta al escritorio.

## Interacciones

| Interacción | Antes (ms) | Después (ms) | Indicador usado | Cómo se ha medido |
|---|---|---|---|---|
| **Arranque**: del lanzamiento a la primera pantalla con respuesta del motor | 1.855 (1.460–2.344) | sin cambios | spinner tras 500 ms | `perf-start.mjs`, 6 arranques |
| Comprobación de piezas (`system.check`) | 46 | 46 | — | medido |
| **Biblioteca**: abrir (vacía) | 49 | 36 | — | medido |
| Biblioteca: abrir (4.000 fotos) | 115 | 102 | esqueletos en la barra lateral y la cuadrícula si pasa de 300 ms | medido |
| Biblioteca: añadir una carpeta | 1.809 | 1.806 | aviso modal hasta que la carpeta está dada de alta (si pasa de 300 ms); barra de progreso mientras se lee | medido |
| Biblioteca: desplazar, por paso de rueda (mediana / p95) | 99 / 126 | 111 / 121 | celdas en gris hasta que llega cada foto | medido: **sin mejora apreciable** en el contenedor |
| Biblioteca: volver atrás, por paso (mediana / p95) | 113 / 133 | 109 / 122 | las miniaturas ya hechas salen sin paso intermedio | medido; guiones de la página en 40 pasos: 143 → 83 ms |
| Biblioteca: filtrar, respuesta rápida | 26 | 28 | ninguno (no parpadea) | medido |
| Biblioteca: filtrar, respuesta de 1,5 s | sin aviso hasta el final (1.524) | aviso a los 308 | cuadrícula de celdas grises y «Buscando…» | simulado (motor lento) |
| Biblioteca: buscar (incluye la pausa de 280 ms al escribir) | 531 | 520 | el mismo que al filtrar | medido |
| Biblioteca: poner estrellas, con el motor a 1,2 s | 1.243 | 26 | ninguno: la estrella se enciende al pulsar | simulado (motor lento) |
| Biblioteca: elegir una foto | 186 | 125 | esqueleto en la foto del panel | medido (incluye la espera del guion) |
| Biblioteca: seleccionar las 4.000 | 84 | 121 | — | medido; diferencia dentro del ruido |
| Biblioteca: varios móviles, abrir la revisión de horas | 1.829 | 1.825 | spinner en línea; miniaturas en gris; modal al guardar las horas | simulado (1,5 s añadidos) |
| Biblioteca: etiquetas, álbumes, personas, quitar carpeta | — | — | aviso modal si pasa de 300 ms | revisado en código, sin medir |
| Biblioteca: «Nueva película» con las 4.000 fotos | sin aviso hasta el final (1.295) | aviso a los 309 (1.850) | aviso modal «Preparando las fotos…» | medido, una sola vuelta; la espera es del motor, que no ha cambiado |
| Recuerdos: crear una película | — | — | aviso modal y spinner en el botón | revisado en código, sin medir |
| **Crear**: elegir la carpeta de fotos | 95 | 49 | mosaico en gris; cada foto llena su sitio | medido |
| Crear: música elegida por Muninn | — | — | aviso modal («Preparando la música…»; antes solo se apagaba el botón) | revisado en código, sin medir |
| Crear: empezar desde cero con 200 fotos | 1.135 | 915 | pantalla de progreso | medido; varía mucho entre vueltas |
| Crear una película automática (análisis) | — | — | pantalla de progreso; «Cancelar» dice «Cancelando…» | sin medir (necesita los modelos) |
| **Importar** de cámara, móvil o escáner | — | — | esqueleto de la ficha del aparato; barra de progreso; «Cancelando…» | revisado en código, sin medir (sin aparato) |
| **Abrir** el proyecto (200 fotos) | 572 | 503 | pantalla de progreso | medido |
| Guardar con Ctrl+S | 166 | 167 | «Guardando» en la cabecera | medido |
| Volver al inicio | 60 | 61 | ninguno | medido |
| Volver al inicio con un guardado de 2,5 s | solo la insignia «Guardando» (2.592) | aviso a los 319 (2.624) | aviso modal «Guardando la película…» | simulado (disco lento) |
| Cerrar la ventana con un guardado lento | aviso propio | igual | el aviso que ya había (no bloquea y deja volver a cerrar) | revisado en código |
| **Fichero del proyecto**: tamaño de las fotos | 84 | 27 | spinner en línea si tarda | medido |
| Fichero del proyecto: copia con las fotos dentro | 1.304 | 1.312 | aviso modal con porcentaje, bytes y «Cancelar» a los 318 ms | medido |
| **Fotos** (panel): abrir | 42 | 46 | filas en gris si pasa de 300 ms | medido |
| Fotos: buscar, con el motor a 1,5 s | sin aviso hasta el final (2.516) | aviso a los 304 | filas en gris | simulado (motor lento) |
| Añadir fotos o una carpeta a la película | — | — | aviso modal con progreso y «Cancelar» (antes, un aviso en una esquina) | revisado en código, sin medir |
| **Fotos que faltan**: abrir la película | 355 | 195 | pantalla de progreso | medido |
| Fotos que faltan: «Buscar archivos», con el motor a 1,5 s | sin aviso hasta el final (2.500) | aviso a los 307 | aviso modal | simulado (motor lento) |
| **Exportar**: abrir la ventana | 22 | 21 | — | medido |
| Exportar: tamaño estimado de cada opción | 186 | 180 | esqueleto en el sitio del tamaño (antes, hueco que se movía) | medido |
| Exportar: comprobar 8K o HDR | — | — | línea con spinner | revisado en código, sin medir |
| Exportar: empezar | 27 | 94 | la pantalla de progreso que ya había | simulado; el resto de vueltas, 41 y 47 |
| Exportar: cancelar (1,5 s en soltar los ficheros) | sin aviso hasta el final (1.806) | aviso a los 306 | aviso modal «Cancelando…» | simulado |
| Exportar: añadir a la cola | 41 | 38 | contador en «Exportar» y aviso breve | medido |
| **Cola**: editar mientras corre un trabajo (4 s, 20 avisos por segundo) | 208 ms de guiones | 16 ms de guiones | — | simulado (trabajo falso, editor real) |
| Cola: cancelar el trabajo que corre | sin señal en la fila (1.793) | al momento | «Cancelando…» con spinner en la fila; no bloquea | simulado |
| Disco: calcular lo que ocupará | 794 | 796 | línea con spinner a los 304 ms, también al recalcular | medido |
| Disco: añadir otra película | — | — | aviso modal | revisado en código, sin medir |
| **Grabar**: buscar grabadoras (2 s) | spinner | igual | spinner; «Volver a mirar» ahora también lo tiene | simulado (sin grabadora) |
| Grabar y comprobar el disco | — | — | pantalla de progreso; «Cancelando…» al parar | revisado en código, sin medir |
| **Limpiar un archivo**: leer el audio o vídeo elegido | — | — | spinner en el propio botón; «Cancelando…» | revisado en código, sin medir |
| **Extras**: ver qué hay instalado | — | — | filas en gris hasta saberlo (antes salían todos como «sin instalar») | revisado en código, sin medir |
| Extras: quitar uno | — | — | spinner en su botón | revisado en código, sin medir |
| Extras y biblioteca de sonidos: descargar | — | — | barra de progreso que ya había; «Cancelando…» | revisado en código, sin medir |
| **Proceso principal**: mirar qué son 2.000 ficheros soltados | 254, parado 250 | 40, parado 10 | — | medido |
| Proceso principal: guardar una grabación de 100 MB | 599, parado 385 | 434, parado 69 | — | medido; los 69 son la copia entre procesos |
| Proceso principal: leer una respuesta del motor de 5 MB / 20 MB | 18,9 / 292,9 | 0,4 / 1,8 | — | Node en el Mac, función suelta |
| Proceso principal: comprobar un fichero de 8 MB de la biblioteca de sonidos | 14,2 | 0,2 | — | Node en el Mac, función suelta |

## Causas encontradas

1. **El editor entero se dibujaba con cada aviso de progreso de la cola**, varias veces por segundo durante toda la exportación. Solo necesitaba saber
   cuántos trabajos hay: ahora usa `useJobsGlance`, que no cambia con el progreso. Los pasos que no mueven la barra tampoco cambian nada.
2. **El proceso principal buscaba el fin de línea en todo lo recibido con cada trozo** de la respuesta del motor. El coste crece con el cuadrado del
   tamaño. Ahora cada trozo se mira una vez (`electron/lines.ts`).
3. **El proceso principal esperaba al disco** (`statSync`, `realpathSync`, `existsSync`, `writeFileSync`) al servir cada miniatura, mirar ficheros
   soltados, listar las películas recientes y guardar una grabación. En un disco de red o dormido, cada espera deja la ventana sin contestar. Ahora no
   espera, y una película reciente cuyo disco no contesta en 1 s sigue en la lista.
4. **Controles que esperaban al motor para cambiar**: las estrellas. Ahora cambian al pulsar, y una respuesta con las estrellas viejas no las pisa.
5. **Esperas sin ninguna señal**: filtros y búsquedas lentas, salir del editor con un guardado lento, cancelar una exportación, preparar las fotos o la
   música de una película nueva, añadir una carpeta y buscar las fotos que faltan.
6. **La cuadrícula de la biblioteca se dibujaba con cada evento de desplazamiento**, con un estilo nuevo por celda que anulaba la memoria de React, y
   cada celda que volvía a entrar pasaba por un fotograma vacío. Ahora se dibuja cuando cambian las filas. Al pedir otra vez la biblioteca, las fotos
   que no han cambiado no se vuelven a dibujar.
7. **Mover la selección con las flechas con todo seleccionado** recorría la lista entera por cada foto seleccionada.
8. **Esqueletos que no acababan nunca**: el mosaico de una carpeta con menos de nueve fotos, o con una foto que no se puede leer.
9. **Extras que salían como «sin instalar»** un instante, con su botón de descarga, antes de saber qué había.

## Disco

- La caché derivada (miniaturas, fotos reducidas, vídeos intermedios) tenía un límite fijo de 40 GB. Ahora es, como mucho, un tercio del sitio que
  habría sin ella, entre 4 y 40 GB. Lo usado en las últimas 24 horas nunca se borra, y `MUNINN_CACHE_MAX_GB` sigue mandando.
- Los carteles de la pantalla final de cada exportación (`posters/`) no se borraban nunca: ahora entran en ese límite.

## Lo que se probó y no se ha dejado

- Arrancar el motor a la vez que la ventana: 1.645 ms de mediana frente a 1.855, pero con los intervalos solapados (1.582–2.590 y 1.460–2.344). Sin
  mejora demostrada, se ha quitado.

## Queda sin medir

- Todo con tarjeta gráfica real: la fluidez del desplazamiento de la biblioteca hay que mirarla en un ordenador con GPU.
- Con aparatos o piezas que el contenedor no tiene: importar de cámara, móvil y escáner, grabadora, modelos de IA, descargas de varios GB y la
  exportación real (al contenedor le falta el exportador).
- Discos de red y discos dormidos: el arreglo tiene pruebas automáticas con un disco que no contesta, no una medida real.
- Los recorridos e2e (`app/e2e`) no se han ejecutado: en esta sesión Electron no abre ventana en el Mac. El caso FE-03 de `16-robustness.spec.ts` se ha cambiado sin poder ejecutarlo: ya no se puede editar
  mientras se añaden fotos, porque el aviso bloquea la ventana.
- El motor no se ha tocado salvo el límite de la caché: añadir una carpeta o abrir un proyecto tardan lo mismo que antes.

# Rendimiento del primer uso: primer arrastre y miniaturas de transiciones

Issue #45. Medido entre el 2026-12-15 y el 2026-12-16 con `app/scripts/perf-first-use.mjs` y `perf-compare.mjs`: la 1.1.0, la 1.1.1 y la rama `cierre/regresiones`.

**Resumen.** Con tarjeta gráfica ninguna de las dos regresiones se nota. Sin ella eran reales y tienen dos causas: un shader que se compilaba varias veces y
miniaturas que se dibujaban de una en una. La rama quita la parada de diez segundos, que ya tenía la 1.1.0, y deja el arrastre como en la 1.1.0. Las miniaturas van
mucho más rápido que en la 1.1.1, pero, sin tarjeta y con los shaders ya guardados, siguen tardando más que en la 1.1.0.

## Cómo leer los números

- Proyecto de 200 fotos sintéticas de 12 a 24 MP y cuatro canciones. Cada medida abre la app de nuevo. Las versiones se alternan.
- Mediana y, entre paréntesis, mínimo y máximo, en milisegundos.
- **El Mac estaba cargado por trabajos de otros proyectos:** carga media de 16 a 28 (10 núcleos) en el contenedor y de 25 a 12 con GPU. Entre las 00:29 y las
  00:32 del 2026-12-16 otro agente pasó pruebas durante la medida con GPU. Los tiempos absolutos salen altos; valen las diferencias claras entre versiones.
- La rama se midió con el commit `3114209`; lo posterior no cambia lo que se dibuja ni cuándo.
- «p95 de los pasos» no cuenta toda la historia: de 40 pasos, una sola parada de diez segundos no aparece en él. Por eso se da también el paso más largo.

## Con tarjeta gráfica (Apple M4), 5 repeticiones

**Qué se mide:** la página compilada de la app y el servidor .NET de verdad, en un Chromium 160 sin ventana que dibuja con la tarjeta (`ANGLE Metal Renderer: Apple
M4`), unidos por `perf-bridge.mjs`. **En qué se diferencia de la app:** no hay proceso principal de Electron, la versión de Chromium es otra (Electron lleva la 146), las llamadas pasan por Playwright y
nada llega a una pantalla. La app con ventana sigue sin medirse.

| Medida | 1.1.0 | 1.1.1 | Rama |
| --- | --- | --- | --- |
| Primer arrastre, p95 de los pasos | 57 (56–90) | 57 (55–75) | 56 (54–107) |
| Primer arrastre, el paso más largo | 79 (56–380) | 59 (56–96) | 56 (55–112) |
| Primer arrastre, la tarea más larga de la página | 0 (0–53) | 0 (0–0) | 0 (0–0) |
| Las 27 miniaturas, desde que aparece la lista | 88 (1–109) | 322 (231–360) | 169 (129–216) |
| Las 27 miniaturas, desde el clic | 180 (129–1619) | 398 (295–524) | 758 (177–1039) |
| Transiciones, la tarea más larga de la página | 62 (0–162) | 0 (0–54) | 0 (0–57) |
| Aplicar la duración a 20 fotos | 506 (214–683) | 595 (451–1005) | 264 (222–480) |
| Abrir la pestaña Aspecto | 50 (34–61) | 27 (21–61) | 35 (15–70) |

«Desde el clic» no es concluyente: incluye la respuesta del servidor con la lista, que en las tres rondas con más carga tardó de 577 a 823 ms en la rama y hasta
1510 en la 1.1.0. En las dos tranquilas, la rama tarda 177 y 228 ms; la 1.1.0, 180 y 144; la 1.1.1, 295 y 398.

## Contenedor Linux sin tarjeta gráfica, la app real

### Con los shaders ya guardados en el disco (cualquier día menos el primero), 6 repeticiones

| Medida | 1.1.0 | 1.1.1 | Rama |
| --- | --- | --- | --- |
| Primer arrastre, p95 de los pasos | 143 (107–297) | 199 (119–406) | 152 (125–192) |
| Primer arrastre, el paso más largo | 293 (231–537) | 417 (263–518) | 246 (162–349) |
| Primer arrastre, la tarea más larga de la página | 252 (186–917) | 266 (145–948) | 144 (0–552) |
| Las 27 miniaturas, desde el clic | 887 (770–2309) | 5789 (4684–12054) | 3042 (1814–3991) |
| Transiciones, la tarea más larga de la página | 307 (250–1100) | 405 (234–595) | 273 (171–491) |
| Transiciones, el fotograma más largo | 521 (476–1128) | 634 (256–1224) | 394 (201–828) |
| Todos los filtros del panel, desde que se eligen las fotos | 363 (277–1195) | 2659 (1702–3463) | 5383 (4718–12787) |
| Aplicar la duración a 20 fotos | 2034 (1818–2545) | 325 (222–612) | 757 (281–1219) |
| Abrir la pestaña Aspecto | 276 (180–671) | 32 (21–85) | 38 (29–143) |

En esta tanda la rama iba siempre la última. Repetido solo el arrastre por turnos cambiados (2 repeticiones), la duración de 20 fotos da 525 (345–704) en la 1.1.1 y
321 (221–420) en la rama, y la pestaña Aspecto, 129 (94–164) y 36 (25–46): no hay pérdida demostrada.

### La primera vez en un ordenador (sin shaders guardados), 2 repeticiones

| Medida | 1.1.0 | 1.1.1 | Rama |
| --- | --- | --- | --- |
| Primer arrastre, p95 de los pasos | 101 · 318 | 688 | 107 · 139 |
| Primer arrastre, el paso más largo | 11380 · 17385 | 11090 · falló | 750 · 1638 |
| Las 27 miniaturas, desde el clic | 12614 · no llegó en 60 s | 16526 · 28949 | 4640 · 11211 |
| Transiciones, el fotograma más largo | 12198 · 15769 | 10033 · 17098 | 683 · 3587 |
| Transiciones, la tarea más larga de la página | 12153 · 3436 | 455 · 1183 | 187 · 454 |
| Aplicar la duración a 20 fotos | 1613 · 3858 | 289 | 346 · 730 |
| Abrir la pestaña Aspecto | 239 · 311 | 57 | 28 · 33 |

Con dos repeticiones se dan las dos, no la mediana. Una pasada de arrastre de la 1.1.1 no terminó. Con la máquina tan cargada son pocas, pero la diferencia es de varias veces.

Una pasada suelta con la máquina más libre y casi el mismo código dio 4,7 y 5,6 s para las 27 miniaturas en la rama, 13,0 y 22,2 s en la 1.1.0 y 16,4 y 25,4 s en la 1.1.1.

## Qué es concluyente y qué no

- **Concluyente:** sin tarjeta, la primera vez, la parada de 10 a 17 s en el primer arrastre y en las transiciones baja a entre 0,7 y 3,6 s. Solo hay dos repeticiones por
  versión, pero el banco de un solo shader explica la causa (abajo). La parada al abrir la película, en la que el shader se compila por primera y única vez, sigue ahí en todas las versiones.
- **Concluyente:** las miniaturas de la rama van más rápido que las de la 1.1.1 (con GPU, contando desde que aparece la lista). En el contenedor, las seis repeticiones de la rama quedan por debajo de las seis de la 1.1.1.
- **Concluyente:** sin tarjeta y con los shaders guardados, las miniaturas **no** llegan al tiempo total de la 1.1.0 (unas tres veces más con carga; 1,2 s frente a 0,5 en la ronda más limpia). La 1.1.0 las
  dibuja de un tirón con la ventana parada; la rama, por tiras, con fotogramas más cortos. Se ha preferido la fluidez.
- **No concluyente:** el p95 del arrastre de la rama frente a la 1.1.0 (los rangos se cruzan: van igual dentro del ruido), la duración de 20 fotos y la pestaña Aspecto frente a la 1.1.1, y el total «desde el clic» con GPU.

## Causas

1. **El shader de las fotos se compilaba varias veces.** Sin tarjeta, Mesa compila el shader otra vez para cada clase de textura que se le conecta (formato, filtro, mipmaps, tamaño potencia de
   dos), y este tarda unos 10 s. Donde una escena no tenía fondo desenfocado, tabla de color, pincel o sujeto se conectaba un relleno de otra clase. Ahora los
   rellenos son negros y de la misma clase que los de verdad (`renderer/src/renderer.ts`, `emptyBlur`). En un banco con solo el renderer, abrir una foto con fondo, otra sin él y un filtro en otro contexto
   cuesta 15 + 17 + 12,7 s en la 1.1.1 y 9,7 s + 15 ms + 11 ms en la rama. El primer trazo de una máscara pasa de 9,1 s a 51 ms
   en el mismo banco (una pasada de cada).
2. **Una miniatura por cada fotograma de la ventana.** La 1.1.1 esperaba a la tarjeta después de cada una, y sin tarjeta cada espera incluye repintar la ventana. Ahora van por tiras, que crecen mientras
   el turno sea corto (`TileStrip` en `lib/lookPreview.ts`: 50 ms por turno con tarjeta, 200 sin ella).
3. **Los bloques grises repintaban la ventana al respirar.** Sin tarjeta se quedan quietos.
4. **Las miniaturas se dibujaban durante el arrastre.** Ahora esperan mientras hay un botón pulsado; sin tarjeta, también un momento después. Por eso el panel de filtros termina
   de rellenarse más tarde que en la 1.1.1 si se arrastra nada más elegir las fotos.
5. **El compilador competía con el primer arrastre.** Los shaders de las miniaturas se preparan en reposo, cuando la vista previa ya ha dibujado.

## Repetirlo

Con una sesión gráfica (Terminal.app en el Mac, o Linux), una sola orden mide la app con su ventana. Las dos carpetas tienen que estar compiladas (`npm run app:build`):

```bash
node app/scripts/perf-compare.mjs --open proyecto.muninn.json --runs 5 --app 1.1.0=/ruta/v1.1.0/app --app main=/ruta/main/app
```

Deja la tabla en `out/review/perf/compare.md`. Con `--host chromium` mide la página sin ventana (solo en un Mac con el Chromium de Playwright) y con `--cold`, en Linux, cada pasada empieza sin shaders guardados.

## Comprobado

- Pruebas de píxeles del renderer con GL en el contenedor, un fichero cada vez: 376 pasan y 1 falla en la rama; 375 y 1 en la 1.1.1. Es el mismo fallo en las dos (`pair.pixels`, la junta de la pareja). Todas a la vez con la
  máquina cargada fallan 21: es la carga, no el código.
- El ahorro entre un contexto y otro depende de que Mesa haya escrito ya el shader en su caché. En una pasada del banco con mucha carga no llegó a tiempo y lo volvió a compilar.

## Sin verificar

- La app con ventana en un equipo con tarjeta gráfica: no hay sesión gráfica en el Mac y Pedro ha decidido que no la habrá.
- La batería e2e con estos cambios.

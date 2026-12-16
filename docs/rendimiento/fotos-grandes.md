# Fotos muy grandes (200 Mpx): edición y exportación a resolución original

Issue #47. Medido el 2026-12-15 en un Mac con Apple Silicon (10 núcleos, 16 GB), motor en Release, modelos en el procesador. «Antes» es la 1.1.1 (`a4e2527`).
La foto es de 16320 × 12240, JPEG de 72 MB con rayas, damero y números de un píxel de detalle, y otra con una cara y grano para retrato, restauración, color y
estilo. Descomprimida ocupa 800 MB. Salvo donde se dice otra cosa, cada medida es **una sola ejecución**, en un proceso nuevo y con la caché vacía.

## Cómo funciona ahora

- **La vista previa no cambia.** Los pasos (borrar, manchas, retrato, restauración, color, estilo) se calculan una vez sobre la foto reducida a 3840 píxeles.
- **La resolución original se compone aparte y por zonas**, sin volver a pasar ningún modelo: el resultado reducido, ampliado, más el detalle fino que solo tiene
  el original. Lo que ningún paso ha tocado sale con los píxeles del original. Así el relleno que la persona aceptó es el mismo en la película.
- **El original se lee por franjas de 64 filas.** La foto entera no está nunca en memoria ni se escribe en el disco. Las zonas cambiadas se guardan sin pérdida,
  en cuadros de hasta 1024 píxeles.
- **La exportación recibe los píxeles que el fotograma puede enseñar**, reducidos una sola vez desde el original con un filtro Lanczos. Si la cámara o el recorte
  amplían una parte por encima de lo que tiene la foto a 3840, esa parte va aparte y más nítida. Un zoom largo usa varias, una por tramo.

## Hasta dónde llega cada paso

| Paso | Antes | Después | Qué detalle tiene |
| --- | --- | --- | --- |
| Borrar objetos | 3840 × 2880 (3072 × 2304 en Full HD) | 16320 × 12240 | Fuera de la máscara, píxeles del original. El relleno lo inventa LaMa, que trabaja a 512 × 512 sobre una ventana de unas 2,5 veces el hueco: sus formas son suaves vistas al 100 %. La textura fina se copia del entorno, a resolución original |
| Manchas: clonar | igual | 16320 × 12240 | Los píxeles del origen, tal cual |
| Manchas: corregir | igual | 16320 × 12240 | Luz y color de la versión reducida; poros y grano del origen, a resolución original |
| Retrato | igual | 16320 × 12240 | El cambio de tono se calcula a 3840; los poros y el grano son los del original |
| Restaurar caras | igual | 16320 × 12240 | La cara la rehace GFPGAN a 512 × 512; encima se conserva el detalle fino del original |
| Foto antigua (polvo y rayas) | igual | 16320 × 12240 | Se buscan a 3840, para lo que está ajustado el filtro; donde se quita una mota no vuelve su detalle |
| Color | igual | 16320 × 12240 | El color sale de un modelo de 512 × 512 y es suave; la luz es la del original |
| Estilo artístico | igual | 16320 × 12240, **pero no la pintura** | La red pinta a 768 píxeles. Los trazos no tienen más resolución que esa; solo el detalle de la foto que se mezcla está a resolución original |
| Recorte, filtros y perspectiva | igual | los píxeles que el fotograma pueda enseñar | Los calcula la tarjeta gráfica sobre la zona visible |

El detector de caras mira la foto a 640 píxeles, antes y ahora. SAM 2 solo dice qué seleccionar: la máscara se guarda a 1024 y se suaviza al ampliarla.

## Tiempo y memoria de cada paso

Memoria: pico del proceso entero, con los modelos dentro.

| Paso | Antes | Después: vista previa | Después: además, a resolución original | Memoria antes | Memoria después |
| --- | --- | --- | --- | --- | --- |
| Borrar un objeto | 7,6 s | 7,7 s | 1,1 s | 1140 MB | 1167 MB |
| Borrar tres objetos | sin medir | 10,5 s | 2,2 s | sin medir | 1520 MB |
| Cuatro manchas | 2,7 s | 3,0 s | 0,7 s | 371 MB | 588 MB |
| Retrato | 5,8 s | 7,8 s | 1,8 s | 804 MB | 676 MB |
| Restaurar caras | 8,9 s | 7,6 s | 1,8 s | 1685 MB | 2055 MB |
| Foto antigua | 12,0 s | 13,0 s | 1,2 s por zona | 2471 MB | 1465 MB |
| Color | 6,7 s | 6,5 s | 1,0 s por zona | 2422 MB | 3143 MB |
| Estilo | 5,4 s | 5,4 s | 0,9 s por zona | 875 MB | 1134 MB |

Esta tabla es anterior al arreglo de «La primera vista previa, por etapas», que acorta todos los pasos. Con una sola ejecución, diferencias de uno o dos segundos no dicen nada. Los picos de más de 2 GB son de los modelos y ya estaban. Leer una zona de una foto sin
cambios usa unos 270 MB de proceso, y la foto entera de 200 Mpx con sus cambios se recorre en 1 a 2,6 s.

## ¿Sigue fluida la aplicación mientras calcula?

Motor real por JSON-RPC con un proyecto de 20 fotos de 24 Mpx. Mientras trabaja sobre la foto de 200 Mpx se le pide sin parar `preview.prepare` con otra duración, como
al mover un deslizador. Cinco rondas alternadas de 1.1.1 y de la rama, con el Mac reservado.

| Qué | 1.1.1 (mediana; mínimo-máximo) | Rama |
| --- | --- | --- |
| Vista previa de dos manchas, primera vez en esa foto (antes del arreglo) | 3,5 s (3,4-5,1) | 4,2 s (3,5-6,5) |
| Vista previa de retrato, primera vez en esa foto (antes del arreglo) | 7,7 s (7,0-9,6) | 8,9 s (6,2-11,2) |
| Después, dos manchas a resolución original | no existía | 0,7 s (0,6-1,0) |
| Después, retrato a resolución original | no existía | 1,8 s (1,6-2,4) |
| Respuesta a otra llamada mientras calcula a resolución original | no existía | 1-3 ms de mediana, 8 ms la peor |
| Respuesta a otra llamada mientras hace la vista previa | 2-3 ms, 29 ms la peor | 2-3 ms, 13 ms la peor |
| Contestar a una cancelación pedida a los 300 ms | no existía | 6-10 ms |

La primera vista previa salía entre 0,6 y 1,2 s más lenta en esa medida. La causa se buscó por etapas y está corregida: ver el apartado siguiente.

## La primera vista previa, por etapas (2026-12-16)

Motor directo, proceso nuevo y caché vacía en cada medida, cinco rondas alternadas con el Mac reservado. Medianas en milisegundos, 1.1.1 → rama.

| Etapa | 200 Mpx | 24 Mpx | 12 Mpx |
| --- | --- | --- | --- |
| Reducir la foto a 3840 (leer, filtrar y guardar) | 1132 → 1101 | 570 → 500 | 514 → 474 |
| Manchas: calcular y guardar el resultado | 5461 → 555 | 2601 → 497 | 2777 → 478 |
| Retrato: ídem | 5488 → 764 | 2733 → 706 | 3330 → 768 |
| **Vista previa de manchas, entera** | **7038 → 2028** | **3544 → 1372** | **3651 → 1324** |
| **Vista previa de retrato, entera** | **7180 → 2192** | **3706 → 1624** | **4265 → 1670** |

Las etapas de leer y guardar las dos imágenes de muestra no cambian (unos 150 y 40 ms cada una). No había trabajo para la resolución original antes de responder.

- **Causa 1: reducir la foto.** El filtro nuevo esperaba a que cada franja estuviera descodificada y reservaba memoria por fila: unos 0,3 s más con 200 Mpx. Ahora filtra
  una franja mientras se descodifica la siguiente y reutiliza sus búferes.
- **Causa 2: guardar el resultado.** Casi todo el tiempo de un paso era comprimir su PNG al máximo, también en la 1.1.1, y la foto reducida de ahora conserva más grano y se
  comprime peor. Se guarda con compresión rápida, igual de exacta; el fichero ocupa algo más.
- **Memoria de Color y Caras.** La subida de la primera tabla era de la medida: incluía, en el mismo proceso, el trabajo a resolución original, y el pico residente cambia de una
  ejecución a otra. Con el paso solo, la huella es de 2057 → 2032 MB en Color y 1506 → 1496 MB en Caras (mediana de tres). Componer después una zona a resolución original
  suma unos 220 MB en Color y 25 MB en Caras. El pico es de los modelos.

## La exportación

| Escena con la foto de 200 Mpx | Antes | Después |
| --- | --- | --- |
| Quieta, Full HD | 1,1 s, 283 MB | 0,7 s, 205 MB |
| Quieta, 4K | 1,2 s, 314 MB | 0,9 s, 254 MB |
| Recorte al 25 %, 4K | **49,8 s**, 647 MB | 3,0 s, 322 MB |
| Zoom hasta 5 ×, 4K | **48,3 s**, 642 MB | 13,3 s, 382 MB (una sola parte; con partes por tramos, sin repetir esta medida) |
| Zoom hasta 4 ×, 4K, con partes por tramos | sin medir | 3,7 s |

Los 49 s de antes eran de la mejora por IA (solo si su modelo está instalado): ampliaba la foto reducida y la volvía a dejar en 3840, sin ganar resolución. Ya no se
lanza con fotos que tienen esos píxeles.

## Lo que se ve en el vídeo

Fotogramas dibujados por el exportador real (WebGL2 por software, en GitHub), comparados con una reducción ideal del original. «Detalle fino» es el contraste entre
píxeles vecinos que queda (100 % = el de la reducción ideal). «Textura» es una imagen sintética de 200 Mpx con detalle a todos los tamaños, como una escena real;
«carta», la de rayas de un píxel. Zoom lineal de la foto entera a una cuarta parte.

| Fotograma | Textura, antes | Textura, después | Carta, antes | Carta, después |
| --- | --- | --- | --- | --- |
| Full HD, cámara quieta | 37,6 dB · 62 % | idéntico · 100 % | 39,4 dB · 73 % | idéntico · 100 % |
| Full HD, final del zoom | 33,7 dB · 22 % | idéntico · 100 % | 35,6 dB · 27 % | idéntico · 100 % |
| Full HD, principio del zoom | 37,6 dB · 62 % | 43,7 dB · 105 % | 39,4 dB · 73 % | 45,7 dB · 102 % |
| 4K, cámara quieta | 42,1 dB · 72 % | idéntico · 100 % | 49,1 dB · 98 % | idéntico · 100 % |
| 4K, final del zoom | 32,6 dB · 9 % | 40,1 dB · 40 % | 20,5 dB · 1 % | 20,0 dB · 10 % |
| 4K, principio del zoom | 42,1 dB · 72 % | 45,3 dB · 86 % | **49,1 dB · 98 %** | **44,5 dB · 86 %** |

- Un píxel de foto por cada píxel del fotograma da el mejor resultado: con 1,25 o 1,6 la tarjeta promedia y queda entre el 67 y el 75 % del detalle.
- **Peor que antes:** el principio del zoom en 4K con la carta de rayas. La 1.1.1 tenía ahí justo un píxel por punto y lo perdía en cuanto la cámara avanzaba.
- **Final del zoom en 4K:** ese encuadre tiene 4080 píxeles para 3840. El 60 % que falta se atribuye a que la tarjeta lee entre dos píxeles; no está comprobado.
  Las rayas de un píxel no caben en esos 3840, así que la carta da una trama falsa en cualquier caso.
- La tarjeta recibe, además de la foto a 3840, partes de 8192 píxeles de lado y 48 Mpx como mucho. Un barrido muy largo a mucho aumento puede quedarse en ese tope.

## Sin verificar

- Una tarjeta gráfica real, Windows y Linux fuera de la CI, y una foto auténtica de 200 Mpx: las de prueba son sintéticas o ampliadas.
- «Calidad alta» del borrado (Stable Diffusion): no se descargó. Usa el mismo camino que LaMa.
- JPEG progresivos, PNG y HEIC de 200 Mpx. Los que no se pueden leer por filas se decodifican enteros (800 MB), de uno en uno en todo el programa.

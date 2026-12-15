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

Con una sola ejecución, diferencias de uno o dos segundos no dicen nada. Los picos de más de 2 GB son de los modelos y ya estaban. Leer una zona de una foto sin
cambios usa unos 270 MB de proceso, y la foto entera de 200 Mpx con sus cambios se recorre en 1 a 2,6 s.

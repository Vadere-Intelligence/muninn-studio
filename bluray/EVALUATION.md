# Evaluación de herramientas de autoría Blu-ray (fase 0, tarea B)

Fecha: 01/12/2026. Máquina: Arch Linux, ffmpeg 9 (libx264, ac3), mpv 0.41 + libbluray 1.5.1. Sin grabadora ni reproductor físico: **nada de lo de abajo se ha probado en un reproductor real**.

## Resumen

- Las tres herramientas compilan o se instalan en Arch sin sudo y generaron un disco válido para libbluray (BDMV + ISO UDF 2.50).
- **tsMuxer** (fork teaching-droid) solo multiplexa: sin menús. Sirve de motor interno, no como solución.
- **bdmvauthor** y **OpenBDAuth** hicieron el disco de prueba completo (2 títulos, capítulos cada 15 s, 2 pistas de audio por título, menú principal, submenú de capítulos y submenú de audio).
- **Recomendación: OpenBDAuth** como herramienta de menús, manejada desde nuestro programa con un proyecto JSON (sin tocar su interfaz gráfica). Plan B: **bdmvauthor** (tiene CLI de verdad, pero hoy le faltan controles de maquetación). Detalle y motivos al final.

## Qué se construyó

| Herramienta | Versión | Dónde está | Tamaño en disco |
|---|---|---|---|
| tsMuxer (fork teaching-droid) | 4.0.0, commit 6c8fda1 (20/11/2026), binario CLI | `~/projects/photostory-tools/tsMuxer/bin/tsMuxeR` | 72 MB el árbol (el binario, 8 MB) |
| bdmvauthor | 0.1.133, commit e8b9f0d (11/10/2026), GUI + CLI | `~/projects/photostory-tools/bdmvauthor/build/` (`bdmvauthor-cli`, `bdmvauthor`, `tsmuxer` y `mkisofs` propios) | 41 MB |
| OpenBDAuth | 1.40.1 (01/12/2026), Python | `~/projects/photostory-tools/OpenBDAuth/` + entorno `obda-venv-lite/` (solo Pillow) | 9 MB + 21 MB |
| tsMuxer original 2.7.0 (binario oficial, SHA-256 comprobado) | solo para comparar | `~/projects/photostory-tools/tsmuxer-2.7.0-upstream/` | 13 MB |

Paquetes del sistema que faltan: **ninguno obligatorio**. Opcional: `sudo pacman -S qt6-tools` (sin él no compila la interfaz gráfica de tsMuxer; la compilamos con `-DTSMUXER_GUI=OFF`, que es lo que necesitamos). Para montar las ISO sin sudo se usa `udisksctl` (ya instalado).

## Comparativa

| | tsMuxer (fork) | bdmvauthor | OpenBDAuth |
|---|---|---|---|
| ¿Compila/instala en Arch? | Sí, CMake + Ninja, ~1 min. La GUI pide `qt6-tools` | Sí a la primera, CMake + Ninja (109 pasos, unos minutos) con Qt6, OpenSSL y FreeType del sistema | Sí: Python 3.12 + Pillow (PySide6 solo hace falta para la GUI; el export sin ventana va sin él) |
| Esfuerzo | Mínimo | Bajo | Bajo, pero hubo que escribir un script de Python que use su modelo interno |
| Menús HDMV | No | Sí (IG), varios menús | Sí (IG), varias páginas por menú, fondos propios |
| Menú principal con «Play all» | No | **Sí, bien**: «Play all» reproduce Viaje y luego Boda | Parcial: «Play all» y «Viaje» son el mismo salto (Viaje → Boda al acabar). No hay «reproducir todo» aparte sin duplicar el vídeo |
| Un botón por título | No | Sí (por defecto, con miniatura si se quiere) | Sí |
| Submenú de capítulos | No | Sí, 7 botones de texto | Sí, con **miniaturas** (imagen de fondo compuesta por nosotros + botones de línea encima) |
| Miniaturas | No | Solo en los botones de título del menú principal, por CLI. En el submenú de capítulos no se pudo por CLI | Sí, donde queramos (fondo propio) |
| Submenú de audio | No | Sí, 4 botones (título × pista) + «Back» automático | Sí, 4 botones + «Back» |
| Capítulos cada 15 s | `--custom-chapters` | `--chapters-manual 15,30,45` (ver fallo 3) | Lista de capítulos en el proyecto |
| Varias pistas de audio | Sí (2 AC3 por título) | Sí | Sí |
| Varios títulos | Sí, uno por ejecución con `--mplsOffset/--m2tsOffset` (sin menú) | Sí | Sí |
| ISO UDF 2.50 | Sí (`--bdmv-to-iso` o salida `.iso`) | Sí (su `udf25mkiso`) | Sí (motor UDF propio) |
| Automatización | **CLI + fichero `.meta` + `--json`** para listar | **CLI muy completa** (`bdmvauthor-cli`); el proyecto `.bdmvproject` solo lo abre la GUI | **Sin CLI**, pero el proyecto es JSON y su modelo en Python se puede usar sin ventana (ver abajo) |
| Probado en hardware | Muy usado en general | No (autor: «experimental») | **Sí**: Sony UBP-X700, BDP-S4200, PS3, Panasonic DMP-BDT111EG; grabación en BD-RE en Windows/macOS |
| Simulador de menús | No | No | **Sí**, y funciona sin ventana con ISO en Linux |
| Licencia | Apache-2.0 | Apache-2.0 | Apache-2.0 + Commons Clause (no se puede vender). Para uso personal, sin problema |
| Mantenimiento | Activo (último push 20/11/2026, 59 estrellas, 16 incidencias abiertas) | Un solo autor, muy nuevo (1 estrella); último push 12/10/2026, hace 7 semanas | Un solo autor, muy activo (último push 01/12/2026), 2 estrellas, documentación en alemán |

## Cómo se probó (sin hardware)

Todos los pasos están en scripts de `bluray/`. Lo comprobado en los tres discos:

1. **Estructura BDMV** (`verify_disc.sh`): `index.bdmv`, `MovieObject.bdmv`, `PLAYLIST`, `CLIPINF`, `STREAM`. La ISO se monta con `udisksctl` sin sudo.
2. **libbluray** (`bd_info`, `bd_list_titles`): lo detecta como Blu-ray HDMV, 0 títulos BD-J, «Top menu supported: yes». Las listas de reproducción de menú aparecen con `IG:1` (hay flujo de gráficos interactivos).
3. **mpv bd://** (`--vo=null --ao=null`): abre la ISO, lista los títulos, las 2 pistas de audio AC3 por título y los capítulos (4 en Viaje, 3 en Boda). mpv no muestra los menús HDMV, así que **esto no prueba la navegación**.
4. **Volumen UDF**: los tres ISO llevan UDF 2.50 (marca `*OSTA UDF Compliant` con revisión 0x0250).
5. **Simulador de OpenBDAuth** (`tools/simulate_disc.py`), que funciona sin ventana y acepta ISO. Lo usamos con los discos de las tres herramientas. Resultado final: OpenBDAuth 0 errores y 0 avisos; bdmvauthor ver fallo 6.
6. **Pulsar todos los botones** (`simulate_clicks.py`, usa el simulador): recorre todas las páginas y dice qué arranca cada botón. En los dos discos con menú, cada botón de capítulo arranca su título en su marca (marcas 0 a 3 en Viaje, 0 a 2 en Boda), cada botón de audio deja la pista elegida (PSR1 = 1 o 2) y el título arranca con ella.
7. **Revisión visual de los menús** (`render_menu_pages.py`): pinta cada página del menú leyendo el flujo IG del disco terminado. Las capturas salieron como se esperaba (miniaturas con su línea de selección en OpenBDAuth; lista de botones en bdmvauthor).

**No se pudo verificar:** cómo se ve y navega en un reproductor real, el comportamiento tras acabar un título en hardware, ni la grabación en BD-RE. El simulador sigue el estándar y libbluray, pero un reproductor estricto puede decidir otra cosa.

## Comandos de codificación que funcionaron

Script completo: `encode_bd.sh`. Resumen: x264 vía ffmpeg, High@4.1, 1080p a 24000/1001, GOP cerrado de 24, VBV 30 Mbit de buffer y 25 Mbps de máximo (límite del estándar 40 Mbps), `bluray-compat=1`, AUD y `nal-hrd=vbr`; audio AC3 48 kHz estéreo 384 kbps, un fichero por pista.

```
ffmpeg -i in.mkv -map 0:v:0 -an -vf "scale=1920:1080:flags=lanczos,fps=24000/1001,format=yuv420p,setsar=1" \
  -c:v libx264 -preset medium -profile:v high -level:v 4.1 -b:v 15M \
  -x264-params "bluray-compat=1:level=4.1:vbv-maxrate=25000:vbv-bufsize=30000:keyint=24:min-keyint=1:open-gop=0:bframes=3:ref=4:slices=4:nal-hrd=vbr:aud=1:colorprim=bt709:transfer=bt709:colormatrix=bt709:fullrange=off" \
  -f h264 viaje.264
ffmpeg -i in.mkv -map 0:a:N -vn -c:a ac3 -b:a 384k -ar 48000 -ac 2 -f ac3 viaje_aN.ac3
```

OpenBDAuth usó esas pistas tal cual; bdmvauthor hizo su propia codificación desde el MKV de origen ( con bitrate automático hasta 40 Mbps: el título «Viaje» salió de 184 MB frente a 124 MB con nuestro codificado).

## Qué se consiguió con cada herramienta

### tsMuxer (fork)

- `tsmuxer/build_disc.sh`: dos ejecuciones con un `.meta` (`MUXOPT --blu-ray --custom-chapters=… --label=…`; pistas `V_MPEG4/ISO/AVC` y `A_AC3`), la segunda con `--mplsOffset=1 --m2tsOffset=1` para añadir Boda a la misma carpeta, y `--bdmv-to-iso` para la ISO.
- Resultado: 2 listas de reproducción (4 y 3 capítulos, 2 audios cada una), `index.bdmv` con un solo título. **Sin menú**: el reproductor arranca Viaje y no hay forma de llegar a Boda salvo por la lista de títulos del propio reproductor.
- Muxado limpio: sin paquetes corruptos en mpv.
- Trampa: `--bdmv-to-iso` quiere la carpeta `BDMV` (no la carpeta que la contiene); si no, la ISO queda con una carpeta extra y libbluray no la reconoce.

### bdmvauthor

- `bdmvauthor/build_disc.sh`: una sola llamada a `bdmvauthor-cli` con ~40 argumentos. Tarda unos 23 s (codifica todo con 20 hilos). Salida: 8 clips y 5 listas de reproducción (3 menús + 2 títulos).
- Menú principal: «Play all», «Chapters», «Audio» y los dos botones de título como **miniaturas**. «Play all» encadena Viaje y Boda correctamente.
- Capítulos: 7 botones de texto («Viaje 1…4», «Boda 1…3») + «Back» automático. Audio: «Viaje: Musica», «Viaje: Original», «Boda: Musica», «Boda: Original» + «Back»; marcan la pista elegida con un indicador amarillo.
- **Fallos y límites encontrados:**
  1. Los botones por título que crea por defecto se colocan desde el mismo origen que los botones añadidos (`--title-button`, `--menu-link`): se **superponen** y el simulador avisa de botones inalcanzables con las flechas. Solución: moverlos con `--button-style N --button-y …`.
  2. `--button-style N` (posición, tamaño, imagen) solo funciona sobre los botones por título del menú principal. En los submenús los botones salen en columna y **no se pueden colocar ni poner miniaturas por CLI**. En la GUI sí.
  3. `--chapters-every 15s` añade un capítulo justo al final del título (a los 60 s o 45 s). Con `--chapters-manual 15,30,45` queda bien.
  4. Los proyectos `.bdmvproject` (JSON) solo se abren desde la GUI: **no hay `--project` en el CLI**. La librería del núcleo (`libbdmvauthor_core.a`) sí lo permitiría con un parche pequeño, pero habría que mantener un fork.
  5. Cada menú genera su propio clip de vídeo de ~30 s (16 MB por menú aunque sea un fondo fijo).
  6. En el menú de audio el simulador avisa de flechas que apuntan a un botón inexistente (65535): son los botones indicadores de «pista elegida», que no se navegan; es cosmético.
  7. Tras acabar un título suelto, el simulador de OpenBDAuth lo marca como «Sackgasse» (`JumpTitle(0)`: dice que el título 0 no existe). En libbluray el título 0 es el menú principal y `bd_info` dice «Top menu supported: yes», así que **probablemente es una limitación del simulador**, pero solo un reproductor real lo confirma.

### OpenBDAuth

- No tiene CLI ni script de exportación. Lo que sí tiene: un modelo de proyecto en Python (`core/disc_model.py`, JSON «bdauthmax-disc-graph» versión 2), un adaptador (`core/disc_adapter.py`) y `modules/disc_export.py`. Con eso hicimos:
  - `openbdauth/make_project.py`: construye el proyecto con sus clases (películas, pistas, capítulos, menús, botones, fondos) y lo guarda en JSON (`openbdauth/example_project.json` es el resultado, 12 KB).
  - `openbdauth/export_project.py`: carga el JSON y exporta carpeta BDMV o ISO **sin ventana**.
  - Funciona con un entorno de solo Pillow (21 MB); no hace falta PySide6.
- Menús: principal con 5 botones de texto (PLAY ALL, VIAJE, BODA, CHAPTERS, AUDIO), capítulos con **miniaturas reales** (compuestas por nosotros en la imagen de fondo; los botones son líneas que se iluminan al seleccionar) y audio con 4 botones. Todo se coloca por coordenadas.
- Solo ve el vídeo ya codificado: usa nuestros `.264` y `.ac3` tal cual.
- **Fallos y límites encontrados:**
  1. **Choca con el tsMuxeR del fork 4.0.0**: OpenBDAuth escribe `--demux --blu-ray` en el `.meta` de los clips de menú y el fork lo rechaza («give one of --demux and --blu-ray»). OpenBDAuth lo captura y usa su plan B con ffmpeg: el disco sale bien (simulador 0 errores, ffmpeg sin errores en los clips), solo se ve el aviso en la consola. Con el tsMuxeR 2.7.0 original no hay aviso, **pero mpv muestra cientos de «Packet corrupt» al reproducir el título** (el fork 4.0.0 sale limpio). Conviene quitar `--demux` en esa línea de `modules/menu_author.py` (un parche de una palabra) y usar el fork.
  2. «Play all» no es un objeto aparte: se hace con «fin de película → siguiente película», así que el botón de Viaje también continúa en Boda. Para separarlo habría que duplicar el vídeo en el disco.
  3. `add_menu()` crea un botón BACK por defecto; si colocamos los nuestros hay que vaciar la lista (se vio como una línea suelta en la captura).
  4. Los temporales del menú van a `/tmp` (poco volumen).
  5. La API interna no está documentada ni es estable (comentarios y mensajes en alemán). Cada versión nueva puede romper el script: hay que **fijar la versión** y repetir el disco de prueba al actualizar.
  6. Menús por página con una «página 0 invisible» de arranque: el simulador la lista como botón que «no hace nada». Es por diseño.

## Recomendación

**Integrar OpenBDAuth** como herramienta de menús:

- Es la única con pruebas en hardware (4 reproductores, grabación en BD-RE), y eso pesa más que la comodidad de la línea de comandos: es la parte de más riesgo.
- Su filosofía encaja con la nuestra: el fondo del menú lo hacemos nosotros (fondo animado, miniaturas, tema) y la herramienta solo coloca botones, páginas y los saltos. Con bdmvauthor por CLI no pudimos poner miniaturas en capítulos.
- Tiene simulador y funciona sin ventana, útil para una prueba automática antes de grabar.
- Cómo conectarlo: nuestro programa (.NET) genera el JSON del proyecto (títulos, `.264`, `.ac3`, capítulos, imágenes de fondo y posiciones de los botones) y lanza `python export_project.py` con el entorno de Pillow; después ejecuta `simulate_disc.py` y mira el código de salida. Pasos de integración: fijar la versión de OpenBDAuth, parchar la línea `--demux`, y añadir al disco de prueba un test que falle si cambia el esquema.
- Licencia: la Commons Clause solo molesta si algún día Muninn se vende; para uso personal no hay problema. Si eso cambiara, el plan B no tiene esa restricción.

**Plan B: bdmvauthor.** Tiene la CLI más completa (menús, submenús, «Play all» correcto, miniaturas en el menú principal) y licencia Apache-2.0 limpia. Antes de usarlo habría que parchar el CLI (`--project` para cargar `.bdmvproject`, o colocar botones en submenús) y probarlo en un reproductor real. Es el más nuevo (0.1.x) y está declarado experimental.

**Plan C:** generador propio de menús HDMV usando el código de OpenBDAuth (IG, RLE, MovieObject) como referencia.

**tsMuxer (fork):** se queda como muxer. Es lo que ya usan los otros dos por dentro, y salió el más limpio en las pruebas.

## Siguiente paso con hardware

Grabar en BD-RE (o probar con un reproductor de red) las ISO de OpenBDAuth y de bdmvauthor y mirar: arranque del menú, flechas, botón de capítulos, cambio de pista de audio y qué pasa al acabar un título (¿vuelve al menú?). Es lo único que decide de verdad.

## Cómo reproducirlo

```
cd ~/projects/photostory/bluray
./build_all.sh                 # fuentes sintéticas, los tres discos y las comprobaciones
./verify_disc.sh <iso>         # estructura + bd_info + mpv
python3 simulate_clicks.py ~/projects/photostory-tools/OpenBDAuth <iso>
python3 render_menu_pages.py ~/projects/photostory-tools/OpenBDAuth <iso> <carpeta-de-png>
```

Todo lo generado (fuentes, ISO, carpetas de trabajo) va a `~/projects/photostory-tools/work/` y no entra en el repositorio (`.gitignore`).

## Integración en Muninn (01/12/2026)

`muninn disc <proyectos…> --out disc.iso` (ver `README.md`) ya usa la recomendación: OpenBDAuth manejado con un proyecto JSON generado desde C# (`src/Muninn.Disc`) y el fork de tsMuxer.

- **Parche `--demux`:** se aplica solo, de forma idempotente, a la copia local de OpenBDAuth (`modules/menu_author.py`).
- **«Reproducir todo»:** OpenBDAuth no tiene un «reproducir todo» aparte. Solución: un título más, `play_all`, sin vídeo propio, cuya lista escribe `openbdauth/play_all.py` con un PlayItem por película sobre los mismos clips. Cada película está una sola vez en el disco. Si las películas tienen formatos de vídeo distintos, el título reproduce sus listas una detrás de otra. `simulate_chain.py` lo comprueba: `btn1: pl3[00000 00003] > menu`. (Hasta la 1.2.0, las películas 1 a n-1 se guardaban dos veces.)
- **Audio:** pista 1 = mezcla completa (con música), pista 2 = solo sonido original. En OpenBDAuth el botón de audio fija la pista (PSR1) y vuelve al menú, así que la página «Audio» es una lista de opciones válida para todas las películas, no una fila por película.
- **Menús:** el fondo de cada página se dibuja en C# (Skia) y los botones son formas de resalte (triángulo o línea) colocadas encima, como recomienda OpenBDAuth; los textos van en el fondo, en español.
- **Comprobaciones automáticas:** simulador (0 errores), recorrido de todos los botones (`simulate_clicks.py`) y reproducción hasta el final de cada título (`simulate_chain.py`). Siguen sin probarse en un reproductor real.

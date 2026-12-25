# Ultra HD Blu-ray (4K) en Muninn

Fecha: 01/12/2026. Decisión del dueño: el disco objetivo es UHD BD, con el Blu-ray 1080p actual como opción. **Nada de esto se ha probado en un reproductor real** (ni PS5/Xbox): solo libbluray, mpv, el simulador de OpenBDAuth y las comprobaciones de estructura propias.

## Resumen

- `muninn disc ... --format uhd` genera una ISO UHD sin cifrar: 2160p HEVC Main 10, SDR BT.709, AC-3 (2 pistas), **con menús HDMV** (Reproducir todo, una entrada por película, capítulos con miniaturas, audio).
- OpenBDAuth 1.40.1 **no** sabe hacer UHD (solo versión 0200 y H.264; su `docs/plaene/uhd.md` es un plan sin implementar). El fork de tsMuxer 4.0.0 **sí** (`--blu-ray-v3`). Solución: tsMuxer escribe las películas en versión 0300 y `bluray/openbdauth/uhd_patch.py` (parche en tiempo de ejecución, sin tocar la carpeta de OpenBDAuth) convierte lo que escribe OpenBDAuth para los menús.
- Predeterminado: **`bd`** (1080p). Motivo: los menús UHD pasan simulador, libbluray y mpv, pero ningún reproductor físico los ha visto; el 1080p tiene tras de sí las pruebas en hardware de OpenBDAuth. Cuando se pruebe en el reproductor de Pedro, cambiar el valor por defecto es una línea (`DiscCommand.cs`).

## Restricciones que importan

| Tema | Valor | Fuente |
|---|---|---|
| Vídeo | HEVC Main 10, nivel 5.1 tier alto, 3840x2160 (también 1920x1080) progresivo, 4:2:0 10 bits | Wikipedia (HEVC, 3840x2160, hasta 60p); doc de x265 `--uhd-bd`; avisos de `warnDiscVideo` de tsMuxer |
| Imágenes por segundo | 23,976 / 24 / 25 / 29,97 / 50 / 59,94 progresivas. A diferencia del BD 1080, 25 y 29,97 son progresivas (sin falso entrelazado) y 50/59,94 existen (no se reducen a la mitad) | `warnDiscVideo` en `tsMuxer.cpp` del fork; AVS Forum (24/25/50/60) |
| Color | HDR10 (BT.2020, PQ) es obligatorio para los reproductores; SDR también existe (el fork marca el disco SDR en `index.bdmv`, byte 0x96 = 1, y en las listas de reproducción: tipo dinámico 0) | fork tsMuxer (`blurayHelper.cpp`, `composeUHD_metadata`); Wikipedia no dice nada del SDR |
| Tasa de lectura del flujo de transporte | 109 Mbit/s en discos de 66/100 GB; 127,9 en la zona alta de los grandes; 81,7 en 50 GB; 64 en la zona interior de 50 GB. Vídeo de disco comercial hasta ~100 Mbit/s | `docs/DISC_AUTHORING.md` del fork (libro blanco BD-ROM v3); Wikipedia (72/92 y 92/123/144 Mbit/s, fuentes distintas discrepan); FlatpanelsHD (100 Mbit/s de vídeo) |
| Medios | BD-50 (2 capas), BD-66 (3 capas), BD-100 (4 capas, BDXL). Muchos reproductores no leen BD-R XL grabados | Wikipedia; `DISC_AUTHORING.md` del fork |
| Audio | Mismo conjunto que BD (LPCM, AC-3, E-AC-3, TrueHD, DTS, DTS-HD). AC-3 vale | `USAGE.md` del fork (`--blu-ray`) |
| Menús | HDMV (IG) o BD-J permitidos. El gráfico IG sigue siendo 1920x1080 y el reproductor lo escala sobre el vídeo 4K | Wikipedia; plan de OpenBDAuth |
| Cifrado | Los discos comerciales usan AACS 2.x. **Los discos sin cifrar** se leen en varios reproductores, pero hay informes que dicen que algunos solo reproducen 4K desde un BD-R si la estructura es válida, y que el BD-R XL falla a menudo | foros (VideoHelp, AVS, redfox): anecdótico, hay que probarlo |
| Ficheros | `index.bdmv` `INDX0300` + 36 bytes de datos de extensión UHD; `MovieObject.bdmv` `MOBJ0300`; `.mpls` `MPLS0300` (vídeo tipo 0x24 = HEVC, formato 8 = 2160p, byte de rango dinámico/color; bloque de extensión id 3/5); `.clpi` `HDMV0300` | volcado de los ficheros que escribe el fork + `blurayHelper.cpp` |

### Decisión de color: SDR BT.709 en 10 bits (no HDR10, no BT.2020)

El material de Muninn es SDR BT.709 (fotos y vídeos normalizados por ffmpeg). Se codifica **Main 10 con la etiqueta BT.709** (VUI primarios/transferencia/matriz bt709, rango limitado) y el disco queda marcado SDR. Razones:

1. No hay conversión de color: el 1080p y el 4K se ven igual, sin riesgo de colores falsos por una matriz mal aplicada.
2. Marcar BT.2020/PQ un contenido SDR (o `--hdr10-override` de tsMuxer) haría que el televisor cambiara a modo HDR con la imagen codificada en SDR: se ve apagada. El propio fork lo avisa.
3. Hay discos UHD comerciales SDR y los reproductores los aceptan; el fork marca el flag SDR expresamente para este caso.
4. HDR10 de verdad exigiría fuentes HDR y metadatos de mastering (que el material de prueba no tiene) y menús con brillo calibrado (aún sin resolver en el plan de OpenBDAuth).

Si un reproductor real rechazara BT.709 en UHD, el plan B es convertir a BT.2020 SDR (`zscale` primarios 2020, mismo gamma) y poner `colorprim=bt2020`; son dos líneas en `UhdEncoding.cs` y el valor `0x02` del byte de color en `uhd_patch.py`. **Pendiente de probar en hardware.**

### Codificación (x265)

`ffmpeg -c:v libx265 -profile:v main10 -crf 17 -x265-params uhd-bd=1:level-idc=5.1:high-tier=1:vbv-maxrate=60000:vbv-bufsize=60000:keyint=<fps>:min-keyint=1:open-gop=0:aud=1:repeat-headers=1:hrd=1:colorprim=bt709:transfer=bt709:colormatrix=bt709:range=limited` y `format=yuv420p10le`. GOP cerrado de 1 s, AUD, cabeceras repetidas, HRD.

- Tope de vídeo 60 Mbit/s (por defecto; `--uhd-max-rate`): con audio y sobrecarga del transporte queda bajo los 64 Mbit/s de la zona interior de un BD-50. Para 66/100 GB se puede subir hasta ~100.
- tsMuxer recibe `--maxbitrate` (81,7 Mbit/s para BD-25/50; 109 para 66/100): sin él, el primer ensayo avisó de 220 Mbit/s de pico y 10 % de paquetes por encima del límite.
- Se usa x265 por software: los codificadores por hardware (`hevc_nvenc`, `hevc_vaapi` existen aquí) no garantizan las reglas de `--uhd-bd`. El render intermedio sí va por NVENC.

## Qué funciona y qué no

| | Resultado |
|---|---|
| tsMuxer UHD (HEVC, 2 pistas AC-3, capítulos) | Sí: `INDX/MOBJ/MPLS/HDMV 0300`, marcado SDR |
| OpenBDAuth UHD sin parche | No (0200 y H.264) |
| OpenBDAuth + `uhd_patch.py` | Sí: 3 menús con fondo HEVC 2160p, IG 1080, 2 películas + cadena «Reproducir todo» |
| Simulador de OpenBDAuth (lee 0300) | 0 errores, 0 avisos; botones: capítulos arrancan en su marca, audio fija PSR1; cadenas `btn1: pl3[00000 00003] > menu`, `btn2: pl1[00000] > menu`, `btn3: pl2[00003] > menu` |
| libbluray 1.5.1 (`bd_info`) | Blu-ray detectado, menú principal soportado, 3 títulos HDMV, 0 BD-J |
| mpv `bd://` | hevc Main 10 3840x2160 25 fps, 2 audios AC-3, 4 capítulos |
| tsMuxer lee la ISO | Todos los títulos «SDR» |
| Menús HDMV en UHD | **Sí con estas herramientas** (con el parche). Lo que falta es verlo en un reproductor real: IG sobre vídeo 4K SDR |
| Plan B (generador propio de IG) | No hace falta. Estimación si el parche fallase en hardware: 3-5 días de persona, unas horas de agente, tomando `modules/igs` de OpenBDAuth como referencia |

## Velocidades medidas (máquina de desarrollo)

- Render 2160p (Electron/WebGL2, NVENC intermedio): **21-23 fps** (el 1080p daba ~109 fps).
- x265 `medium` 2160p con 20 hilos: **~7 fps** (814 fotogramas en 118-132 s, ~0,28x tiempo real). La película de 32 s sale a 22,9 Mbit/s de media (93 MB).
- Fondos de menú HEVC: ~25 s por menú (3 menús).
- Película de 5 minutos: ~18 min de x265 + ~6 min de render.

## Archivos del repositorio

- `src/Muninn.Disc/UhdEncoding.cs`: mapa de imágenes por segundo, parámetros x265, argumentos de ffmpeg.
- `src/Muninn.Disc/DiscSizing.cs`: medios (BD-25/50, UHD 25/50/66/100), estimación y avisos.
- `src/Muninn.Disc/UhdVerification.cs` + `bluray/openbdauth/uhd_patch.py` (`verify_bdmv`): versión de todos los ficheros de control, `ffprobe` de cada `.m2ts` (HEVC Main 10 3840x2160), flag SDR.
- `bluray/openbdauth/uhd_patch.py`: parche en tiempo de ejecución (`MUNINN_UHD=1`), con pruebas en `bluray/test_uhd_patch.py`.

## Riesgos abiertos

1. Reproductor real: ¿acepta el BDMV sin AACS en BD-R/BD-RE? ¿BT.709 en UHD? ¿IG 1080 sobre vídeo 4K? PS5 y Xbox no tienen documentación fiable para discos grabados (no se encontró nada).
2. El byte 0x94 de `index.bdmv` (clase de disco 66/100 GB y 109 Mbit/s) lo escribe el fork siempre igual en 4K, también en un BD-50; no se ha podido contrastar con la especificación (de pago).
3. BD-R XL (66/100 GB): muchos reproductores no los leen. Mantener el disco bajo ~46 GB.
4. El bloque de extensión del `.mpls` (id 3/5) se ha copiado de lo que escribe el fork para SDR; no hay especificación pública que lo confirme.

## Fuentes

- Wikipedia, Ultra HD Blu-ray: https://en.wikipedia.org/wiki/Ultra_HD_Blu-ray
- x265, `--uhd-bd`, `--high-tier`, `--level-idc`, `--vbv-maxrate`: https://x265.readthedocs.io/en/master/cli.html
- AVS Forum, Ultra HD Blu-ray spec at CES 2015: https://www.avsforum.com/threads/ultra-hd-blu-ray-spec-at-ces-2015.1842273/
- FlatpanelsHD, Ultra HD Blu-ray review: https://www.flatpanelshd.com/review.php?subaction=showfull&id=1463743719
- Doom9, x265 HEW (UHD BD: Main 10 5.1 tier alto, ~100 Mbit/s): https://forum.doom9.org/showthread.php?t=168814&page=359
- Foros sobre discos UHD sin cifrar y BD-R XL: https://www.avsforum.com/threads/uhd-blu-ray-disc-in-bdxl-drive-test-request.2293498/page-25 y https://forum.redfox.bz/threads/are-there-any-standalone-players-that-can-play-bd-re-xl.76605/
- Fork de tsMuxer (teaching-droid), `docs/DISC_AUTHORING.md`, `docs/USAGE.md`, `tsMuxer.cpp`, `blurayHelper.cpp`: `~/projects/photostory-tools/tsMuxer`
- OpenBDAuth `docs/plaene/uhd.md` (plan UHD sin implementar): `~/projects/photostory-tools/OpenBDAuth`

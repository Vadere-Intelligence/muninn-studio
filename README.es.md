<p align="center">
  <img src="docs/brand/svg/horizontal-oscuro.svg" alt="Muninn" width="420">
</p>

<p align="center"><strong>Convierte fotos, vídeos y música en una película terminada o en un Blu-ray con menús. Gratis, local, sin cuenta.</strong></p>

<p align="center">
  <a href="../../releases/latest"><strong>Descargar</strong></a> ·
  <a href="#instalación">Instalación</a> ·
  <a href="docs/DEVELOPMENT.md">Guía para desarrolladores</a> ·
  <a href="CONTRIBUTING.md">Contribuir</a> ·
  <a href="README.md">English</a>
</p>

<p align="center">
  <img src="docs/media/hero.gif" alt="Fragmento de una película hecha con Muninn: fundidos, una cortinilla en forma de corazón y un movimiento lento de cámara sobre un paisaje" width="560">
</p>

<p align="center"><sub>Fotos de colaboradores de Wikimedia Commons; el fragmento tiene licencia CC BY-SA 4.0. <a href="docs/media/CREDITS.md">Créditos de las imágenes</a>.</sub></p>

Muninn toma una carpeta de fotos y vídeos y unas cuantas canciones, y monta una película: cortes al ritmo de la música, movimientos Ken Burns que apuntan a las caras, transiciones elegidas según el ritmo y una diapositiva de apertura con el lugar y la fecha. Después puedes retocar cada escena o exportar tal cual: un MP4, o un disco Blu-ray, UHD Blu-ray, DVD o AVCHD con menús de verdad. El análisis se hace en tu ordenador. No se sube nada.

Funciona en Linux, Windows y macOS, y se publica bajo la GPL-3.0-or-later.

El nombre viene del cuervo de la memoria de Odín.

## Qué hace

**Películas**

- Montaje con un clic a partir de una carpeta y música: cortes al pulso, transiciones según el tempo (más de 120 de la colección `gl-transitions` y estilos 3D y de fundido propios), una semilla para volver a sortear el resultado y fijar las escenas que te gustan.
- Las fotos borrosas, mal expuestas, las capturas de pantalla y los casi duplicados se dejan fuera, y Muninn explica el motivo de cada una. «¿Por qué esta foto?» funciona con las que se quedan.
- Movimientos Ken Burns que mantienen las caras en cuadro; admite panorámicas, fotos de 360°, RAW y HEIC.
- Dos fotos verticales hechas juntas comparten escena, una al lado de la otra, en una película apaisada (el encuadre mantiene las caras en cada mitad); se pueden separar, juntar e intercambiar.
- Fotos en movimiento (Samsung, Google Pixel, Live Photos del iPhone): cada escena puede quedarse en foto, reproducir su clip corto o reproducirlo y quedarse luego en la foto; la película tiene una opción para todas.
- Guion gráfico y línea de tiempo multipista, vista previa idéntica a la exportación, deshacer y rehacer, proyectos guardados en JSON legible.
- Capa de texto con 24 plantillas, rótulos, créditos, un mapa animado del viaje sin conexión y subtítulos a partir de la voz.
- Cuatro pistas de audio (música, sonido original, voz, efectos) con atenuación automática, grabadora de locución, voces sin conexión, reducción de ruido y sonoridad EBU R128.
- Formatos 16:9, 9:16, 1:1, 4:5, 4:3 y 21:9; exportación hasta 8K y HDR10; perfiles HEVC, YouTube y GIF.

**Discos**

- Blu-ray 1080, **UHD Blu-ray 4K**, DVD y AVCHD, varias películas por disco, capítulos y dos pistas de audio.
- Ocho plantillas de menú con vista previa, fondos en movimiento y música de menú, y un simulador de mando a distancia.
- Etiqueta del disco y carátula de la caja para imprimir; grabación desde la aplicación (Linux, Windows y macOS), con comprobación del resultado.

**Edición de fotos e IA**

- Color y tono, 46 efectos de un clic, marcos, pegatinas, recorte, ojos rojos, igualar tonos entre fotos.
- Modelos en el propio equipo: ampliar, restaurar caras, colorear fotos antiguas, estilos artísticos, borrar objetos (LaMa, con un motor opcional de Stable Diffusion), búsqueda por contenido y agrupación de caras con los nombres que les pongas.
- Una biblioteca de las carpetas que vigilas, con estrellas, etiquetas, álbumes y álbumes inteligentes.

**Herramientas de vídeo**

- Velocidad de 0,25x a 16x, cámara lenta con IA, marcha atrás, estabilización, reducción de ruido, croma, máscaras y seguimiento de objetos.
- Borrar una persona u objeto de un clip, con un paquete opcional (véase [Descargas opcionales](#descargas-opcionales)).

**Privacidad**

- Todo se analiza y se renderiza en tu equipo. Sin cuenta, sin telemetría, sin comprobar actualizaciones por su cuenta, sin créditos de nube.
- El único uso de red es opcional: los modelos de IA, cuando decides descargarlos, y las teselas de mapa detallado de OpenStreetMap, si las activas en una película.

## Descarga

Elige el instalador de tu sistema en la [última versión](../../releases/latest):

| Sistema | Archivo |
|---|---|
| Linux (x86-64) | `Muninn-<versión>-x86_64.AppImage` |
| Windows 10 u 11 (x64) | `Muninn-<versión>-win-x64.exe` |
| macOS 14 o posterior, Apple Silicon | `Muninn-<versión>-mac-arm64.dmg` |

No hay versión para Mac con procesador Intel: el motor de IA que usa Muninn (ONNX Runtime 1.30) ya no se publica para ellos.

Cada versión incluye las sumas SHA-256 en `SHA256SUMS`. Los instaladores **no están firmados** todavía, así que tu sistema avisará la primera vez (más abajo).

## Instalación

### Linux

```bash
chmod +x Muninn-*.AppImage
./Muninn-*.AppImage
```

Si el AppImage no arranca, instala FUSE 2 (`libfuse2` en Debian y Ubuntu, `fuse2` en Arch) o ejecútalo con `--appimage-extract-and-run`. La versión de Linux no incluye ffmpeg: instala `ffmpeg` (con libx264, libx265 y vid.stab) desde tu distribución. Para fotos HEIC necesitas `libheif` (`heif-convert`); para DVD, `dvdauthor` y `xorriso` o `genisoimage`; para grabar, `growisofs` o `xorriso`. La pantalla del primer arranque indica qué falta y el comando que lo arregla.

En el primer arranque Muninn te ofrece añadirse al menú de aplicaciones. Cada AppImage nuevo actualiza ese lanzador y su icono la primera vez que lo abres. Si el dock sigue mostrando un icono antiguo, desancla Muninn, cierra la sesión, vuelve a entrar y ánclalo otra vez. Si no basta, refresca la caché de iconos y vuelve a iniciar sesión:

```bash
touch ~/.local/share/icons/hicolor
[ -f ~/.local/share/icons/hicolor/icon-theme.cache ] && gtk-update-icon-cache -f -t ~/.local/share/icons/hicolor   # GNOME, Xfce, Cinnamon
rm -f ~/.cache/icon-cache.kcache && kbuildsycoca6 --noincremental                                                   # KDE Plasma 6
```

### Windows

Ejecuta el instalador. SmartScreen dirá que ha protegido tu equipo porque el archivo no está firmado: pulsa **Más información** y después **Ejecutar de todas formas**. Se instala para tu usuario y no pide permisos de administrador. ffmpeg, tsMuxeR, Piper, whisper.cpp y las herramientas de Blu-ray vienen dentro del instalador.

### macOS

Apple Silicon (M1 o posterior) y macOS 14 Sonoma o posterior. Abre el DMG y arrastra Muninn a Aplicaciones. La aplicación no tiene Apple Developer ID ni está notarizada, así que macOS la bloquea la primera vez:

1. Abre Muninn desde Aplicaciones. macOS dirá que no puede verificar al desarrollador: pulsa **Aceptar** (o **OK**).
2. Abre **Ajustes del Sistema** y entra en **Privacidad y seguridad**. Casi al final, junto al aviso sobre Muninn, pulsa **Abrir igualmente** y confirma con tu contraseña.
3. Vuelve a abrir Muninn y elige **Abrir**. A partir de ahí se abre con normalidad.

Si macOS dice que la aplicación «está dañada y no se puede abrir», o no aparece **Abrir igualmente**, quita la marca de cuarentena desde el Terminal y vuelve a abrirla:

```bash
xattr -dr com.apple.quarantine /Applications/Muninn.app
```

ffmpeg, tsMuxeR, whisper.cpp y las herramientas de Blu-ray vienen dentro del DMG. Las voces sin conexión (Piper) no están disponibles en macOS en esta versión.

## Requisitos del sistema

- Linux de 64 bits, Windows 10/11, o macOS 14 o posterior en Apple Silicon. Los instaladores pesan entre 300 y 450 MB.
- 8 GB de RAM son suficientes; 16 GB para bibliotecas grandes o 4K. Unos 10 GB libres en disco para cachés, más los modelos de IA si los descargas (unos 2 GB, 4 GB con el borrado de objetos de alta calidad).
- La GPU es opcional. Sin ella todo funciona, solo que más despacio.
  - Codificación de vídeo: NVIDIA NVENC y VAAPI (Intel, AMD) en Linux; NVENC, Intel QSV y AMD AMF en Windows; VideoToolbox en macOS. Muninn prueba cada codificador y vuelve a la CPU si falla. Los discos usan siempre los codificadores de CPU (x264, x265), que respetan las reglas del disco.
  - Modelos de IA: se ejecutan en la CPU por defecto. En Linux con una NVIDIA pueden usar CUDA (`MUNINN_CUDA_LIBS`). La versión de macOS usa el paquete de ONNX Runtime para CPU.
- Una grabadora de Blu-ray o DVD solo si quieres grabar discos. Siempre puedes crear una imagen ISO.

## Descargas opcionales

Nada de esto va dentro de los instaladores. Muninn arranca y hace películas sin ninguno; la pantalla del primer arranque y los Ajustes dicen qué añade cada uno.

**Dónde van las cosas.** Los modelos van en `<datos>/models` y los paquetes opcionales (voces, whisper.cpp, OpenBDAuth, GeoNames, el paquete de borrado en vídeo) en `<datos>/tools`, donde `<datos>` es:

| Sistema | `<datos>` | Caché |
|---|---|---|
| Linux | `$XDG_DATA_HOME/muninn` (por defecto `~/.local/share/muninn`) | `$XDG_CACHE_HOME/muninn` (por defecto `~/.cache/muninn`) |
| Windows | `%LOCALAPPDATA%\Muninn` | `%LOCALAPPDATA%\Muninn` |
| macOS | `~/Library/Application Support/Muninn` | `~/Library/Caches/Muninn` |

`MUNINN_MODELS` y `MUNINN_TOOLS` los sustituyen. Los scripts de instalación de `tools/` usan las mismas carpetas.

**Modelos de IA.** Abre **Ajustes, Modelos de IA** (o **Descargar modelos de IA** en la pantalla del primer arranque) para descargarlos desde la propia aplicación: detección y reconocimiento de caras, detección de voz, búsqueda por palabras, cámara lenta con IA, borrar objetos en fotos y descripciones de fotos para sugerir títulos. Cada archivo se comprueba con su SHA-256, una descarga interrumpida continúa donde se quedó y los archivos van a la carpeta de modelos de la aplicación. Licencias: MIT y Apache-2.0, salvo el borrado de objetos de alta calidad (Stable Diffusion 1.5, CreativeML OpenRAIL-M, 2,1 GB), que es una descarga aparte con su licencia indicada. La lista completa: [`tools/export-models/MODELS.md`](tools/export-models/MODELS.md).

Los modelos que exporta el propio Muninn (puntuación y etiquetas de las fotos, ritmo, ampliación, restauración de caras, coloreado y estilos artísticos) están alojados como archivos de la [versión `models-1`](https://github.com/Vadere-Intelligence/muninn-studio/releases/tag/models-1) y se descargan desde el mismo panel; cada archivo se comprueba con su SHA-256. Sin ellos la aplicación elige las fotos por fecha, usa una rejilla de ritmo fija y oculta esas herramientas. Si prefieres generarlos tú mismo necesitas una copia del repositorio, `bash`, `curl` y [`uv`](https://docs.astral.sh/uv/) (Linux o macOS; en Windows, Git Bash no está probado):

```bash
git clone <este repositorio> && cd <carpeta>
tools/export-models/setup_models.sh ~/muninn-tools
```

Después, en la aplicación, elige esa carpeta `models` (**Elegir carpeta** en la pantalla del primer arranque), o define `MUNINN_MODELS=~/muninn-tools/models` (o `MUNINN_TOOLS=~/muninn-tools`, de donde Muninn lee `models/` y `geonames/`). Un `export` solo llega a las aplicaciones abiertas desde ese terminal, no desde el Dock, el Finder ni el menú Inicio.

**Sonido y voz** (solo Linux): `tools/setup-audio.sh` (voces Piper, whisper.cpp, RNNoise) y `tools/setup-audio-library.sh` (unos 120 sonidos y canciones CC0 y CC BY, con créditos). En Windows el instalador ya trae Piper y whisper.cpp; los modelos de voz y de habla aún no tienen forma de descargarse en Windows ni en macOS.

**Paquetes con licencia propia**

| Paquete | Para qué | Licencia | Léelo |
|---|---|---|---|
| ProPainter (`tools/video-erase/setup.sh`) | Borrar objetos del vídeo | S-Lab License 1.0: **solo uso no comercial** | [`docs/VIDEO_ERASE.md`](docs/VIDEO_ERASE.md) |
| Stable Diffusion 1.5 inpainting (Ajustes, Modelos de IA; modo de alta calidad de borrar objetos en fotos) | Borrar objetos en fotos | CreativeML OpenRAIL-M: uso comercial permitido, con restricciones de uso | [`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md) |

Nunca se incluyen en los instaladores ni se descargan si no los pides. La interfaz marca los de uso no comercial. Si necesitas uso comercial, no los instales; el resto de Muninn no depende de ellos.

## Limitaciones conocidas

Muninn está en su primera versión. Lee [las notas de la versión](docs/releases/v1.0.0.md) para ver la lista completa y sincera. En resumen: los instaladores no están firmados, los discos se han comprobado con reproductores de software y simuladores pero no en muchos reproductores y grabadoras reales, y borrar objetos del vídeo funciona mejor con cámara fija.

## Compilar desde el código

Necesitas el SDK de .NET 10 y Node.js 26 con npm (la versión que usa la CI). `npm run app:dist` necesita además, en Windows, Python 3 con pip; en macOS, las herramientas de línea de órdenes de Xcode, cmake y Python 3 con pip. Descarga por su cuenta los programas que incluye (fijados y con su SHA-256 comprobado).

```bash
npm install
npm run build          # paquete del renderizador + dotnet build -c Release
npm test               # vitest (renderizador, app) + xUnit, sin las pruebas que necesitan los modelos de IA
npm run app:dev        # la aplicación con recarga en caliente
npm run app:dist       # instalador del sistema en el que estés, en out/dist/
```

Más en la [guía para desarrolladores](docs/DEVELOPMENT.md) (en inglés) y en [CONTRIBUTING.md](CONTRIBUTING.md).

## Comparación

Una mirada neutral a Muninn junto al programa comercial de presentaciones de fotos típico. «Típico» significa lo que suelen ofrecer estos productos; cada uno es distinto, así que comprueba el que uses.

| | Muninn | Software comercial típico de presentaciones |
|---|---|---|
| Precio y licencia | Gratis, GPL-3.0-or-later | Licencia de pago o suscripción |
| Plataformas | Linux, Windows, macOS | A menudo solo Windows |
| Cuenta o internet | No hacen falta | A menudo una cuenta; algunas funciones de IA usan la nube |
| Funciones de IA | En tu equipo, sin créditos ni límites | En el equipo o en la nube, a veces con créditos |
| Montaje automático | Al ritmo de la música, explica lo que deja fuera | Suele ser un asistente con menos explicaciones |
| Discos | Blu-ray, UHD Blu-ray 4K, DVD, AVCHD, con menús | Blu-ray 1080 y DVD son habituales |
| Archivos de proyecto | JSON legible | Propietarios |
| Código fuente | Abierto | Cerrado |
| Contenido incluido, plantillas, soporte | Poco (bibliotecas CC0 y CC BY que te descargas) | A menudo mucho, con soporte oficial |
| Madurez | Nuevo, primera versión | Años de versiones y pulido |

## Idiomas

La aplicación y los menús de disco están en inglés británico y en español de España, y siguen el idioma del sistema. En [docs/I18N.md](docs/I18N.md) se explica cómo añadir otro.

## Licencia

Copyright (C) 2026 Pedro Manso. Muninn es software libre bajo la **Licencia Pública General de GNU, versión 3 o (a tu elección) cualquier versión posterior**: véase [LICENSE](LICENSE). No tiene garantía.

La excepción son los ocho scripts de prueba de `bluray/` que cargan OpenBDAuth: tienen licencia MIT ([bluray/LICENSE-MIT.txt](bluray/LICENSE-MIT.txt)), porque la licencia de OpenBDAuth no encaja con la GPL.

Los componentes de terceros conservan sus licencias, que se listan con sus condiciones en [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). El mismo aviso se abre desde la aplicación, en Ajustes, Acerca de.

## Créditos

Escrito por Pedro Manso, de Vadere. Muninn se apoya en el trabajo de muchos proyectos: FFmpeg, ONNX Runtime, Electron, SkiaSharp, gl-transitions, OpenBDAuth, tsMuxeR, whisper.cpp, Piper, LibRaw y los autores de los modelos y las fuentes que figuran en los avisos. El cuervo y la marca están en [`docs/brand`](docs/brand).

# Extras opcionales que se instalan a mano

Muninn descarga con un botón sus modelos de IA y (en cuanto se publique el paquete `library-1`) la biblioteca de sonidos. Algunos extras todavía
no los puede descargar la app; esta página explica cómo instalarlos. Todo va a la **carpeta de herramientas** de Muninn, la misma que lee la app:

| Sistema | Carpeta de herramientas |
|---|---|
| Linux | `~/.local/share/muninn/tools` (o `$XDG_DATA_HOME/muninn/tools`) |
| macOS | `~/Library/Application Support/Muninn/tools` |
| Windows | `%LOCALAPPDATA%\Muninn\tools` |

Los scripts están en este repositorio. Descárgalos una vez:

```sh
git clone --depth 1 https://github.com/Vadere-Intelligence/muninn-studio.git
cd muninn-studio
```

Cada script descarga versiones fijas, comprueba cada fichero con su SHA-256 (salvo GeoNames, que no tiene un fichero fijo: ver más abajo) y se puede repetir sin problema. Después, reinicia Muninn (o vuelve a
abrir «Comprobar el equipo»): encuentra los extras solo.

## Voz en off (Piper) y subtítulos automáticos (Whisper)

Solo Linux x86_64 por ahora: en Windows y macOS la app dice que aún no están disponibles. Hace falta `curl`, `tar`, `cmake` y un compilador de C++ (`sudo pacman -S base-devel cmake` en Arch, `sudo apt install build-essential cmake` en Debian o Ubuntu).

```sh
bash tools/setup-audio.sh                     # Piper con dos voces en español, whisper.cpp con el modelo «small» y RNNoise
WHISPER_MODEL=medium bash tools/setup-audio.sh # añade el modelo de subtítulos mejor (y más lento)
bash tools/setup-whisper-gpu.sh               # opcional: whisper.cpp para una gráfica NVIDIA
```

Por qué aún no hay botón: whisper.cpp no publica un programa para Linux, así que se compila en el equipo; el programa de Piper llega en un
`tar.gz` con sus propias bibliotecas para cada sistema. Los dos están previstos para una versión posterior.

## Nombres de lugares sin conexión (GeoNames)

Sirven para poner el nombre del pueblo o la ciudad en la portada. Datos © GeoNames, CC BY 4.0. Las coordenadas de las fotos no salen del equipo.

```sh
bash tools/export-models/setup_models.sh   # también descarga los modelos de IA; GeoNames es el paso 6
```

O a mano: descarga `cities1000.zip`, `admin1CodesASCII.txt` y `countryInfo.txt` de <https://download.geonames.org/export/dump/> en
`<carpeta de herramientas>/geonames` y descomprime ahí `cities1000.txt`.

Por qué aún no hay botón: GeoNames publica un volcado nuevo cada día, así que no hay un fichero fijo cuyo SHA-256 pueda comprobar la app. La idea
es publicar una copia fija como recurso de una release de este repositorio, como la biblioteca de sonidos.

## Borrar objetos de un vídeo (solo uso no comercial)

Unos 3 GB, licencia S-Lab 1.0 (solo uso no comercial): nunca va dentro de Muninn. Hace falta `curl`, `tar` y Python 3.10–3.12 (o `uv`).

```sh
bash tools/video-erase/setup.sh
```

Más detalles, también para Windows y macOS, en [VIDEO_ERASE.md](VIDEO_ERASE.md).

## Biblioteca de sonidos (mientras no funcione el botón)

```sh
bash tools/setup-audio-library.sh
```

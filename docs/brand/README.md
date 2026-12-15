# Muninn v2.1

Lettering personalizado en trazados. Space Grotesk solo para interfaz y documentación (fuente no incluida).

SVG y PNG: variantes claro, oscuro, negro y blanco. Iconos: micro 16–32, medio 48–64, completo 128–1024. ICO e ICNS con recursos adaptativos.

`svg/icono-micro-oscuro.svg` y `svg/icono-medio-oscuro.svg` son las variantes micro y media del kit en SVG, con los mismos trazados que `app/src/components/Brand.tsx`. Los iconos de la aplicación (`app/build/icons`) se generan desde esos dos SVG y `svg/isotipo-oscuro.svg` con `node scripts/make-icons.mjs`.

Retr trazado manual con curvas cúbicas y perforaciones regularizadas; pequeñas diferencias respecto al original son posibles. Validar en el sistema operativo de destino.

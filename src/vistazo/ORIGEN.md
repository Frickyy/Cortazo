# Motor de video de Vistazo

Estos archivos son copias **sin modificar** de Vistazo, rama `eco/03-hevc`, commit `3634d05868d1edb32bcb39039604a70a7e6d1285`, que sale de `eco/02-errores-vistazo`.
No se editan acá: si algo falla, se corrige en Vistazo y se vuelven a copiar.

**El dueño todavía no aprobó esa rama** (24/12/2026). Alcanza para este prototipo local; antes de publicar el editor tiene que estar aprobada, o hay que volver a copiar lo que quede.

Se usa esa rama y no la 1.5 porque respeta la lista de edición de los MP4. Sin eso, en un clip ya cortado la imagen y los tiempos quedan hasta medio segundo corridos, y el corte caería en otro lado.

Se usan `Engine`, `Reader`, `Canvas`, `Sound`, `Ffmpeg`, `FfmpegVideo` (HEVC, AV1 y VP9 cuando Windows no puede), `Folder`, `Mp4` y `Controls` (colores, letra y botones).

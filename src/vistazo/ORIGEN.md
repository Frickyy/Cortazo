# Motor de video de Vistazo

Estos archivos son copias **sin modificar** de [Vistazo](https://github.com/Frickyy/Vistazo), versión 1.6 (commit `c844daa`).
No se editan acá: si algo falla, se corrige en Vistazo y se vuelven a copiar.

Hace falta la 1.6 o más nueva porque respeta la lista de edición de los MP4. Sin eso, en un clip ya cortado la imagen y los tiempos quedan hasta medio segundo corridos, y el corte caería en otro lado.

Se usan `Engine`, `Reader`, `Canvas`, `Sound`, `Ffmpeg`, `FfmpegVideo` (HEVC, AV1 y VP9 cuando Windows no puede), `Folder`, `Mp4` y `Controls` (colores, letra y botones).

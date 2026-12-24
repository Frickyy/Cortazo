# Motor de video de Vistazo

Estos archivos son copias **sin modificar** de Vistazo, rama `eco/02-errores-vistazo`, commit `db50f0f63fc6052aef330e0aa9876a0688d76ce5`.
No se editan acá: si algo falla, se corrige en Vistazo y se vuelven a copiar.

**El dueño todavía no aprobó esa rama** (24/12/2026). Alcanza para este prototipo local; antes de publicar el editor tiene que estar aprobada, o hay que volver a copiar lo que quede.

Se usa esa rama y no la 1.5 porque respeta la lista de edición de los MP4. Sin eso, en un clip ya cortado la imagen y los tiempos quedan hasta medio segundo corridos, y el corte caería en otro lado.

Se usan `Engine`, `Reader`, `Canvas`, `Sound`, `Ffmpeg`, `Folder`, `Mp4` y `Controls` (colores, letra y botones).

# Editor (nombre provisorio): notas

## Archivos
- `Motor.cs`: todo lo de ffmpeg, sin ventana. `Source.Open(ruta)`, `Motor.Prepare(partes, opciones)` (no escribe nada) y `Motor.Run(...)` (fuera del hilo de la ventana).
- `Project.cs`: la línea de tiempo y deshacer, sin ventana. `Player.cs`: traduce esa línea de tiempo al motor de Vistazo. `Timeline.cs`, `SidePanel.cs`, `Wave.cs` y `EditorForm.cs`: lo que se ve.
- `vistazo\`: copias sin modificar de una rama de Vistazo que el dueño todavía no aprobó; ver `ORIGEN.md`.

## Lo que hay que saber
- ffmpeg entra por el tiempo de imagen y sale por el de decodificación. Con fotogramas B no son iguales. Sin `setts`, la imagen copiada arranca 13 a 73 ms después que el sonido.
- El sonido se rehace siempre (AAC 192 kbps), también al copiar.
- Un video ya cortado sin recodificar trae fotogramas escondidos (`F=0x4` en framecrc). No cuentan como visibles.
- "Clave" no alcanza para cortar al instante: tiene que ser IDR. Se comprueba al abrir, en paralelo.
- En `.ts`, ffmpeg cuenta los tiempos distinto según qué pistas se usan: se corta con `-copyts`. `-seek_timestamp` no sirve en ffmpeg 9.1.
- Lo recodificado sale sin fotogramas B (`Encoder.Plain`). Con ellos el `.mp4` necesita una lista de edición, Windows la ignora y la imagen se vería 12 a 45 ms después del sonido. Cuesta hasta 8 % de tamaño o, con tamaño fijo, cerca de un punto de VMAF. `-movflags negative_cts_offsets` da lo mismo sin ese costo y anda en Windows, pero no está probado en celulares.
- Al copiar un video que ya trae fotogramas B, la lista de edición queda, igual que en el original.
- Los −21,4 ms que se miden con el motor 1.5 son el arranque del AAC. Los clips de Clipeo tienen lo mismo.
- `Player` apunta un 30 % adentro del fotograma: en `.mkv` los tiempos vienen redondeados a milisegundos.
- La onda se lee con Windows y no con ffmpeg. ffmpeg corre un instante al abrir (la lista de fotogramas) y después solo al guardar.
- Discord gratis: 20 MB desde el 13/8/2026. WhatsApp: su ayuda dice 64 MB, y 100 con buena conexión; se usa 64.

## Pruebas (`pruebas\`)
- `crear-videos.sh`: arma los videos de prueba.
- `Pruebas.cs`: el motor, por grupos (copia, exacto, tamano, raro, sincro).
- `Modelo.cs`: la línea de tiempo con operaciones al azar contra un modelo tonto.
- `Ventana.cs`: la ventana entera, fuera de la pantalla y con volumen 3. Grupos: capturas, exactitud, saltos, varios, mouse, guardar, revision, azar y consumo. Para correr varios a la vez, cada uno en su carpeta y con otra variable `LUGAR` (0, 1, 2...): si comparten lugar, los clics no llegan.

## Sin probar
Abrir `Editor.exe` a mano en la pantalla y arrastrarle archivos desde el Explorador; pegar el resultado en Discord o WhatsApp; placas AMD e Intel, HDR y 10 bits; escalado distinto de 100 %; disco lleno; videos de más de una hora; rutas de más de 260 caracteres; guardar con un juego abierto.

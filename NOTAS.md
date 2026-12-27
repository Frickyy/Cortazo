# Cortazo: notas

El nombre lo eligió el dueño el 25/12/2026. Por dentro, la carpeta y el `namespace` siguen siendo `editor`.

## Archivos
- `Motor.cs`: todo lo de ffmpeg, sin ventana. `Source.Open(ruta)`, `Motor.Prepare(partes, opciones)` (no escribe nada) y `Motor.Run(...)` (fuera del hilo de la ventana).
- `Project.cs`: la línea de tiempo y deshacer, sin ventana. `Player.cs`: traduce esa línea de tiempo al motor de Vistazo. `Timeline.cs`, `SidePanel.cs`, `Wave.cs` y `EditorForm.cs`: lo que se ve.
- `vistazo\`: copias sin modificar de Vistazo 1.7; ver `ORIGEN.md`.

## Lo que hay que saber
- Cada texto va en los dos idiomas con `L.T("español", "English")`, que está en `vistazo\Lang.cs`. Los controles se escriben en `SetTexts()`, para poder cambiar de idioma sin cerrar.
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
- En un `.avi` con fotogramas B no está escrito cuándo se ve cada uno: se usan los tiempos con que están guardados (`untimed`). La vista previa de Windows en esos archivos no es exacta; lo guardado, sí.
- Windows no acepta comandos de más de 32.767 letras. Con muchas partes y una ruta normal se pasaba: `Ffmpeg.Shorten` manda los filtros en un archivo. Eso pide ffmpeg 7 o más nuevo, y solo se usa si hace falta.
- `Source.Path` va sin el prefijo de rutas largas, porque ffmpeg lo pone solo. Para .NET, `Folder.Reach`.
- `Plan.CanCopy` apaga «Al instante» cuando no se puede.
- HDR: al recodificar queda en 8 bits con la marca de HDR. No se convierte a colores comunes.
- Discord gratis: 20 MB desde el 13/8/2026. WhatsApp: su ayuda dice 64 MB, y 100 con buena conexión; se usa 64.

## Pruebas (`pruebas\`)
- `crear-videos.sh`: arma los videos de prueba.
- `Pruebas.cs`: el motor, por grupos (copia, exacto, tamano, raro, sincro).
- `Raros.cs`: abre cualquier archivo y lo guarda de las cuatro formas.
- `Falso.cs`: un ffmpeg que falla a propósito, para el grupo `fallos`. Se compila como `falso.exe` al lado de la prueba.
- `Modelo.cs`: la línea de tiempo con operaciones al azar contra un modelo tonto.
- `Ventana.cs`: la ventana entera, fuera de la pantalla y con volumen 3. Grupos: capturas, exactitud, saltos, varios, mouse, guardar, revision, fallos, ver, azar y consumo. En `guardar`, el segundo video tiene que durar más de 80 s; en `revision`, el tercero tiene que ser uno que Windows no muestre (`.flv`). `saltos` pide H.264: con HEVC cada salto tarda medio segundo. Para correr varios a la vez, cada uno en su carpeta y con otra variable `LUGAR` (0, 1, 2...): si comparten lugar, los clics no llegan.

## Sin probar
Abrir `Cortazo.exe` a mano en la pantalla y arrastrarle archivos desde el Explorador; pegar el resultado en Discord o WhatsApp; placas AMD e Intel, los colores de HDR; escalado de Windows distinto de 100 % (simulado a 125, 150 y 200 %); un disco lleno de verdad (simulado); guardar con un juego abierto.

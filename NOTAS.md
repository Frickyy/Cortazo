# Editor (nombre provisorio): notas del motor

`src/Motor.cs` hace todo lo de ffmpeg y no depende de ninguna ventana. Uso:

```
var s = Source.Open(ruta);                    // 0,1 s por clip; lanza EditorException con un texto para mostrar
var plan = Motor.Prepare(partes, opciones);   // no escribe nada: sirve para mostrar qué va a pasar
Motor.Run(plan, salida, avance, cancelar);    // llamar fuera del hilo de la ventana
```

- `plan.Copy`: se guarda sin volver a codificar. `plan.Added`: segundos de más que quedan por empezar en un punto de corte. `plan.Reason`: por qué no se pudo copiar. La ventana tiene que mostrar las tres cosas en palabras simples.
- `Source.Keys`: puntos de corte rápido, para marcarlos en la línea de tiempo. `Source.Snap`: lleva un instante al límite de fotograma.
- `avance` llega desde otro hilo. Los tiempos se cuentan desde el principio del archivo.

## Lo que hay que saber
- ffmpeg entra por el tiempo de imagen y sale por el de decodificación. Con fotogramas B no son iguales.
- Sin `setts`, la imagen copiada arranca 13 a 73 ms después que el sonido. No sacarlo.
- El sonido se rehace siempre (AAC 192 kbps), también al copiar: así el corte es exacto y no se desfasa.
- En `.ts` no se puede saltar con precisión: siempre se vuelve a codificar.
- Discord gratis: 20 MB por archivo desde agosto de 2026 (según su FAQ y la prensa, no 10). WhatsApp: sus páginas dicen 64 MB y también 100 MB; usar 64 para no fallar.

## Probado (24/12/2026)
`pruebas/Pruebas.cs`, 176 comprobaciones, todas bien: cortes, unión, tamaño máximo, vertical, cancelar, errores, giro, HEVC, sin sonido, `.mkv`, `.ts` y nombres con comillas y eñes. Sincronía medida con destello y pitido: 1,2 ms de diferencia como mucho.

| Clip de 24 s, 1080p a 60 | Tarda | Queda |
|---|---|---|
| Copiar un tramo | 0,3 a 0,6 s | imagen idéntica bit a bit |
| Máximo 25 MB | 14 s | 23,9 MB, 1080p a 60 |
| Máximo 10 MB | 9 s | 9,6 MB, 720p a 60 |
| Máximo 5 MB | 4 s | 4,8 MB, 540p a 30 |

Calidad al codificar (SSIM, 1 es idéntico): NVIDIA 0,989, AMD integrada 0,983, procesador 0,979.

## Sin probar
Disco lleno de verdad, placas Intel (usan el procesador), HDR, 10 bits, videos de más de una hora y rutas de más de 260 caracteres.

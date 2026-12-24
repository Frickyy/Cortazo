# Editor (nombre provisorio)

Editor simple para clips de juegos en Windows 10 y 11 de 64 bits: recortar, sacar partes del medio, unir, achicar para un chat y pasar a vertical. Los originales no se tocan: siempre guarda en un archivo nuevo.

Necesita [ffmpeg](https://ffmpeg.org), el mismo que usa Clipeo. Si no lo tenés: `winget install Gyan.FFmpeg`, o copiá `ffmpeg.exe` en la carpeta del programa.

## Usar

1. Arrastrá un video a la ventana, o abrilo con `Editor.exe "ruta"`. Con varios, los une.
2. Arrastrá los bordes naranjas para recortar las puntas. Para sacar algo del medio: **Cortar** donde empieza, **Cortar** donde termina, elegí esa parte y **Quitar**.
3. Elegí forma y peso máximo, y **Guardar**. Queda al lado del original.

Lo naranja se guarda; lo gris y bajito, no, pero se puede recuperar. El dibujo es el sonido: los tiros se ven como picos.

**Al instante o exacto.** Al instante no vuelve a codificar: tarda alrededor de un segundo y no pierde calidad, pero solo puede empezar en ciertos fotogramas (en los clips de Clipeo, uno por segundo). Lo que sobra se ve rayado. Exacto corta justo donde marcaste y tarda más.

| Tecla | Qué hace |
| --- | --- |
| Espacio, o clic en la imagen | Reproducir o pausar |
| `,` y `.` | Fotograma anterior o siguiente |
| ← y → (con Shift) | Un segundo (cinco) |
| Re Pág y Av Pág | Corte anterior o siguiente |
| I y O | Empieza acá, termina acá |
| C y Supr | Cortar; quitar o recuperar la parte |
| Ctrl + Z y Ctrl + Y | Deshacer y rehacer |
| Ruedita sobre la línea de tiempo (con Shift) | Acercar (correr) |
| ↑, ↓ y M | Volumen de la vista previa |
| Ctrl + O y Ctrl + S | Abrir y guardar |

Los videos HEVC, AV1 y VP9 se pueden cortar, pero para verlos Windows necesita su extensión de Microsoft Store.

## Compilar

```powershell
powershell -ExecutionPolicy Bypass -File .\compilar.ps1
```

# Cortazo

**Español** · [English](README.en.md)

Editor simple para clips de juegos en Windows 10 y 11 de 64 bits: recortar, sacar partes del medio, unir, achicar para un chat y pasar a vertical. Los originales no se tocan: siempre guarda en un archivo nuevo.

Necesita [ffmpeg](https://ffmpeg.org), el mismo que usa Clipeo. Si no lo tenés, abrí PowerShell, escribí `winget install Gyan.FFmpeg` y volvé a abrir el editor. También podés copiar `ffmpeg.exe` en la carpeta del programa.

## Instalar

Bajá [Cortazo-Instalador.exe](https://github.com/Frickyy/Cortazo/releases/latest/download/Cortazo-Instalador.exe) y abrilo. No pide permisos de administrador. Si Windows muestra un aviso azul, es porque no está firmado: **Más información → Ejecutar de todas formas**. Ese mismo instalador también trae [Clipeo](https://github.com/Frickyy/Clipeo) y [Vistazo](https://github.com/Frickyy/Vistazo), por si los querés, y si ya tenés alguno en una versión anterior te ofrece actualizarlo. Después cada uno aparece en Inicio y se desinstala por separado desde **Configuración → Aplicaciones**. Si te falta ffmpeg, ofrece instalarlo.

Si preferís no instalarlo, bajá `Cortazo.zip` de la [última versión](https://github.com/Frickyy/Cortazo/releases/latest) y descomprimilo en una carpeta propia, por ejemplo `C:\Cortazo`. Como el programa no está firmado, la primera vez Windows puede mostrar un aviso: **Más información** → **Ejecutar de todas formas**.

Es una versión temprana. Si algo falla, contalo en [Issues](https://github.com/Frickyy/Cortazo/issues).

## Usar

1. Arrastrá un video a la ventana, o abrilo con `Cortazo.exe "ruta"`. Con varios, los une.
2. Arrastrá los bordes naranjas para recortar las puntas. Para sacar algo del medio: **Cortar** donde empieza, **Cortar** donde termina, elegí esa parte y **Quitar**.
3. Elegí forma y peso máximo, y **Guardar**. Queda al lado del original.

Lo naranja se guarda; lo gris y bajito, no, pero se puede recuperar. El dibujo es el sonido: los tiros se ven como picos.

**Al instante o exacto.** Al instante no vuelve a codificar: tarda alrededor de un segundo y no pierde calidad, pero solo puede empezar en ciertos fotogramas (en los clips de Clipeo, uno por segundo). Lo que sobra se ve rayado. Exacto corta justo donde marcaste y tarda más.

Si tu Windows está en español, arranca en español; si no, en inglés. Para cambiarlo, clic derecho en la imagen y elegí **Español** o **English**.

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

## Si algo no anda

- **Al instante está apagado.** Con ese video, esa forma o ese peso hay que volver a codificar. El panel dice por qué.
- **No se ve la imagen.** Windows no puede mostrar ese tipo de archivo (`.flv` o `.gif`, por ejemplo). Igual se puede cortar y guardar, guiándote por el sonido y los tiempos.
- **HEVC, AV1 y VP9 van a los saltos.** Si a Windows le falta el decodificador, la imagen la prepara ffmpeg: gasta más y tarda cerca de medio segundo en cada salto. Lo que se guarda sale igual de bien.
- **En un `.avi` la imagen no coincide justo.** En algunos, Windows la muestra corrida unos fotogramas. Lo guardado sigue los tiempos del marcador.
- **Tarda en abrir.** Lee el archivo entero: con uno de varios GB depende del disco.
- **No deja guardar en esa carpeta.** Elegí otra con **Cambiar**.

## Compilar

```powershell
powershell -ExecutionPolicy Bypass -File .\compilar.ps1
```

No hace falta instalar nada: usa el compilador que ya trae Windows. Deja `Cortazo.exe` en la misma carpeta.

El instalador se arma desde el [repositorio de Clipeo](https://github.com/Frickyy/Clipeo/tree/main/instalador).

## Licencia

[MIT](LICENSE). El motor de video es el de [Vistazo](https://github.com/Frickyy/Vistazo).

# Cortazo

[Español](README.md) · **English**

A simple editor for game clips on 64-bit Windows 10 and 11: trim, take out parts from the middle, join, shrink for a chat and turn vertical. The originals are never touched: it always saves to a new file.

It needs [ffmpeg](https://ffmpeg.org), the same one Clipeo uses. If you do not have it, open PowerShell, type `winget install Gyan.FFmpeg` and open the editor again. You can also copy `ffmpeg.exe` into the program folder.

## Install

Download [Cortazo-Instalador.exe](https://github.com/Frickyy/Cortazo/releases/latest/download/Cortazo-Instalador.exe) and open it. It does not ask for administrator rights. If Windows shows a blue warning, that is because it is not signed: **More info → Run anyway**. The same installer also carries [Clipeo](https://github.com/Frickyy/Clipeo/blob/main/README.en.md) and [Vistazo](https://github.com/Frickyy/Vistazo/blob/main/README.en.md), in case you want them, and if you already have an older version of any of them it offers to update it. Each one then shows up in Start and is uninstalled separately from **Settings → Apps**. If you are missing ffmpeg, it offers to install it.

If you would rather not install it, download `Cortazo.zip` from the [latest release](https://github.com/Frickyy/Cortazo/releases/latest) and unzip it into its own folder, for example `C:\Cortazo`. Since the program is not signed, Windows may show a warning the first time: **More info** → **Run anyway**.

This is an early version. If something fails, tell me in [Issues](https://github.com/Frickyy/Cortazo/issues).

## Use

1. Drop a video on the window, or open it with `Cortazo.exe "path"`. With several, it joins them.
2. Drag the orange edges to trim the ends. To take something out of the middle: **Cut** where it starts, **Cut** where it ends, pick that part and **Remove**.
3. Choose shape and maximum size, and **Save**. It goes next to the original.

Orange gets saved; the low grey parts do not, but you can bring them back. The drawing is the sound: shots show up as spikes.

**Instant or exact.** Instant does not re-encode: it takes about a second and loses no quality, but it can only start on certain frames (one per second in Clipeo's clips). The extra shows up striped. Exact cuts right where you marked and takes longer.

It starts in Spanish if your Windows is in Spanish, and in English otherwise. To change it, right-click the picture and pick **Español** or **English**.

| Key | What it does |
| --- | --- |
| Space, or click on the picture | Play or pause |
| `,` and `.` | Previous or next frame |
| ← and → (with Shift) | One second (five) |
| Page Up and Page Down | Previous or next cut |
| I and O | Start here, end here |
| C and Delete | Cut; remove or restore the part |
| Ctrl + Z and Ctrl + Y | Undo and redo |
| Wheel over the timeline (with Shift) | Zoom (scroll) |
| ↑, ↓ and M | Preview volume |
| Ctrl + O and Ctrl + S | Open and save |

## If something does not work

- **Instant is off.** That video, shape or size has to be re-encoded. The panel says why.
- **There is no picture.** Windows cannot show that kind of file (`.flv` or `.gif`, for example). You can still cut and save, going by the sound and the times.
- **HEVC, AV1 and VP9 are choppy.** If Windows lacks the decoder, ffmpeg prepares the picture: it uses more and takes about half a second on each jump. What you save comes out just as well.
- **In an `.avi` the picture is slightly off.** Windows shows some of them shifted by a few frames. What you save follows the marker's times.
- **It takes long to open.** It reads the whole file: with one of several GB it depends on the disk.
- **It will not save in that folder.** Pick another with **Change**.

## Building

```powershell
powershell -ExecutionPolicy Bypass -File .\compilar.ps1
```

Nothing to install: it uses the compiler that comes with Windows. It leaves `Cortazo.exe` in the same folder.

The installer is built from the [Clipeo repository](https://github.com/Frickyy/Clipeo/tree/main/instalador).

## License

[MIT](LICENSE). The video engine is [Vistazo](https://github.com/Frickyy/Vistazo/blob/main/README.en.md)'s.

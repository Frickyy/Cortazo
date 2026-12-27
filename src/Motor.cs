using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using L = Vistazo.L;

namespace Editor
{
    /// <summary>Un error que se le puede mostrar tal cual a la persona.</summary>
    class EditorException : Exception { public EditorException(string m) : base(m) { } }

    struct Frame
    {
        public double Time, Decode; // segundos desde el principio del archivo
        public int Bytes;           // lo que pesa en el archivo
        public bool Key;            // se puede empezar aqui sin volver a codificar
        public bool Hidden;         // el archivo lo trae pero dice que no se vea: pasa en los videos cortados sin volver a codificar
    }

    /// <summary>Un video abierto. Todo sale de una sola pasada de ffmpeg que no decodifica nada.</summary>
    class Source
    {
        public string Path, Codec, Extra; // Extra: firma de la cabecera del codificador
        public int Width, Height, Rotation;
        public double Fps, Duration, Start; // Start: lo que hay que sumar a nuestros tiempos para tener los que lleva escritos el archivo
        public bool HasAudio, Reordered;    // Reordered: tiene fotogramas B
        public bool Seekable;               // ffmpeg sabe saltar justo a un fotograma clave
        public Frame[] Frames;              // los que se ven, en orden de imagen
        public double[] Keys, Hidden;       // Hidden: los tiempos de los escondidos, que estan antes del primero que se ve

        /// <summary>Ancho y alto tal como se ven, con el giro aplicado.</summary>
        public int ViewWidth { get { return Rotation % 180 == 0 ? Width : Height; } }
        public int ViewHeight { get { return Rotation % 180 == 0 ? Height : Width; } }

        /// <param name="progress">Cuanto se leyo, de 0 a 1: con un video de varios GB puede tardar.</param>
        public static Source Open(string path, Action<double> progress = null)
        {
            path = System.IO.Path.GetFullPath(path);
            if (path.StartsWith(@"\\?\") && !path.StartsWith(@"\\?\UNC\")) path = path.Substring(4); // ese prefijo lo pone cada uno cuando le hace falta
            long size = Readable(path), read = 0;
            var s = new Source { Path = path };
            var frames = new List<Frame>();
            var stamps = new List<string>(); // el tiempo de cada uno, tal como lo escribe ffmpeg
            HashSet<string> fresh = null;
            Thread check = null;
            double tb = 0;
            bool untimed = false; // en un .avi con fotogramas B no esta escrito cuando se ve cada uno
            string log = Ffmpeg.Read("-hide_banner -nostdin -i " + Ffmpeg.Quote(path) + " -map 0:V:0 -c copy -f framecrc -", line =>
            {
                if (line.StartsWith("#"))
                {
                    int colon = line.IndexOf(": ", StringComparison.Ordinal);
                    if (colon < 0) return;
                    string v = line.Substring(colon + 2).Trim();
                    if (line.StartsWith("#tb 0")) { var p = v.Split('/'); tb = Num(p[0]) / Num(p[1]); }
                    else if (line.StartsWith("#extradata 0")) s.Extra = v;
                    else if (line.StartsWith("#codec_id 0"))
                    {
                        s.Codec = v;
                        if (v == "h264") { check = new Thread(() => fresh = Restarts(path)); check.Start(); }
                    }
                    else if (line.StartsWith("#dimensions 0")) { var p = v.Split('x'); s.Width = int.Parse(p[0]); s.Height = int.Parse(p[1]); }
                    return;
                }
                var f = line.Split(',');
                if (f.Length < 6 || tb == 0) return;
                int flags = 1; // sin nada escrito es un fotograma clave
                for (int i = 6; i < f.Length; i++)
                {
                    string x = f[i].Trim();
                    if (x.StartsWith("F=0x")) flags = Convert.ToInt32(x.Substring(4), 16);
                }
                untimed |= f[2].Trim() == NoTime;
                frames.Add(new Frame { Decode = Num(f[1]) * tb, Time = Num(f[2]) * tb, Bytes = (int)Num(f[4]), Key = (flags & 1) != 0, Hidden = (flags & 4) != 0 });
                stamps.Add(f[2].Trim());
                if (progress != null && (read += (long)Num(f[4])) <= size) progress(read / (double)size);
            });
            if (check != null) check.Join();
            if (frames.Count == 0) throw new EditorException(Ffmpeg.Unfit(log) ?? L.T("Ese archivo no tiene video, o está dañado.", "That file has no video, or it is damaged."));
            if (frames.Count == 1 && Vistazo.Folder.IsPhoto(path)) throw new EditorException(L.T("Eso es una imagen, no un video.", "That is an image, not a video."));
            // Se ven en otro orden pero al mismo ritmo: sirven los tiempos con que estan guardados.
            if (untimed) for (int i = 0; i < frames.Count; i++) { var f = frames[i]; f.Time = f.Decode; frames[i] = f; }

            var m = Regex.Match(log, @"Duration: [^,]+, start: (-?[\d.]+)");
            if (m.Success) s.Start = Num(m.Groups[1].Value);
            s.Seekable = Regex.IsMatch(log, @"Input #0, (mov|matroska)");
            // En un .ts, ffmpeg cuenta distinto segun que pistas se usan: se pregunta que tiempo tiene escrito el primer fotograma.
            double first = frames[0].Time;
            // Si no esta escrito, hay que decodificarlo para saber cual le pone.
            if (!s.Seekable) Ffmpeg.Read("-hide_banner -nostdin -copyts -i " + Ffmpeg.Quote(path) + " -map 0:V:0 " + (untimed ? "-fps_mode passthrough" : "-c copy") + " -frames:v 1 -f framecrc -", line =>
            {
                var f = line.Split(',');
                if (line.StartsWith("#tb 0")) { var p = line.Substring(line.IndexOf(": ", StringComparison.Ordinal) + 2).Split('/'); tb = Num(p[0]) / Num(p[1]); }
                else if (!line.StartsWith("#") && f.Length > 2 && f[2].Trim() != NoTime) s.Start = Num(f[2]) * tb - first;
            });
            s.HasAudio = Regex.IsMatch(log, @"Stream #0:\d+.*: Audio: (?!none)");
            m = Regex.Match(log, @"display ?matrix: rotation of (-?[\d.]+)", RegexOptions.IgnoreCase);
            if (m.Success) s.Rotation = (((int)Math.Round(-Num(m.Groups[1].Value)) % 360) + 360) % 360;

            // Un fotograma clave sirve para cortar si el decodificador puede empezar de cero ahi y nada de lo que viene despues se ve antes que el.
            if (fresh != null && fresh.Count > 0)
                for (int i = 0; i < frames.Count; i++)
                    if (frames[i].Key && !fresh.Contains(stamps[i])) { var f = frames[i]; f.Key = false; frames[i] = f; }
            double least = double.MaxValue;
            for (int i = frames.Count - 1; i >= 0; i--)
            {
                var f = frames[i];
                if (f.Key && least < f.Time) { f.Key = false; frames[i] = f; }
                least = Math.Min(least, f.Time);
                if (Math.Abs(f.Time - f.Decode - (frames[0].Time - frames[0].Decode)) > 1e-6) s.Reordered = true;
            }
            frames.Sort((a, b) => a.Time.CompareTo(b.Time));
            var hidden = frames.FindAll(f => f.Hidden);
            if (hidden.Count == frames.Count) hidden.Clear();
            else frames.RemoveAll(f => f.Hidden);
            s.Hidden = hidden.ConvertAll(f => f.Time).ToArray();
            s.Frames = frames.ToArray();
            // La mediana, porque un hueco en la grabacion no cambia los fotogramas por segundo.
            var steps = new List<double>();
            for (int i = 1; i < s.Frames.Length; i++) steps.Add(s.Frames[i].Time - s.Frames[i - 1].Time);
            steps.Sort();
            double step = steps.Count > 0 && steps[steps.Count / 2] > 0 ? steps[steps.Count / 2] : 1 / 30.0;
            // Los .mkv redondean a milisegundos (16, 17, 17...): se promedia lo que esta cerca de la mediana.
            double sum = 0; int near = 0;
            foreach (double x in steps) if (Math.Abs(x - step) < 0.0012) { sum += x; near++; }
            if (near > 0) step = sum / near;
            s.Fps = 1 / step;
            s.Duration = s.Frames[s.Frames.Length - 1].Time + step;
            var keys = new List<double>();
            foreach (var f in s.Frames) if (f.Key) keys.Add(f.Time);
            s.Keys = keys.ToArray();
            return s;
        }

        const string NoTime = "-9223372036854775808"; // como escribe ffmpeg un tiempo que no se sabe

        /// <summary>Lo que ocupa. Si no se puede leer, dice por que.</summary>
        static long Readable(string path)
        {
            string real = Vistazo.Folder.Reach(path);
            if (Directory.Exists(real)) throw new EditorException(L.T("Eso es una carpeta. Abrí los videos que tiene adentro.", "That is a folder. Open the videos inside it."));
            try
            {
                using (var f = new FileStream(real, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (f.Length == 0) throw new EditorException(L.T("Ese archivo está vacío.", "That file is empty."));
                    return f.Length;
                }
            }
            catch (FileNotFoundException) { throw new EditorException(L.T("No encuentro ese archivo.", "File not found.")); }
            catch (DirectoryNotFoundException) { throw new EditorException(L.T("No encuentro ese archivo.", "File not found.")); }
            catch (UnauthorizedAccessException) { throw new EditorException(L.T("Windows no da permiso para leer ese archivo.", "Windows does not allow reading that file.")); }
            catch (IOException e) { throw new EditorException(L.T("No se puede leer ese archivo: ", "That file cannot be read: ") + e.Message); } // lo usa otro programa, fallo el disco...
        }

        /// <summary>
        /// Los fotogramas de H.264 desde los que se puede decodificar de cero (IDR). Algunos archivos marcan como clave otros que no lo son,
        /// y uniendo ahi se perderian imagenes.
        /// </summary>
        static HashSet<string> Restarts(string path)
        {
            var list = new HashSet<string>();
            try
            {
                Ffmpeg.Read("-hide_banner -nostdin -i " + Ffmpeg.Quote(path) + " -map 0:V:0 -c copy -bsf:v filter_units=pass_types=5 -f framecrc -",
                    line => { var f = line.Split(','); if (!line.StartsWith("#") && f.Length > 2) list.Add(f[2].Trim()); });
            }
            catch (Exception) { } // sin esta lista se confia en lo que dice el archivo
            return list;
        }

        /// <summary>El fotograma que se esta viendo en ese momento.</summary>
        public int FrameAt(double t)
        {
            int lo = 0, hi = Frames.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Frames[mid].Time <= t + 1e-4) lo = mid; else hi = mid - 1;
            }
            return lo;
        }

        /// <summary>Donde termina el fotograma que se esta viendo en ese momento.</summary>
        public double After(double t) { int i = FrameAt(t); return i + 1 < Frames.Length ? Frames[i + 1].Time : Duration; }

        /// <summary>Lleva un instante al limite de fotograma mas cercano; el final del video tambien vale.</summary>
        public double Snap(double t)
        {
            if (t <= Frames[0].Time) return Frames[0].Time;
            if (t >= Duration) return Duration;
            int i = FrameAt(t);
            double a = Frames[i].Time, b = i + 1 < Frames.Length ? Frames[i + 1].Time : Duration;
            return t - a <= b - t ? a : b;
        }

        /// <summary>El fotograma clave desde el que hay que empezar para que se vea t.</summary>
        public double KeyBefore(double t)
        {
            double best = -1;
            foreach (double k in Keys) { if (k > t + 1e-4) break; best = k; }
            return best;
        }

        public double KeyAfter(double t)
        {
            foreach (double k in Keys) if (k >= t - 1e-4) return k;
            return Duration;
        }

        static double Num(string s) { return double.Parse(s.Trim(), CultureInfo.InvariantCulture); }
    }

    /// <summary>Un tramo que se conserva: [Start, End).</summary>
    class Part
    {
        public Source Source;
        public double Start, End;
        public double Length { get { return End - Start; } }
        public Part(Source s, double start, double end) { Source = s; Start = start; End = end; }
    }

    class Options
    {
        public bool Exact;       // volver a codificar para cortar justo donde se marco
        public long MaxBytes;    // 0: sin limite
        public bool Vertical;    // 9:16
        public double CropX = 0.5; // de 0 (izquierda) a 1 (derecha)
    }

    /// <summary>Lo que se va a hacer, ya resuelto, para poder mostrarlo antes de guardar.</summary>
    class Plan
    {
        public List<Part> Parts = new List<Part>(); // los tramos reales, despues de ajustar
        public Options Options;
        public bool Copy;            // la imagen se copia sin tocarla
        public bool CanCopy;         // se podria copiar, aunque se haya elegido Exacto
        public string Reason;        // por que no se puede copiar, si se queria
        public int Width, Height;
        public double Fps, Seconds, Added; // Added: segundos de mas por empezar en un fotograma clave
        public bool HasAudio;
        public int VideoKbps, AudioKbps;   // solo con tamaño maximo
        public long EstimatedBytes;        // 0: no se sabe
    }

    static class Motor
    {
        const int MaxParts = 60; // la linea de comandos de Windows tiene un limite
        const double SafeSize = 0.97; // cabeceras del .mp4 y desvio del codificador

        public static Plan Prepare(IList<Part> wanted, Options o)
        {
            var parts = new List<Part>();
            foreach (var p in wanted)
            {
                double a = p.Source.Snap(p.Start), b = p.Source.Snap(p.End);
                if (b - a > 1e-4) parts.Add(new Part(p.Source, a, b));
            }
            if (parts.Count == 0) throw new EditorException(L.T("No queda nada para guardar: elegí al menos una parte.", "Nothing left to save: keep at least one part."));
            if (parts.Count > MaxParts) throw new EditorException(L.T("Son demasiadas partes para un solo video (máximo ", "Too many parts for one video (maximum ") + MaxParts + ").");

            var first = parts[0].Source;
            var plan = new Plan { Options = o };
            foreach (var p in parts) plan.HasAudio |= p.Source.HasAudio;

            if (!o.Vertical)
            {
                string why = WhyNotCopy(parts);
                if (!o.Exact) plan.Reason = why;
                if (why == null)
                {
                    var real = AlignToKeys(parts, plan);
                    plan.EstimatedBytes = Weight(real, plan.HasAudio);
                    // Con un maximo, si copiado ya entra no hay nada que achicar.
                    plan.CanCopy = o.MaxBytes == 0 || plan.EstimatedBytes < o.MaxBytes * SafeSize;
                    plan.Copy = plan.CanCopy && !o.Exact;
                    if (plan.Copy) parts = real; else plan.Added = 0;
                }
            }
            plan.Parts = parts;
            foreach (var p in parts) plan.Seconds += p.Length;

            plan.Width = first.ViewWidth; plan.Height = first.ViewHeight; plan.Fps = first.Fps;
            if (o.Vertical) { plan.Width = 1080; plan.Height = 1920; }
            if (!plan.Copy) plan.EstimatedBytes = 0;
            if (!plan.Copy && o.MaxBytes > 0) FitSize(plan);
            if (!plan.Copy) { plan.Width &= ~1; plan.Height &= ~1; }
            return plan;
        }

        /// <summary>Lo que va a pesar copiado: los fotogramas de verdad, mas el sonido.</summary>
        static long Weight(List<Part> parts, bool sound)
        {
            double bytes = 0;
            foreach (var p in parts)
            {
                foreach (var f in p.Source.Frames) if (f.Time > p.Start - 1e-4 && f.Time < p.End - 1e-4) bytes += f.Bytes;
                if (sound) bytes += p.Length * 192000 / 8;
            }
            return (long)bytes;
        }

        static string WhyNotCopy(List<Part> parts)
        {
            var a = parts[0].Source;
            foreach (var p in parts)
            {
                var b = p.Source;
                if (b.Codec != "h264" && b.Codec != "hevc") return L.T("ese formato de video no se puede copiar a un .mp4 compatible", "that video format cannot be copied to a compatible .mp4");
                if (!b.Seekable) return L.T("ese tipo de archivo no permite cortar con precisión sin volver a codificar", "that type of file does not allow precise cuts without re-encoding");
                bool none = b.KeyBefore(p.Start) < 0;
                // Con fotogramas escondidos y ademas B, ffmpeg entra un fotograma clave antes de lo que se le pide.
                if (b.Hidden.Length > 0 && (none || b.Reordered)) return L.T("ese video ya venía cortado con otro programa", "that video was already cut with another program");
                if (none) return L.T("ese video no tiene puntos donde cortar sin volver a codificar", "that video has no points where it can be cut without re-encoding");
                if (b.Codec != a.Codec || b.Width != a.Width || b.Height != a.Height || b.Extra != a.Extra || b.Rotation != a.Rotation)
                    return L.T("los videos no se grabaron con la misma configuración", "the videos were not recorded with the same settings");
            }
            return null;
        }

        static List<Part> AlignToKeys(List<Part> parts, Plan plan)
        {
            var list = new List<Part>();
            foreach (var p in parts)
            {
                double start = p.Source.KeyBefore(p.Start);
                // Con fotogramas B, los del final se guardan antes de tiempo: solo se puede terminar justo antes de uno clave.
                double end = p.Source.Reordered && p.End < p.Source.Duration - 1e-4 ? p.Source.KeyAfter(p.End) : p.End;
                var last = list.Count > 0 ? list[list.Count - 1] : null;
                // Al ampliar los tramos, dos vecinos se pueden pisar: se unen para no repetir imagen.
                if (last != null && last.Source == p.Source && start >= last.Start && start <= last.End + 1e-4) last.End = Math.Max(last.End, end);
                else list.Add(new Part(p.Source, start, end));
            }
            double before = 0, after = 0;
            foreach (var p in parts) before += p.Length;
            foreach (var p in list) after += p.Length;
            plan.Added = after - before;
            return list;
        }

        /// <summary>Elige resolucion, fotogramas y calidad para que entre en el tamaño pedido.</summary>
        static void FitSize(Plan plan)
        {
            double total = plan.Options.MaxBytes * 8.0 * SafeSize / plan.Seconds / 1000; // kbps
            plan.AudioKbps = !plan.HasAudio ? 0 : total > 1500 ? 128 : total > 500 ? 96 : 64;
            double video = total - plan.AudioKbps;
            if (video < 100)
                throw new EditorException(L.T("No entra en ese tamaño: es muy largo. Recortalo más o elegí un tamaño mayor.", "It does not fit in that size: it is too long. Trim it more or pick a larger size."));
            // Mas bits que los que trae el original no lo mejoran. Otros formatos comprimen mas que H.264: a esos se les deja margen.
            double own = 0;
            foreach (var p in plan.Parts) own += Weight(new List<Part> { p }, false) * (p.Source.Codec == "h264" ? 1 : 2);
            video = Math.Min(video, Math.Max(100, own * 8 / plan.Seconds / 1000));
            plan.VideoKbps = (int)video;
            plan.EstimatedBytes = Math.Min(plan.Options.MaxBytes, (long)((video + plan.AudioKbps) * plan.Seconds * 125));

            int w = plan.Width, h = plan.Height, small = Math.Min(w, h);
            // Se prefiere conservar los fotogramas: en un juego se nota mas que bajar la resolucion.
            double[] rates = plan.Fps > 45 ? new[] { plan.Fps, plan.Fps / 2 } : new[] { plan.Fps };
            int side = small; double fps = plan.Fps;
            bool found = false;
            foreach (double r in rates)
            {
                foreach (int s in new[] { small, 1080, 720, 540, 480, 360 })
                {
                    if (s > small) continue;
                    if (r == rates[0] && rates.Length > 1 && s < 540) continue;
                    double k = s / (double)small;
                    if (video * 1000 / (w * k * h * k * r) >= 0.055) { side = s; fps = r; found = true; break; }
                }
                if (found) break;
            }
            if (!found) { side = Math.Min(small, 360); fps = rates[rates.Length - 1]; }
            double scale = side / (double)small;
            plan.Width = Even(w * scale); plan.Height = Even(h * scale); plan.Fps = fps;
        }

        static int Even(double v) { return Math.Max(2, (int)Math.Round(v / 2) * 2); }

        /// <summary>El mismo nombre si esta libre; si no, con un numero.</summary>
        public static string Free(string path)
        {
            string f = path, start = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path), System.IO.Path.GetFileNameWithoutExtension(path));
            for (int n = 2; File.Exists(Vistazo.Folder.Reach(f)); n++) f = start + " " + n + System.IO.Path.GetExtension(path);
            return f;
        }

        /// <summary>Que se pueda crear ese archivo: mejor saberlo antes que despues de esperar.</summary>
        static void CheckName(string output)
        {
            try { using (new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8, FileOptions.DeleteOnClose)) { } }
            catch (UnauthorizedAccessException) { throw new EditorException(NoPermission); }
            catch (PathTooLongException) { throw new EditorException(LongName); }
            catch (IOException e) { throw new EditorException(L.T("No se puede guardar ahí: ", "It cannot be saved there: ") + e.Message + L.T(" Elegí otro lugar con Cambiar.", " Pick another place with Change.")); }
        }
        static string LongName { get { return L.T("El nombre es demasiado largo. Elegí otro con Cambiar.", "The name is too long. Pick another with Change."); } }
        public static string NoPermission { get { return L.T("Windows no da permiso para guardar en esa carpeta. Elegí otra con Cambiar.", "Windows does not allow saving in that folder. Pick another with Change."); } }

        /// <summary>Hace el video. Escribe en un archivo aparte y lo renombra solo si salio bien. Devuelve como quedo llamado.</summary>
        public static string Run(Plan plan, string output, Action<double> progress, CancellationToken cancel)
        {
            try { output = System.IO.Path.GetFullPath(output); }
            catch (PathTooLongException) { throw new EditorException(LongName); }
            string real = Vistazo.Folder.Reach(output);
            if (File.Exists(real)) throw new EditorException(L.T("Ya hay un archivo con ese nombre.", "There is already a file with that name."));
            foreach (var p in plan.Parts)
                if (!File.Exists(Vistazo.Folder.Reach(p.Source.Path))) throw new EditorException(L.T("No encuentro ", "Cannot find ") + System.IO.Path.GetFileName(p.Source.Path) + L.T(": se movió, se borró o se desconectó su disco.", ": it was moved or deleted, or its disk was disconnected."));
            string dir = System.IO.Path.GetDirectoryName(output), id = Guid.NewGuid().ToString("N").Substring(0, 8);
            try { Directory.CreateDirectory(Vistazo.Folder.Reach(dir)); }
            catch (UnauthorizedAccessException) { throw new EditorException(NoPermission); }
            catch (IOException) { throw new EditorException(L.T("No encuentro la carpeta ", "Cannot find the folder ") + dir + L.T(". Elegí otra con Cambiar.", ". Pick another with Change.")); } // un disco desconectado
            CheckName(real);
            CheckSpace(plan, dir);
            string tmp = Vistazo.Folder.Reach(System.IO.Path.Combine(dir, "~" + id + ".tmp.mp4"));
            string work = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cortazo-" + id);
            Directory.CreateDirectory(work);
            try
            {
                if (plan.Copy) Copy(plan, tmp, work, progress, cancel);
                else if (plan.Options.MaxBytes > 0) Shrink(plan, tmp, work, progress, cancel);
                else Ffmpeg.Run(Inputs(plan) + Graph(plan) + Maps(plan) + Encoder.Quality() + Audio(192) + Tail(tmp), plan.Seconds, progress, cancel);
                cancel.ThrowIfCancellationRequested();
                if (plan.Options.MaxBytes > 0 && new FileInfo(tmp).Length > plan.Options.MaxBytes) throw new EditorException(L.T("Salió un poco más pesado que el máximo. Elegí Exacto para achicarlo.", "It came out slightly over the limit. Pick Exact to shrink it."));
                for (; ; )
                    try { File.Move(tmp, Vistazo.Folder.Reach(output)); return output; }
                    catch (IOException)
                    {
                        // Mientras se guardaba aparecio otro con ese nombre (otra ventana del editor, por ejemplo): no se pisa ni se pierde lo hecho.
                        string other = Free(output);
                        if (other == output) throw;
                        output = other;
                    }
            }
            finally
            {
                try { File.Delete(tmp); } catch (Exception) { }
                try { Directory.Delete(work, true); } catch (Exception) { }
            }
        }

        static void CheckSpace(Plan plan, string dir)
        {
            long need = plan.EstimatedBytes;
            if (need == 0) return;
            ulong free, a, b;
            if (GetDiskFreeSpaceExW(dir, out free, out a, out b) && free < (ulong)need + (50UL << 20))
                throw new EditorException(L.T("No hay lugar en el disco: hacen falta unos ", "Not enough disk space: it needs about ") + (need >> 20) + " MB.");
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceExW(string dir, out ulong free, out ulong total, out ulong totalFree);

        // ---- Copiar la imagen; solo se rehace el sonido, para que el corte sea exacto y no se desfase ----
        static void Copy(Plan plan, string tmp, string work, Action<double> progress, CancellationToken cancel)
        {
            var list = new StringBuilder("ffconcat version 1.0\n");
            foreach (var p in plan.Parts)
            {
                list.Append("file '" + p.Source.Path.Replace("\\", "/").Replace("'", "'\\''") + "'\n");
                // ffmpeg entra por el tiempo de imagen y sale por el de decodificacion. Medio fotograma de margen al salir, por el redondeo.
                double half = 0.5 / p.Source.Fps, zero = p.Source.Start;
                if (p.Start > p.Source.Frames[0].Time + 1e-4) list.Append("inpoint " + N(zero + p.Start + 1e-5) + "\n");
                if (p.End < p.Source.Duration - 1e-4) list.Append("outpoint " + N(zero + FirstDecode(p.Source, p.End) - half) + "\n");
                list.Append("duration " + N(p.Length) + "\n");
            }
            string file = System.IO.Path.Combine(work, "lista.txt");
            File.WriteAllText(file, list.ToString(), new UTF8Encoding(false));

            var src = plan.Parts[0].Source;
            string args = (src.Rotation != 0 ? " -display_rotation:v:0 " + -src.Rotation : "")
                + " -f concat -safe 0 -i " + Ffmpeg.Quote(file);
            string graph = "", maps = " -map 0:v:0";
            if (plan.HasAudio)
            {
                int n = 1;
                foreach (var p in plan.Parts) args += Input(p, false);
                foreach (var p in plan.Parts) graph += Sound(p, n, plan.Parts.Count, false) + "[a" + n++ + "];";
                for (int i = 1; i < n; i++) graph += "[a" + i + "]";
                graph = " -filter_complex \"" + graph + "concat=n=" + plan.Parts.Count + ":v=0:a=1[a]\"";
                maps += " -map \"[a]\"";
            }
            // setts: sin esto la imagen arranca hasta 70 ms despues que el sonido.
            Ffmpeg.Run(args + graph + maps + " -c:v copy -bsf:v setts=pts=PTS-STARTPTS:dts=DTS-STARTPTS" + (src.Codec == "hevc" ? " -tag:v hvc1" : "") + Audio(192) + Tail(tmp),
                plan.Seconds, progress, cancel);
        }

        static double FirstDecode(Source s, double t)
        {
            foreach (var f in s.Frames) if (Math.Abs(f.Time - t) < 1e-4) return f.Decode;
            return t;
        }

        // ---- Volver a codificar ----
        /// <summary>
        /// En los archivos donde ffmpeg no salta con precision se empieza a leer bastante antes y se corta por los tiempos que lleva
        /// escritos el archivo, los unicos que valen igual para la imagen y el sonido. Eso (-copyts) es para todo el comando.
        /// </summary>
        const double Margin = 20;
        static bool Written(Plan plan) { return plan.Parts.Exists(p => !p.Source.Seekable); }

        static string Input(Part p, bool video)
        {
            if (!p.Source.Seekable)
            {
                double early = Math.Max(0, p.Start - Margin);
                return (early > 0 ? " -ss " + N(early) : "") + " -t " + N(p.End - early + 1) + " -i " + Ffmpeg.Quote(p.Source.Path);
            }
            // Para la imagen se entra un poco antes del fotograma y se sale un poco antes del siguiente: asi no falta ni sobra uno.
            double back = video ? 0.4 / p.Source.Fps : 0, from = p.Start - back;
            return (from > 0 ? " -ss " + N(from) : "") + " -t " + N(from > 0 ? p.Length : p.End - back) + " -i " + Ffmpeg.Quote(p.Source.Path);
        }

        static string Inputs(Plan plan)
        {
            string s = Written(plan) ? " -copyts" : "";
            foreach (var p in plan.Parts) s += Input(p, true);
            if (plan.HasAudio) foreach (var p in plan.Parts) s += Input(p, false);
            return s;
        }

        static string Graph(Plan plan)
        {
            int n = plan.Parts.Count;
            var g = new StringBuilder(" -filter_complex \"");
            bool same = true, slower = false;
            foreach (var p in plan.Parts)
            {
                same &= Math.Abs(p.Source.Fps - plan.Parts[0].Source.Fps) < 0.01;
                slower |= p.Source.Fps > plan.Fps + 0.01;
            }
            for (int i = 0; i < n; i++)
            {
                var s = plan.Parts[i].Source;
                double zero = s.Start - 0.4 / s.Fps;
                g.Append("[" + i + ":V:0]" + (s.Seekable ? "" : "trim=start=" + N(zero + plan.Parts[i].Start) + ":end=" + N(zero + plan.Parts[i].End) + ",") + "setpts=PTS-STARTPTS");
                if (slower || !same) g.Append(",fps=" + N(plan.Fps));
                if (plan.Options.Vertical)
                {
                    // El recorte 9:16 mas grande que entra en la imagen.
                    g.Append(",crop='min(iw,floor(ih*9/16/2)*2)':'min(ih,floor(iw*16/9/2)*2)':'(iw-ow)*" + N(Math.Max(0, Math.Min(1, plan.Options.CropX))) + "':'(ih-oh)/2'");
                }
                if (plan.Options.Vertical || s.ViewWidth != plan.Width || s.ViewHeight != plan.Height)
                    g.Append(",scale=" + plan.Width + ":" + plan.Height + ":force_original_aspect_ratio=decrease:force_divisible_by=2:flags=lanczos,pad="
                        + plan.Width + ":" + plan.Height + ":(ow-iw)/2:(oh-ih)/2");
                g.Append(",setsar=1,format=yuv420p[v" + i + "];");
            }
            if (plan.HasAudio) for (int i = 0; i < n; i++) g.Append(Sound(plan.Parts[i], n + i, n, Written(plan)) + "[s" + i + "];");
            for (int i = 0; i < n; i++) { g.Append("[v" + i + "]"); if (plan.HasAudio) g.Append("[s" + i + "]"); }
            g.Append("concat=n=" + n + ":v=1:a=" + (plan.HasAudio ? 1 : 0) + "[v]" + (plan.HasAudio ? "[a]" : "") + "\"");
            return g.ToString();
        }

        /// <summary>El sonido de un tramo, con su duracion exacta aunque falte un pedazo o no haya.</summary>
        /// <param name="written">Los tiempos llegan como estan escritos en el archivo, y no contados desde el comienzo del tramo.</param>
        static string Sound(Part p, int input, int parts, bool written)
        {
            string len = N(p.Length);
            if (!p.Source.HasAudio) return "anullsrc=r=48000:cl=stereo,atrim=duration=" + len;
            string s = "[" + input + ":a:0]" + (written ? "asetpts=PTS-" + N(p.Source.Start + p.Start) + "/TB," : "")
                + "aresample=48000:async=1:first_pts=0,aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=duration=" + len + ",asetpts=PTS-STARTPTS";
            // 5 ms de entrada y salida, para que la union no haga un chasquido.
            if (parts > 1 && p.Length > 0.05) s += ",afade=t=in:d=0.005,afade=t=out:d=0.005:st=" + N(p.Length - 0.005);
            return s;
        }

        static string Maps(Plan plan) { return " -map \"[v]\"" + (plan.HasAudio ? " -map \"[a]\"" : ""); }
        static string Audio(int kbps) { return " -c:a aac -b:a " + kbps + "k"; }
        static string Tail(string file) { return " -map_metadata -1 -map_chapters -1 -movflags +faststart -f mp4 -n " + Ffmpeg.Quote(file); }

        static void Shrink(Plan plan, string tmp, string work, Action<double> progress, CancellationToken cancel)
        {
            int kbps = plan.VideoKbps;
            string log = Ffmpeg.Quote(System.IO.Path.Combine(work, "pasada"));
            double[] done = { 0.35, 0.9, 0.97, 1 }; // el avance al terminar cada paso: si hay que repetir, la barra no vuelve atras
            // Dos pasadas: la primera mide y la segunda reparte los bits. Es lo que mejor clava el tamaño.
            Func<int, int, string> video = (pass, rate) => " -c:v libx264 -preset medium -profile:v high" + Encoder.Plain + " -b:v " + rate + "k -maxrate " + rate * 2
                + "k -bufsize " + rate * 2 + "k -pass " + pass + " -passlogfile " + log;
            Ffmpeg.Run(Inputs(plan) + Graph(plan) + " -map \"[v]\"" + video(1, kbps) + (plan.HasAudio ? " -map \"[a]\" -c:a pcm_s16le" : "") + " -f null -",
                plan.Seconds, p => progress(p * done[0]), cancel);
            for (int attempt = 0; ; attempt++) // casi siempre alcanza con uno
            {
                Ffmpeg.Run(Inputs(plan) + Graph(plan) + Maps(plan) + video(2, kbps) + (plan.HasAudio ? Audio(plan.AudioKbps) : "") + Tail(tmp),
                    plan.Seconds, p => progress(done[attempt] + p * (done[attempt + 1] - done[attempt])), cancel);
                long size = new FileInfo(tmp).Length;
                if (size <= plan.Options.MaxBytes) return;
                if (attempt == 2) throw new EditorException(L.T("No pude hacerlo entrar en ese tamaño. Probá con uno un poco mayor.", "It could not be made to fit in that size. Try a slightly larger one."));
                kbps = (int)(kbps * (double)plan.Options.MaxBytes / size * 0.96);
                File.Delete(tmp);
            }
        }

        static string N(double v) { return v.ToString("0.######", CultureInfo.InvariantCulture); }
    }

    /// <summary>El mejor codificador que de verdad funciona en esta PC. Se prueba una vez, la primera que hace falta.</summary>
    static class Encoder
    {
        /// <summary>
        /// Sin fotogramas B. Con ellos el .mp4 necesita una lista de edicion, y Windows no le hace caso: la imagen se veria hasta 45 ms
        /// despues que el sonido. Sacarlos cuesta poco: hasta 8 % de tamaño o, con tamaño fijo, un punto de VMAF.
        /// </summary>
        public const string Plain = " -bf 0";
        static string chosen;
        static readonly string[] Options =
        {
            " -c:v h264_nvenc -preset p5 -tune hq -rc vbr -cq 19 -b:v 0 -profile:v high" + Plain,
            " -c:v h264_amf -usage transcoding -quality quality -rc cqp -qp_i 19 -qp_p 21 -profile:v high" + Plain,
            " -c:v libx264 -preset veryfast -crf 18 -profile:v high" + Plain
        };
        public static string Quality()
        {
            if (chosen != null) return chosen;
            for (int i = 0; i < Options.Length - 1; i++)
                try
                {
                    Ffmpeg.Run(" -f lavfi -i color=black:s=640x360:r=30 -frames:v 3 -pix_fmt yuv420p" + Options[i] + " -f null -", 0, null, CancellationToken.None);
                    return chosen = Options[i];
                }
                catch (EditorException) { } // esa placa no esta, o no puede
            return chosen = Options[Options.Length - 1];
        }
    }

    static class Ffmpeg
    {
        static string path;
        public static string Path
        {
            get
            {
                if (path != null && File.Exists(path)) return path;
                var dirs = new List<string> { AppDomain.CurrentDomain.BaseDirectory };
                dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
                foreach (string raw in dirs)
                    try
                    {
                        string d = raw.Trim().Trim('"');
                        // Una entrada relativa buscaria en la carpeta del video: ahi podria haber cualquier cosa.
                        if (d.Length < 3 || !System.IO.Path.IsPathRooted(d)) continue;
                        string f = System.IO.Path.Combine(d, "ffmpeg.exe");
                        if (File.Exists(f)) return path = f;
                    }
                    catch (ArgumentException) { }
                return null;
            }
        }

        public static string Quote(string s) { return "\"" + s + "\""; }

        /// <summary>
        /// Windows no acepta comandos de mas de 32.767 letras, y con muchas partes y una ruta larga se pasa. Entonces los filtros van en
        /// un archivo y los videos se nombran desde su carpeta. Solo si hace falta: leer filtros de un archivo pide ffmpeg 7 o mas nuevo.
        /// </summary>
        static string Shorten(string args, out string dir, out string file)
        {
            dir = file = null;
            if (args.Length < 32000) return args;
            var graph = Regex.Match(args, "-filter_complex \"([^\"]*)\"");
            if (graph.Success)
            {
                file = System.IO.Path.GetTempFileName();
                File.WriteAllText(file, graph.Groups[1].Value, new UTF8Encoding(false));
                args = args.Substring(0, graph.Index) + "-/filter_complex " + Quote(file) + args.Substring(graph.Index + graph.Length);
            }
            var last = Regex.Match(args, "-i \"([^\"]*)\"", RegexOptions.RightToLeft); // las ultimas entradas son siempre videos
            if (last.Success) dir = System.IO.Path.GetDirectoryName(last.Groups[1].Value);
            while (dir != null && dir.Length > 200) dir = System.IO.Path.GetDirectoryName(dir); // la carpeta de trabajo si tiene limite
            return dir == null ? args : args.Replace("-i \"" + dir.TrimEnd('\\') + "\\", "-i \".\\");
        }

        /// <summary>Lo que hay que decir si el problema es el ffmpeg instalado y no el video, o null.</summary>
        public static string Unfit(string log)
        {
            return Regex.IsMatch(log, "Unknown encoder|Unrecognized option|Option not found|No such filter|Unknown bitstream filter|Unknown decoder")
                ? L.T("El ffmpeg de esta PC es viejo o le faltan partes. Instalá la versión completa: winget install Gyan.FFmpeg", "The ffmpeg on this PC is old or incomplete. Install the full version: winget install Gyan.FFmpeg") : null;
        }

        static Process Start(string args, out string file)
        {
            file = null;
            if (Path == null) throw new EditorException(L.T("Falta ffmpeg. Instalalo o copiá ffmpeg.exe junto al programa.", "ffmpeg is missing. Install it, or copy ffmpeg.exe next to the program."));
            string dir;
            args = Shorten(args, out dir, out file);
            var p = new Process
            {
                StartInfo = new ProcessStartInfo(Path, args)
                {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir ?? "", RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                }
            };
            try { p.Start(); } catch (Exception) { Forget(file); throw; }
            // Clipeo o un juego pueden estar corriendo: que exportar no les saque procesador.
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { } // ya termino
            Job.Add(p);
            return p;
        }

        static void Forget(string file) { if (file != null) try { File.Delete(file); } catch (Exception) { } }

        /// <summary>Entrega cada linea de la salida y devuelve los mensajes de ffmpeg.</summary>
        public static string Read(string args, Action<string> line)
        {
            string file;
            using (var p = Start(args, out file))
            {
                var log = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null && log.Length < 20000) lock (log) log.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                string l;
                while ((l = p.StandardOutput.ReadLine()) != null) line(l);
                p.WaitForExit();
                Forget(file);
                lock (log) return log.ToString();
            }
        }

        public static void Run(string args, double seconds, Action<double> progress, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            string file;
            using (var p = Start("-hide_banner -loglevel error -nostdin -progress pipe:1" + args, out file))
            using (cancel.Register(() => { try { p.Kill(); } catch (Exception) { } }))
            {
                var log = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null && log.Length < 4000) lock (log) log.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                string l;
                while ((l = p.StandardOutput.ReadLine()) != null)
                {
                    long us;
                    if (progress != null && seconds > 0 && l.StartsWith("out_time_us=") && long.TryParse(l.Substring(12), out us) && us > 0)
                        progress(Math.Min(1, us / 1e6 / seconds));
                }
                p.WaitForExit();
                Forget(file);
                cancel.ThrowIfCancellationRequested();
                if (p.ExitCode != 0)
                {
                    string err; lock (log) err = log.ToString().Trim();
                    if (err.Contains("No space left")) throw new EditorException(L.T("Se llenó el disco. Hacé lugar o elegí otra carpeta con Cambiar.", "The disk is full. Free some space or pick another folder with Change."));
                    if (err.Contains("Permission denied")) throw new EditorException(Motor.NoPermission);
                    if (Unfit(err) != null) throw new EditorException(Unfit(err));
                    if (err == "") throw new EditorException(L.T("ffmpeg falló sin decir por qué. Probá de nuevo; si sigue, volvé a instalarlo.", "ffmpeg failed without saying why. Try again; if it keeps happening, reinstall it."));
                    throw new EditorException(L.T("ffmpeg no pudo: ", "ffmpeg failed: ") + Regex.Replace(err.Split('\n')[0], @"^(\[[^\]]*\] )+", "").Trim());
                }
            }
        }
    }

    /// <summary>Si el programa se cierra de golpe, Windows cierra tambien los ffmpeg que haya abierto.</summary>
    static class Job
    {
        static readonly IntPtr handle = Create();
        public static void Add(Process p) { try { if (handle != IntPtr.Zero) AssignProcessToJobObject(handle, p.Handle); } catch (Exception) { } }

        static IntPtr Create()
        {
            IntPtr h = CreateJobObjectW(IntPtr.Zero, null);
            const int size = 144; // JOBOBJECT_EXTENDED_LIMIT_INFORMATION en 64 bits
            IntPtr info = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i += 4) Marshal.WriteInt32(info, i, 0);
            Marshal.WriteInt32(info, 16, 0x2000); // KILL_ON_JOB_CLOSE
            SetInformationJobObject(h, 9, info, size);
            Marshal.FreeHGlobal(info);
            return h;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr a, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr h, int c, IntPtr info, int size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr h, IntPtr p);
    }
}

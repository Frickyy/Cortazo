using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Editor
{
    /// <summary>
    /// Uso: pruebas.exe carpeta-de-salida grupo a.mp4 b.mp4 c.mp4 (a y c con la misma configuracion; b, con otra)
    /// Grupos: copia, exacto, tamano, raro (los videos que siguen a los tres primeros) y sincro (videos con un destello y un pitido en cada segundo; ver crear-videos.sh).
    /// </summary>
    static class Pruebas
    {
        static int bad;
        static string dir;
        static void Check(bool ok, string what) { if (!ok) bad++; Console.WriteLine((ok ? "OK   " : "MAL  ") + what); }

        /// <summary>La firma de cada paquete de video: si es igual, la imagen es la misma bit a bit.</summary>
        static List<string> Packets(string f)
        {
            var l = new List<string>();
            Ffmpeg.Read("-hide_banner -nostdin -i " + Ffmpeg.Quote(f) + " -map 0:V:0 -c copy -f framecrc -", x =>
            { if (!x.StartsWith("#")) { var p = x.Split(','); l.Add(p[4].Trim() + p[5].Trim()); } });
            return l;
        }
        /// <summary>La firma de cada imagen ya decodificada, en orden.</summary>
        static List<string> Images(string f)
        {
            var l = new List<string>();
            Ffmpeg.Read("-hide_banner -nostdin -i " + Ffmpeg.Quote(f) + " -map 0:V:0 -fps_mode passthrough -f framemd5 -", x => { if (!x.StartsWith("#")) l.Add(x.Split(',')[5].Trim()); });
            return l;
        }
        static double AudioSeconds(string f)
        {
            double n = 0;
            Ffmpeg.Read("-hide_banner -nostdin -i " + Ffmpeg.Quote(f) + " -map 0:a:0 -f framecrc -", x => { if (!x.StartsWith("#")) n += long.Parse(x.Split(',')[3].Trim()); });
            return n / 48000;
        }
        static string Errors(string f)
        {
            string e = "";
            try { Ffmpeg.Run(" -i " + Ffmpeg.Quote(f) + " -f null -", 0, null, CancellationToken.None); } catch (Exception x) { e = x.Message; }
            return e;
        }
        static Source Make(string name, IList<Part> parts, Options o, out Plan plan)
        {
            string f = Path.Combine(dir, name + ".mp4");
            if (File.Exists(f)) File.Delete(f);
            plan = Motor.Prepare(parts, o);
            var sw = Stopwatch.StartNew();
            double last = -1; bool back = false;
            Motor.Run(plan, f, p => { if (p < last - 1e-9) back = true; last = p; }, CancellationToken.None);
            var s = Source.Open(f);
            Console.WriteLine("     " + name + ": " + (plan.Copy ? "copia" : "codifica") + ", " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s, " + (new FileInfo(f).Length / 1e6).ToString("0.00") + " MB, "
                + s.Width + "x" + s.Height + " a " + s.Fps.ToString("0.#") + ", " + s.Frames.Length + " fotogramas, " + s.Duration.ToString("0.000") + " s" + (plan.Reason != null ? " (" + plan.Reason + ")" : ""));
            Check(Math.Abs(s.Duration - plan.Seconds) < 1.5 / plan.Fps, name + ": dura lo previsto (" + plan.Seconds.ToString("0.000") + ")");
            double gap = 0; for (int i = 1; i < s.Frames.Length; i++) gap = Math.Max(gap, s.Frames[i].Time - s.Frames[i - 1].Time);
            double own = 1 / plan.Fps; // el original puede traer sus propios huecos
            foreach (var p in plan.Parts) for (int i = 1; i < p.Source.Frames.Length; i++) if (p.Source.Frames[i - 1].Time > p.Start - 1e-4 && p.Source.Frames[i].Time < p.End) own = Math.Max(own, p.Source.Frames[i].Time - p.Source.Frames[i - 1].Time);
            Check(gap < own + 0.6 / plan.Fps, name + ": sin saltos en la imagen (" + (gap * 1000).ToString("0.0") + " ms)");
            Check(s.Frames[0].Time < 0.001, name + ": imagen y sonido arrancan juntos (" + (s.Frames[0].Time * 1000).ToString("0.0") + " ms)");
            Check(!back, name + ": el avance no retrocede");
            Check(!plan.HasAudio || Math.Abs(AudioSeconds(f) - plan.Seconds) < 0.05, name + ": el sonido dura igual que la imagen");
            Check(Errors(f) == "", name + ": se decodifica sin errores");
            Check(plan.Copy || !s.Reordered, name + ": lo recodificado sale sin fotogramas B, para los reproductores que ignoran la lista de edicion");
            return s;
        }
        /// <summary>Los momentos en que algo pasa de un limite, con lo que escribe un filtro de ffmpeg.</summary>
        static List<double> Rises(string args, string key, double limit)
        {
            var l = new List<double>(); double t = 0, last = -9;
            Ffmpeg.Read("-hide_banner -nostdin -v error " + args, x =>
            {
                int i = x.IndexOf("pts_time:"); if (i >= 0) { t = double.Parse(x.Substring(i + 9).Trim(), System.Globalization.CultureInfo.InvariantCulture); return; }
                i = x.IndexOf(key + "="); double v;
                if (i >= 0 && double.TryParse(x.Substring(i + key.Length + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v > limit) { if (t - last > 0.3) l.Add(t); last = t; }
            });
            return l;
        }
        /// <summary>El sonido respecto de la imagen, en ms: la peor diferencia entre cada destello y su pitido.</summary>
        static void Sync(string name, List<Part> parts, Options o)
        {
            Plan plan; var r = Make(name, parts, o, out plan);
            var light = Rises("-i " + Ffmpeg.Quote(r.Path) + " -map 0:V:0 -fps_mode passthrough -vf \"signalstats,metadata=mode=print:key=lavfi.signalstats.YAVG:file=-\" -f null -", "YAVG", 120);
            var beep = Rises("-i " + Ffmpeg.Quote(r.Path) + " -map 0:a:0 -af \"asetnsamples=n=48,astats=metadata=1:reset=1:measure_overall=Peak_level:measure_perchannel=none,ametadata=mode=print:file=-\" -f null -", "Peak_level", -10);
            double worst = 0; int pairs = 0;
            foreach (double t in light) { double best = 9; foreach (double b in beep) if (Math.Abs(b - t) < Math.Abs(best)) best = b - t; if (Math.Abs(best) < 0.4) { pairs++; if (Math.Abs(best) > Math.Abs(worst)) worst = best; } }
            Check(pairs >= 3 && pairs >= light.Count - 1 && Math.Abs(worst) < 0.004, name + ": imagen y sonido juntos (" + pairs + " de " + light.Count + " destellos, peor " + (worst * 1000).ToString("0.0") + " ms)");
        }

        static int Count(Source s, double a, double b) { return s.Frames.Count(f => f.Time >= a - 1e-4 && f.Time < b - 1e-4); }

        static int Main(string[] a)
        {
            dir = a[0]; Directory.CreateDirectory(dir);
            var sw = Stopwatch.StartNew();
            if (a[1] == "sincro")
            {
                var all = a.Skip(2).Select(f => Source.Open(f)).ToList();
                foreach (var s in all)
                {
                    string name = Path.GetFileName(s.Path).Replace('.', '-');
                    Func<List<Part>> two = () => new List<Part> { new Part(s, 1.7, 5.3), new Part(s, 6.6, 9.4) };
                    Sync("sincro-rapido-" + name, two(), new Options());
                    Sync("sincro-exacto-" + name, two(), new Options { Exact = true });
                }
                if (all.Count > 1) Sync("sincro-mezcla", all.Select(s => new Part(s, 2.4, 5.6)).ToList(), new Options());
                Console.WriteLine(bad == 0 ? "TODO BIEN" : bad + " MAL");
                return bad;
            }
            Source A = Source.Open(a[2]), B = Source.Open(a[3]), C = Source.Open(a[4]);
            Console.WriteLine("abrir los tres: " + sw.ElapsedMilliseconds + " ms");
            Plan p;
            if (a[1] == "copia")
            {
                var src = Packets(a[2]);
                var r = Make("copia-una", new[] { new Part(A, 3.4, 9.7) }, new Options(), out p);
                Check(p.Copy && Math.Abs(p.Parts[0].Start - 3) < 1e-3 && Math.Abs(p.Parts[0].End - 9.7) < 0.01, "empieza en el segundo anterior y termina exacto");
                var got = Packets(r.Path); int at = A.FrameAt(3);
                Check(got.SequenceEqual(src.Skip(at).Take(got.Count)) && got.Count == Count(A, 3, 9.7), "la imagen es identica bit a bit (" + got.Count + " fotogramas)");
                r = Make("copia-sacar-medio", new[] { new Part(A, 0, 5), new Part(A, 12, A.Duration) }, new Options(), out p);
                got = Packets(r.Path);
                Check(got.SequenceEqual(src.Take(Count(A, 0, 5)).Concat(src.Skip(A.FrameAt(12)))), "sin el medio, el resto es identico");
                r = Make("copia-unir", new[] { new Part(A, 1, 4), new Part(C, 2, 6), new Part(A, 20, 22) }, new Options(), out p);
                Check(p.Copy, "dos clips con la misma configuracion se unen copiando");
                var srcC = Packets(a[4]);
                Check(Packets(r.Path).SequenceEqual(src.Skip(60).Take(180).Concat(srcC.Skip(C.FrameAt(2)).Take(240)).Concat(src.Skip(A.FrameAt(20)).Take(120))), "la union es identica a los originales");
                Make("copia-vecinos", new[] { new Part(A, 2.2, 4.5), new Part(A, 4.8, 7) }, new Options(), out p);
                Check(p.Parts.Count == 1, "dos tramos que se pisan al ajustar no repiten imagen");
            }
            else if (a[1] == "exacto")
            {
                Make("exacto-una", new[] { new Part(A, 3.4, 9.7) }, new Options { Exact = true }, out p);
                Check(Source.Open(Path.Combine(dir, "exacto-una.mp4")).Frames.Length == Count(A, 3.4, 9.7), "tiene justo los fotogramas marcados");
                var r = Make("exacto-distintos", new[] { new Part(A, 0, 2.5), new Part(B, 5.25, 8), new Part(C, 1, 2) }, new Options(), out p);
                Check(!p.Copy && p.Reason != null && r.Width == 1920, "une videos de distinta resolucion y dice por que codifica");
                Make("vertical", new[] { new Part(A, 3, 8) }, new Options { Vertical = true, CropX = 0.5 }, out p);
            }
            else if (a[1] == "tamano")
            {
                foreach (int mb in new[] { 25, 10, 5 })
                {
                    var r = Make("max-" + mb, new[] { new Part(A, 0, A.Duration) }, new Options { MaxBytes = mb * 1000000L }, out p);
                    long n = new FileInfo(r.Path).Length;
                    Check(n <= mb * 1000000L && n > mb * 1000000L * 0.85, "entra en " + mb + " MB y lo aprovecha (" + (n / 1e6).ToString("0.00") + ")");
                }
            }
            else
            {
                string f = Path.Combine(dir, "cancelado.mp4"); File.Delete(f);
                p = Motor.Prepare(new[] { new Part(A, 0, A.Duration) }, new Options { MaxBytes = 10000000, Exact = true });
                var stop = new CancellationTokenSource(); stop.CancelAfter(150);
                bool cancelled = false;
                try { Motor.Run(p, f, x => { }, stop.Token); } catch (OperationCanceledException) { cancelled = true; }
                Check(cancelled && !File.Exists(f) && Directory.GetFiles(dir, "~*").Length == 0, "al cancelar no queda nada");
                Expect("no pisa un archivo", () => { File.WriteAllText(f, "x"); Motor.Run(Motor.Prepare(new[] { new Part(A, 0, 1) }, new Options()), f, x => { }, CancellationToken.None); });
                Check(File.ReadAllText(f) == "x", "el archivo que ya estaba sigue igual"); File.Delete(f);
                Expect("nada marcado", () => Motor.Prepare(new[] { new Part(A, 5, 5) }, new Options()));
                Expect("tamaño imposible", () => Motor.Prepare(new[] { new Part(A, 0, A.Duration) }, new Options { MaxBytes = 100000 }));
                string t = Path.Combine(dir, "no-es-video.mp4"); File.WriteAllText(t, "hola"); Expect("archivo dañado", () => Source.Open(t));
                Expect("archivo que no existe", () => Source.Open(t + "x"));
                foreach (string extra in a.Skip(5))
                {
                    var s = Source.Open(extra);
                    Console.WriteLine("     " + Path.GetFileName(extra) + ": " + s.Codec + " " + s.Width + "x" + s.Height + " giro " + s.Rotation + ", B " + s.Reordered + ", sonido " + s.HasAudio + ", cortes " + s.Keys.Length + ", inicio " + s.Start);
                    var all = Images(extra);
                    var r = Make("raro-" + Path.GetFileNameWithoutExtension(extra), new[] { new Part(s, 2.3, 4.1), new Part(s, 6.2, 7.3) }, new Options(), out p);
                    if (p.Copy) { var got = Images(r.Path); Check(got.SequenceEqual(p.Parts.SelectMany(x => all.Skip(s.FrameAt(x.Start)).Take(Count(s, x.Start, x.End)))), "copiado identico, sin fotogramas de mas ni de menos"); }
                    Check(r.Rotation == (p.Copy ? s.Rotation : 0) && r.ViewWidth == s.ViewWidth, "conserva el giro");
                    Make("raroexacto-" + Path.GetFileNameWithoutExtension(extra), new[] { new Part(s, 2.3, 4.1), new Part(s, 6.2, 7.3) }, new Options { Exact = true }, out p);
                    Check(Source.Open(Path.Combine(dir, "raroexacto-" + Path.GetFileNameWithoutExtension(extra) + ".mp4")).Frames.Length == p.Parts.Sum(x => Count(s, x.Start, x.End)), "exacto: justo los fotogramas marcados");
                }
            }
            Console.WriteLine(bad == 0 ? "TODO BIEN" : bad + " MAL");
            return bad;
        }
        static void Expect(string what, Action act)
        {
            string m = null;
            try { act(); } catch (EditorException e) { m = e.Message; }
            Check(m != null, what + " -> " + (m ?? "no aviso"));
        }
    }
}

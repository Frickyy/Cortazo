using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Editor
{
    /// <summary>
    /// Archivos raros: abre cada uno y lo guarda de las cuatro formas. Uso: raros.exe carpeta-de-salida video [mas videos]
    /// No comprueba que se vea bien: que no falle, que dure lo previsto, que se decodifique sin errores y que los avisos se entiendan.
    /// </summary>
    static class Raros
    {
        static int bad;
        static string Errors(string f)
        {
            try { Ffmpeg.Run(" -i " + Ffmpeg.Quote(f) + " -f null -", 0, null, CancellationToken.None); return ""; } catch (Exception x) { return x.Message; }
        }
        static int Main(string[] a)
        {
            string dir = a[0]; Directory.CreateDirectory(dir);
            foreach (string file in a.Skip(1))
            {
                string name = Path.GetFileName(file); Source s;
                try { s = Source.Open(file); }
                catch (EditorException e) { Console.WriteLine("AVISO " + name + ": " + e.Message); continue; }
                catch (Exception e) { bad++; Console.WriteLine("MAL   " + name + ": " + e.GetType().Name + " " + e.Message); continue; }
                Console.WriteLine("ABRE  " + name + ": " + s.Codec + " " + s.Width + "x" + s.Height + " giro " + s.Rotation + " a " + s.Fps.ToString("0.##") + ", " + s.Frames.Length + " fotogramas, " + s.Duration.ToString("0.000") + " s desde " + s.Frames[0].Time.ToString("0.000") + ", inicio " + s.Start + ", B " + s.Reordered + ", escondidos " + s.Hidden.Length + ", claves " + s.Keys.Length + ", sonido " + s.HasAudio);
                double z = s.Frames[0].Time, n = s.Duration - z;
                foreach (var o in new[] { new Options(), new Options { Exact = true }, new Options { MaxBytes = 1000000 }, new Options { Vertical = true, CropX = 0.3 } })
                {
                    string kind = o.Exact ? "exacto" : o.MaxBytes > 0 ? "1 MB" : o.Vertical ? "vertical" : "al instante", f = Path.Combine(dir, "salida.mp4"); File.Delete(f);
                    try
                    {
                        var plan = Motor.Prepare(n < 1 ? new[] { new Part(s, z, s.Duration) } : new[] { new Part(s, z + n * 0.12, z + n * 0.41), new Part(s, z + n * 0.63, z + n * 0.87) }, o);
                        Motor.Run(plan, f, p => { }, CancellationToken.None);
                        var r = Source.Open(f); string e = Errors(f);
                        int want = plan.Parts.Sum(p => p.Source.Frames.Count(q => q.Time >= p.Start - 1e-4 && q.Time < p.End - 1e-4));
                        bool ok = e == "" && Math.Abs(r.Duration - plan.Seconds) < 1.6 / plan.Fps && (Math.Abs(plan.Fps - s.Fps) > 0.1 || r.Frames.Length == want) && (r.Width & 1) == 0 && (o.MaxBytes == 0 || new FileInfo(f).Length <= o.MaxBytes);
                        if (!ok) bad++;
                        Console.WriteLine((ok ? "  bien " : "  MAL  ") + kind + (plan.Copy ? " (copia)" : "") + ": " + r.ViewWidth + "x" + r.ViewHeight + ", " + r.Frames.Length + " de " + want + " fotogramas, " + r.Duration.ToString("0.000") + " de " + plan.Seconds.ToString("0.000") + " s, empieza en " + r.Frames[0].Time.ToString("0.000") + (e != "" ? " ERROR " + e : "") + (kind == "al instante" && plan.Reason != null ? " [" + plan.Reason + "]" : ""));
                    }
                    catch (EditorException e) { bad++; Console.WriteLine("  MAL  " + kind + ": " + e.Message); }
                    catch (Exception e) { bad++; Console.WriteLine("  MAL  " + kind + ": " + e.GetType().Name + " " + e.Message); }
                    finally { File.Delete(f); }
                }
            }
            Console.WriteLine(bad == 0 ? "TODO BIEN" : bad + " MAL");
            return bad;
        }
    }
}

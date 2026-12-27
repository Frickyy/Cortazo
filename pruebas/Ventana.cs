using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using L = Vistazo.L;
using Btn = Vistazo.Btn;

namespace Editor
{
    /// <summary>
    /// Maneja la ventana entera con mensajes de mouse y teclado, fuera de la pantalla y sin foco.
    /// Uso: ventana.exe grupo carpeta-de-salida video.mp4 [mas videos]
    /// </summary>
    static class Ventana
    {
        class Quiet : EditorForm
        {
            public int Asked; public bool Answer;
            // Cada proceso en otro lugar: Windows solo da el clic a la ventana que esta arriba en ese punto.
            // El lugar (0, 1, 2...) sale de la variable LUGAR.
            static readonly int left = -6000 - int.Parse(Environment.GetEnvironmentVariable("LUGAR") ?? "0") * 1700;
            public Quiet(string[] files, Size size) : base(files) { ShowInTaskbar = false; MinimumSize = Size.Empty; Bounds = new Rectangle(left, 40, size.Width, size.Height); }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000; return p; } }
            protected override bool Ask(string text) { Asked++; return Answer; }
        }
        const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        static Quiet f;
        static int bad, good;
        static string dir;

        static T G<T>(object o, string n) { var t = o.GetType(); FieldInfo x = null; while (x == null && t != null) { x = t.GetField(n, All); t = t.BaseType; } return (T)x.GetValue(o); }
        static void Ok(string what, bool ok, string extra = "") { if (ok) good++; else bad++; if (!ok) Console.WriteLine("MAL  " + what + (extra == "" ? "" : "  -> " + extra)); }
        static void W(double s) { var w = Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(2); } while (w.Elapsed.TotalSeconds < s); }
        static bool Until(Func<bool> ok, double s = 8) { var w = Stopwatch.StartNew(); while (!ok()) { if (w.Elapsed.TotalSeconds > s) return false; Application.DoEvents(); Thread.Sleep(2); } return true; }

        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
        static IntPtr At(int x, int y) { return (IntPtr)((y << 16) | (x & 0xFFFF)); }
        static void Down(Control c, int x, int y) { SendMessage(c.Handle, 0x201, (IntPtr)1, At(x, y)); Application.DoEvents(); }
        static void Move(Control c, int x, int y, bool held = true) { SendMessage(c.Handle, 0x200, (IntPtr)(held ? 1 : 0), At(x, y)); Application.DoEvents(); }
        static void Up(Control c, int x, int y) { SendMessage(c.Handle, 0x202, IntPtr.Zero, At(x, y)); Application.DoEvents(); }
        static void Click(Control c) { Down(c, c.Width / 2, c.Height / 2); Up(c, c.Width / 2, c.Height / 2); }
        static void Click(Control c, int x, int y) { Down(c, x, y); Up(c, x, y); }
        static readonly MethodInfo cmd = typeof(EditorForm).GetMethod("ProcessCmdKey", All);
        static void Key(Keys k) { cmd.Invoke(f, new object[] { new Message(), k }); Application.DoEvents(); }

        static Project P { get { return G<Project>(f, "project"); } }
        static Player Pl { get { return G<Player>(f, "player"); } }
        static Timeline Tl { get { return G<Timeline>(f, "timeline"); } }
        static SidePanel Side { get { return G<SidePanel>(f, "side"); } }
        static Plan ThePlan { get { return G<Plan>(f, "plan"); } }
        static Vistazo.Engine Motor_ { get { return G<Vistazo.Engine>(Pl, "engine"); } }
        static Btn_ B(string n) { return new Btn_ { C = G<Control>(f, n) }; }
        class Btn_ { public Control C; public void Press() { Click(C); } }
        static Control S_(string n) { return G<Control>(Side, n); }
        static int X(double t) { return (int)Math.Round((double)typeof(Timeline).GetMethod("X", All).Invoke(Tl, new object[] { t })); }
        static int Mid { get { return Tl.Height / 2; } }
        /// <summary>Quieto: la imagen ya es la del marcador.</summary>
        static bool Still() { W(0.02); return Until(() => Pl.Source != null && G<bool>(Pl, "ready") && !G<bool>(Pl, "seek") && !G<bool>(Pl, "show") && !Motor_.Seeking && G<int>(Motor_, "steps") == 0) && Settle(); }
        /// <summary>Que lleguen los avisos del motor.</summary>
        static bool Settle() { W(0.02); return true; }
        /// <summary>El fotograma que tiene puesto el motor, contado desde el primero.</summary>
        static int Shown()
        {
            object cur = typeof(Vistazo.Engine).GetField("current", All).GetValue(Motor_);
            if (cur == null) return -1; // no hay ninguno puesto
            double t = ((Vistazo.Frame)cur).Time / 1e7 - G<double>(Pl, "shift");
            return Pl.Source.FrameAt(t);
        }
        static string Pieces() { return string.Join(" ", P.Pieces.Select(p => (p.Off ? "x" : "") + p.Start.ToString("0.00") + "-" + p.End.ToString("0.00"))); }

        static Bitmap Shot(string name)
        {
            f.Refresh(); W(0.15);
            var b = new Bitmap(f.Width, f.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(b)) { IntPtr dc = g.GetHdc(); PrintWindow(f.Handle, dc, 2); g.ReleaseHdc(dc); }
            if (name != null) b.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
            return b;
        }
        /// <summary>El brillo del centro de la imagen, que en los videos de prueba dice que fotograma es (de 0 a 63).</summary>
        static int Level()
        {
            using (var b = Shot(null))
            {
                var c = G<Panel>(f, "screen"); var p = c.PointToScreen(new Point(c.Width / 2, c.Height / 2));
                return (int)Math.Round((b.GetPixel(p.X - f.Left, p.Y - f.Top).G / 255.0 * 219 + 16 - 32) / 3);
            }
        }
        static void Open(params string[] files) { OpenAt(new Size(1180, 720), files); }
        static void OpenAt(Size size, params string[] files)
        {
            if (f != null) { f.Close(); W(0.1); }
            File.WriteAllText(Path.Combine(Application.StartupPath, "cortazo.ini"), "volumen=3\r\nidioma=" + L.Code + "\r\n");
            f = new Quiet(files, size); f.Show();
            if (files.Length > 0) { Ok("abre " + Path.GetFileName(files[0]), Until(() => !P.Empty) && Still()); }
        }

        [STAThread]
        static int Main(string[] a)
        {
            if (Process.GetProcessesByName("cs2").Length > 0) { Console.WriteLine("Hay un juego abierto: no se prueba."); return 9; }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => { bad++; Console.WriteLine("EXCEPCION " + e.Exception); };
            L.Use(Environment.GetEnvironmentVariable("IDIOMA") ?? "es"); // las comprobaciones de textos estan en español
            dir = a[1]; Directory.CreateDirectory(dir);
            var v = a.Skip(2).ToArray();
            typeof(Ventana).GetMethod(a[0], All | BindingFlags.Static).Invoke(null, new object[] { v });
            if (f != null) f.Close();
            Console.WriteLine(a[0] + ": " + (bad == 0 ? "TODO BIEN, " + good + " comprobaciones" : bad + " MAL, " + good + " bien"));
            return bad;
        }

        // ---- Capturas para mirar ----
        static void capturas(string[] v)
        {
            Open(); W(0.3); Shot("1-vacia");
            Open(v[0]); W(1.5); Shot("2-abierto");
            // Quitar un pedazo del medio y recortar las puntas.
            Tl.Focus();
            Click(Tl, X(6.3), 5); Key(Keys.I); Click(Tl, X(20.4), 5); Key(Keys.C); Click(Tl, X(31.7), 5); Key(Keys.C); Click(Tl, X(25), Mid); Key(Keys.Delete); Click(Tl, X(44.2), 5); Key(Keys.O);
            Click(Tl, X(12), 5); Still(); Shot("3-cortado");
            Click(S_("exact")); W(0.1); Shot("4-exacto");
            Click(S_("chat")); W(0.1); Shot("5-chat");
            Click(S_("vertical")); Still(); W(0.2); Shot("6-vertical");
            Click(S_("free")); Click(S_("normal")); Click(S_("quick")); Still();
            Click(Tl, X(25), Mid); Still(); Shot("7-parte-quitada");
            if (v.Length > 1)
            {
                Open(v); W(1.5); Shot("8-varios");
                OpenAt(new Size(936, 619), v[0]); W(1); Shot("9-chica");
            }
        }
        // ---- Los dos idiomas ----
        /// <summary>Cambiarlo con un video abierto no pierde nada de lo hecho.</summary>
        static void idioma(string[] v)
        {
            Open(v[0]); Click(Tl, X(P.Length * 0.3), 5); Still(); Key(Keys.C); Key(Keys.Delete); string was = Pieces();
            string es = S_("title").Text; var menu = G<ContextMenuStrip>(f, "general");
            menu.Items[3].PerformClick(); W(0.3);
            Ok("pasa a ingles", L.Code == "en" && S_("save").Text == "Save" && G<Btn>(f, "cut").Text == "Cut" && S_("title").Text.StartsWith("Result: "), S_("title").Text);
            Ok("los cortes quedan igual", Pieces() == was && P.CanUndo, Pieces()); Shot("ingles");
            string file = Save(); Ok("guarda con el nombre en ingles", Path.GetFileName(file).EndsWith("(trimmed).mp4") && S_("title").Text.StartsWith("Done"), file);
            Open(file); File.Delete(Path.Combine(dir, "x")); Ok("no junta marcas en los nombres", !Path.GetFileName((string)typeof(EditorForm).GetMethod("Output", All).Invoke(f, null)).Contains("trimmed) ("));
            menu = G<ContextMenuStrip>(f, "general"); menu.Items[2].PerformClick(); W(0.3); Ok("vuelve a español", G<Btn>(f, "cut").Text == "Cortar" && S_("save").Text == "Guardar");
            f.Close(); Ok("se recuerda", File.ReadAllText(Path.Combine(Application.StartupPath, "cortazo.ini")).Contains("idioma=es")); f = null;
        }

        // ---- Lo que se ve es lo que se guarda ----
        /// <summary>El numero de fotograma (de 0 a 63) de cada imagen de un video de prueba.</summary>
        static List<int> Levels(string file)
        {
            var l = new List<int>();
            Ffmpeg.Read("-hide_banner -nostdin -v error -i " + Ffmpeg.Quote(file) + " -map 0:V:0 -fps_mode passthrough -vf \"crop=16:16,signalstats,metadata=mode=print:key=lavfi.signalstats.YAVG:file=-\" -f null -",
                x => { int i = x.IndexOf("YAVG="); if (i >= 0) l.Add((int)Math.Round((double.Parse(x.Substring(i + 5), System.Globalization.CultureInfo.InvariantCulture) - 32) / 3)); });
            return l;
        }
        static string Save(double limit = 40)
        {
            Click(S_("save"));
            Ok("termina de guardar", Until(() => G<object>(f, "saving") == null, limit));
            string file = G<string>(f, "saved");
            Ok("queda el archivo", file != null && File.Exists(file), S_("title").Text + " / " + S_("detail").Text);
            return file;
        }

        static void exactitud(string[] v)
        {
            var r = new Random(3);
            foreach (string video in v)
            {
                string name = Path.GetFileName(video), copy = Path.Combine(dir, name);
                File.Copy(video, copy, true);
                foreach (string old in Directory.GetFiles(dir, Path.GetFileNameWithoutExtension(name) + " (*")) File.Delete(old);
                var level = Levels(copy);
                Open(copy);
                Ok(name + ": el editor cuenta los mismos fotogramas que ffmpeg", Pl.Source.Frames.Length == level.Count, Pl.Source.Frames.Length + " y " + level.Count);
                Action<string> same = what =>
                {
                    Still();
                    int k = Pl.Source.FrameAt(Pl.At), shown = Shown(), pixel = Level();
                    for (int i = 0; i < 5 && pixel != level[k]; i++) { W(0.03); pixel = Level(); }
                    Ok(name + ": " + what, shown == k && pixel == level[k], "marcador en el " + k + " (" + level[k] + "), motor en el " + shown + ", en pantalla " + pixel);
                };
                double n = P.Length;
                for (int i = 0; i < 12; i++)
                {
                    Click(Tl, X(r.NextDouble() * n * 0.94), 5); same("salto");
                    int step = r.Next(2) == 0 ? 1 : -1, before = Pl.Source.FrameAt(Pl.At);
                    for (int j = 0; j < 4; j++) { Key(step > 0 ? Keys.OemPeriod : Keys.Oemcomma); Until(() => G<int>(Motor_, "steps") == 0, 2); }
                    same("paso a paso");
                    int want = Math.Max(0, Math.Min(Pl.Source.Frames.Length - 1, before + 4 * step));
                    Ok(name + ": cuatro pasos son cuatro fotogramas", Pl.Source.FrameAt(Pl.At) == want, before + " -> " + Pl.Source.FrameAt(Pl.At));
                }
                // Marcar mirando la imagen, y comparar con lo guardado.
                Click(Tl, X(n * 0.21), 5); Key(Keys.OemPeriod); same("comienzo"); int first = Pl.Source.FrameAt(Pl.At); Key(Keys.I);
                Click(Tl, X(n * 0.38), 5); same("corte 1"); int hole = Pl.Source.FrameAt(Pl.At); Key(Keys.C);
                Click(Tl, X(n * 0.52), 5); same("corte 2"); int back = Pl.Source.FrameAt(Pl.At); Key(Keys.C);
                Click(Tl, X(n * 0.45), Mid); Still(); Key(Keys.Delete);
                Click(Tl, X(n * 0.71), 5); same("final"); int last = Pl.Source.FrameAt(Pl.At); Key(Keys.O);
                var want2 = level.Skip(first).Take(hole - first).Concat(level.Skip(back).Take(last - back + 1)).ToList();
                Click(S_("exact"));
                var got = Levels(Save());
                Ok(name + ": exacto guarda justo lo marcado", got.SequenceEqual(want2), got.Count + " fotogramas contra " + want2.Count + "; empieza " + string.Join(" ", got.Take(3)) + " y se marco " + string.Join(" ", want2.Take(3)) + "; termina " + got.Last() + " y se marco " + want2.Last());
                Click(S_("quick"));
                if (ThePlan.Copy)
                {
                    // Al instante: lo marcado, mas lo que el panel dice que sobra.
                    var real = ThePlan.Parts.SelectMany(p => level.Skip(Pl.Source.FrameAt(p.Start)).Take(Pl.Source.Frames.Count(q => q.Time > p.Start - 1e-4 && q.Time < p.End - 1e-4))).ToList();
                    double added = ThePlan.Added;
                    got = Levels(Save());
                    Ok(name + ": al instante guarda lo que dice", got.SequenceEqual(real) && Math.Abs((got.Count - want2.Count) / Pl.Source.Fps - added) < 0.02, got.Count + " contra " + real.Count + ", de mas " + added);
                    Console.WriteLine("     " + name + ": al instante, " + added.ToString("0.00") + " s de mas");
                }
                else Console.WriteLine("     " + name + ": no se puede al instante (" + ThePlan.Reason + ")");
            }
        }

        // ---- Reproducir ----
        static void saltos(string[] v)
        {
            foreach (string video in v)
            {
                Open(video);
                string name = Path.GetFileName(video);
                double n = P.Length;
                var marks = new[] { 0.05, 0.13, 0.2, 0.29, 0.36, 0.42 };
                foreach (double m in marks) { Click(Tl, X(n * m), 5); Key(Keys.C); }
                foreach (double m in new[] { 0.02, 0.16, 0.32, 0.6 }) { Click(Tl, X(n * m), Mid); Key(Keys.Delete); }
                var off = P.Pieces.Where(p => p.Off).ToList();
                Ok(name + ": cuatro partes quitadas", off.Count == 4, Pieces());
                Key(Keys.Home); Still(); Key(Keys.Space);
                var seen = new List<double[]>(); var sw = Stopwatch.StartNew(); int prev = -1;
                Ok(name + ": termina solo", Until(() =>
                {
                    int k = G<bool>(Pl, "ready") ? Shown() : prev;
                    if (k != prev) { seen.Add(new[] { sw.Elapsed.TotalMilliseconds, k }); prev = k; }
                    return !Pl.Playing;
                }, 40));
                var s = Pl.Source;
                seen.RemoveAt(0); // donde estaba al empezar
                int wrong = seen.Count(q => off.Any(p => s.Frames[(int)q[1]].Time > p.Start - 1e-4 && s.Frames[(int)q[1]].Time < p.End - 1e-4));
                Ok(name + ": nunca muestra lo quitado", wrong == 0, wrong + " fotogramas: " + string.Join(" ", seen.Select((q, i) => new { q, i }).Where(z => off.Any(p => s.Frames[(int)z.q[1]].Time > p.Start - 1e-4 && s.Frames[(int)z.q[1]].Time < p.End - 1e-4)).Select(z => z.q[1] + " a los " + z.q[0].ToString("0") + " ms, entre " + (z.i > 0 ? seen[z.i - 1][1].ToString() : "-") + " y " + (z.i + 1 < seen.Count ? seen[z.i + 1][1].ToString() : "-"))) + "; " + Pieces());
                var jumps = new List<double>(); int early = 0;
                for (int i = 1; i < seen.Count; i++) if (seen[i][1] - seen[i - 1][1] > 20)
                { jumps.Add(seen[i][0] - seen[i - 1][0]); early = Math.Max(early, (int)Math.Round((P.KeptUntil(s, s.Frames[(int)seen[i - 1][1]].Time) - s.Frames[(int)seen[i - 1][1]].Time) * s.Fps) - 1); }
                Ok(name + ": hace todos los saltos", jumps.Count == 2, jumps.Count.ToString());
                double real = P.Kept, took = sw.Elapsed.TotalSeconds;
                Ok(name + ": dura lo que dice", Math.Abs(took - real) < 0.6, took.ToString("0.00") + " s contra " + real.ToString("0.00"));
                Ok(name + ": queda en el ultimo que se guarda", Still() && Shown() == s.FrameAt(P.Pieces.Last(p => !p.Off).End - 0.001) && Shown() == s.FrameAt(Pl.At), Shown().ToString());
                Console.WriteLine("     " + name + ": en cada salto la imagen queda quieta " + string.Join(" y ", jumps.Select(j => j.ToString("0"))) + " ms; se pierden hasta " + early + " fotogramas antes del corte");
                Key(Keys.Space); W(0.5);
                Ok(name + ": al volver a apretar, empieza de nuevo", Pl.Playing && Pl.At < P.Pieces.First(p => !p.Off).Start + 1.2, Pl.At.ToString());
                Click(Tl, X(n * 0.16), Mid); W(0.1);
                Ok(name + ": al tocar algo quitado, pausa ahi", !Pl.Playing && Still() && s.FrameAt(Pl.At) == Shown(), Pl.Playing + " " + Shown());
                Key(Keys.Space); W(0.4);
                Ok(name + ": y sigue con la parte que viene", Pl.Playing && Pl.At >= n * 0.2 - 0.1 && Pl.At < n * 0.2 + 1, Pl.At.ToString());
                Key(Keys.Space);
            }
        }

        static void varios(string[] v)
        {
            Open(v); W(0.3);
            Ok("estan todos", P.Sources().Count == v.Length, P.Sources().Count.ToString());
            var src = P.Sources(); double cut = src[0].Duration - src[0].Frames[0].Time;
            Click(Tl, X(cut - 1.0), 5); Still(); Key(Keys.Space);
            double gap = 0, last = 0; var sw = Stopwatch.StartNew(); int prev = -1; var order = new List<Source>();
            Until(() =>
            {
                if (order.Count == 0 || order[order.Count - 1] != Pl.Source) order.Add(Pl.Source);
                int k = G<bool>(Pl, "ready") && !G<bool>(Pl, "show") ? Shown() + 100000 * order.Count : prev;
                if (k != prev) { if (prev / 100000 != k / 100000 && prev > 0) gap = sw.Elapsed.TotalMilliseconds - last; last = sw.Elapsed.TotalMilliseconds; prev = k; }
                return sw.Elapsed.TotalSeconds > 2.6;
            }, 5);
            Ok("pasa solo al segundo video", order.Count == 2 && order[1] == src[1] && Pl.Playing, order.Count.ToString());
            Console.WriteLine("     de un video al otro la imagen queda quieta " + gap.ToString("0") + " ms");
            Key(Keys.Space); Still();
            // Paso a paso por la union.
            Click(Tl, X(cut) + 2, 5); Still(); Key(Keys.Home); Still(); player_Go(src[1], src[1].Frames[0].Time); Still();
            Ok("primer fotograma del segundo", Pl.Source == src[1] && Shown() == 0);
            Key(Keys.Oemcomma); Still();
            Ok("el anterior es el ultimo del primero", Pl.Source == src[0] && Pl.Source.FrameAt(Pl.At) == src[0].Frames.Length - 1 && Shown() == src[0].Frames.Length - 1, Pl.Source.FrameAt(Pl.At) + " " + Shown() + " de " + src[0].Frames.Length);
            Key(Keys.OemPeriod); Still();
            Ok("y el siguiente, el primero del segundo", Pl.Source == src[1] && Shown() == 0);
            // Reordenar, sacar y deshacer.
            P.Move(src[1], -1); Still(); Ok("mover", P.Sources()[0] == src[1] && Pl.Source == src[1]);
            P.Remove(src[1]); Still(); Ok("sacar el que se ve lleva a otro", Pl.Source == P.Sources()[0] && !P.Sources().Contains(src[1]) && Shown() == Pl.Source.FrameAt(Pl.At));
            Key(Keys.Control | Keys.Z); Key(Keys.Control | Keys.Z); Still(); Ok("deshacer dos veces vuelve al principio", P.Sources().SequenceEqual(src));
            Shot("varios");
        }
        static void player_Go(Source s, double x) { Pl.Go(s, x); }

        // ---- Mouse ----
        static void mouse(string[] v)
        {
            Open(v[0]); var s = Pl.Source; double n = P.Length;
            // Borde izquierdo del video hacia adentro y de vuelta.
            Down(Tl, X(0) + 2, Mid); for (int i = 1; i <= 20; i++) { Move(Tl, X(n * 0.01 * i), Mid); W(0.004); }
            Ok("arrastrar la punta saca el comienzo", P.Pieces.Count == 2 && P.Pieces[0].Off && Math.Abs(P.Pieces[0].End - n * 0.2) < n / Tl.Width * 4, Pieces());
            Ok("y muestra el primer fotograma que queda", Still() && Shown() == s.FrameAt(P.Pieces[1].Start), Shown() + " " + Pieces());
            Shot("arrastrando");
            Up(Tl, X(n * 0.2), Mid);
            Ok("un arrastre se deshace de una vez", P.CanUndo); Key(Keys.Control | Keys.Z); Ok("deshecho", P.Pieces.Count == 1 && !P.CanUndo, Pieces()); Key(Keys.Control | Keys.Y);
            Down(Tl, X(n) - 2, Mid); Move(Tl, X(n * 0.9), Mid); Move(Tl, X(n * 0.7), Mid);
            Ok("la otra punta muestra el ultimo que queda", Still() && Shown() == s.FrameAt(P.Pieces[1].End - 0.001) && P.Pieces.Count == 3, Shown() + " " + Pieces());
            Up(Tl, X(n * 0.7), Mid);
            // Pasarse de largo no puede dejar una parte vacia.
            Down(Tl, X(P.Pieces[1].Start) + 2, Mid); Move(Tl, X(n) + 500, Mid); Ok("no se puede comer toda la parte", P.Pieces.Count(p => !p.Off) == 1 && Math.Round(P.Kept * s.Fps) == 1, Pieces()); Move(Tl, X(n * 0.3), Mid); Up(Tl, X(n * 0.3), Mid);
            // Un clic en un borde sin mover no cambia nada.
            string was = Pieces(); int undos = G<System.Collections.ICollection>(P, "undo").Count; Click(Tl, X(P.Pieces[1].Start) + 1, Mid); Ok("un clic en el borde no lo mueve", Pieces() == was && G<System.Collections.ICollection>(P, "undo").Count == undos, was + " -> " + Pieces());
            // Reproduciendo: apretar pausa, soltar sigue.
            Click(Tl, X(n * 0.4), 5); Still(); Key(Keys.Space); W(0.2); Down(Tl, X(n * 0.5), 5); Ok("apretado no reproduce", !Pl.Playing); Move(Tl, X(n * 0.52), 5); Up(Tl, X(n * 0.52), 5); W(0.2); Ok("al soltar sigue desde ahi", Pl.Playing && Pl.At > n * 0.5 && Pl.At < n * 0.52 + 0.6, Pl.At.ToString()); Key(Keys.Space);
            // Acercar con la ruedita: lo que esta bajo el mouse no se mueve.
            int at = X(n * 0.45); double t0 = (double)typeof(Timeline).GetMethod("T", All).Invoke(Tl, new object[] { (double)at }); for (int i = 0; i < 12; i++) Tl.Wheel(at, 1, false); double t1 = (double)typeof(Timeline).GetMethod("T", All).Invoke(Tl, new object[] { (double)at });
            Ok("acercar deja quieto lo de abajo del mouse", Math.Abs(t0 - t1) < 1e-6, t0 + " " + t1); Shot("acercado");
            Click(Tl, X(n * 0.45), 5); Still(); Key(Keys.Space); W(1.2); Ok("acercado, sigue al marcador", X(Tl.Time) > 0 && X(Tl.Time) < Tl.Width, X(Tl.Time).ToString()); Key(Keys.Space);
            for (int i = 0; i < 20; i++) Tl.Wheel(at, -1, false); Ok("alejar vuelve a mostrar todo", Math.Abs(X(0) - Vistazo.Theme.S(12)) <= 1 && G<double>(Tl, "scale") == 0);
            // El boton derecho lleva el marcador y abre el menu.
            Key(Keys.Home);
            // Vertical: arrastrar la imagen mueve el encuadre, y un clic reproduce.
            Click(S_("vertical")); Still(); var c = G<Panel>(f, "screen"); double crop = Pl.CropX; Down(c, 100, 100); Move(c, 60, 100); Up(c, 60, 100);
            double moved = (Pl.CropX - crop) * (s.ViewWidth - s.ViewHeight * 9 / 16.0) / (s.ViewHeight * 9 / 16.0) * c.Width;
            Ok("el encuadre sigue al mouse", Math.Abs(moved - 40) < 0.5 && !Pl.Playing, moved.ToString());
            for (int i = 0; i < 30; i++) { Down(c, 200, 100); Move(c, 20, 100); Up(c, 20, 100); } Ok("y no se pasa del borde", Pl.CropX == 1, Pl.CropX.ToString()); Shot("encuadre");
            Click(c); W(0.1); Ok("un clic en la imagen reproduce", Pl.Playing); Click(c); Ok("y otro pausa", !Pl.Playing);
        }

        // ---- Guardar ----
        static void guardar(string[] v)
        {
            string copy = Path.Combine(dir, "Ace de prueba.mp4"); File.Copy(v[0], copy, true); foreach (string old in Directory.GetFiles(dir, "Ace de prueba (*")) File.Delete(old);
            string hash = Hash(copy);
            Open(copy); double n = P.Length;
            Click(Tl, X(n * 0.3), 5); Still(); Key(Keys.I); Click(Tl, X(n * 0.6), 5); Still(); Key(Keys.O);
            var sw = Stopwatch.StartNew(); string a = Save(); Console.WriteLine("     al instante: " + sw.ElapsedMilliseconds + " ms, " + S_("title").Text);
            Ok("nombre", Path.GetFileName(a) == "Ace de prueba (recortado).mp4", a); Shot("guardado");
            string b = Save(); Ok("el segundo no pisa al primero", Path.GetFileName(b) == "Ace de prueba (recortado 2).mp4", b);
            Click(S_("chat")); sw.Restart(); Click(S_("save")); W(1.5); Shot("guardando"); Ok("se puede seguir mirando mientras guarda", Still());
            Click(S_("cancel")); Ok("cancela rapido", Until(() => G<object>(f, "saving") == null, 3)); Ok("no queda nada a medias", Directory.GetFiles(dir, "~*").Length == 0 && !Directory.GetFiles(dir, "*20 MB*").Any(), string.Join(" ", Directory.GetFiles(dir).Select(Path.GetFileName)));
            Ok("avisa que se cancelo", S_("title").Text == "Cancelado", S_("title").Text);
            string c = Save(60); Ok("entra en 20 MB", new FileInfo(c).Length <= 20000000, new FileInfo(c).Length.ToString()); Ok("nombre con el peso", Path.GetFileName(c) == "Ace de prueba (20 MB).mp4", c); Console.WriteLine("     20 MB: " + S_("title").Text);
            // Cerrar en la mitad.
            Click(S_("save")); W(0.8); f.Answer = false; f.Close(); Ok("cerrar pregunta, y decir que no lo deja seguir", f.Asked == 1 && !f.IsDisposed && G<object>(f, "saving") != null); f.Answer = true; sw.Restart(); f.Close(); Ok("decir que si cierra y limpia", f.IsDisposed && Directory.GetFiles(dir, "~*").Length == 0 && sw.ElapsedMilliseconds < 5000, sw.ElapsedMilliseconds + " ms"); f = null;
            Ok("recuerda el peso elegido", File.ReadAllText(Path.Combine(Application.StartupPath, "cortazo.ini")).Contains("peso=20"));
            Ok("el original sigue igual", Hash(copy) == hash);
            // Errores.
            Open(v[1]); Click(Tl, X(1), Mid); Still(); Key(Keys.Delete); Ok("quitar sin haber cortado no saca todo: explica", P.Kept == P.Length && S_("title").Text == "Primero partilo" && S_("save").Enabled, S_("title").Text); Shot("consejo");
            Key(Keys.C); Key(Keys.Delete); Click(Tl, X(0) + 9, Mid); Still(); Key(Keys.Delete); Ok("sin nada para guardar, el boton se apaga y dice por que", !S_("save").Enabled && S_("detail").Text.Contains("No queda nada"), S_("detail").Text); Key(Keys.Space); Ok("y no hay que reproducir", !Pl.Playing); Shot("nada"); while (P.CanUndo) Key(Keys.Control | Keys.Z);
            var size = S_("size"); G<TextBox>(size, "box").Text = "1"; W(0.05); Ok("un peso imposible se explica", !S_("save").Enabled && S_("detail").Text.Contains("No entra"), S_("detail").Text); G<TextBox>(size, "box").Text = ""; W(0.05); Ok("vacio es sin limite", S_("save").Enabled && ThePlan.Copy);
            string bad = Path.Combine(dir, "roto.mp4"); File.WriteAllText(bad, "esto no es un video");
            typeof(EditorForm).GetMethod("OpenFiles", All).Invoke(f, new object[] { new[] { bad }, false }); Until(() => !G<bool>(f, "loading")); Ok("un archivo roto no tira lo que estaba abierto", P.Sources().Count == 1 && Pl.Source.Path == Path.GetFullPath(v[1]) && S_("title").Text == "No se pudo", S_("title").Text + ": " + S_("detail").Text); Shot("roto-con-proyecto");
            Open(); typeof(EditorForm).GetMethod("OpenFiles", All).Invoke(f, new object[] { new[] { bad }, false }); Until(() => !G<bool>(f, "loading")); Ok("y sin nada abierto lo dice en el medio", G<Label>(f, "hint").Text.Contains("no tiene video")); Shot("roto");
        }
        static string Hash(string file) { using (var h = System.Security.Cryptography.SHA256.Create()) using (var s = File.OpenRead(file)) return BitConverter.ToString(h.ComputeHash(s)); }

        // ---- Cuando algo falla ----
        /// <summary>Un video corto. Al lado del programa tiene que estar falso.exe (Falso.cs).</summary>
        static void fallos(string[] v)
        {
            string copy = Path.Combine(dir, "fallos.mp4"); foreach (string old in Directory.GetFiles(dir, "fallos*")) File.Delete(old); File.Copy(v[0], copy);
            var where = typeof(Ffmpeg).GetField("path", All | BindingFlags.Static); string path = Environment.GetEnvironmentVariable("PATH"), real = Ffmpeg.Path, fake = Path.Combine(Application.StartupPath, "falso.exe");
            Func<string> says = () => S_("title").Text + " / " + S_("detail").Text;
            Func<int> left = () => Directory.GetFiles(dir, "~*").Length + Directory.GetFiles(dir, "fallos (*").Length;
            // Sin ffmpeg.
            Environment.SetEnvironmentVariable("PATH", "C:\\nada"); where.SetValue(null, null);
            Open(); Ok("sin ffmpeg lo dice al abrir", G<Label>(f, "hint").Text.Contains("Falta ffmpeg"), G<Label>(f, "hint").Text); Shot("sin-ffmpeg");
            Files(copy); Ok("y al abrir un video", G<Label>(f, "hint").Text.Contains("Falta ffmpeg"), G<Label>(f, "hint").Text); Shot("sin-ffmpeg-2");
            Environment.SetEnvironmentVariable("PATH", path); Files(copy); Ok("aparece ffmpeg y anda sin reiniciar", !P.Empty && Still());
            Click(Tl, X(1), 5); Still(); Key(Keys.I);
            // Se fue mientras se editaba.
            Environment.SetEnvironmentVariable("PATH", "C:\\nada"); where.SetValue(null, null); Click(S_("save")); Until(() => G<object>(f, "saving") == null); Ok("sin ffmpeg al guardar, lo dice", says().Contains("Falta ffmpeg"), says()); Environment.SetEnvironmentVariable("PATH", path);
            // ffmpeg que falla.
            foreach (string how in new[] { "lleno", "viejo", "mudo" })
            {
                Environment.SetEnvironmentVariable("FALSO", how); where.SetValue(null, fake); Click(S_("save")); Until(() => G<object>(f, "saving") == null);
                Ok(how + ": se explica", S_("title").Text == "No se pudo" && S_("detail").Text.Contains(how == "lleno" ? "Se llenó el disco" : how == "viejo" ? "viejo" : "sin decir por qué"), says()); Ok(how + ": no queda nada a medias", left() == 0); Shot("falla-" + how);
                Ok(how + ": se puede volver a intentar", S_("save").Enabled && S_("save").Visible);
            }
            Environment.SetEnvironmentVariable("FALSO", "colgado"); Click(S_("save")); W(0.7); var sw = Stopwatch.StartNew(); Click(S_("cancel")); Ok("colgado: se puede cancelar", Until(() => G<object>(f, "saving") == null, 3) && sw.ElapsedMilliseconds < 1000 && left() == 0, sw.ElapsedMilliseconds + " ms, quedan " + left());
            Click(S_("save")); W(0.5); f.Answer = true; f.Close(); Ok("colgado: se puede cerrar", f.IsDisposed && left() == 0); f = null; where.SetValue(null, real);
            // Lugares donde no se puede.
            Open(copy); var chosen = typeof(EditorForm).GetField("chosen", All);
            chosen.SetValue(f, @"C:\Windows\System32\fallos.mp4"); Click(S_("save")); Until(() => G<object>(f, "saving") == null); Ok("carpeta sin permiso", says().Contains("permiso"), says()); Shot("sin-permiso");
            chosen.SetValue(f, @"Q:\no\fallos.mp4"); Click(S_("save")); Until(() => G<object>(f, "saving") == null); Ok("disco que no esta", says().Contains("No encuentro la carpeta"), says()); chosen.SetValue(f, null);
            // Aparece otro con el mismo nombre mientras se guarda: no se pierde lo hecho ni se pisa el otro.
            Click(S_("exact")); Click(S_("save")); W(0.05); string taken = Path.Combine(dir, "fallos (recortado).mp4"); File.WriteAllText(taken, "de otro"); Until(() => G<object>(f, "saving") == null, 40);
            Ok("aparece otro con ese nombre", File.ReadAllText(taken) == "de otro" && Path.GetFileName(G<string>(f, "saved")) == "fallos (recortado) 2.mp4" && S_("title").Text.StartsWith("Listo"), says());
            // Cosas que no son un video, con uno abierto.
            foreach (string[] c in new[] { new[] { dir, "carpeta" }, new[] { v[1], "imagen" }, new[] { Path.Combine(dir, "no-esta.mp4"), "No encuentro" } }) { Files(c[0]); Ok("no es un video: " + c[1], says().Contains(c[1]) && P.Sources().Count == 1, says()); }
        }
        static void Files(params string[] list) { typeof(EditorForm).GetMethod("OpenFiles", All).Invoke(f, new object[] { list, false }); Until(() => !G<bool>(f, "loading")); W(0.05); }

        // ---- Mirar ----
        /// <summary>Una captura de cada video, abierto y en la mitad.</summary>
        static void ver(string[] v)
        {
            foreach (string x in v) { if (f != null) { f.Close(); W(0.1); } f = new Quiet(new[] { x }, new Size(1180, 720)); f.Show(); Until(() => !P.Empty); W(0.8); Click(Tl, X(P.Length / 2), 5); W(1); Shot("ver-" + Path.GetFileName(x)); Console.WriteLine("     " + Path.GetFileName(x) + ": " + (Pl.Error ?? "se ve") + (Pl.Error == null ? "; marcador " + Pl.Source.FrameAt(Pl.At) + ", motor " + (G<bool>(Pl, "ready") ? Shown().ToString() : "todavia sin imagen") : "")); }
        }

        // ---- Consumo ----
        [DllImport("user32.dll")] static extern bool WaitMessage();
        /// <summary>Procesador (100 % es un nucleo entero) mientras pasan esos segundos, sin que la prueba gaste.</summary>
        static double Cpu(double seconds)
        {
            var me = Process.GetCurrentProcess(); bool end = false; var t = new System.Windows.Forms.Timer { Interval = (int)(seconds * 1000) }; t.Tick += delegate { end = true; };
            var a = me.TotalProcessorTime; var sw = Stopwatch.StartNew(); t.Start();
            while (!end) { WaitMessage(); Application.DoEvents(); }
            t.Dispose(); me.Refresh(); return (me.TotalProcessorTime - a).TotalSeconds / sw.Elapsed.TotalSeconds * 100;
        }
        static string Memory() { var p = Process.GetCurrentProcess(); p.Refresh(); return (p.PrivateMemorySize64 >> 20) + " MB"; }
        static void consumo(string[] v)
        {
            Open(); Console.WriteLine("     vacia: " + Cpu(3).ToString("0.0") + " %, " + Memory());
            var sw = Stopwatch.StartNew(); Open(v[0]); Console.WriteLine("     de abrir la ventana a ver la imagen: " + sw.ElapsedMilliseconds + " ms"); W(1.5);
            Console.WriteLine("     en pausa: " + Cpu(4).ToString("0.0") + " %, " + Memory());
            Key(Keys.Space); W(1); Console.WriteLine("     reproduciendo: " + Cpu(8).ToString("0.0") + " %, " + Memory()); Key(Keys.Space); f.Close(); f = null; W(0.5);
            var alone = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(-6000, 40, 864, 486) }; var h = alone.Handle; alone.Visible = false;
            typeof(Control).GetMethod("SetVisibleCore", All).Invoke(alone, new object[] { false }); ShowWindow(h, 4);
            var e = new Vistazo.Engine(h, alone.ClientSize, SynchronizationContext.Current); e.Ready += () => e.Show(alone.ClientSize, new RectangleF(0, 0, 864, 486)); e.Volume = 0.03; e.Open(v[0]); W(1.5);
            Console.WriteLine("     el motor de Vistazo solo, reproduciendo: " + Cpu(8).ToString("0.0") + " %"); e.Dispose(); alone.Dispose();
        }
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);

        // ---- Un caso por cada error que aparecio al revisar el codigo ----
        /// <summary>Videos: uno corto de Clipeo (para copiar), s-b.ts y uno HEVC.</summary>
        static void revision(string[] v)
        {
            string copy = Path.Combine(dir, "corto.mp4"); foreach (string old in Directory.GetFiles(dir, "corto*")) File.Delete(old); File.Copy(v[0], copy);
            Open(copy); double n = P.Length;
            // Una tecla en medio de un arrastre.
            Down(Tl, X(0) + 2, Mid); Move(Tl, X(n * 0.2), Mid); Key(Keys.C); Key(Keys.Delete); Move(Tl, X(n * 0.3), Mid); Move(Tl, X(n * 0.4), Mid); Up(Tl, X(n * 0.4), Mid);
            Ok("una tecla en medio de un arrastre no rompe nada", Still() && !P.Dragging && Math.Abs(P.Length - n) < 1e-6, Pieces()); while (P.CanUndo) Key(Keys.Control | Keys.Z);
            // El clic derecho actua donde se hizo clic.
            foreach (double m in new[] { 0.3, 0.6 }) { Click(Tl, X(n * m), 5); Key(Keys.C); } Click(Tl, X(n * 0.1), 5); Still();
            typeof(Timeline).GetField("Menu", All).SetValue(Tl, (Action<int, Point>)((i, q) => { })); // sin abrir el menu: Windows lo pondria dentro de la pantalla de quien usa la PC
            SendMessage(Tl.Handle, 0x204, (IntPtr)2, At(X(n * 0.8), Mid)); SendMessage(Tl.Handle, 0x205, IntPtr.Zero, At(X(n * 0.8), Mid)); W(0.1);
            Ok("el menu trabaja donde se hizo clic", Math.Abs(Tl.Time - n * 0.8) < 0.05, Tl.Time.ToString()); typeof(EditorForm).GetMethod("Remove", All).Invoke(f, null); Ok("y quita esa parte", P.Pieces[2].Off && !P.Pieces[0].Off, Pieces());
            // Volver atras reproduciendo, cruzando algo quitado.
            Key(Keys.Control | Keys.Z); Click(Tl, X(n * 0.45), Mid); Still(); Key(Keys.Delete); Click(Tl, X(n * 0.6) + 20, 5); Still(); Key(Keys.Space); W(0.2); Key(Keys.Shift | Keys.Left); W(0.1); Ok("la flecha cruza lo quitado", Pl.Playing && Pl.At < n * 0.3, Pl.At + " " + Pieces()); Key(Keys.Space);
            while (P.CanUndo) Key(Keys.Control | Keys.Z);
            // El nombre elegido a mano se conserva.
            string mine = Path.Combine(dir, "corto elegido.mp4"); typeof(EditorForm).GetField("chosen", All).SetValue(f, mine); Click(Tl, X(n * 0.2), 5); Still(); Key(Keys.I); Ok("el nombre elegido se conserva al editar", Path.GetFullPath(Save()) == Path.GetFullPath(mine), G<string>(f, "saved"));
            // Un maximo mayor que el clip: se copia.
            G<TextBox>(S_("size"), "box").Text = "300"; W(0.05); Ok("si ya entra, no se vuelve a codificar", ThePlan.Copy && !S_("detail").Text.Contains("codificar"), S_("title").Text + " / " + S_("detail").Text); long guess = ThePlan.EstimatedBytes; long real = new FileInfo(Save()).Length;
            Ok("el peso anunciado es el real", Math.Abs(real - guess) < guess * 0.01 + 50000, guess + " y " + real); G<TextBox>(S_("size"), "box").Text = ""; W(0.05);
            // Un aviso mientras se guarda.
            Click(S_("exact")); Click(S_("save")); G<SidePanel>(f, "side").ShowError("otro aviso", false); W(0.15); Ok("un aviso no corta el guardado", S_("title").Text.StartsWith("Guardando") && S_("detail").Text.Contains("otro aviso") && S_("cancel").Visible, S_("title").Text + S_("detail").Text); Until(() => G<object>(f, "saving") == null, 40); Ok("y sigue al terminar", S_("title").Text.StartsWith("Listo") && S_("detail").Text.Contains("otro aviso"), S_("title").Text); Shot("aviso"); Click(S_("quick"));
            // Se borra el original.
            File.Delete(copy); Click(Tl, X(n * 0.5), 5); Key(Keys.C); Click(S_("save")); Until(() => G<object>(f, "saving") == null, 5); Ok("sin el original, lo dice", S_("detail").Text.Contains("No encuentro corto.mp4"), S_("detail").Text);
            // .ts: el sonido dibujado cae donde suena.
            Open(v[1]); W(0.8); var wave = G<Dictionary<Source, Wave>>(f, "waves")[Pl.Source]; Ok("en un .ts la onda coincide", wave.Peak(1.99, 2.03) > 0.5 && wave.Peak(1.7, 1.9) < 0.2 && wave.Peak(2.6, 2.9) < 0.2, wave.Peak(1.99, 2.03) + " " + wave.Peak(2.6, 2.9));
            // Un video que Windows no muestra, unido a otro que si.
            Open(v[0], v[2]); var bad = P.Sources()[1]; Pl.Go(bad, 1); Ok("dice por que no se ve", Until(() => Pl.Error != null) && G<Label>(f, "hint").Visible, Pl.Error); Shot("sin-imagen");
            GoToStart(); Still(); P.Toggle(0); Key(Keys.Space); W(0.2); Ok("no queda reproduciendo algo que no se ve", !Pl.Playing && Pl.Source == bad, Pl.Playing + ""); P.Remove(bad); Still(); Ok("queda un pedazo quitado", P.Pieces.Count == 1 && P.Pieces[0].Off, Pieces()); Key(Keys.Delete); Ok("y se puede recuperar", !P.Pieces[0].Off, Pieces());
        }
        static void GoToStart() { Pl.Go(P.Sources()[0], 0); }

        // ---- Al azar ----
        static void azar(string[] v)
        {
            var r = new Random(int.Parse(v[0])); double seconds = double.Parse(v[1]); var files = v.Skip(2).ToArray();
            Open(files); var sw = Stopwatch.StartNew(); int acts = 0; var names = new List<string>();
            var keys = new[] { Keys.Space, Keys.Space, Keys.Oemcomma, Keys.OemPeriod, Keys.Left, Keys.Right, Keys.Shift | Keys.Left, Keys.Shift | Keys.Right, Keys.Home, Keys.End, Keys.PageUp, Keys.PageDown, Keys.I, Keys.O, Keys.C, Keys.C, Keys.Delete, Keys.Control | Keys.Z, Keys.Control | Keys.Z, Keys.Control | Keys.Y, Keys.M };
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                string act; int q = r.Next(12);
                if (q < 6) { var k = keys[r.Next(keys.Length)]; act = k.ToString(); int times = r.Next(4) == 0 ? r.Next(1, 9) : 1; for (int i = 0; i < times; i++) Key(k); }
                else if (q < 8) { int x = r.Next(Tl.Width); act = "clic " + x; Click(Tl, x, r.Next(Tl.Height)); }
                else if (q == 8) { int x = r.Next(Tl.Width), y = r.Next(Tl.Height); act = "arrastre " + x; Down(Tl, x, y); for (int i = 0; i < 6; i++) { x += r.Next(-90, 90); Move(Tl, x, y); if (r.Next(3) == 0) W(0.01); } Up(Tl, x, y); }
                else if (q == 9) { act = "ruedita"; Tl.Wheel(r.Next(Tl.Width), r.Next(-3, 4), r.Next(3) == 0); }
                else if (q == 10) { act = "tamaño"; f.Size = new Size(r.Next(760, 1500), r.Next(420, 900)); }
                else { string b = new[] { "vertical", "normal", "chat", "free", "exact", "quick" }[r.Next(6)]; act = b; Click(S_(b)); }
                acts++; names.Add(act); if (names.Count > 12) names.RemoveAt(0);
                if (r.Next(3) == 0) W(r.NextDouble() * 0.15);
                if (P.Empty) { Ok("nunca queda vacio", false, string.Join(", ", names)); return; }
                if (r.Next(4) != 0) continue;
                // En pausa, todo tiene que decir lo mismo: el marcador, el motor y la linea de tiempo.
                if (Pl.Playing) { Key(Keys.Space); }
                bool still = Still(); int k2 = Pl.Source.FrameAt(Pl.At), shown = still ? Shown() : -1;
                if (!still || shown != k2) { Ok("la imagen es la del marcador", false, "marcador " + k2 + ", motor " + shown + ", quieto " + still + " tras " + string.Join(", ", names)); if (bad > 5) return; }
                else good++;
                Ok("el marcador esta donde dice", Math.Abs(Tl.Time - P.TimeOf(Pl.Source, Pl.At)) < 1e-6, Tl.Time + " " + P.TimeOf(Pl.Source, Pl.At));
                foreach (var g in P.Pieces.GroupBy(p => p.Source)) Ok("cada video sigue entero", Math.Abs(g.Sum(p => p.Length) - (g.Key.Duration - g.Key.Frames[0].Time)) < 1e-6, Pieces());
            }
            Console.WriteLine("     " + acts + " acciones; quedo " + Pieces());
        }
    }
}

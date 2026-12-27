using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Vistazo;

namespace Editor
{
    /// <summary>
    /// La linea de tiempo, con el sonido dibujado. Lo que queda es alto y naranja, con bordes para arrastrar; lo sacado se achica
    /// y se apaga, pero no se mueve de su lugar. Arriba, en los numeros, un clic lleva siempre a ese momento.
    /// </summary>
    class Timeline : Widget
    {
        /// <summary>Se agarro o se solto algo con el mouse.</summary>
        public event Action Grabbed, Released;
        /// <summary>Ir a ese lugar de la linea de tiempo.</summary>
        public event Action<double> Seek;
        /// <summary>Se esta arrastrando un borde: conviene mostrar ese fotograma.</summary>
        public event Action<Source, double> Trimming;
        /// <summary>Clic derecho sobre un pedazo.</summary>
        public event Action<int, Point> Menu;

        static readonly Color KeptBack = Mix(Theme.Card, Theme.Accent, 0.16f), KeptHot = Mix(Theme.Card, Theme.Accent, 0.27f), KeptFrame = Mix(Theme.Card, Theme.Accent, 0.62f),
            KeptWave = Mix(Theme.Card, Theme.Accent, 0.72f), OffWave = Color.FromArgb(82, 88, 101);

        readonly Project project;
        readonly Dictionary<Source, Wave> waves;
        double time;                     // donde esta el marcador
        double from, scale;              // segundo del borde izquierdo y pixeles por segundo; escala 0: entra todo
        Plan plan;                       // lo que de verdad se va a guardar
        string drop;                     // se esta por soltar un archivo aca
        Edge hover = Edge.Nothing, edge = Edge.Nothing;
        Source edgeSource;
        double edgeShift;                // de la linea de tiempo al momento dentro del video que se arrastra
        double lit = -1;                 // donde esta el borde resaltado
        int grab;                        // a cuantos pixeles del borde se lo agarro
        enum Mode { None, Time, Edge, Scroll }
        Mode mode;

        public Timeline(Project project, Dictionary<Source, Wave> waves)
        {
            this.project = project; this.waves = waves;
            AccessibleName = L.T("Línea de tiempo", "Timeline"); AccessibleRole = AccessibleRole.Slider;
        }

        static Color Mix(Color a, Color b, float k)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
        }
        static int S(int v) { return Theme.S(v); }

        // ---- Medidas ----
        int Pad { get { return S(12); } }
        int Inner { get { return Math.Max(1, Width - 2 * Pad); } }
        int RulerHeight { get { return S(20); } }
        Rectangle Strip { get { return new Rectangle(0, RulerHeight, Width, Math.Max(1, Height - RulerHeight - S(10))); } }
        double Fit { get { return Inner / Math.Max(0.001, project.Length); } }
        double PerSecond { get { return scale > 0 ? scale : Fit; } }
        double Span { get { return Inner / PerSecond; } } // segundos a la vista
        double X(double t) { return Pad + (t - from) * PerSecond; }
        double T(double x) { return from + (x - Pad) / PerSecond; }

        // ---- Lo que se le dice desde afuera ----
        public double Time
        {
            get { return time; }
            set
            {
                if (value == time) return;
                bool seen = Seen(time);
                int a = (int)X(time), b = (int)X(value), w = S(9);
                int was = Here;
                time = value;
                if (seen && !Seen(value)) { from = value - Span * 0.1; Clamp(); Invalidate(); return; } // acercado: se da vuelta la hoja
                if (was != Here) { Invalidate(); return; } // cambio el pedazo resaltado
                Invalidate(new Rectangle(a - w, 0, 2 * w, Height));
                Invalidate(new Rectangle(b - w, 0, 2 * w, Height));
            }
        }
        bool Seen(double t) { return t >= from - 1e-6 && t <= from + Span + 1e-6; }
        public Plan Plan { set { plan = value; Clamp(); Invalidate(); } }
        public string Drop { set { if (drop != value) { drop = value; Invalidate(); } } }
        /// <summary>Vuelve a mostrar todo.</summary>
        public void Reset() { scale = 0; from = 0; time = 0; Invalidate(); }

        /// <summary>El pedazo donde esta el marcador, o -1.</summary>
        public int Here { get { return PieceAt(time); } }
        int PieceAt(double t)
        {
            var list = project.Pieces;
            for (int i = 0; i < list.Count; i++) { if (t < list[i].Length - Project.Eps || i == list.Count - 1) return i; t -= list[i].Length; }
            return -1;
        }

        void Clamp()
        {
            if (scale > 0 && scale <= Fit * 1.001) scale = 0;
            from = scale == 0 ? 0 : Math.Max(0, Math.Min(project.Length - Span, from));
        }
        protected override void OnResize(EventArgs e) { Clamp(); base.OnResize(e); }

        /// <summary>La ruedita acerca o aleja alrededor del mouse; con Shift, corre.</summary>
        public void Wheel(int x, double notches, bool pan)
        {
            if (project.Empty || mode != Mode.None) return;
            if (pan) from -= notches * Span * 0.15;
            else
            {
                double at = T(x), most = Math.Max(Fit, 40 * 60); // hasta 40 pixeles por fotograma a 60 fps
                scale = Math.Max(Fit, Math.Min(most, PerSecond * Math.Pow(1.3, notches)));
                from = at - (x - Pad) / scale;
            }
            Clamp();
            Invalidate();
        }

        // ---- Mouse ----
        /// <summary>El borde que se puede agarrar en ese lugar.</summary>
        Edge EdgeAt(int x)
        {
            var best = Edge.Nothing;
            double near = S(7) + 0.5, t = 0;
            var list = project.Pieces;
            for (int i = 0; i <= list.Count; i++)
            {
                Piece a = i > 0 ? list[i - 1] : null, b = i < list.Count ? list[i] : null;
                double d = x - X(t);
                if (b != null) t += b.Length;
                if (Math.Abs(d) > near) continue;
                bool joined = a != null && b != null && b.Follows(a);
                if (joined) { if (a.Off && b.Off) continue; near = Math.Abs(d); best = new Edge { Index = i }; continue; }
                // Entre dos videos hay dos bordes en el mismo lugar: vale el del lado del mouse.
                bool left = d < 0 && a != null || b == null;
                if (left ? a.Off : b.Off) continue;
                near = Math.Abs(d);
                best = new Edge { Index = i, Right = left, Left = !left };
            }
            return best;
        }
        double EdgeTime(Edge e) { return project.StartOf(e.Index); }

        Rectangle Thumb
        {
            get
            {
                if (scale == 0 || project.Empty) return Rectangle.Empty;
                double all = project.Length;
                int w = Math.Max(S(30), (int)(Inner * Span / all));
                return new Rectangle(Pad + (int)((Inner - w) * from / Math.Max(1e-6, all - Span)), Height - S(6), w, S(4));
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || project.Empty || mode != Mode.None) return;
            var thumb = Thumb;
            if (!thumb.IsEmpty && e.Y >= Height - S(10)) { mode = Mode.Scroll; grab = thumb.Contains(e.X, thumb.Y) ? e.X - thumb.X : thumb.Width / 2; Invalidate(); Drag(e.X); return; }
            edge = e.Y < RulerHeight ? Edge.Nothing : EdgeAt(e.X);
            mode = edge.None ? Mode.Time : Mode.Edge;
            if (Grabbed != null) Grabbed();
            if (mode == Mode.Edge)
            {
                var p = project.Pieces[edge.Right ? edge.Index - 1 : edge.Index];
                edgeSource = p.Source;
                edgeShift = (edge.Right ? p.End : p.Start) - EdgeTime(edge);
                grab = e.X - (int)Math.Round(X(EdgeTime(edge)));
                project.BeginDrag();
            }
            Drag(e.X);
        }

        void Drag(int x)
        {
            if (mode == Mode.Scroll)
            {
                var thumb = Thumb;
                from = (x - grab - Pad) / (double)Math.Max(1, Inner - thumb.Width) * (project.Length - Span);
                Clamp(); Invalidate();
                return;
            }
            // Acercado, al llegar a un costado la linea de tiempo se corre sola.
            if (scale > 0 && (x < Pad || x > Width - Pad)) { from += (x < Pad ? x - Pad : x - Width + Pad) / PerSecond * 0.3; Clamp(); Invalidate(); }
            if (mode == Mode.Time) { if (Seek != null) Seek(Math.Max(0, Math.Min(project.Length, T(x)))); }
            else if (!project.Dragging) { mode = Mode.None; edge = Edge.Nothing; lit = -1; } // en medio del arrastre cambio otra cosa: ese borde ya no es el mismo
            else
            {
                double to = T(x - grab) + edgeShift, look = project.Drag(edge, ref to);
                lit = to - edgeShift;
                if (Trimming != null) Trimming(edgeSource, look);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (mode != Mode.None) { Drag(e.X); return; }
            var h = project.Empty || e.Y < RulerHeight || e.Y >= Strip.Bottom ? Edge.Nothing : EdgeAt(e.X);
            if (h.Index != hover.Index || h.Left != hover.Left || h.Right != hover.Right) { hover = h; lit = h.None ? -1 : EdgeTime(h); Invalidate(); }
            Cursor = !h.None ? Cursors.SizeWE : project.Empty ? Cursors.Default : Cursors.Hand;
        }
        protected override void OnMouseLeave(EventArgs e) { if (mode == Mode.None) { hover = Edge.Nothing; lit = -1; } base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) Stop();
            else if (e.Button == MouseButtons.Right && mode == Mode.None && !project.Empty && Menu != null)
            {
                // Lo que dice "aca" en el menu es donde se hizo clic: primero va el marcador.
                double t = Math.Max(0, Math.Min(project.Length, T(e.X)));
                if (Grabbed != null) Grabbed();
                if (Seek != null) Seek(t);
                Menu(PieceAt(t), e.Location);
            }
        }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); if (!Capture) Stop(); }
        void Stop()
        {
            if (mode == Mode.None) return;
            var was = mode;
            mode = Mode.None; edge = hover = Edge.Nothing; lit = -1;
            if (was == Mode.Edge) project.EndDrag();
            Invalidate();
            if (was != Mode.Scroll && Released != null) Released();
        }

        // ---- Dibujo ----
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var strip = Strip;
            if (project.Empty)
            {
                Theme.Fill(g, new RectangleF(Pad, strip.Y, Inner, strip.Height), S(6), drop != null ? KeptHot : Theme.Back);
                return;
            }
            DrawRuler(g, e.ClipRectangle);
            var list = project.Pieces;
            int here = Here;
            double t = 0, first = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                if (i > 0 && !p.Follows(list[i - 1])) first = t; // donde empieza este video
                double a = X(t), b = X(t + p.Length);
                if (b >= e.ClipRectangle.Left - S(4) && a <= e.ClipRectangle.Right + S(4)) DrawPiece(g, e.ClipRectangle, p, t, a, b, X(first), i == here);
                t += p.Length;
            }
            DrawExtra(g, strip);
            DrawNames(g, strip);

            // El marcador.
            float x = (float)Math.Round(X(time));
            if (x >= Pad - 2 && x <= Width - Pad + 2)
            {
                float w = S(2), top = S(5);
                g.SmoothingMode = SmoothingMode.None;
                using (var dark = new SolidBrush(Color.FromArgb(150, Theme.Back))) g.FillRectangle(dark, x - w / 2 - 1, RulerHeight, w + 2, strip.Height);
                using (var white = new SolidBrush(Theme.Text)) g.FillRectangle(white, x - w / 2, top, w, strip.Bottom - top);
                Theme.Fill(g, new RectangleF(x - S(5), top, S(10), S(10)), S(3), Theme.Text);
            }
            var thumb = Thumb;
            if (!thumb.IsEmpty) Theme.Fill(g, thumb, thumb.Height / 2f, mode == Mode.Scroll || Hot ? Theme.Dim : Theme.FieldHot);
            if (drop != null)
            {
                Theme.Fill(g, new RectangleF(Pad, strip.Y, Inner, strip.Height), S(6), KeptHot);
                TextRenderer.DrawText(g, drop, Theme.Bold, strip, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        static readonly double[] Steps = { 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600 };
        void DrawRuler(Graphics g, Rectangle clip)
        {
            double step = Steps[Steps.Length - 1];
            foreach (double s in Steps) if (s * PerSecond >= S(62)) { step = s; break; }
            double end = Math.Min(project.Length, T(clip.Right + S(60)));
            using (var pen = new Pen(Theme.FieldHot))
                for (long i = (long)Math.Max(0, Math.Floor(T(clip.Left - S(60)) / step)); i * step <= end + 1e-9; i++)
                {
                    int x = (int)Math.Round(X(i * step));
                    if (x < Pad - 1) continue;
                    g.DrawLine(pen, x, S(4), x, RulerHeight - S(3));
                    string text = Words.Time(i * step, step < 1);
                    if (x + TextRenderer.MeasureText(g, text, Theme.Small).Width <= Width) TextRenderer.DrawText(g, text, Theme.Small, new Point(x + S(1), S(1)), Theme.Dim, TextFormatFlags.NoPrefix);
                }
        }

        RectangleF Box(double a, double b, bool off)
        {
            var strip = Strip;
            float h = off ? strip.Height * 0.4f : strip.Height;
            return new RectangleF((float)a + 0.5f, strip.Y + (strip.Height - h) / 2, Math.Max(1, (float)(b - a) - 1), h - 1);
        }

        void DrawPiece(Graphics g, Rectangle clip, Piece p, double start, double a, double b, double first, bool here)
        {
            var r = Box(a, b, p.Off);
            float corner = Math.Min(S(6), r.Width / 2);
            Theme.Fill(g, r, corner, p.Off ? Theme.Field : here ? KeptHot : KeptBack);

            Wave wave;
            if (waves.TryGetValue(p.Source, out wave))
            {
                // Barras de 2 pixeles cada 3, siempre en el mismo lugar del video: al acercar o cortar no bailan.
                int bar = S(2), step = bar + Math.Max(1, S(1));
                double origin = p.Source.Frames[0].Time, k = PerSecond;
                float side = p.Off ? S(2) : S(8), room = r.Height - S(p.Off ? 6 : 14), middle = r.Y + r.Height / 2;
                long n = (long)Math.Ceiling((Math.Max(r.Left + side, clip.Left - step) - first) / step);
                g.SmoothingMode = SmoothingMode.None;
                using (var brush = new SolidBrush(p.Off ? OffWave : here ? Theme.Accent : KeptWave))
                    for (; ; n++)
                    {
                        double x = first + n * step;
                        if (x + bar > r.Right - side || x > clip.Right) break;
                        float h = Math.Max(1, wave.Peak(origin + n * step / k, origin + (n + 1) * step / k) * room);
                        g.FillRectangle(brush, (float)x, middle - h / 2, bar, h);
                    }
            }

            if (p.Off)
            {
                if (here) using (var path = Theme.Round(r, corner)) using (var pen = new Pen(Theme.Dim, 1.5f)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.DrawPath(pen, path); }
                return;
            }
            // El marco con los costados gruesos, como el recorte de los telefonos: se nota que se pueden arrastrar.
            Color frame = here ? Theme.Accent : KeptFrame;
            float grip = Math.Min(S(6), r.Width / 2), line = Math.Max(1, S(2));
            var old = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Round(r, corner)) g.SetClip(path, CombineMode.Intersect);
            g.SmoothingMode = SmoothingMode.None;
            using (var brush = new SolidBrush(frame))
            {
                g.FillRectangle(brush, r.X, r.Y, r.Width, line);
                g.FillRectangle(brush, r.X, r.Bottom - line, r.Width, line);
            }
            // Entre dos videos hay dos bordes en el mismo lugar: se resalta solo el que se agarra.
            var held = mode == Mode.Edge ? edge : hover;
            Grip(g, r.X, grip, r, frame, !held.Right && Math.Abs(start - lit) < Project.Eps);
            Grip(g, r.Right - grip, grip, r, frame, !held.Left && Math.Abs(start + p.Length - lit) < Project.Eps);
            g.Restore(old);
        }
        void Grip(Graphics g, float x, float w, RectangleF r, Color frame, bool lit)
        {
            using (var brush = new SolidBrush(lit ? Theme.Text : frame)) g.FillRectangle(brush, x, r.Y, w, r.Height + 1);
            if (w < S(5)) return;
            using (var notch = new SolidBrush(Theme.OnAccent)) g.FillRectangle(notch, x + w / 2 - S(1) / 2f, r.Y + r.Height / 2 - S(6), Math.Max(1, S(1)), S(12));
        }

        /// <summary>Rayado: lo que se guarda de mas por cortar al instante, que solo puede empezar en ciertos fotogramas.</summary>
        void DrawExtra(Graphics g, Rectangle strip)
        {
            if (plan == null || !plan.Copy || plan.Added < 0.02) return;
            double t = 0;
            using (var brush = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(200, Theme.Accent), Color.FromArgb(60, Theme.Accent)))
                foreach (var p in project.Pieces)
                {
                    if (p.Off)
                        foreach (var real in plan.Parts)
                        {
                            double a = Math.Max(real.Start, p.Start), b = Math.Min(real.End, p.End);
                            if (real.Source != p.Source || b - a < 0.001) continue;
                            float left = (float)X(t + a - p.Start), right = (float)X(t + b - p.Start);
                            g.SmoothingMode = SmoothingMode.None;
                            g.FillRectangle(brush, left, strip.Y + S(6), Math.Max(1, right - left), strip.Height - S(12));
                        }
                    t += p.Length;
                }
        }

        /// <summary>Con varios videos, el nombre de cada uno.</summary>
        void DrawNames(Graphics g, Rectangle strip)
        {
            var list = project.Pieces;
            if (project.Sources().Count < 2) return;
            double t = 0;
            for (int i = 0; i < list.Count; )
            {
                double start = t;
                int k = i;
                do { t += list[k].Length; k++; } while (k < list.Count && list[k].Follows(list[k - 1]));
                int a = (int)Math.Max(Pad, X(start)) + S(10), b = (int)Math.Min(Width - Pad, X(t)) - S(10);
                string name = System.IO.Path.GetFileNameWithoutExtension(list[i].Source.Path);
                int w = Math.Min(b - a, TextRenderer.MeasureText(g, name, Theme.Small).Width + S(4));
                if (b - a > S(36))
                {
                    var r = new Rectangle(a, strip.Y + S(5), w, S(17));
                    Theme.Fill(g, r, S(4), Color.FromArgb(215, Theme.Back));
                    TextRenderer.DrawText(g, name, Theme.Small, r, Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                i = k;
            }
        }
    }
}

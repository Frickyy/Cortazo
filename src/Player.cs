using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Vistazo;

namespace Editor
{
    /// <summary>
    /// La vista previa. El motor de Vistazo solo sabe de un archivo entero: aca se traduce la linea de tiempo a ese archivo,
    /// se salta lo sacado y se pasa de un video al siguiente. El motor no se toca.
    /// </summary>
    class Player : IDisposable
    {
        const double Nudge = 0.3;    // se apunta un poco adentro del fotograma: hay archivos con los tiempos redondeados, y se veria el anterior
        const double Early = 0.03;   // se salta un poco antes del corte: perder un fotograma no se nota; ver uno sacado, si

        /// <summary>Moved: cambio el lugar. StateChanged: empezo, paro, o ya no se puede mostrar.</summary>
        public event Action Moved, StateChanged;

        readonly Project project;
        readonly Control screen;
        readonly SynchronizationContext ui;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
        readonly Dictionary<Source, string> broken = new Dictionary<Source, string>(); // los que no se pueden mostrar, y por que
        Engine engine;
        Source source;       // el video que se ve, o que se esta abriendo
        double at;           // el momento, en segundos dentro de ese archivo
        double shift;        // cuanto corre Windows los tiempos de ese archivo: con fotogramas B no empieza en cero
        bool ready;          // el motor ya abrio el archivo
        bool seek, show;     // falta llevarlo a "at"; falta poner la imagen
        bool playing, started, ended; // started: ya se le pidio al motor que arranque
        int readyAt;
        double volume = 1;
        bool muted, hidden, vertical;
        double cropX = 0.5;

        public Player(Project project, Control screen, SynchronizationContext ui)
        {
            this.project = project; this.screen = screen; this.ui = ui;
            timer.Tick += delegate { Work(); };
        }

        public Source Source { get { return source; } }
        public double At { get { return at; } }
        public bool Playing { get { return playing; } }
        /// <summary>Por que no se ve la imagen, o null.</summary>
        public string Error { get; private set; }
        public double Volume { set { volume = value; if (engine != null) engine.Volume = value; } }
        public bool Muted { set { muted = value; if (engine != null) engine.Muted = value; } }
        public bool Hidden { set { hidden = value; if (engine != null) engine.Hidden = value; } }
        public bool Vertical { get { return vertical; } set { vertical = value; } }
        public double CropX { get { return cropX; } set { cropX = value; Place(); } }

        static void Raise(Action a) { if (a != null) a(); }

        // ---- Ordenes ----
        /// <summary>Va a ese momento. Si se esta reproduciendo, sigue desde ahi.</summary>
        public void Go(Source s, double x)
        {
            at = s.Frames[s.FrameAt(x)].Time;
            ended = false;
            if (s != source || engine == null && !broken.ContainsKey(s)) Open(s); else seek = true;
            Work();
            Raise(Moved);
        }

        public void Toggle() { if (playing) Pause(); else Play(); }

        public void Play()
        {
            if (playing || source == null || Error != null) return;
            int i = project.IndexOf(source, at), next = project.NextKept(source, at);
            bool nothing = i < 0 || project.Pieces[i].Off || project.KeptUntil(source, at) <= source.After(at) + Project.Eps;
            if (ended || nothing)
            {
                // Desde algo sacado, o desde el final de una parte, se sigue con la que viene; si no hay mas, desde el principio.
                if (ended || next < 0) next = project.FirstKept();
                if (next < 0) return; // esta todo sacado
                Go(project.Pieces[next].Source, project.Pieces[next].Start);
                if (Error != null) return; // ese no se puede mostrar
            }
            playing = true;
            Work();
            Raise(StateChanged);
        }

        public void Pause()
        {
            if (!playing) return;
            Stop();
            Raise(Moved);
            Raise(StateChanged);
        }
        void Stop()
        {
            if (started && !seek) at = engine.Position - shift;
            playing = started = false;
            at = source.Frames[source.FrameAt(at)].Time;
            if (!ready) return;
            engine.Pause();
            seek = true; // que la imagen sea la de ese momento, y no la de un instante antes
            Work();
        }

        /// <summary>Pausa y pasa al fotograma siguiente (1) o al anterior (-1), tambien de un video a otro.</summary>
        public void Step(int direction)
        {
            if (source == null) return;
            if (playing) Pause();
            int k = source.FrameAt(at) + direction;
            if (k < 0 || k >= source.Frames.Length)
            {
                var other = project.Beside(source, direction);
                if (other != null) Go(other, direction > 0 ? other.Frames[0].Time : other.Duration);
                return;
            }
            // El motor guarda los fotogramas de alrededor: pasar de a uno asi es mas rapido que saltar.
            if (!ready || seek || engine.Seeking) { Go(source, source.Frames[k].Time); return; }
            ended = false;
            engine.Step(direction);
            Stepped();
        }
        void Stepped()
        {
            if (playing || seek || !ready) return;
            at = source.Frames[source.FrameAt(engine.Position - shift)].Time;
            Raise(Moved);
        }

        // ---- El motor ----
        void Open(Source s)
        {
            source = s;
            ready = started = false; seek = show = true;
            if (Error != null) { Error = null; Raise(StateChanged); }
            string why;
            if (broken.TryGetValue(s, out why)) { Break(why); return; }
            try
            {
                if (engine == null)
                {
                    engine = new Engine(screen.Handle, screen.ClientSize, ui);
                    engine.Ready += OnReady;
                    engine.Moved += Stepped;
                    engine.Failed += OnFailed;
                    engine.Resized += Place;
                    engine.Volume = volume; engine.Muted = muted; engine.Hidden = hidden;
                }
                engine.Open(s.Path);
                engine.Pause(); // espera en el primer fotograma hasta que se sepa a donde ir
            }
            catch (Exception) { Close(); Break(L.T("La placa de video no puede mostrar la vista previa.", "The graphics card cannot show the preview.")); }
        }

        void OnReady()
        {
            if (source == null || Error != null) return; // mientras cargaba se paso a uno que no se puede mostrar
            // En pausa, el reloj esta justo en el primer fotograma: asi se sabe cuanto corre Windows los tiempos (en un .ts, 0,7 s).
            shift = engine.Position - source.Frames[0].Time;
            // Si esta antes del primero que se ve es uno escondido por el archivo, y los dos cuentan igual.
            if (shift < 0) shift = 0;
            ready = true; readyAt = Environment.TickCount;
            Work();
            Raise(StateChanged);
        }

        void OnFailed(int hr, string codec)
        {
            Close(); // si fallo la grafica hay que empezar de cero
            // Si ya se estaba viendo, fue la grafica (se reinicio el controlador, volvio de suspender): se prueba otra vez.
            bool again = ready && unchecked(Environment.TickCount - readyAt) > 3000;
            ready = false;
            if (again) { Open(source); return; }
            string why = codec != null && NoDecoder.Missing(hr) ? L.T("A Windows le falta el decodificador de " + codec + " para mostrar este video.", "Windows does not have the " + codec + " decoder to show this video.") : L.T("Windows no puede mostrar este video.", "Windows cannot show this video.");
            broken[source] = why;
            Break(why);
        }

        void Break(string why)
        {
            ready = started = playing = seek = show = false;
            if (engine != null) engine.Pause();
            Error = why + L.T("\nIgual se puede cortar y guardar, guiándote por el sonido y los tiempos.", "\nYou can still cut and save it, going by the sound and the times.");
            Raise(StateChanged);
        }

        /// <summary>Lo que quedo pendiente. Corre mientras se reproduce o hasta que la imagen este en su lugar; en pausa no gasta nada.</summary>
        void Work()
        {
            if (ready && !engine.Seeking) // si todavia esta yendo a otro lado, se espera: al arrastrar no se le piden mas saltos de los que puede
            {
                if (seek)
                {
                    seek = false;
                    engine.Position = at + shift + Nudge / source.Fps;
                    double x = engine.Position - shift;
                    if (at - x > 0.5 / source.Fps) { at = source.Frames[source.FrameAt(x)].Time; Raise(Moved); } // Windows dice que el archivo termina antes: se muestra la verdad
                }
                if (show && !engine.Seeking) { show = false; Place(); }
                if (playing && !started) { started = true; engine.Play(); }
                else if (playing) Follow();
            }
            timer.Enabled = playing || Error == null && source != null && (seek || show || !ready || engine.Seeking);
        }

        /// <summary>Reproduciendo: salta lo que se saco y pasa de un video al otro.</summary>
        void Follow()
        {
            if (engine.Seeking) return;
            bool over = engine.Paused; // el motor llego al final del archivo
            at = engine.Position - shift;
            double until = project.KeptUntil(source, at);
            if (over || until < source.Duration - Project.Eps && until - at < Early)
            {
                int next = project.NextKept(source, at);
                started = !over;
                if (next >= 0) { Go(project.Pieces[next].Source, project.Pieces[next].Start); return; }
                at = until - Project.Eps * 2;
                started = false; // que no vuelva a leer el lugar del motor
                Stop();
                ended = true;
                Raise(StateChanged);
            }
            Raise(Moved);
        }

        // ---- La imagen ----
        /// <summary>Acomoda la imagen en su lugar: entera o, en vertical, solo la parte elegida.</summary>
        public void Place()
        {
            if (!ready || show) return;
            Size size = engine.VideoSize, box = screen.ClientSize;
            if (box.Width < 1 || box.Height < 1) return;
            double k, w = size.Width, h = size.Height, x, y;
            if (vertical)
            {
                double cw = Math.Min(w, h * 9 / 16), ch = Math.Min(h, w * 16 / 9); // el mismo recorte que hace Motor
                k = box.Width / cw;
                x = -(w - cw) * cropX * k; y = -(h - ch) / 2 * k;
            }
            else
            {
                k = Math.Min(box.Width / w, box.Height / h);
                x = (box.Width - w * k) / 2; y = (box.Height - h * k) / 2;
            }
            engine.Show(box, new RectangleF((float)x, (float)y, (float)(w * k), (float)(h * k)));
        }

        /// <summary>Arrastrar la imagen en vertical: cuanto cambia el encuadre por cada pixel del mouse.</summary>
        public double CropPerPixel
        {
            get
            {
                if (source == null) return 0;
                double w = source.ViewWidth, cw = Math.Min(w, source.ViewHeight * 9 / 16.0);
                return w - cw < 1 ? 0 : cw / screen.ClientSize.Width / (w - cw);
            }
        }

        // ---- Cierre ----
        /// <summary>Suelta el video que se ve si ya no esta en la linea de tiempo.</summary>
        public void Forget() { if (engine != null) engine.Pause(); playing = started = ended = false; source = null; ready = seek = show = false; }

        void Close()
        {
            if (engine == null) return;
            engine.Dispose();
            engine = null;
            GC.Collect();
        }
        public void Dispose() { timer.Dispose(); ready = false; Close(); }
    }
}

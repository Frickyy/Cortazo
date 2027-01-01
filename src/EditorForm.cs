using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Vistazo;

[assembly: System.Reflection.AssemblyTitle("Cortazo")]
[assembly: System.Reflection.AssemblyProduct("Cortazo")]
[assembly: System.Reflection.AssemblyVersion("0.2.1.0")]

namespace Editor
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            L.Use(Settings.Load().Language); // antes de crear nada que tenga textos
            Application.Run(new EditorForm(args));
        }
    }

    /// <summary>La ventana: arriba se mira y se elige como guardar; abajo se corta.</summary>
    class EditorForm : Form
    {
        const string PlayIcon = "\uE768", PauseIcon = "\uE769", SoundIcon = "\uE767", MuteIcon = "\uE74F", UndoIcon = "\uE7A7", RedoIcon = "\uE7A6", AddIcon = "\uE710";
        static string Welcome { get { return L.T("Arrastrá un video acá, o hacé clic para elegirlo", "Drop a video here, or click to pick one"); } }
        const int SideWidth = 300, ToolsHeight = 158;

        readonly Panel stage = new Panel { BackColor = Color.Black }, screen = new Panel { BackColor = Color.Black, Visible = false }, tools = new Panel { BackColor = Theme.Card };
        readonly Label hint = new Label { ForeColor = Theme.Dim, BackColor = Color.Black, Font = Theme.Big, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false, Text = Welcome, Cursor = Cursors.Hand };
        readonly Label clock = new Label { ForeColor = Theme.Text, BackColor = Theme.Card, Font = Theme.Normal, TextAlign = ContentAlignment.MiddleLeft };
        readonly Btn play = new Btn(PlayIcon, true),
            start = new Btn(""), cut = new Btn(""), remove = new Btn(""), end = new Btn(""),
            undo = new Btn(UndoIcon), redo = new Btn(RedoIcon),
            mute = new Btn(SoundIcon, true), open = new Btn(""), add = new Btn(AddIcon);
        readonly Slider volume = new Slider(Enumerable.Range(1, 100).ToArray());
        readonly ToolTip tips = new ToolTip();
        readonly ContextMenuStrip general = new ContextMenuStrip { Renderer = new DarkRenderer(), Font = Theme.Normal };
        readonly System.Windows.Forms.Timer meter = new System.Windows.Forms.Timer { Interval = 100 }; // solo mientras se guarda
        readonly SynchronizationContext ui = SynchronizationContext.Current;
        readonly Settings settings = Settings.Load();

        readonly Project project = new Project();
        readonly Dictionary<Source, Wave> waves = new Dictionary<Source, Wave>();
        readonly Player player;
        readonly Timeline timeline;
        readonly SidePanel side;

        int opening;                   // cambia con cada pedido: si mientras lee un archivo se abre otro, el primero ya no vale
        bool loading, resume, muted;   // resume: seguir reproduciendo al soltar el mouse
        string trouble;                // por que no se pudo abrir lo ultimo
        Plan plan;
        string chosen;                 // nombre elegido a mano
        double cropX = 0.5;
        bool framing, framed;          // se esta arrastrando la imagen para elegir el encuadre; ya se movio
        int frameFrom;
        CancellationTokenSource saving;
        Thread worker;
        volatile float progress;
        int savingFrom;
        string saved;                  // el ultimo que se guardo

        static int S(int v) { return Theme.S(v); }

        public EditorForm(string[] files)
        {
            Text = "Cortazo";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.Normal;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true; AllowDrop = true;

            player = new Player(project, screen, ui);
            timeline = new Timeline(project, waves);
            side = new SidePanel(tips);
            PlaceWindow();

            play.Font = undo.Font = redo.Font = mute.Font = add.Font = new Font("Segoe MDL2 Assets", 11f);
            stage.Controls.Add(hint); stage.Controls.Add(screen);
            tools.Controls.AddRange(new Control[] { play, clock, start, cut, remove, end, undo, redo, mute, volume, open, timeline, add });
            Controls.Add(stage); Controls.Add(side); Controls.Add(tools);

            foreach (var c in new Control[] { hint, stage, screen, side }) c.ContextMenuStrip = general;
            SetTexts();

            play.Click += delegate { player.Toggle(); };
            start.Click += delegate { StartHere(); };
            end.Click += delegate { EndHere(); };
            cut.Click += delegate { Cut(); };
            remove.Click += delegate { Remove(); };
            undo.Click += delegate { project.Undo(); };
            redo.Click += delegate { project.Redo(); };
            mute.Click += delegate { muted = !muted; ApplyVolume(); };
            volume.Changed += delegate { muted = false; ApplyVolume(); };
            open.Click += delegate { Browse(false); };
            add.Click += delegate { Browse(true); };
            hint.Click += delegate { if (project.Empty) Browse(false); };

            project.Changed += Edited;
            player.Moved += ShowPlace;
            player.StateChanged += RefreshState;
            timeline.Grabbed += delegate { resume = player.Playing; player.Pause(); };
            timeline.Released += delegate { if (resume && !Piece.Off) player.Play(); resume = false; };
            timeline.Seek += GoTo;
            timeline.Trimming += (s, x) => { resume = false; player.Go(s, x); };
            timeline.Menu += ShowMenu;
            side.Changed += delegate { Reframe(); RefreshPlan(); };
            side.Typed += delegate { timeline.Focus(); };
            side.Save += Save;
            side.Cancel += delegate { if (saving != null) saving.Cancel(); };
            side.Rename += Rename;
            side.Watch += delegate { Launch(saved, null); };
            side.Reveal += delegate { Launch("explorer.exe", "/select,\"" + saved + "\""); };
            side.CopyFile += CopyFile;

            // En vertical, arrastrar la imagen elige el encuadre; un clic sin mover pausa o sigue, como en Vistazo.
            screen.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { timeline.Focus(); framing = true; framed = false; frameFrom = e.X; } };
            screen.MouseMove += (s, e) => Frame(e.X);
            screen.MouseUp += (s, e) => { if (framing && !framed && e.Button == MouseButtons.Left) player.Toggle(); framing = false; };
            screen.MouseCaptureChanged += delegate { if (!screen.Capture) framing = false; };
            stage.Paint += (s, e) => { if (side.Vertical && screen.Visible) using (var pen = new Pen(Theme.FieldHot)) { var r = screen.Bounds; e.Graphics.DrawRectangle(pen, r.X - 1, r.Y - 1, r.Width + 1, r.Height + 1); } };

            DragEnter += (s, e) => { if (Droppable(e)) { e.Effect = DragDropEffects.Copy; ShowDrop(true); } };
            DragOver += (s, e) => { if (Droppable(e)) e.Effect = DragDropEffects.Copy; };
            DragLeave += delegate { ShowDrop(false); };
            DragDrop += (s, e) =>
            {
                ShowDrop(false);
                var list = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (list == null || list.Length == 0) return;
                Activate();
                OpenFiles(list, !project.Empty && tools.ClientRectangle.Contains(tools.PointToClient(new Point(e.X, e.Y))));
            };
            meter.Tick += delegate { side.ShowProgress(progress, unchecked(Environment.TickCount - savingFrom)); };

            volume.Value = settings.Volume; muted = settings.Muted;
            side.MaxMb = settings.MaxMb; side.Exact = settings.Exact;
            ApplyVolume();
            RefreshState();
            if (files.Length > 0) Shown += delegate { OpenFiles(files, false); };
        }

        // ---- Idioma ----
        void SetTexts()
        {
            start.Text = L.T("Empieza acá", "Start here"); end.Text = L.T("Termina acá", "End here"); cut.Text = L.T("Cortar", "Cut"); remove.Text = L.T("Quitar", "Remove"); open.Text = L.T("Abrir", "Open");
            play.AccessibleName = L.T("Reproducir o pausar", "Play or pause"); undo.AccessibleName = L.T("Deshacer", "Undo"); redo.AccessibleName = L.T("Rehacer", "Redo");
            mute.AccessibleName = L.T("Silenciar", "Mute"); add.AccessibleName = L.T("Agregar otro video al final", "Add another video at the end");
            volume.AccessibleName = L.T("Volumen de la vista previa", "Preview volume"); timeline.AccessibleName = L.T("Línea de tiempo", "Timeline");
            tips.SetToolTip(play, L.T("Reproducir o pausar (Espacio). Salta lo que quitaste", "Play or pause (Space). Skips what you removed"));
            tips.SetToolTip(start, L.T("El video empieza en este fotograma (I)", "The video starts at this frame (I)"));
            tips.SetToolTip(end, L.T("El video termina en este fotograma (O)", "The video ends at this frame (O)"));
            tips.SetToolTip(cut, L.T("Partir en dos acá (C). Después elegí una parte y quitala", "Split in two here (C). Then pick a part and remove it"));
            tips.SetToolTip(remove, L.T("Quitar la parte donde está el marcador, o recuperarla (Supr)", "Remove the part under the marker, or restore it (Delete)"));
            tips.SetToolTip(undo, L.T("Deshacer (Ctrl + Z)", "Undo (Ctrl + Z)"));
            tips.SetToolTip(redo, L.T("Rehacer (Ctrl + Y)", "Redo (Ctrl + Y)"));
            tips.SetToolTip(mute, L.T("Silenciar la vista previa (M)", "Mute the preview (M)"));
            tips.SetToolTip(open, L.T("Abrir otro video y empezar de nuevo (Ctrl + O)", "Open another video and start over (Ctrl + O)"));
            tips.SetToolTip(add, L.T("Agregar otro video al final", "Add another video at the end"));
            side.SetTexts();
            general.Items.Clear();
            general.Items.Add(L.T("Abrir…", "Open…"), null, delegate { Browse(false); });
            general.Items.Add(new ToolStripSeparator());
            general.Items.Add(new ToolStripMenuItem("Español", null, delegate { Speak("es"); }) { Checked = L.Code == "es" });
            general.Items.Add(new ToolStripMenuItem("English", null, delegate { Speak("en"); }) { Checked = L.Code == "en" });
            foreach (ToolStripItem i in general.Items) i.ForeColor = Theme.Text;
        }

        void Speak(string language)
        {
            if (language == L.Code) return;
            L.Use(language);
            settings.Language = language;
            BeginInvoke((Action)delegate // el menu todavia se esta cerrando
            {
                trouble = null; // estaba escrito en el otro idioma
                SetTexts();
                ShowPlace(); RefreshPlan(); RefreshState();
            });
        }

        // ---- La ventana ----
        void PlaceWindow()
        {
            StartPosition = FormStartPosition.Manual;
            var least = SizeFromClientSize(new Size(S(920), S(580)));
            var r = settings.Window;
            var title = new Rectangle(r.X + S(60), r.Y, Math.Max(1, r.Width - S(120)), S(30)); // de ahi se agarra: tiene que verse
            var area = Rectangle.Empty;
            foreach (var s in Screen.AllScreens) if (s.WorkingArea.IntersectsWith(title)) { area = s.WorkingArea; break; }
            bool known = !r.IsEmpty && !area.IsEmpty;
            if (!known) area = Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize = new Size(Math.Min(least.Width, area.Width), Math.Min(least.Height, area.Height)); // con letra muy grande en una pantalla chica, lo que entre
            if (!known)
            {
                int w = Math.Max(S(920), area.Width * 7 / 10), h = (w - S(SideWidth)) * 9 / 16 + S(ToolsHeight);
                var size = SizeFromClientSize(new Size(w, h));
                size = new Size(Math.Min(area.Width, size.Width), Math.Min(area.Height, size.Height));
                r = new Rectangle(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);
            }
            Bounds = r;
            if (settings.Maximized) WindowState = FormWindowState.Maximized;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        protected override void OnHandleCreated(EventArgs e)
        {
            int on = 1;
            DwmSetWindowAttribute(Handle, 20, ref on, 4); // barra de titulo oscura
            base.OnHandleCreated(e);
        }

        protected override void OnResize(EventArgs e)
        {
            if (player != null) player.Hidden = WindowState == FormWindowState.Minimized;
            base.OnResize(e);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (side == null || WindowState == FormWindowState.Minimized) return;
            int w = ClientSize.Width, h = ClientSize.Height, b = S(h < S(560) ? ToolsHeight - 32 : ToolsHeight), sw = S(SideWidth); // en una pantalla chica con letra grande
            stage.SetBounds(0, 0, w - sw, h - b);
            side.SetBounds(w - sw, 0, sw, h - b);
            tools.SetBounds(0, h - b, w, b);
            hint.Bounds = stage.ClientRectangle;
            Reframe();

            int m = S(12), y = S(10), rh = S(34), gap = S(4), x = m;
            play.SetBounds(x, y, S(48), rh); x += S(48) + S(10);
            clock.SetBounds(x, y, S(128), rh); x += S(128) + S(6);
            start.SetBounds(x, y, S(98), rh); x += S(98) + gap;
            cut.SetBounds(x, y, S(66), rh); x += S(66) + gap;
            remove.SetBounds(x, y, S(84), rh); x += S(84) + gap;
            end.SetBounds(x, y, S(98), rh); x += S(98) + S(14);
            undo.SetBounds(x, y, S(38), rh); x += S(38) + gap;
            redo.SetBounds(x, y, S(38), rh);
            open.SetBounds(w - m - S(64), y, S(64), rh);
            volume.SetBounds(open.Left - S(12) - S(118), y, S(118), rh); // al menos un pixel por valor
            mute.SetBounds(volume.Left - gap - S(38), y, S(38), rh);

            int top = S(52), aw = S(40);
            timeline.SetBounds(0, top, w - aw - m, b - top);
            add.SetBounds(w - m - aw, top + S(20), aw, b - top - S(30));
        }

        /// <summary>El lugar de la imagen: todo el espacio o, en vertical, un recuadro de 9:16 con lo que va a quedar.</summary>
        void Reframe()
        {
            var r = stage.ClientRectangle;
            if (r.Width < 1 || r.Height < 1) return;
            if (side.Vertical)
            {
                int h = Math.Max(1, r.Height - S(16)), w = Math.Max(1, h * 9 / 16);
                if (w > r.Width) { w = r.Width; h = Math.Max(1, w * 16 / 9); }
                r = new Rectangle((r.Width - w) / 2, (r.Height - h) / 2, w, h);
            }
            player.Vertical = side.Vertical;
            screen.Cursor = side.Vertical ? Cursors.SizeWE : Cursors.Default;
            if (screen.Bounds != r) { screen.Bounds = r; stage.Invalidate(); }
            player.Place();
        }

        void Frame(int x)
        {
            if (!framing || !side.Vertical || !framed && Math.Abs(x - frameFrom) < S(4)) return; // un clic puede temblar un poco
            framed = true;
            cropX = Math.Max(0, Math.Min(1, cropX - (x - frameFrom) * player.CropPerPixel));
            frameFrom = x;
            player.CropX = cropX;
            RefreshPlan();
        }

        // ---- Abrir ----
        void Browse(bool adding)
        {
            using (var d = new OpenFileDialog
            {
                Title = adding ? L.T("Agregar un video al final", "Add a video at the end") : L.T("Abrir un video", "Open a video"), Multiselect = true,
                Filter = "Videos|*" + string.Join(";*", Folder.Videos) + L.T("|Todos los archivos|*.*", "|All files|*.*")
            })
                if (d.ShowDialog(this) == DialogResult.OK) OpenFiles(d.FileNames, adding && !project.Empty);
        }

        void OpenFiles(string[] files, bool adding)
        {
            int v = ++opening;
            loading = true; trouble = null;
            player.Pause();
            RefreshState();
            ThreadPool.QueueUserWorkItem(delegate // leer un archivo grande puede tardar
            {
                var list = new List<Source>();
                string error = null;
                foreach (string f in files)
                    try
                    {
                        int told = 0;
                        list.Add(Source.Open(f, x =>
                        {
                            int now = (int)(x * 100);
                            if (now == told) return;
                            told = now;
                            ui.Post(delegate { if (v == opening && loading && !IsDisposed) ShowOpening(now); }, null);
                        }));
                    }
                    catch (EditorException e) { error = Named(files, f) + e.Message; }
                    catch (Exception e) { error = Named(files, f) + L.T("No se pudo abrir: ", "Could not open: ") + e.Message; }
                ui.Post(delegate { if (v == opening && !IsDisposed) Opened(list, error, adding); }, null);
            });
        }
        static string Named(string[] files, string f) { return files.Length > 1 ? Path.GetFileName(f) + ": " : ""; }

        void Opened(List<Source> list, string error, bool adding)
        {
            loading = false; trouble = error;
            if (list.Count > 0)
            {
                foreach (var s in list) waves[s] = new Wave(s, Redraw);
                if (adding) project.Add(list);
                else
                {
                    chosen = null;
                    foreach (var old in waves.Keys.Except(list).ToArray()) { waves[old].Stop(); waves.Remove(old); }
                    cropX = player.CropX = 0.5;
                    timeline.Reset();
                    project.Open(list);
                    player.Go(list[0], list[0].Frames[0].Time);
                    timeline.Focus();
                }
            }
            RefreshState();
            if (error != null && !project.Empty) side.ShowError(error, false);
        }
        /// <summary>Con un video de varios GB, abrir tarda lo que tarde el disco en leerlo.</summary>
        void ShowOpening(int percent)
        {
            Text = L.T("Abriendo… ", "Opening… ") + percent + " % - Cortazo";
            if (project.Empty) hint.Text = L.T("Abriendo… ", "Opening… ") + percent + " %";
        }
        /// <summary>Llega desde el hilo que lee el sonido.</summary>
        void Redraw() { ui.Post(delegate { if (!IsDisposed) timeline.Invalidate(); }, null); }

        bool Droppable(DragEventArgs e) { return e.Data.GetDataPresent(DataFormats.FileDrop) && !loading; }
        void ShowDrop(bool on)
        {
            if (project.Empty) return;
            timeline.Drop = on ? L.T("Soltalo acá para agregarlo al final", "Drop it here to add it at the end") : null;
            if (on) { hint.Text = L.T("Soltalo acá para empezar de nuevo con ese video", "Drop it here to start over with that video"); hint.Visible = true; hint.BringToFront(); }
            else RefreshState();
        }

        // ---- Editar ----
        Piece Piece { get { return project.Pieces[Math.Max(0, project.IndexOf(player.Source, player.At))]; } }

        void GoTo(double t)
        {
            if (project.Empty) return;
            Source s; double x;
            project.Locate(t, out s, out x);
            player.Go(s, x);
        }
        void StartHere() { if (Ready()) project.StartHere(player.Source, player.At); }
        void EndHere() { if (Ready()) project.EndHere(player.Source, player.At); }
        void Cut() { if (Ready()) project.Split(player.Source, player.At); }
        void Remove()
        {
            if (!Ready()) return;
            if (project.Pieces.Count == 1 && !Piece.Off) side.ShowTip(L.T("Primero partilo", "Split it first"), L.T("Llevá el marcador a donde empieza lo que sobra y apretá Cortar; después, a donde termina, y Cortar de nuevo. Ahí elegís esa parte y la quitás.", "Move the marker to where the unwanted part starts and press Cut; then to where it ends, and Cut again. Then pick that part and remove it."));
            else project.Toggle(project.IndexOf(player.Source, player.At));
        }
        /// <summary>Para marcar algo hay que ver el fotograma: se pausa.</summary>
        bool Ready() { player.Pause(); return !project.Empty; }

        /// <summary>Al corte anterior o al siguiente.</summary>
        void NextCut(int direction)
        {
            if (project.Empty) return;
            double now = timeline.Time, t = 0, to = direction > 0 ? project.Length : 0;
            foreach (var p in project.Pieces)
            {
                t += p.Length;
                if (direction > 0 && t > now + 0.001) { to = t; break; }
                if (direction < 0 && t < now - 0.001) to = t;
            }
            player.Pause();
            GoTo(to);
        }

        void Edited()
        {
            if (project.IndexOf(player.Source, player.At) < 0) GoTo(0); // se saco el video que se estaba viendo
            ShowPlace();
            RefreshPlan();
            RefreshState();
        }

        void ShowMenu(int index, Point at)
        {
            resume = false;
            var s = project.Pieces[index].Source;
            var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), ShowImageMargin = false, Font = Theme.Normal };
            Action<string, Action> item = (text, act) => menu.Items.Add(new ToolStripMenuItem(text, null, delegate { act(); }) { ForeColor = Theme.Text });
            item(L.T("Empieza acá", "Start here"), StartHere);
            item(L.T("Termina acá", "End here"), EndHere);
            item(L.T("Cortar acá", "Cut here"), Cut);
            item(Piece.Off ? L.T("Recuperar esta parte", "Restore this part") : L.T("Quitar esta parte", "Remove this part"), Remove);
            if (project.Sources().Count > 1)
            {
                menu.Items.Add(new ToolStripSeparator());
                if (project.Beside(s, -1) != null) item(L.T("Mover este video antes", "Move this video earlier"), () => project.Move(s, -1));
                if (project.Beside(s, 1) != null) item(L.T("Mover este video después", "Move this video later"), () => project.Move(s, 1));
                item(L.T("Sacar este video", "Take this video out"), () => project.Remove(s));
            }
            menu.Items.Add(new ToolStripSeparator());
            item(L.T("Agregar otro video…", "Add another video…"), () => Browse(true));
            menu.Closed += delegate { if (IsHandleCreated) BeginInvoke((Action)menu.Dispose); };
            menu.Show(timeline, at);
        }

        // ---- Lo que se ve ----
        void ShowPlace()
        {
            if (project.Empty) return;
            double t = project.TimeOf(player.Source, player.At);
            timeline.Time = t;
            clock.Text = Words.Time(t, true) + " / " + Words.Time(project.Length, false);
            remove.Text = Piece.Off ? L.T("Recuperar", "Restore") : L.T("Quitar", "Remove");
        }

        void RefreshPlan()
        {
            plan = null;
            if (project.Empty) return;
            string error = null;
            try { plan = Motor.Prepare(project.Parts(), new Options { Exact = side.Exact, Vertical = side.Vertical, CropX = cropX, MaxBytes = side.MaxMb * 1000000L }); }
            catch (EditorException e) { error = e.Message; }
            timeline.Plan = plan;
            side.ShowPlan(plan, error, plan == null ? null : Output(), project.Whole);
        }

        void RefreshState()
        {
            bool any = !project.Empty;
            play.Text = player.Playing ? PauseIcon : PlayIcon;
            play.Enabled = any && player.Error == null;
            start.Enabled = cut.Enabled = remove.Enabled = end.Enabled = any;
            undo.Enabled = project.CanUndo; redo.Enabled = project.CanRedo;
            add.Visible = any;
            string say = loading && !any ? L.T("Abriendo…", "Opening…") : any ? player.Error : trouble != null ? trouble + L.T("\n\nHacé clic para elegir otro", "\n\nClick to pick another one") : Editor.Ffmpeg.Path == null
                ? L.T("Falta ffmpeg, el programa que corta y guarda los videos.\n\nEn una terminal: winget install Gyan.FFmpeg\nDespués, cerrá el editor y abrilo de nuevo.", "ffmpeg is missing. It is the program that cuts and saves the videos.\n\nIn a terminal: winget install Gyan.FFmpeg\nThen close the editor and open it again.") : Welcome;
            hint.Text = say; hint.Visible = say != null;
            screen.Visible = any && player.Error == null;
            var sources = project.Sources();
            Text = (loading ? "Abriendo… - " : any ? (sources.Count > 1 ? sources.Count + " videos" : Path.GetFileName(sources[0].Path)) + " - " : "") + "Cortazo";
        }

        void ApplyVolume()
        {
            mute.Text = muted ? MuteIcon : SoundIcon;
            player.Volume = volume.Value / 100.0;
            player.Muted = muted;
        }
        void StepVolume(int direction)
        {
            int v = volume.Value;
            volume.Value = Theme.Clamp((direction > 0 ? v / 5 + 1 : (v + 4) / 5 - 1) * 5, 1, 100);
            muted = false;
            ApplyVolume();
        }

        // ---- Guardar ----
        static readonly Regex OwnTag = new Regex(@" \((recortado|unido|trimmed|joined|vertical|\d+ MB)[^()]*\)$");

        /// <summary>Al lado del original y con lo que se le hizo en el nombre. Nunca uno que ya exista.</summary>
        string Output()
        {
            if (chosen != null) return chosen;
            string first = plan.Parts[0].Source.Path, name = OwnTag.Replace(Path.GetFileNameWithoutExtension(first), "");
            var tags = new List<string>();
            if (side.Vertical) tags.Add("vertical");
            if (side.MaxMb > 0 && !plan.Copy) tags.Add(side.MaxMb + " MB");
            if (tags.Count == 0) tags.Add(plan.Parts.Any(p => p.Source != plan.Parts[0].Source) ? L.T("unido", "joined") : L.T("recortado", "trimmed"));
            for (int n = 1; ; n++)
            {
                string end = " (" + string.Join(", ", tags) + (n > 1 ? " " + n : "") + ").mp4";
                string f = Path.Combine(Path.GetDirectoryName(first), name.Substring(0, Math.Min(name.Length, 255 - end.Length)).TrimEnd() + end); // Windows no admite nombres de mas de 255 letras
                if (!File.Exists(Folder.Reach(f))) return f;
            }
        }

        void Rename()
        {
            if (plan == null) return;
            string f = Output();
            using (var d = new SaveFileDialog { Title = L.T("Guardar como", "Save as"), Filter = L.T("Video MP4|*.mp4", "MP4 video|*.mp4"), DefaultExt = "mp4", FileName = Path.GetFileName(f), InitialDirectory = Path.GetDirectoryName(f), OverwritePrompt = false })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (File.Exists(Folder.Reach(d.FileName))) { side.ShowError(L.T("Ya hay un archivo con ese nombre. Elegí otro: no se pisa ninguno.", "There is already a file with that name. Pick another: nothing gets overwritten."), false); return; }
                chosen = d.FileName;
            }
            RefreshPlan();
        }

        void Save()
        {
            if (plan == null || saving != null) return;
            var job = plan;
            string file = Output();
            saving = new CancellationTokenSource();
            var cancel = saving.Token;
            progress = 0; savingFrom = Environment.TickCount;
            side.ShowProgress(0, 0);
            meter.Start();
            worker = new Thread(() =>
            {
                string error = null;
                SetThreadExecutionState(0x80000001); // que la PC no se suspenda a la mitad
                try { file = Motor.Run(job, file, p => progress = (float)p, cancel); }
                catch (OperationCanceledException) { error = ""; }
                catch (EditorException e) { error = e.Message; }
                catch (Exception e) { error = L.T("No se pudo guardar: ", "Could not save: ") + e.Message; }
                ui.Post(delegate { if (!IsDisposed) Saved(file, error); }, null);
            }) { IsBackground = true };
            worker.Start();
        }
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

        void Saved(string file, string error)
        {
            meter.Stop();
            saving = null;
            if (error == "") { side.ShowCancelled(); return; }
            if (error != null) { side.ShowError(error, true); return; }
            chosen = null; saved = file;
            RefreshPlan(); // el nombre que sigue
            side.ShowDone(file, new FileInfo(Folder.Reach(file)).Length);
        }

        void Launch(string file, string args)
        {
            try { using (args == null ? Process.Start(file) : Process.Start(file, args)) { } }
            catch (Exception e) { side.ShowError(e.Message, false); } // se borro, o no hay con que abrirlo
        }
        void CopyFile()
        {
            try { Clipboard.SetFileDropList(new StringCollection { saved }); side.ShowCopied(); }
            catch (ExternalException) { side.ShowError(L.T("Otro programa está usando el portapapeles. Probá de nuevo.", "Another program is using the clipboard. Try again."), false); }
        }

        /// <summary>Pregunta de si o no. Aparte, para poder probar la ventana sola.</summary>
        protected virtual bool Ask(string text)
        {
            return MessageBox.Show(this, text, "Cortazo", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (saving != null)
            {
                if (e.CloseReason == CloseReason.UserClosing && !Ask(L.T("Se está guardando un video. ¿Cerrar igual? Lo que falta se descarta.", "A video is being saved. Close anyway? It will be discarded."))) { e.Cancel = true; return; }
                if (saving != null) { saving.Cancel(); worker.Join(5000); } // para que no quede un archivo a medias
            }
            base.OnFormClosing(e);
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            opening++;
            meter.Dispose();
            foreach (var w in waves.Values) w.Stop();
            player.Dispose();
            settings.Volume = volume.Value; settings.Muted = muted; settings.MaxMb = side.MaxMb; settings.Exact = side.Exact;
            settings.Maximized = WindowState == FormWindowState.Maximized;
            settings.Window = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            settings.Save();
            base.OnFormClosed(e);
        }

        // ---- Teclado y ruedita ----
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var p = timeline.PointToClient(PointToScreen(e.Location));
            if (timeline.ClientRectangle.Contains(p)) timeline.Wheel(p.X, e.Delta / 120.0, (ModifierKeys & Keys.Shift) != 0);
        }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            switch (k)
            {
                case Keys.Control | Keys.O: Browse(false); return true;
                case Keys.Control | Keys.S: Save(); return true;
            }
            if (side.Typing || project.Empty) return base.ProcessCmdKey(ref m, k);
            switch (k)
            {
                case Keys.Space: player.Toggle(); return true;
                case Keys.Oemcomma: player.Step(-1); return true;
                case Keys.OemPeriod: case Keys.Decimal: player.Step(1); return true;
                case Keys.Left: Jump(-1); return true;
                case Keys.Right: Jump(1); return true;
                case Keys.Shift | Keys.Left: Jump(-5); return true;
                case Keys.Shift | Keys.Right: Jump(5); return true;
                case Keys.Home: GoTo(0); return true;
                case Keys.End: player.Pause(); GoTo(project.Length); return true;
                case Keys.PageUp: NextCut(-1); return true;
                case Keys.PageDown: NextCut(1); return true;
                case Keys.Up: StepVolume(1); return true;
                case Keys.Down: StepVolume(-1); return true;
                case Keys.M: muted = !muted; ApplyVolume(); return true;
                case Keys.I: StartHere(); return true;
                case Keys.O: EndHere(); return true;
                case Keys.C: Cut(); return true;
                case Keys.Delete: case Keys.Back: Remove(); return true;
                case Keys.Control | Keys.Z: project.Undo(); return true;
                case Keys.Control | Keys.Y: case Keys.Control | Keys.Shift | Keys.Z: project.Redo(); return true;
            }
            return base.ProcessCmdKey(ref m, k);
        }
        /// <summary>Reproduciendo se cuenta solo lo que queda: si no, al volver atras caeria en lo quitado y saltaria otra vez adelante.</summary>
        void Jump(double seconds)
        {
            GoTo(player.Playing ? project.Along(timeline.Time, seconds) : Math.Max(0, Math.Min(project.Length, timeline.Time + seconds)));
        }
    }

    /// <summary>Lo que se recuerda de una vez para otra, en cortazo.ini, junto al programa.</summary>
    class Settings
    {
        public int Volume = 100, MaxMb;
        public string Language = ""; // "" = el de Windows; si no, es | en
        public bool Muted, Exact, Maximized;
        public Rectangle Window; // sin maximizar; vacia si no se sabe

        static string FilePath { get { return Path.Combine(Application.StartupPath, "cortazo.ini"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    string[] p = line.Split(new[] { '=' }, 2);
                    if (p.Length == 2 && p[0] == "idioma") { s.Language = p[1].Trim(); continue; }
                    int[] v;
                    try { v = p.Length < 2 ? new int[0] : p[1].Split(',').Select(int.Parse).ToArray(); }
                    catch (Exception) { continue; } // no son numeros, o no caben
                    if (p[0] == "ventana" && v.Length == 4 && v[2] > 0 && v[3] > 0) s.Window = new Rectangle(v[0], v[1], v[2], v[3]);
                    if (v.Length != 1) continue;
                    if (p[0] == "volumen") s.Volume = Theme.Clamp(v[0], 1, 100);
                    else if (p[0] == "peso") s.MaxMb = Theme.Clamp(v[0], 0, 99999);
                    else if (p[0] == "silenciado") s.Muted = v[0] != 0;
                    else if (p[0] == "exacto") s.Exact = v[0] != 0;
                    else if (p[0] == "maximizada") s.Maximized = v[0] != 0;
                }
            }
            catch (IOException) { } // la primera vez no existe
            catch (UnauthorizedAccessException) { }
            return s;
        }

        public void Save()
        {
            var lines = new List<string> { "volumen=" + Volume, "silenciado=" + (Muted ? 1 : 0), "peso=" + MaxMb, "exacto=" + (Exact ? 1 : 0), "maximizada=" + (Maximized ? 1 : 0) };
            if (!Window.IsEmpty) lines.Add("ventana=" + Window.X + "," + Window.Y + "," + Window.Width + "," + Window.Height);
            if (Language != "") lines.Add("idioma=" + Language);
            try { File.WriteAllLines(FilePath, lines); }
            catch (IOException) { } // carpeta de solo lectura: se usa igual, pero no se recuerda
            catch (UnauthorizedAccessException) { }
        }
    }
}

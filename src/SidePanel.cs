using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Vistazo;

namespace Editor
{
    /// <summary>Como sale el video al guardar, dicho en palabras antes de hacerlo.</summary>
    class SidePanel : Panel
    {
        /// <summary>Changed: se eligio otra cosa. Los demas son los botones.</summary>
        public event Action Changed, Save, Cancel, Rename, Watch, CopyFile, Reveal, Typed;

        readonly Btn normal = new Btn("Original"), vertical = new Btn("Vertical 9:16"), // igual en los dos idiomas
            free = new Btn(""), chat = new Btn("20 MB"), phone = new Btn("64 MB"),
            quick = new Btn(""), exact = new Btn(""),
            save = new Btn("") { Primary = true, Font = Theme.Bold }, cancel = new Btn(""), rename = new Btn(""),
            watch = new Btn(""), copy = new Btn(""), reveal = new Btn("");
        readonly SizeBox size = new SizeBox();
        readonly Label shapeTitle = Text_(""), sizeTitle = Text_(""), cutTitle = Text_(""),
            sizeHint = Text_(""), title = Text_(""), detail = Text_(""), name = Text_("");
        readonly Meter meter = new Meter { Visible = false };
        readonly ToolTip tips;
        bool isVertical, isExact, saving, done, ready;
        bool copies = true; // asi como esta, se podria guardar al instante
        string aside; // un aviso que llego mientras se guardaba otra cosa

        static Label Text_(string text)
        {
            return new Label { Text = text, ForeColor = Theme.Dim, BackColor = Theme.Card, Font = Theme.Normal, UseMnemonic = false, AutoEllipsis = true };
        }
        static int S(int v) { return Theme.S(v); }

        public SidePanel(ToolTip tips)
        {
            this.tips = tips;
            BackColor = Theme.Card; DoubleBuffered = true;
            title.Font = Theme.Bold; title.ForeColor = Theme.Text;
            sizeHint.Font = name.Font = Theme.Small;
            name.TextAlign = ContentAlignment.MiddleLeft;
            Controls.AddRange(new Control[] { shapeTitle, normal, vertical, sizeTitle, free, chat, phone, size, sizeHint, cutTitle, quick, exact,
                title, detail, watch, copy, reveal, meter, name, rename, save, cancel });
            normal.Click += delegate { isVertical = false; Choose(); };
            vertical.Click += delegate { isVertical = true; Choose(); };
            free.Click += delegate { size.Value = 0; Choose(); };
            chat.Click += delegate { size.Value = 20; Choose(); };
            phone.Click += delegate { size.Value = 64; Choose(); };
            size.Changed += delegate { Choose(); };
            size.Entered += delegate { if (Typed != null) Typed(); };
            quick.Click += delegate { isExact = false; Choose(); };
            exact.Click += delegate { isExact = true; Choose(); };
            save.Click += delegate { if (Save != null) Save(); };
            cancel.Click += delegate { if (Cancel != null) Cancel(); };
            rename.Click += delegate { if (Rename != null) Rename(); };
            watch.Click += delegate { if (Watch != null) Watch(); };
            copy.Click += delegate { if (CopyFile != null) CopyFile(); };
            reveal.Click += delegate { if (Reveal != null) Reveal(); };
            Mark();
            Clear();
        }

        public void SetTexts()
        {
            shapeTitle.Text = L.T("Forma", "Shape"); sizeTitle.Text = L.T("Peso máximo", "Maximum size"); cutTitle.Text = L.T("Corte", "Cut");
            sizeHint.Text = L.T("Discord gratis acepta 20 MB; WhatsApp, 64.", "Free Discord accepts 20 MB; WhatsApp, 64.");
            free.Text = L.T("Sin límite", "No limit"); quick.Text = L.T("Al instante", "Instant"); exact.Text = L.T("Exacto", "Exact");
            save.Text = done ? L.T("Guardar otra copia", "Save another copy") : L.T("Guardar", "Save"); cancel.Text = L.T("Cancelar", "Cancel"); rename.Text = L.T("Cambiar", "Change");
            watch.Text = L.T("Ver", "Watch"); copy.Text = L.T("Copiar", "Copy"); reveal.Text = L.T("Carpeta", "Folder");
            size.BoxName = L.T("Otro peso máximo, en MB", "Other maximum size, in MB");
            normal.AccessibleName = L.T("Forma original", "Original shape"); vertical.AccessibleName = L.T("Vertical, para el celular", "Vertical, for phones");
            free.AccessibleName = L.T("Sin límite de peso", "No size limit"); chat.AccessibleName = L.T("Hasta 20 MB", "Up to 20 MB"); phone.AccessibleName = L.T("Hasta 64 MB", "Up to 64 MB");
            quick.AccessibleName = L.T("Cortar al instante", "Instant cut"); exact.AccessibleName = L.T("Corte exacto", "Exact cut");
            tips.SetToolTip(vertical, L.T("Para el celular: se ve solo una parte, la que elijas arrastrando la imagen", "For phones: only one part shows, the one you choose by dragging the picture"));
            tips.SetToolTip(quick, L.T("No vuelve a codificar: tarda muy poco y no pierde calidad, pero solo puede empezar en ciertos fotogramas", "No re-encoding: very fast and lossless, but it can only start at certain frames"));
            tips.SetToolTip(exact, L.T("Vuelve a codificar: tarda más y corta justo donde marcaste", "Re-encodes: takes longer and cuts exactly where you marked"));
            tips.SetToolTip(chat, L.T("Lo que acepta Discord gratis", "What free Discord accepts")); tips.SetToolTip(phone, L.T("Lo que acepta WhatsApp", "What WhatsApp accepts"));
            tips.SetToolTip(save, L.T("Guardar en un archivo nuevo (Ctrl + S). El original no se toca", "Save to a new file (Ctrl + S). The original is not touched"));
            tips.SetToolTip(copy, L.T("Copia el archivo: pegalo en un chat o en una carpeta con Ctrl + V", "Copies the file: paste it in a chat or a folder with Ctrl + V"));
            tips.SetToolTip(watch, L.T("Abrirlo con tu reproductor", "Open it with your player"));
            tips.SetToolTip(reveal, L.T("Mostrarlo en su carpeta", "Show it in its folder"));
        }

        public bool Vertical { get { return isVertical; } }
        public bool Exact { get { return isExact; } set { isExact = value; Mark(); } }
        public int MaxMb { get { return size.Value; } set { size.Value = value; Mark(); } }
        /// <summary>Se esta escribiendo el peso: las teclas son de ese campo.</summary>
        public bool Typing { get { return size.Typing; } }

        void Choose() { Mark(); if (Changed != null) Changed(); }
        void Mark()
        {
            bool forced = isVertical || !copies; // hay que volver a codificar si o si, y entonces el corte ya es exacto
            normal.Selected = !isVertical; vertical.Selected = isVertical;
            free.Selected = size.Value == 0; chat.Selected = size.Value == 20; phone.Selected = size.Value == 64;
            size.Marked = size.Value > 0 && size.Value != 20 && size.Value != 64;
            quick.Enabled = !forced && !saving;
            quick.Selected = !forced && !isExact; exact.Selected = forced || isExact;
        }

        // ---- Lo que se muestra ----
        void Say(string head, Color color, string text)
        {
            title.Text = head; title.ForeColor = color;
            if (detail.Text == text) return;
            detail.Text = text;
            tips.SetToolTip(detail, text); // con la ventana chica puede no entrar todo
        }
        void Arrange()
        {
            foreach (var c in new Control[] { normal, vertical, free, chat, phone, size, exact }) c.Enabled = !saving;
            watch.Visible = copy.Visible = reveal.Visible = done && !saving;
            meter.Visible = cancel.Visible = saving;
            save.Visible = !saving;
            save.Enabled = ready;
            // Recien guardado, lo que sigue es verlo o mandarlo; hacer otra copia igual queda a mano, sin llamar la atencion.
            save.Primary = !done; save.Text = done ? L.T("Guardar otra copia", "Save another copy") : L.T("Guardar", "Save"); save.Invalidate();
            name.Visible = rename.Visible = ready && !saving && !done;
            Mark();
            PerformLayout();
        }

        /// <summary>Todavia no hay nada abierto.</summary>
        public void Clear() { ready = done = saving = false; Say("", Theme.Text, ""); Arrange(); }

        /// <summary>Que va a salir si se guarda ahora, o por que no se puede.</summary>
        /// <param name="whole">No se corto nada todavia.</param>
        public void ShowPlan(Plan plan, string error, string file, bool whole)
        {
            done = false; ready = plan != null;
            copies = plan == null || plan.CanCopy;
            name.Text = file == null ? "" : Path.GetFileName(file);
            tips.SetToolTip(name, file);
            if (saving) return; // al terminar se muestra como salio
            if (plan == null) Say(L.T("No se puede guardar", "Cannot save"), Theme.Accent, error);
            else if (whole && plan.Copy) Say(L.T("Dura ", "It is ") + Words.Length(plan.Seconds) + L.T(" y pesa ", ", ") + Words.Size(plan.EstimatedBytes), Theme.Text, plan.Options.MaxBytes > 0
                ? L.T("Ya entra en " + plan.Options.MaxBytes / 1000000 + " MB así como está. Arrastrá los bordes naranjas para recortarlo.", "It already fits in " + plan.Options.MaxBytes / 1000000 + " MB as it is. Drag the orange edges to trim it.")
                : L.T("Está entero. Arrastrá los bordes naranjas para recortarlo, o elegí un peso máximo para achicarlo.", "It is untouched. Drag the orange edges to trim it, or pick a maximum size to shrink it."));
            else Say(Head(plan), Theme.Text, Explain(plan));
            Arrange();
        }

        static string Head(Plan plan)
        {
            string s = L.T("Queda de ", "Result: ") + Words.Length(plan.Seconds);
            return plan.Options.MaxBytes > 0 && !plan.Copy ? s + L.T(" en menos de ", " in under ") + plan.Options.MaxBytes / 1000000 + " MB" : plan.EstimatedBytes > 0 ? s + L.T(" y pesa unos ", ", about ") + Words.Size(plan.EstimatedBytes) : s;
        }

        static string Explain(Plan plan)
        {
            string picture = Words.Picture(plan.Width, plan.Height, plan.Fps);
            if (plan.Copy)
                return plan.Added < 0.02 ? L.T("Se guarda al instante y la imagen no cambia.", "It saves instantly and the picture does not change.")
                    : L.T("Se guarda al instante y la imagen no cambia, pero quedan " + Words.Seconds(plan.Added) + " de más: lo rayado en la línea de tiempo. Para sacarlos, elegí Exacto.",
                        "It saves instantly and the picture does not change, but " + Words.Seconds(plan.Added) + " extra stays in: the striped part of the timeline. To drop it, pick Exact.");
            string s;
            if (plan.Options.MaxBytes > 0)
            {
                var first = plan.Parts[0].Source;
                bool lower = !plan.Options.Vertical && (plan.Height < first.ViewHeight - 1 || plan.Fps < first.Fps - 1);
                s = (lower ? L.T("Para que entre, baja a ", "To make it fit, it drops to ") : L.T("Se ve a ", "Plays at ")) + picture + ".";
            }
            else s = L.T("Se ve a ", "Plays at ") + picture + (plan.Options.Vertical ? L.T(". Arrastrá la imagen para elegir qué parte entra.", ". Drag the picture to choose which part fits.") : L.T(" y corta justo donde marcaste.", " and cuts exactly where you marked."));
            return s + (plan.Reason != null ? L.T("\nHay que volver a codificar: ", "\nIt has to be re-encoded: ") + plan.Reason + "." : L.T(" Tarda más, porque hay que volver a codificar.", " It takes longer because it has to be re-encoded."));
        }

        /// <param name="save">Lo que fallo es el guardado. Cualquier otra cosa no lo interrumpe: se dice al lado del avance.</param>
        public void ShowError(string text, bool save)
        {
            if (saving && !save) { aside = text; return; }
            saving = done = false; Say(L.T("No se pudo", "It did not work"), Theme.Accent, text + Aside()); Arrange();
        }
        string Aside() { string s = aside == null ? "" : "\n" + aside; aside = null; return s; }

        public void ShowProgress(double part, int elapsed)
        {
            bool start = !saving;
            saving = true; done = false;
            meter.Value = part;
            // Al principio la cuenta no dice nada: se espera un poco para no mostrar cualquier numero.
            string left = part > 0.05 && elapsed > 1500 ? L.T("Faltan unos ", "About ") + Math.Max(1, (int)Math.Round(elapsed / 1000.0 * (1 - part) / part)) + L.T(" s.", " s left.") : "";
            Say(L.T("Guardando… ", "Saving… ") + (int)(part * 100) + " %", Theme.Text, left + (aside == null ? "" : "\n" + aside));
            if (start) Arrange();
        }

        public void ShowDone(string file, long bytes)
        {
            saving = false; done = true;
            copy.Text = L.T("Copiar", "Copy");
            Say(L.T("Listo: pesa ", "Done: it is ") + Words.Size(bytes), Theme.Ok, Path.GetFileName(file) + Aside());
            Arrange();
        }
        public void ShowTip(string head, string text) { if (saving) return; done = false; Say(head, Theme.Text, text); Arrange(); }
        public void ShowCancelled() { saving = done = false; Say(L.T("Cancelado", "Cancelled"), Theme.Text, L.T("No quedó ningún archivo a medias.", "No half-made file was left behind.") + Aside()); Arrange(); }
        public void ShowCopied() { copy.Text = L.T("Copiado", "Copied"); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int m = S(16), w = Width - 2 * m, gap = S(6), h = S(32), half = (w - gap) / 2;
            if (w < 10) return;
            // Con poco alto se juntan los renglones: lo que va a salir tiene que poder leerse.
            bool tight = Height < S(480);
            int shapeTop = S(tight ? 6 : 12), sizeTop = S(tight ? 64 : 80), cutTop = S(tight ? 122 : 168), sayTop = S(tight ? 182 : 240), down = S(tight ? 20 : 22);
            sizeHint.Visible = !tight;
            shapeTitle.SetBounds(m - S(3), shapeTop, w, S(20));
            normal.SetBounds(m, shapeTop + down, half, h); vertical.SetBounds(m + half + gap, shapeTop + down, w - half - gap, h);
            sizeTitle.SetBounds(m - S(3), sizeTop, w, S(20));
            int wide = S(80), small = (w - wide - 3 * gap) / 3;
            free.SetBounds(m, sizeTop + down, wide, h);
            chat.SetBounds(m + wide + gap, sizeTop + down, small, h);
            phone.SetBounds(chat.Right + gap, sizeTop + down, small, h);
            size.SetBounds(phone.Right + gap, sizeTop + down, m + w - phone.Right - gap, h);
            sizeHint.SetBounds(m - S(3), S(138), w + S(6), S(18));
            cutTitle.SetBounds(m - S(3), cutTop, w, S(20));
            quick.SetBounds(m, cutTop + down, half, h); exact.SetBounds(m + half + gap, cutTop + down, w - half - gap, h);

            int foot = Height - m - S(42);
            save.SetBounds(m, foot, w, S(42)); cancel.SetBounds(m, foot, w, S(42));
            meter.SetBounds(m, foot - S(20), w, S(8));
            rename.SetBounds(m + w - S(70), foot - S(36), S(70), S(26));
            name.SetBounds(m - S(3), foot - S(36), w - S(72), S(26));
            title.SetBounds(m - S(3), sayTop, w + S(6), S(22));
            int top = sayTop + down + S(tight ? 0 : 2), end = done && !saving ? top + S(detail.Text.Contains("\n") ? 74 : 38) : foot - S(42), third = (w - 2 * gap) / 3; // el nombre de un archivo entra en dos renglones
            detail.SetBounds(m - S(3), top, w + S(6), Math.Max(S(18), end - top));
            watch.SetBounds(m, end + S(4), third, h); copy.SetBounds(m + third + gap, end + S(4), third, h); reveal.SetBounds(m + 2 * (third + gap), end + S(4), w - 2 * (third + gap), h);
        }
    }
}

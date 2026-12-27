using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using Vistazo;

namespace Editor
{
    /// <summary>Numeros en palabras de todos los dias.</summary>
    static class Words
    {
        static CultureInfo Culture { get { return CultureInfo.GetCultureInfo(L.T("es-AR", "en-US")); } }

        /// <summary>1:05 o, con centesimas, 1:05,30.</summary>
        public static string Time(double s, bool fine)
        {
            long n = (long)Math.Floor(Math.Max(0, s) * 100 + 0.001);
            string rest = (n / 100 % 60).ToString("00") + (fine ? L.T(",", ".") + (n % 100).ToString("00") : "");
            return n >= 360000 ? n / 360000 + ":" + (n / 6000 % 60).ToString("00") + ":" + rest : n / 6000 + ":" + rest;
        }
        public static string Seconds(double s) { return s.ToString("0.0", Culture) + " s"; }
        /// <summary>Cuanto dura: 27,6 s o, desde un minuto, 1:10.</summary>
        public static string Length(double s) { return s < 59.95 ? Seconds(s) : Time(s + 0.5, false); }
        /// <summary>En MB de un millon, como los cuentan los chats.</summary>
        public static string Size(long bytes)
        {
            double mb = bytes / 1e6;
            return mb >= 1000 ? (mb / 1000).ToString("0.0", Culture) + " GB" : mb.ToString(mb < 9.95 ? "0.0" : "0", Culture) + " MB";
        }
        public static string Picture(int w, int h, double fps)
        {
            return (w > h ? h + "p" : w + "×" + h) + L.T(" y ", ", ") + Math.Round(fps) + " fps";
        }
    }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Theme.Field); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using (var b = new SolidBrush(e.Item.Selected && e.Item.Enabled ? Theme.FieldHot : Theme.Field))
                e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size));
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(Theme.FieldHot)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
        }
    }

    /// <summary>Un peso en MB escrito a mano. Vacio es sin limite.</summary>
    class SizeBox : Widget
    {
        readonly TextBox box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text, Font = Theme.Normal, TextAlign = HorizontalAlignment.Right, MaxLength = 5 };
        int value;
        bool setting, marked;

        public SizeBox()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            box.KeyPress += (s, e) =>
            {
                if (e.KeyChar == '\r') { e.Handled = true; if (Entered != null) Entered(); }
                else if (!char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)) e.Handled = true;
            };
            box.TextChanged += delegate
            {
                if (setting) return;
                int n;
                value = int.TryParse(box.Text, out n) ? n : 0; // cinco cifras como mucho: siempre entra
                RaiseChanged();
            };
            box.GotFocus += delegate { Invalidate(); };
            box.LostFocus += delegate { Invalidate(); };
            Controls.Add(box);
        }
        public event Action Entered;
        public bool Typing { get { return box.Focused; } }
        /// <summary>Se resalta cuando lo elegido es lo escrito aca y no uno de los botones.</summary>
        public bool Marked { set { if (marked != value) { marked = value; Invalidate(); } } }
        public string BoxName { set { box.AccessibleName = value; } }

        public int Value
        {
            get { return value; }
            set { this.value = value; setting = true; box.Text = value > 0 ? value.ToString() : ""; setting = false; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e) { if (Enabled) { box.Focus(); box.SelectAll(); } }
        protected override void OnLayout(LayoutEventArgs e)
        {
            int unit = TextRenderer.MeasureText("MB", Font).Width;
            box.SetBounds(Theme.S(5), (Height - box.PreferredHeight) / 2, Math.Max(10, Width - unit - Theme.S(9)), box.PreferredHeight);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), Theme.S(7), Theme.Field);
            if (marked || box.Focused)
                using (var p = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), Theme.S(7)))
                using (var pen = new Pen(marked ? Theme.Accent : Theme.Text, 1.5f)) e.Graphics.DrawPath(pen, p);
            TextRenderer.DrawText(e.Graphics, "MB", Font, new Rectangle(0, 0, Width - Theme.S(4), Height), Enabled ? Theme.Text : Theme.Dim, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>Barra de avance al guardar.</summary>
    class Meter : Control
    {
        double value;
        public Meter()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card; AccessibleRole = AccessibleRole.ProgressBar; AccessibleName = L.T("Avance", "Progress");
        }
        public double Value { get { return value; } set { if ((int)(value * Width) != (int)(this.value * Width)) Invalidate(); this.value = value; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            float r = Height / 2f, w = (float)(value * (Width - 1));
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), r, Theme.Field);
            if (w > Height) Theme.Fill(e.Graphics, new RectangleF(0, 0, w, Height - 1), r, Theme.Accent);
        }
    }
}

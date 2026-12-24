using System;
using System.Collections.Generic;

namespace Editor
{
    /// <summary>Un pedazo de la linea de tiempo. No cambia nunca: editar es hacer otra lista, y deshacer es volver a la anterior.</summary>
    class Piece
    {
        public readonly Source Source;
        public readonly double Start, End; // segundos dentro del archivo
        public readonly bool Off;          // sacado: se sigue viendo en la linea de tiempo, pero no se guarda
        public double Length { get { return End - Start; } }
        public Piece(Source s, double start, double end, bool off) { Source = s; Start = start; End = end; Off = off; }
        public Piece Turn(bool off) { return new Piece(Source, Start, End, off); }
        /// <summary>Va pegado al otro en el mismo video.</summary>
        public bool Follows(Piece p) { return p != null && p.Source == Source && Math.Abs(p.End - Start) < 1e-6; }
    }

    /// <summary>Un borde que se puede arrastrar: entre el pedazo Index-1 y el Index, o la punta de un video entero.</summary>
    struct Edge
    {
        public int Index;     // el pedazo a la derecha del borde
        public bool Right;    // es la punta derecha del pedazo Index-1 y ahi termina el video
        public bool Left;     // es la punta izquierda del pedazo Index y ahi empieza el video
        public bool None { get { return Index < 0; } }
        public static readonly Edge Nothing = new Edge { Index = -1 };
    }

    /// <summary>
    /// Lo que se esta editando: uno o mas videos, uno atras del otro, partidos en pedazos que quedan o se sacan.
    /// La linea de tiempo muestra tambien lo sacado, asi nada se mueve de lugar y todo se puede recuperar.
    /// </summary>
    class Project
    {
        public const double Eps = 1e-4;
        List<Piece> pieces = new List<Piece>(), before; // before: como estaba al empezar a arrastrar
        readonly Stack<List<Piece>> undo = new Stack<List<Piece>>(), redo = new Stack<List<Piece>>();
        public event Action Changed;

        public IList<Piece> Pieces { get { return pieces; } }
        public bool Empty { get { return pieces.Count == 0; } }
        public bool CanUndo { get { return undo.Count > 0; } }
        public bool CanRedo { get { return redo.Count > 0; } }
        public double Length { get { double n = 0; foreach (var p in pieces) n += p.Length; return n; } }
        public double Kept { get { double n = 0; foreach (var p in pieces) if (!p.Off) n += p.Length; return n; } }

        /// <summary>Un solo video y sin nada sacado: guardarlo asi seria hacer una copia.</summary>
        public bool Whole { get { return !Empty && pieces.TrueForAll(p => !p.Off && p.Source == pieces[0].Source); } }

        // ---- Donde esta cada cosa ----
        /// <summary>Donde empieza un pedazo en la linea de tiempo.</summary>
        public double StartOf(int i) { double t = 0; for (int k = 0; k < i; k++) t += pieces[k].Length; return t; }

        /// <summary>El video y el momento que caen en ese lugar de la linea de tiempo.</summary>
        public void Locate(double t, out Source s, out double x)
        {
            int i = 0;
            t = Math.Max(0, t);
            while (i + 1 < pieces.Count && t >= pieces[i].Length - Eps) t -= pieces[i++].Length;
            s = pieces[i].Source;
            x = Math.Min(pieces[i].End, pieces[i].Start + Math.Max(0, t));
        }

        /// <summary>El pedazo de ese video que se ve en ese momento, o -1 si el video ya no esta.</summary>
        public int IndexOf(Source s, double x)
        {
            int found = -1;
            for (int i = 0; i < pieces.Count; i++)
                if (pieces[i].Source == s && (found < 0 || pieces[i].Start <= x + Eps)) found = i;
            return found;
        }

        public double TimeOf(Source s, double x)
        {
            int i = IndexOf(s, x);
            return i < 0 ? 0 : StartOf(i) + Math.Max(0, Math.Min(pieces[i].Length, x - pieces[i].Start));
        }

        /// <summary>Los videos, en orden.</summary>
        public List<Source> Sources()
        {
            var list = new List<Source>();
            foreach (var p in pieces) if (list.Count == 0 || list[list.Count - 1] != p.Source) list.Add(p.Source);
            return list;
        }
        /// <summary>El video de al lado, o null.</summary>
        public Source Beside(Source s, int step)
        {
            var list = Sources();
            int i = list.IndexOf(s) + step;
            return i >= 0 && i < list.Count ? list[i] : null;
        }

        // ---- Para reproducir ----
        /// <summary>Hasta donde se puede seguir sin saltar nada. Desde algo sacado, el mismo lugar.</summary>
        public double KeptUntil(Source s, double x)
        {
            int i = IndexOf(s, x);
            if (i < 0 || pieces[i].Off) return x;
            while (i + 1 < pieces.Count && !pieces[i + 1].Off && pieces[i + 1].Follows(pieces[i])) i++;
            return pieces[i].End;
        }
        /// <summary>El pedazo con el que sigue el video cuando se termina lo que hay desde ahi, o -1 si ya no queda nada.</summary>
        public int NextKept(Source s, double x)
        {
            int i = IndexOf(s, x);
            if (i >= 0 && !pieces[i].Off) while (i + 1 < pieces.Count && !pieces[i + 1].Off && pieces[i + 1].Follows(pieces[i])) i++;
            for (i++; i < pieces.Count; i++) if (!pieces[i].Off) return i;
            return -1;
        }
        public int FirstKept() { return pieces.FindIndex(p => !p.Off); }
        /// <summary>El lugar que esta a tantos segundos contando solo lo que queda.</summary>
        public double Along(double t, double seconds)
        {
            double start = 0, kept = 0;
            foreach (var p in pieces)
            {
                if (!p.Off) kept += Math.Max(0, Math.Min(p.Length, t - start));
                start += p.Length;
            }
            double want = Math.Max(0, Math.Min(Kept, kept + seconds));
            start = 0;
            foreach (var p in pieces)
            {
                if (!p.Off) { if (want < p.Length) return start + want; want -= p.Length; }
                start += p.Length;
            }
            return t;
        }

        /// <summary>Lo que se guarda. Los pedazos pegados van juntos: un corte sin sacar nada no se nota en el resultado.</summary>
        public List<Part> Parts()
        {
            var list = new List<Part>();
            Piece last = null;
            foreach (var p in pieces)
            {
                if (p.Off) { last = null; continue; }
                if (p.Follows(last)) list[list.Count - 1].End = p.End; else list.Add(new Part(p.Source, p.Start, p.End));
                last = p;
            }
            return list;
        }

        // ---- Cambios ----
        void Raise() { if (Changed != null) Changed(); }

        bool Set(List<Piece> next)
        {
            EndDrag(); // una tecla en medio de un arrastre
            next.RemoveAll(p => p.Length < Eps);
            if (Same(next, pieces)) return false;
            undo.Push(pieces); redo.Clear();
            pieces = next;
            Raise();
            return true;
        }
        static bool Same(List<Piece> a, List<Piece> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Source != b[i].Source || a[i].Off != b[i].Off || Math.Abs(a[i].Start - b[i].Start) > 1e-9 || Math.Abs(a[i].End - b[i].End) > 1e-9) return false;
            return true;
        }

        public void Undo() { Swap(undo, redo); }
        public void Redo() { Swap(redo, undo); }
        void Swap(Stack<List<Piece>> from, Stack<List<Piece>> to)
        {
            if (from.Count == 0 || before != null) return; // en medio de un arrastre no
            to.Push(pieces);
            pieces = from.Pop();
            Raise();
        }

        static Piece Entire(Source s) { return new Piece(s, s.Frames[0].Time, s.Duration, false); }

        /// <summary>Empieza de cero con esos videos.</summary>
        public void Open(List<Source> list)
        {
            undo.Clear(); redo.Clear(); before = null;
            pieces = list.ConvertAll(Entire);
            Raise();
        }
        /// <summary>Los agrega al final.</summary>
        public void Add(List<Source> list)
        {
            var next = new List<Piece>(pieces);
            next.AddRange(list.ConvertAll(Entire));
            Set(next);
        }
        public void Remove(Source s) { Set(pieces.FindAll(p => p.Source != s)); }

        public void Move(Source s, int step)
        {
            var other = Beside(s, step);
            if (other == null) return;
            var next = new List<Piece>();
            foreach (var x in Sources())
                if (x == other) { next.AddRange(pieces.FindAll(p => p.Source == (step < 0 ? s : other))); next.AddRange(pieces.FindAll(p => p.Source == (step < 0 ? other : s))); }
                else if (x != s) next.AddRange(pieces.FindAll(p => p.Source == x));
            Set(next);
        }

        /// <summary>Parte en dos el pedazo: el fotograma que se ve queda del lado derecho.</summary>
        public bool Split(Source s, double x)
        {
            int i = IndexOf(s, x);
            if (i < 0) return false;
            var p = pieces[i];
            x = s.Frames[s.FrameAt(x)].Time;
            if (x - p.Start < Eps || p.End - x < Eps) return false;
            var next = new List<Piece>(pieces);
            next[i] = new Piece(s, p.Start, x, p.Off);
            next.Insert(i + 1, new Piece(s, x, p.End, p.Off));
            return Set(next);
        }

        /// <summary>Saca un pedazo, o lo recupera.</summary>
        public void Toggle(int i)
        {
            var next = new List<Piece>(pieces);
            next[i] = next[i].Turn(!next[i].Off);
            Set(next);
        }

        /// <summary>Ese video empieza en el fotograma que se ve: saca lo de antes y recupera desde ahi si estaba sacado.</summary>
        public bool StartHere(Source s, double x)
        {
            int i = IndexOf(s, x);
            if (i < 0) return false;
            x = s.Frames[s.FrameAt(x)].Time;
            int first = pieces.FindIndex(p => p.Source == s);
            var next = pieces.GetRange(0, first);
            next.Add(new Piece(s, pieces[first].Start, x, true));
            next.Add(new Piece(s, x, pieces[i].End, false));
            next.AddRange(pieces.GetRange(i + 1, pieces.Count - i - 1));
            return Set(next);
        }
        /// <summary>Ese video termina en el fotograma que se ve, que es el ultimo que queda.</summary>
        public bool EndHere(Source s, double x)
        {
            int i = IndexOf(s, x);
            if (i < 0) return false;
            x = s.After(x);
            int last = pieces.FindLastIndex(p => p.Source == s);
            var next = pieces.GetRange(0, i);
            next.Add(new Piece(s, pieces[i].Start, x, false));
            next.Add(new Piece(s, x, pieces[last].End, true));
            next.AddRange(pieces.GetRange(last + 1, pieces.Count - last - 1));
            return Set(next);
        }

        // ---- Arrastrar un borde ----
        public void BeginDrag() { before = pieces; }
        /// <summary>Deja de ser cierto si en el medio llega otro cambio, como una tecla.</summary>
        public bool Dragging { get { return before != null; } }

        /// <summary>Lleva el borde a ese momento del video; en x queda donde se pudo dejar. Devuelve el fotograma que conviene mostrar: el primero o el ultimo que queda.</summary>
        public double Drag(Edge e, ref double x)
        {
            Piece a = e.Left ? null : before[e.Index - 1], b = e.Right ? null : before[e.Index];
            var s = (a ?? b).Source;
            // En las puntas del video, del otro lado del borde aparece un pedazo sacado.
            if (a == null) a = new Piece(s, b.Start, b.Start, true);
            if (b == null) b = new Piece(s, a.End, a.End, true);
            x = s.Snap(x);
            // Lo sacado puede desaparecer; de lo que queda se deja al menos un fotograma.
            double min = a.Off ? a.Start : s.After(a.Start), max = b.Off ? b.End : s.Frames[s.FrameAt(b.End - 2 * Eps)].Time;
            x = Math.Max(min, Math.Min(max, x));
            var next = new List<Piece>(before);
            var both = new[] { new Piece(s, a.Start, x, a.Off), new Piece(s, x, b.End, b.Off) };
            int at = e.Left ? e.Index : e.Index - 1;
            next.RemoveRange(at, e.Left || e.Right ? 1 : 2);
            next.InsertRange(at, both);
            next.RemoveAll(p => p.Length < Eps);
            if (!Same(next, pieces)) { pieces = next; Raise(); }
            return b.Off && !a.Off ? s.Frames[s.FrameAt(x - 2 * Eps)].Time : x;
        }

        public void EndDrag()
        {
            if (before == null) return;
            if (!Same(before, pieces)) { undo.Push(before); redo.Clear(); }
            before = null;
            Raise();
        }
    }
}

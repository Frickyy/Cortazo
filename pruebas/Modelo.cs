using System;
using System.Collections.Generic;
using System.Linq;

namespace Editor
{
    /// <summary>
    /// Prueba Project.cs con operaciones al azar, comparando con un modelo tonto: un si o no por fotograma y una marca por corte.
    /// Uso: modelo.exe [vueltas]
    /// </summary>
    static class Modelo
    {
        class Clip
        {
            public Source S; public bool[] On, Cut; // Cut[i]: hay un corte justo antes del fotograma i
            public Clip Copy() { return new Clip { S = S, On = (bool[])On.Clone(), Cut = (bool[])Cut.Clone() }; }
            public void Range(int k, out int a, out int b) { a = k; while (a > 0 && !Cut[a]) a--; b = k + 1; while (b < On.Length && !Cut[b]) b++; }
        }
        static readonly Random R = new Random(7);
        static int serial;
        static Source Fake()
        {
            double fps = new[] { 60, 30, 59.94, 144, 23.976 }[R.Next(5)], first = R.Next(3) == 0 ? 0.0333333 : 0;
            int n = R.Next(2, 90);
            var s = new Source { Path = "v" + serial++, Fps = fps, Frames = new Frame[n], Hidden = new double[0] };
            for (int i = 0; i < n; i++) s.Frames[i] = new Frame { Time = first + i / fps, Decode = first + i / fps, Key = i % 30 == 0 };
            s.Duration = first + n / fps;
            s.Keys = s.Frames.Where(f => f.Key).Select(f => f.Time).ToArray();
            return s;
        }
        static Clip New(Source s) { return new Clip { S = s, On = Enumerable.Repeat(true, s.Frames.Length).ToArray(), Cut = new bool[s.Frames.Length + 1] }; }
        static List<Clip> Copy(List<Clip> l) { return l.ConvertAll(c => c.Copy()); }
        static string Text(List<Clip> l)
        {
            return string.Join(" | ", l.Select(c => c.S.Path + ":" + string.Concat(c.On.Select((on, i) => (i > 0 && c.Cut[i] ? "/" : "") + (on ? "#" : ".")))));
        }
        static string Text(Project p)
        {
            var parts = new List<string>(); string now = null; Piece last = null;
            foreach (var x in p.Pieces)
            {
                if (!x.Follows(last)) { if (now != null) parts.Add(now); now = x.Source.Path + ":"; } else now += "/";
                now += new string(x.Off ? '.' : '#', (int)Math.Round(x.Length * x.Source.Fps));
                last = x;
            }
            parts.Add(now);
            return string.Join(" | ", parts);
        }

        static int Main(string[] args)
        {
            int rounds = args.Length > 0 ? int.Parse(args[0]) : 3000, done = 0;
            var used = new SortedDictionary<string, int>();
            for (int round = 0; round < rounds; round++)
            {
                var first = Fake();
                var p = new Project(); p.Open(new List<Source> { first });
                var m = new List<Clip> { New(first) };
                var undo = new Stack<List<Clip>>(); var redo = new Stack<List<Clip>>();
                for (int step = 0; step < 25; step++)
                {
                    var before = Copy(m); string was = Text(m), what;
                    int ci = R.Next(m.Count); var c = m[ci]; var s = c.S; int n = c.On.Length, k = R.Next(n), a, b;
                    double x = s.Frames[k].Time + (R.NextDouble() * 0.9) / s.Fps; // cualquier momento dentro del fotograma
                    c.Range(k, out a, out b);
                    switch (R.Next(11))
                    {
                        case 0: what = "partir"; p.Split(s, x); if (k > a) c.Cut[k] = true; break;
                        case 1: what = "quitar"; p.Toggle(p.IndexOf(s, x)); for (int i = a; i < b; i++) c.On[i] = !c.On[i]; break;
                        case 2:
                            what = "empieza"; p.StartHere(s, x);
                            for (int i = 0; i < k; i++) { c.On[i] = false; c.Cut[i] = false; }
                            for (int i = k; i < b; i++) c.On[i] = true;
                            c.Cut[k] = k > 0; break;
                        case 3:
                            what = "termina"; p.EndHere(s, x);
                            for (int i = a; i <= k; i++) c.On[i] = true;
                            for (int i = k + 1; i < n; i++) { c.On[i] = false; c.Cut[i] = false; }
                            if (k + 1 < n) c.Cut[k + 1] = true; break;
                        case 4: case 5:
                        {
                            // Un borde cualquiera de ese video: un corte de adentro o una punta.
                            what = "arrastrar";
                            var borders = Enumerable.Range(1, n - 1).Where(i => c.Cut[i] && (c.On[i - 1] || c.On[i])).ToList();
                            if (c.On[0]) borders.Add(0);
                            if (c.On[n - 1]) borders.Add(n);
                            if (borders.Count == 0) continue;
                            int at = borders[R.Next(borders.Count)], to = R.Next(n + 1);
                            int index = 0; while (p.Pieces[index].Source != s) index++;
                            for (int i = 1; i <= at; i++) if (i == n || c.Cut[i]) index++;
                            var e = new Edge { Index = index, Left = at == 0, Right = at == n };
                            p.BeginDrag();
                            for (int j = 0; j < 3; j++) { double w = s.Frames[0].Time + R.Next(n + 1) / s.Fps; p.Drag(e, ref w); } // vueltas del mouse antes de soltar
                            double end = s.Frames[0].Time + (to + (R.NextDouble() - 0.5) * 0.9) / s.Fps, asked = end;
                            double look = p.Drag(e, ref end);
                            p.EndDrag();
                            int la = 0, lb = 0, ra = n, rb = n; // pedazos a cada lado
                            if (at > 0) c.Range(at - 1, out la, out lb);
                            if (at < n) c.Range(at, out ra, out rb);
                            bool left = at > 0 && c.On[at - 1], right = at < n && c.On[at];
                            int lo = at == 0 ? 0 : left ? la + 1 : la, hi = at == n ? n : right ? rb - 1 : rb;
                            to = Math.Max(lo, Math.Min(hi, to));
                            for (int i = at; i < to; i++) c.On[i] = left;
                            for (int i = to; i < at; i++) c.On[i] = right;
                            c.Cut[at] = false;
                            if (to > 0 && to < n) c.Cut[to] = true;
                            if (at > 0 && at < n && la > 0) c.Cut[la] = true;
                            if (at > 0 && at < n && rb < n) c.Cut[rb] = true;
                            // Lo que se muestra es siempre un fotograma que queda, pegado al borde.
                            int f = s.FrameAt(look);
                            if (!c.On[f] || f != to && f != to - 1) { Console.WriteLine("MAL: al arrastrar muestra el fotograma " + f + " con el borde en " + to); return 1; }
                            break;
                        }
                        case 6: what = "deshacer"; if (undo.Count == 0) { if (p.CanUndo) return Fail(what, was, m, p); continue; } p.Undo(); redo.Push(m); m = undo.Pop(); Count(used, what); if (!Same(m, p)) return Fail(what, was, m, p); done++; continue;
                        case 7: what = "rehacer"; if (redo.Count == 0) { if (p.CanRedo) return Fail(what, was, m, p); continue; } p.Redo(); undo.Push(m); m = redo.Pop(); Count(used, what); if (!Same(m, p)) return Fail(what, was, m, p); done++; continue;
                        case 8: if (m.Count > 3) continue; what = "agregar"; var add = Fake(); p.Add(new List<Source> { add }); m.Add(New(add)); break;
                        case 9: if (m.Count < 2) continue; what = "sacar video"; p.Remove(s); m.RemoveAt(ci); break;
                        default: int dir = R.Next(2) * 2 - 1; what = "mover"; p.Move(s, dir); if (ci + dir < 0 || ci + dir >= m.Count) break; m.RemoveAt(ci); m.Insert(ci + dir, c); break;
                    }
                    Count(used, what);
                    if (Text(m) != was) { undo.Push(before); redo.Clear(); }
                    if (!Same(m, p)) return Fail(what, was, m, p);
                    done++;
                }
            }
            Console.WriteLine("MODELO: " + done + " operaciones bien (" + string.Join(", ", used.Select(u => u.Key + " " + u.Value)) + ")");
            return 0;
        }
        static void Count(SortedDictionary<string, int> d, string k) { int n; d.TryGetValue(k, out n); d[k] = n + 1; }

        static bool Same(List<Clip> m, Project p)
        {
            if (Text(m) != Text(p)) return false;
            // Las partes que se guardan son justo los fotogramas marcados, en orden.
            var kept = m.SelectMany(c => c.On.Select((on, i) => new { on, id = c.S.Path + "-" + i }).Where(q => q.on).Select(q => q.id));
            var got = p.Parts().SelectMany(q => Enumerable.Range(0, q.Source.Frames.Length).Where(i => q.Source.Frames[i].Time > q.Start - 1e-6 && q.Source.Frames[i].Time < q.End - 1e-6).Select(i => q.Source.Path + "-" + i));
            if (!kept.SequenceEqual(got)) return false;
            // Ida y vuelta entre la linea de tiempo y cada video; y a donde salta la reproduccion.
            var all = m.SelectMany(c => c.On.Select((on, i) => new { c, i, on })).ToList();
            double t = 0;
            for (int z = 0; z < all.Count; z++)
            {
                var q = all[z]; var s = q.c.S; double time = s.Frames[q.i].Time, x; Source where;
                if (Math.Abs(p.TimeOf(s, time) - t) > 1e-6) return false;
                p.Locate(t + 0.3 / s.Fps, out where, out x);
                if (where != s || s.FrameAt(x) != q.i) return false;
                int run = q.i; while (q.on && run < q.c.On.Length && q.c.On[run]) run++;
                double until = q.on ? (run < q.c.On.Length ? s.Frames[run].Time : s.Duration) : time;
                if (Math.Abs(p.KeptUntil(s, time) - until) > 1e-6) return false;
                int after = q.on ? z + run - q.i : z; while (after < all.Count && !all[after].on) after++;
                int next = p.NextKept(s, time);
                if (next < 0 ? after < all.Count : after >= all.Count || p.Pieces[next].Source != all[after].c.S || s == null || Math.Abs(p.Pieces[next].Start - all[after].c.S.Frames[all[after].i].Time) > 1e-6) return false;
                t += 1 / s.Fps;
            }
            return true;
        }
        static int Fail(string what, string was, List<Clip> m, Project p)
        {
            Console.WriteLine("MAL en " + what + "\n  antes    " + was + "\n  esperado " + Text(m) + "\n  quedo    " + Text(p));
            return 1;
        }
    }
}

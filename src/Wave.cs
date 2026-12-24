using System;
using System.Threading;

namespace Editor
{
    /// <summary>
    /// La fuerza del sonido a lo largo de un video, para dibujarla: en un juego, los tiros y las jugadas se ven como picos.
    /// La lee Windows en otro hilo, sin apuro y sin ffmpeg.
    /// </summary>
    class Wave
    {
        public const int PerSecond = 100;
        const int MaxSeconds = 4 * 3600;
        readonly byte[] peaks;
        volatile int count;      // hasta donde ya se leyo
        volatile bool stop;
        int top = 1;             // el pico mas alto

        /// <param name="changed">Avisa cada tanto que hay mas para dibujar. Llega desde otro hilo.</param>
        public Wave(Source s, Action changed)
        {
            peaks = new byte[(int)(Math.Min(MaxSeconds, s.Duration) * PerSecond) + 1];
            if (!s.HasAudio) return;
            string path = s.Path;
            double first = s.Seekable ? -1 : s.Frames[0].Time;
            var t = new Thread(() =>
            {
                try { Read(path, first, changed); }
                catch (Exception) { } // Windows no conoce ese sonido: la linea de tiempo queda lisa
                changed();
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }
        public void Stop() { stop = true; }

        /// <param name="first">Cuando empieza la imagen, si el archivo es de los que Windows cuenta desde otro lugar (.ts); si no, -1.</param>
        void Read(string path, double first, Action changed)
        {
            Vistazo.Com.Start();
            long shift = 0;
            if (first >= 0)
                using (var v = new Vistazo.Reader(path, true, IntPtr.Zero))
                {
                    IntPtr picture = v.Read(out shift);
                    if (picture != IntPtr.Zero) System.Runtime.InteropServices.Marshal.Release(picture);
                    shift -= (long)(first * 10000000);
                }
            var block = new float[0];
            int told = Environment.TickCount;
            using (var r = new Vistazo.Reader(path, false, IntPtr.Zero))
                while (!stop)
                {
                    long time;
                    int n = r.ReadSound(ref block, out time), channels = r.Format.Channels, hz = r.Format.Hz;
                    if (n == 0) break;
                    time -= shift;
                    int last = 0;
                    for (int i = 0; i < n; i++)
                    {
                        long at = (time / 10000 * hz / 1000 + i / channels) * PerSecond / hz;
                        if (at < 0) continue;
                        if (at >= peaks.Length) return;
                        int v = (int)Math.Min(255, Math.Abs(block[i]) * 255);
                        if (v > peaks[at]) peaks[at] = (byte)v;
                        last = (int)at;
                    }
                    for (int i = Math.Max(0, count - 1); i <= last; i++) top = Math.Max(top, peaks[i]);
                    count = Math.Max(count, last);
                    if (unchecked(Environment.TickCount - told) > 200) { told = Environment.TickCount; changed(); }
                }
        }

        /// <summary>El pico entre dos momentos, de 0 a 1 respecto del mas alto del video.</summary>
        public float Peak(double from, double to)
        {
            int a = Math.Max(0, (int)(from * PerSecond)), b = Math.Min(count - 1, Math.Max(a, (int)(to * PerSecond) - 1)), v = 0;
            for (int i = a; i <= b; i++) if (peaks[i] > v) v = peaks[i];
            return v / (float)top;
        }
    }
}

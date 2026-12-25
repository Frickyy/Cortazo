using System;
using System.IO;
using System.Linq;
using System.Threading;

/// <summary>Un ffmpeg que falla a proposito, segun la variable FALSO: lleno, viejo, colgado o mudo. Lo usa el grupo "fallos" de Ventana.cs.</summary>
static class Falso
{
    static int Main(string[] a)
    {
        string how = Environment.GetEnvironmentVariable("FALSO"), last = a.LastOrDefault() ?? "";
        if (last.EndsWith(".mp4")) File.WriteAllBytes(last, new byte[3000000]); // deja algo a medias
        if (how == "lleno") { Console.Error.WriteLine("[out#0/mp4 @ 000001] Error writing trailer: No space left on device"); return 1; }
        if (how == "viejo") { Console.Error.WriteLine("Unrecognized option 'fps_mode'.\nError splitting the argument list: Option not found"); return 1; }
        if (how == "colgado") Thread.Sleep(60000);
        return 1; // mudo: falla sin decir nada
    }
}

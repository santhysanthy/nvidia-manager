// NVIDIA MANAGER - sonidos cortos generados al momento (no hace falta ningún archivo de audio).
using System;
using System.IO;
using System.Media;
using System.Threading;

static class Sonido
{
    static byte[] exito, quitar, error, clic, fuera;

    // Notas suaves con un poco de eco (seno + armónico, envolvente rápida).
    static byte[] Wav(double[] notas, double dur, double sep, double vol)
    {
        const int sr = 44100;
        int n = (int)(sr * (sep * (notas.Length - 1) + dur + 0.25));
        float[] buf = new float[n];
        for (int k = 0; k < notas.Length; k++)
        {
            int ini = (int)(sr * sep * k);
            for (int i = 0; i < (int)(sr * dur) && ini + i < n; i++)
            {
                double t = (double)i / sr;
                double env = Math.Min(1, t / 0.006) * Math.Exp(-t * 7.5);
                double v = Math.Sin(2 * Math.PI * notas[k] * t) + 0.35 * Math.Sin(2 * Math.PI * notas[k] * 2 * t) + 0.12 * Math.Sin(2 * Math.PI * notas[k] * 3 * t);
                buf[ini + i] += (float)(v * env * vol);
            }
        }
        int eco = (int)(sr * 0.11);
        for (int i = eco; i < n; i++) buf[i] += buf[i - eco] * 0.28f;
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms))
        {
            w.Write("RIFF".ToCharArray()); w.Write(36 + n * 2); w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sr); w.Write(sr * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(n * 2);
            for (int i = 0; i < n; i++) w.Write((short)(Math.Max(-1, Math.Min(1, buf[i])) * 32000));
            return ms.ToArray();
        }
    }

    static void Tocar(Func<byte[]> crear, ref byte[] cache)
    {
        if (!Datos.AB("Sonidos", true)) return;
        if (cache == null) cache = crear();
        byte[] d = cache;
        ThreadPool.QueueUserWorkItem(_ => { try { using (SoundPlayer p = new SoundPlayer(new MemoryStream(d))) p.PlaySync(); } catch { } });
    }

    public static void Exito() { Tocar(() => Wav(new[] { 659.25, 830.61, 987.77, 1318.5 }, 0.55, 0.075, 0.11), ref exito); }   // Mi - Sol# - Si - Mi
    public static void Quitado() { Tocar(() => Wav(new[] { 987.77, 783.99, 587.33 }, 0.45, 0.08, 0.09), ref quitar); }
    public static void Error() { Tocar(() => Wav(new[] { 311.13, 293.66 }, 0.4, 0.12, 0.09), ref error); }
    public static void Desaparecer() { Tocar(() => Wav(new[] { 1174.66, 880.0, 659.25 }, 0.22, 0.045, 0.06), ref fuera); }
    public static void Clic() { Tocar(() => Wav(new[] { 1567.98 }, 0.08, 0, 0.05), ref clic); }
}

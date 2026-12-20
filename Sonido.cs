// NVIDIA MANAGER - sonidos generados al momento (no hace falta ningún archivo de audio).
// Para que suenen naturales y no "de ordenador":
//  - las notas son instrumentos de láminas (kalimba / marimba): parciales inarmónicos que se apagan
//    cada uno a su ritmo, con el golpe suave de la maza al principio;
//  - un pelín de desafinación y estéreo (cada nota sale de un sitio un poco distinto);
//  - una sala pequeña (reverberación corta) y un filtro que quita lo chillón.
// Todo bajito: el más fuerte no pasa del 25 % del volumen.
using System;
using System.IO;
using System.Media;
using System.Threading;

static class Sonido
{
    const int SR = 44100;
    static byte[] exito, quitar, error, clic, fuera, jugar, abrir;

    // ---------- piezas ----------
    sealed class Pista
    {
        public float[] L, R;
        public Pista(double seg) { int n = (int)(SR * seg); L = new float[n]; R = new float[n]; }
        public int N { get { return L.Length; } }
        public void Poner(int i, double v, double pan)   // pan: -1 izquierda .. 1 derecha
        {
            if (i < 0 || i >= N) return;
            double a = (pan + 1) * Math.PI / 4;
            L[i] += (float)(v * Math.Cos(a)); R[i] += (float)(v * Math.Sin(a));
        }
    }

    // Una lámina golpeada. Proporciones de los parciales de una kalimba/marimba (no son múltiplos exactos:
    // eso es lo que la hace sonar a objeto de verdad y no a pitido).
    static readonly double[] Kalimba = { 1.0, 2.76, 5.40, 8.93 };
    static readonly double[] KalimbaG = { 1.0, 0.32, 0.12, 0.05 };
    static readonly double[] Marimba = { 1.0, 3.93, 9.24 };
    static readonly double[] MarimbaG = { 1.0, 0.18, 0.05 };

    static void Lamina(Pista p, double t0, double f, double vol, double pan, double decae, double[] rel, double[] gan, Random rnd)
    {
        int ini = (int)(t0 * SR);
        double dur = Math.Min(2.5, 6.0 / decae);
        int n = (int)(dur * SR);
        double det = 1 + (rnd.NextDouble() - 0.5) * 0.004;              // ±0,2 %: como un instrumento real
        double[] fase = new double[rel.Length];
        for (int k = 0; k < rel.Length; k++) fase[k] = rnd.NextDouble() * 2 * Math.PI;
        double ruidoLp = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / SR;
            double v = 0;
            for (int k = 0; k < rel.Length; k++)
            {
                double fk = f * rel[k] * det;
                if (fk > 16000) continue;
                double dk = decae * (1 + k * 1.6);                         // los agudos se apagan antes
                v += gan[k] * Math.Sin(2 * Math.PI * fk * t + fase[k]) * Math.Exp(-dk * t);
            }
            double ataque = 1 - Math.Exp(-t / 0.0015);                      // sin "clic" al empezar
            // El golpe de la maza: un poquito de ruido muy corto y filtrado.
            double golpe = 0;
            if (t < 0.012) { ruidoLp += (rnd.NextDouble() * 2 - 1 - ruidoLp) * 0.35; golpe = ruidoLp * Math.Exp(-t / 0.003) * 0.35; }
            p.Poner(ini + i, (v * ataque + golpe) * vol, pan);
        }
    }

    // Aire que pasa (ruido filtrado con un barrido): para "desaparecer" y "jugar".
    static void Soplo(Pista p, double t0, double dur, double fDesde, double fHasta, double vol, double panDesde, double panHasta, Random rnd)
    {
        int ini = (int)(t0 * SR), n = (int)(dur * SR);
        double lp1 = 0, lp2 = 0, hp = 0, prev = 0;
        for (int i = 0; i < n; i++)
        {
            double x = (double)i / n;
            double fc = fDesde * Math.Pow(fHasta / fDesde, x);
            double a = 1 - Math.Exp(-2 * Math.PI * fc / SR);
            double r = rnd.NextDouble() * 2 - 1;
            lp1 += (r - lp1) * a; lp2 += (lp1 - lp2) * a;                   // paso bajo de 2 polos
            hp = 0.995 * (hp + lp2 - prev); prev = lp2;                      // sin graves sordos
            double env = Math.Sin(Math.PI * Math.Pow(x, 0.6));                // sube y baja suave
            p.Poner(ini + i, hp * env * vol, panDesde + (panHasta - panDesde) * x);
        }
    }

    // ---------- sala, filtro y paso a WAV ----------
    static void Sala(Pista p, double mezcla)
    {
        int[] combL = { 1116, 1188, 1277, 1356 }, combR = { 1139, 1211, 1300, 1379 };
        p.L = Reverb(p.L, combL, mezcla); p.R = Reverb(p.R, combR, mezcla);
    }
    static float[] Reverb(float[] x, int[] combs, double mezcla)
    {
        int n = x.Length; float[] wet = new float[n];
        foreach (int d in combs)
        {
            float[] buf = new float[d]; int pos = 0; float lp = 0;
            for (int i = 0; i < n; i++)
            {
                float y = buf[pos];
                lp = y * 0.6f + lp * 0.4f;                                    // la sala absorbe los agudos
                buf[pos] = x[i] + lp * 0.72f;
                wet[i] += y * 0.25f;
                if (++pos == d) pos = 0;
            }
        }
        foreach (int d in new[] { 556, 225 })
        {
            float[] buf = new float[d]; int pos = 0;
            for (int i = 0; i < n; i++)
            {
                float b = buf[pos], y = -wet[i] + b;
                buf[pos] = wet[i] + b * 0.5f; wet[i] = y;
                if (++pos == d) pos = 0;
            }
        }
        float[] o = new float[n];
        for (int i = 0; i < n; i++) o[i] = (float)(x[i] + wet[i] * mezcla);
        return o;
    }

    static byte[] Wav(Pista p, double pico, double brillo)
    {
        int n = p.N;
        // Filtro suave (quita lo chillón) y final con fundido para que no corte en seco.
        float lpL = 0, lpR = 0; float a = (float)brillo;
        double max = 1e-9;
        for (int i = 0; i < n; i++)
        {
            lpL += (p.L[i] - lpL) * a; lpR += (p.R[i] - lpR) * a;
            double fin = Math.Min(1, (n - i) / (SR * 0.15));
            p.L[i] = (float)(lpL * fin); p.R[i] = (float)(lpR * fin);
            max = Math.Max(max, Math.Max(Math.Abs(p.L[i]), Math.Abs(p.R[i])));
        }
        double g = pico / max;                                               // volumen igual siempre, y bajo
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms))
        {
            w.Write("RIFF".ToCharArray()); w.Write(36 + n * 4); w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(SR); w.Write(SR * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data".ToCharArray()); w.Write(n * 4);
            for (int i = 0; i < n; i++)
            {
                w.Write((short)(Math.Max(-1, Math.Min(1, p.L[i] * g)) * 32000));
                w.Write((short)(Math.Max(-1, Math.Min(1, p.R[i] * g)) * 32000));
            }
            return ms.ToArray();
        }
    }

    // ---------- los sonidos ----------
    // Instalado: arpegio de kalimba que sube y se abre de izquierda a derecha (Do - Mi - Sol - Do).
    public static byte[] HacerExito()
    {
        Random r = new Random(11); Pista p = new Pista(1.6);
        double[] f = { 1046.5, 1318.5, 1568.0, 2093.0 };
        for (int i = 0; i < f.Length; i++) Lamina(p, 0.02 + i * 0.085, f[i], i == 3 ? 0.8 : 1, -0.45 + i * 0.3, 3.2, Kalimba, KalimbaG, r);
        Lamina(p, 0.02, 523.25, 0.35, 0, 2.6, Marimba, MarimbaG, r);       // un Do grave debajo, muy suave
        Sala(p, 0.32);
        return Wav(p, 0.25, 0.55);
    }
    // Quitado: dos notas de marimba que bajan, cálidas.
    public static byte[] HacerQuitado()
    {
        Random r = new Random(23); Pista p = new Pista(1.2);
        Lamina(p, 0.01, 784.0, 1, 0.25, 4.0, Marimba, MarimbaG, r);
        Lamina(p, 0.12, 523.25, 0.9, -0.2, 4.0, Marimba, MarimbaG, r);
        Sala(p, 0.28);
        return Wav(p, 0.2, 0.45);
    }
    // Error: dos golpes graves y apagados (madera), sin pitido.
    public static byte[] HacerError()
    {
        Random r = new Random(5); Pista p = new Pista(0.9);
        Lamina(p, 0.01, 233.08, 1, -0.1, 9, Marimba, MarimbaG, r);
        Lamina(p, 0.15, 220.0, 0.9, 0.1, 9, Marimba, MarimbaG, r);
        Sala(p, 0.2);
        return Wav(p, 0.2, 0.3);
    }
    // Desaparecer: un soplo que se va hacia la derecha y una gotita que baja.
    public static byte[] HacerDesaparecer()
    {
        Random r = new Random(41); Pista p = new Pista(0.8);
        Soplo(p, 0, 0.32, 3200, 700, 1, -0.3, 0.6, r);
        Lamina(p, 0.05, 1760, 0.25, 0.3, 9, Kalimba, KalimbaG, r);
        Lamina(p, 0.11, 1318.5, 0.2, 0.45, 10, Kalimba, KalimbaG, r);
        Sala(p, 0.25);
        return Wav(p, 0.14, 0.5);
    }
    // Clic: un toquecito de madera muy corto.
    public static byte[] HacerClic()
    {
        Random r = new Random(3); Pista p = new Pista(0.22);
        Lamina(p, 0, 1318.5, 1, 0, 34, Marimba, MarimbaG, r);
        Lamina(p, 0.004, 2637.0, 0.18, 0.1, 60, Kalimba, KalimbaG, r);
        Sala(p, 0.1);
        return Wav(p, 0.075, 0.42);
    }
    // (1.0.16) Abrir un juego: un soplo corto que entra y una nota que se abre.
    public static byte[] HacerAbrir()
    {
        Random r = new Random(9); Pista p = new Pista(0.7);
        Soplo(p, 0, 0.22, 900, 2600, 0.55, 0.5, -0.1, r);
        Lamina(p, 0.07, 1174.66, 0.5, 0.15, 7, Kalimba, KalimbaG, r);
        Lamina(p, 0.11, 1567.98, 0.35, 0.3, 8, Kalimba, KalimbaG, r);
        Sala(p, 0.25);
        return Wav(p, 0.12, 0.5);
    }
    // Jugar: un soplo que sube y un acorde abierto que se queda flotando.
    public static byte[] HacerJugar()
    {
        Random r = new Random(77); Pista p = new Pista(1.9);
        Soplo(p, 0, 0.55, 500, 4200, 0.7, -0.5, 0.5, r);
        double[] f = { 783.99, 1174.66, 1567.98, 2349.3 };
        for (int i = 0; i < f.Length; i++) Lamina(p, 0.32 + i * 0.05, f[i], i == 0 ? 1 : 0.75, -0.3 + i * 0.2, 2.4, Kalimba, KalimbaG, r);
        Lamina(p, 0.32, 392.0, 0.4, 0, 2.0, Marimba, MarimbaG, r);
        Sala(p, 0.35);
        return Wav(p, 0.22, 0.55);
    }

    // (1.0.16) Cada sonido en su propia salida de audio (waveOut): suenan a la vez sin cortarse unos a otros
    // (con SoundPlayer, uno nuevo cortaba el anterior) y empiezan antes.
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct WAVEFORMATEX { public short wFormatTag, nChannels; public int nSamplesPerSec, nAvgBytesPerSec; public short nBlockAlign, wBitsPerSample, cbSize; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct WAVEHDR { public IntPtr lpData; public int dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public int dwFlags, dwLoops; public IntPtr lpNext, reserved; }
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, int flags);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
    static int sonando;
    static void Reproducir(byte[] wav)
    {
        if (Interlocked.Increment(ref sonando) > 6) { Interlocked.Decrement(ref sonando); return; } // como mucho 6 a la vez
        IntPtr h = IntPtr.Zero, datos = IntPtr.Zero, hdr = IntPtr.Zero;
        try
        {
            int n = wav.Length - 44;
            WAVEFORMATEX f = new WAVEFORMATEX { wFormatTag = 1, nChannels = 2, nSamplesPerSec = SR, nAvgBytesPerSec = SR * 4, nBlockAlign = 4, wBitsPerSample = 16 };
            if (waveOutOpen(out h, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) { using (SoundPlayer p = new SoundPlayer(new MemoryStream(wav))) p.PlaySync(); return; }
            datos = System.Runtime.InteropServices.Marshal.AllocHGlobal(n);
            System.Runtime.InteropServices.Marshal.Copy(wav, 44, datos, n);
            int sz = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WAVEHDR));
            hdr = System.Runtime.InteropServices.Marshal.AllocHGlobal(sz);
            System.Runtime.InteropServices.Marshal.StructureToPtr(new WAVEHDR { lpData = datos, dwBufferLength = n }, hdr, false);
            waveOutPrepareHeader(h, hdr, sz);
            waveOutWrite(h, hdr, sz);
            int espera = (int)(n * 1000L / (SR * 4)) + 60;
            Thread.Sleep(espera);
            for (int i = 0; i < 40 && (((WAVEHDR)System.Runtime.InteropServices.Marshal.PtrToStructure(hdr, typeof(WAVEHDR))).dwFlags & 1) == 0; i++) Thread.Sleep(10); // WHDR_DONE
            waveOutUnprepareHeader(h, hdr, sz);
        }
        catch { }
        finally
        {
            try { if (h != IntPtr.Zero) waveOutClose(h); } catch { }
            if (hdr != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(hdr);
            if (datos != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(datos);
            Interlocked.Decrement(ref sonando);
        }
    }

    static void Tocar(Func<byte[]> crear, ref byte[] cache)
    {
        if (!Datos.AB("Sonidos", true)) return;
        byte[] d = cache;
        if (d == null) { d = crear(); cache = d; }
        ThreadPool.QueueUserWorkItem(_ => Reproducir(d));
    }

    // Se preparan al abrir (en segundo plano) para que el primero no tarde nada en sonar.
    public static void Preparar()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { if (exito == null) exito = HacerExito(); if (clic == null) clic = HacerClic(); if (fuera == null) fuera = HacerDesaparecer(); if (quitar == null) quitar = HacerQuitado(); if (error == null) error = HacerError(); if (jugar == null) jugar = HacerJugar(); if (abrir == null) abrir = HacerAbrir(); }
            catch { }
        });
    }

    public static void Exito() { Tocar(HacerExito, ref exito); }
    public static void Quitado() { Tocar(HacerQuitado, ref quitar); }
    public static void Error() { Tocar(HacerError, ref error); }
    public static void Desaparecer() { Tocar(HacerDesaparecer, ref fuera); }
    public static void Clic() { Tocar(HacerClic, ref clic); }
    public static void Jugar() { Tocar(HacerJugar, ref jugar); }
    public static void Abrir() { Tocar(HacerAbrir, ref abrir); }
}

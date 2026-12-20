using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Filtro por encima de la pantalla (1.0.13).
// Cambia los colores de toda la pantalla con la API de Lupa de Windows (Magnification, la misma que usan los filtros
// de color de accesibilidad). No mete nada en el juego, no lo lee ni lo toca: el juego ni se entera. Por eso sirve en
// Fortnite, Roblox y cualquier otro con antitrampas. Solo se aplica mientras el juego elegido está delante; al
// cambiar de ventana o cerrar NVIDIA MANAGER, la pantalla vuelve a la normalidad.
// Limitaciones: es color (viveza, contraste, temperatura, brillo), no DLSS ni más FPS; y con «pantalla completa
// exclusiva» Windows puede saltárselo: pon el juego en «ventana sin bordes» / «pantalla completa con ventana».
static class Pantalla
{
    [StructLayout(LayoutKind.Sequential)]
    struct MAGCOLOREFFECT { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)] public float[] m; }
    [DllImport("Magnification.dll")] static extern bool MagInitialize();
    [DllImport("Magnification.dll")] static extern bool MagUninitialize();
    [DllImport("Magnification.dll")] static extern bool MagSetFullscreenColorEffect(ref MAGCOLOREFFECT e);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    public static readonly string[] Filtros = { "Apagado", "Vivo", "Cine", "Contraste", "Nítido", "Noche" };
    public static readonly string[] Descs = {
        "Sin filtro.",
        "Más color y algo más de contraste: todo se ve más vivo.",
        "Tono cálido y contraste suave, de película.",
        "Negros más profundos y blancos más limpios.",
        "Más contraste y algo más de color, para distinguir mejor a lo lejos.",
        "Menos azul y menos brillo, para jugar de noche." };

    static readonly string Archivo = Path.Combine(App.Cache, "filtro-pantalla.txt");
    static Dictionary<string, int> porJuego;
    static Dictionary<string, string> exeDe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static bool iniciada, puesto;
    static Timer reloj;
    static int aplicado = -1;

    public static int De(Juego j)
    {
        Cargar();
        int v; return j != null && porJuego.TryGetValue(j.Id, out v) ? v : 0;
    }

    public static void Poner(Juego j, int f)
    {
        Cargar();
        if (f <= 0) porJuego.Remove(j.Id); else porJuego[j.Id] = f;
        if (f > 0) exeDe[j.Id] = Path.GetFileNameWithoutExtension(j.Exe ?? ""); else exeDe.Remove(j.Id);
        Guardar();
        Arrancar();
        Revisar();
    }

    // Se le pasan los juegos al abrir, para saber qué exe vigilar.
    public static void Juegos(IEnumerable<Juego> js)
    {
        Cargar();
        foreach (Juego j in js) if (porJuego.ContainsKey(j.Id)) exeDe[j.Id] = Path.GetFileNameWithoutExtension(j.Exe ?? "");
        if (exeDe.Count > 0) Arrancar();
    }

    static void Arrancar()
    {
        if (reloj != null) return;
        reloj = new Timer { Interval = 400 };
        reloj.Tick += delegate { Revisar(); };
        reloj.Start();
    }

    static void Revisar()
    {
        int f = 0;
        try
        {
            if (exeDe.Count > 0)
            {
                uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                string n = null;
                try { using (Process p = Process.GetProcessById((int)pid)) n = p.ProcessName; } catch { }
                if (n != null)
                    foreach (KeyValuePair<string, string> kv in exeDe)
                        if (string.Equals(kv.Value, n, StringComparison.OrdinalIgnoreCase)) { int v; if (porJuego.TryGetValue(kv.Key, out v)) f = v; break; }
            }
        }
        catch { }
        Aplicar(f);
        if (exeDe.Count == 0 && f == 0 && reloj != null) { reloj.Stop(); reloj.Dispose(); reloj = null; }
    }

    static void Aplicar(int f)
    {
        if (f == aplicado) return;
        try
        {
            if (!iniciada) { if (!MagInitialize()) return; iniciada = true; }
            MAGCOLOREFFECT e = new MAGCOLOREFFECT { m = Matriz(f) };
            if (MagSetFullscreenColorEffect(ref e)) { aplicado = f; puesto = f != 0; }
        }
        catch { }
    }

    // Al cerrar NVIDIA MANAGER: la pantalla vuelve a sus colores.
    public static void Quitar()
    {
        try
        {
            if (reloj != null) { reloj.Stop(); reloj.Dispose(); reloj = null; }
            if (iniciada)
            {
                if (puesto) { MAGCOLOREFFECT e = new MAGCOLOREFFECT { m = Matriz(0) }; MagSetFullscreenColorEffect(ref e); }
                MagUninitialize(); iniciada = false; aplicado = -1; puesto = false;
            }
        }
        catch { }
    }

    // Matriz 5x5 de color (fila = entrada R,G,B,A,1; columna = salida). Saturación s, contraste c, brillo b,
    // y ganancia por canal (temperatura).
    static float[] Matriz(int f)
    {
        float s = 1, c = 1, b = 0, kr = 1, kg = 1, kb = 1;
        switch (f)
        {
            case 1: s = 1.35f; c = 1.08f; break;                                  // Vivo
            case 2: s = 1.1f; c = 1.06f; kr = 1.06f; kg = 1.0f; kb = 0.9f; break;  // Cine
            case 3: s = 1.05f; c = 1.2f; break;                                    // Contraste
            case 4: s = 1.15f; c = 1.14f; b = 0.01f; break;                        // Nítido
            case 5: s = 0.95f; c = 1.0f; b = -0.04f; kr = 1.0f; kg = 0.9f; kb = 0.7f; break; // Noche
        }
        const float lr = 0.2126f, lg = 0.7152f, lb = 0.0722f;
        float[,] sat = {
            { lr * (1 - s) + s, lr * (1 - s), lr * (1 - s) },
            { lg * (1 - s), lg * (1 - s) + s, lg * (1 - s) },
            { lb * (1 - s), lb * (1 - s), lb * (1 - s) + s } };
        float[] k = { kr, kg, kb };
        float off = (1 - c) * 0.5f + b;
        float[] m = new float[25];
        for (int i = 0; i < 3; i++)
            for (int o = 0; o < 3; o++) m[i * 5 + o] = sat[i, o] * c * k[o];
        m[3 * 5 + 3] = 1;
        for (int o = 0; o < 3; o++) m[4 * 5 + o] = off * k[o];
        m[4 * 5 + 4] = 1;
        return m;
    }

    static void Cargar()
    {
        if (porJuego != null) return;
        porJuego = new Dictionary<string, int>();
        try
        {
            if (File.Exists(Archivo))
                foreach (string l in File.ReadAllLines(Archivo))
                {
                    int i = l.LastIndexOf('='), v;
                    if (i > 0 && int.TryParse(l.Substring(i + 1), out v) && v > 0 && v < Filtros.Length) porJuego[l.Substring(0, i)] = v;
                }
        }
        catch { }
    }

    static void Guardar()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Archivo));
            List<string> l = new List<string>();
            foreach (KeyValuePair<string, int> kv in porJuego) l.Add(kv.Key + "=" + kv.Value);
            File.WriteAllLines(Archivo, l.ToArray());
        }
        catch { }
    }
}

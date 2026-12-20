using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

// DLSS 5 en toda la pantalla (1.0.23), como LIVE FLOW de DLSS 5 MANAGER pero sin abrirlo.
// Usa el motor que DLSS 5 MANAGER trae en tu PC («mod files\native\supermotion\Engine\nvngx.dll», que es un programa):
// NVIDIA MANAGER le escribe su start.cfg (toda la pantalla, DLSS 5, MFG...), lo arranca escondido y lo para con su
// señal «Local\SuperMotionEngineStop». No se sube ni se copia nada de DLSS 5 MANAGER: se usa donde está.
static class Liveflow
{
    public static readonly string[] Estilos = { "Natural", "Cinemático" };
    static readonly int[] EstiloVal = { 0, 2 };
    public static readonly int[] Intens = { 50, 100, 150, 199 };
    public static readonly int[] Escalas = { 50, 75, 100 };
    public static readonly int[] Tonos = { 0, 25, 50 };
    public static readonly int[] Estructuras = { 50, 75, 100 };
    public static readonly string[] Mfgs = { "Apagado", "x2", "x3", "x4" };
    public static int Estilo = 1, Intensidad = 199, Pasadas = 3, Escala = 100, Tono = 1, Estructura = 1, Mfg, Modelo;
    public static bool Encendido;
    public static volatile string Estado = "";
    static Process proc;

    static string Txt { get { return Path.Combine(App.Cache, "liveflow.txt"); } }
    static string Dir { get { return Path.Combine(App.Cache, "liveflow"); } }

    public static void Cargar()
    {
        try
        {
            int[] v = File.ReadAllText(Txt).Split(';').Select(int.Parse).ToArray();
            Estilo = v[0]; Intensidad = v[1]; Pasadas = v[2]; Escala = v[3]; Tono = v[4]; Estructura = v[5]; Mfg = v[6]; Encendido = v[7] == 1; Modelo = v[8];
            if (Intensidad <= 3) Intensidad = Intens[Intensidad];   // (1.0.25) antes era la posición en la lista
            if (Escala <= 2) Escala = Escalas[Escala];
        }
        catch { }
    }
    public static void Guardar()
    {
        try { Directory.CreateDirectory(App.Cache); File.WriteAllText(Txt, string.Join(";", new[] { Estilo, Intensidad, Pasadas, Escala, Tono, Estructura, Mfg, Encendido ? 1 : 0, Modelo }.Select(x => x.ToString()).ToArray())); } catch { }
    }

    // La carpeta «mod files» de DLSS 5 MANAGER, si está en el PC.
    public static string ModFiles()
    {
        string exe = Locales.Dlss5Manager();
        if (exe == null) return null;
        string m = Path.Combine(Path.GetDirectoryName(exe), "mod files");
        return File.Exists(Path.Combine(m, @"native\supermotion\Engine\nvngx.dll")) ? m : null;
    }
    public static bool Hay() { return ModFiles() != null; }

    static string Modelo5(string m)
    {
        foreach (string c in new[] { Modelo == 1 ? @"dlss 5\old\nvngx_dlssnr.dll" : @"dlss 5\new\nvngx_dlssnr.dll", @"dlss 5\new\nvngx_dlssnr.dll", @"dlss 5\nvngx_dlssnr.dll" })
            if (File.Exists(Path.Combine(m, c))) return Path.Combine(m, c);
        string otro = Path.Combine(Unishade.Dir, @"Addons\dlss5\nvngx_dlssnr.dll");
        return File.Exists(otro) ? otro : Locales.Buscar("nvngx_dlssnr.dll", null);
    }

    static string Cfg(string m)
    {
        bool d5 = Encendido;
        var s = new StringBuilder();
        Action<string, object> k = (a, b) => s.Append(a).Append('=').Append(b).Append("\r\n");
        k("generator", 0); k("msm_ai", 0); k("xess_tensor", 0); k("gpu", -1);
        k("mfg", Mfg > 0 ? 1 : 0); k("multiplier", Math.Max(2, Mfg + 1)); k("ratio", 0); k("adaptive", 0); k("flow", 35); k("game", 0);
        k("queue", 1); k("still", 1); k("fixed_beat", 1); k("smooth", 0); k("msm_tri", 0); k("guard", 0); k("msm_search", 1);
        k("aml", 0); k("aml_flow", 0); k("hud_ai", 0); k("dlssg_preset", 2); k("frame_limit", 0); k("game_fps", 0); k("screen_limit", 0);
        k("vrr", 0); k("lock", 0); k("sync", 1); k("low_latency", 1); k("hdr", 0); k("gpu_class", 1); k("counter", 0); k("counter_size", 100); k("spout", 0);
        k("upscaler", d5 ? 7 : 0);
        k("dlss5_dll", Modelo5(m) ?? "");
        // (1.0.25) dlss5_model es el preset de la red, no nuevo/viejo: «Viejo» solo cambia la DLL (dlss 5\old). El modelo
        // viejo no tiene el estilo 2 del nuevo: ahí Cine es el 1.
        k("dlss5_model", 0); k("dlss5_style", Modelo == 1 ? (Estilo == 1 ? 1 : 0) : EstiloVal[Estilo]); k("dlss5_scale", Math.Max(25, Math.Min(100, Escala))); k("dlss5_passes", Pasadas);
        k("dlss5_intensity", Math.Max(0, Math.Min(200, Intensidad))); k("dlss5_tone", Tonos[Tono]); k("dlss5_structure", Estructuras[Estructura]); k("dlss5_skin", -100);
        k("dlss5_denoise", 0); k("dlss5_edge", 0); k("dlss5_keep_colors", 100); k("dlss5_low_light", 0);
        k("dlss5_bright", 0); k("dlss5_contrast", 0); k("dlss5_sat", 0); k("dlss5_warm", 0);
        k("keep", 1); k("smsr_strength", 100); k("sharpness", 50); k("over_sharpness", 0); k("bloom", 0); k("bloom_wide", 0);
        k("capture_api", 0); k("motion", 2);
        // Toda la pantalla: fuente fija sin ventana, pantalla principal.
        k("source", 1); k("delay", 0); k("monitor", 0); k("hwnd", "0x0"); k("link", 0); k("log", 0);
        k("owner", Process.GetCurrentProcess().Id);
        return s.ToString();
    }

    public static bool Activo() { return proc != null && !proc.HasExited; }

    public static void Encender()
    {
        string m = ModFiles();
        if (m == null) throw new Exception("No encuentro el motor de LIVE FLOW: hace falta DLSS 5 MANAGER en el PC (no hace falta abrirlo).");
        Parar();
        if (!Encendido && Mfg == 0) { Estado = ""; return; }
        Directory.CreateDirectory(Dir);
        string cfg = Path.Combine(Dir, "start.cfg");
        File.WriteAllText(cfg, Cfg(m));
        string eng = Path.Combine(m, @"native\supermotion\Engine");
        var psi = new ProcessStartInfo(Path.Combine(eng, "nvngx.dll"), "--config \"" + cfg + "\" --no-stdin")
        { WorkingDirectory = eng, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.EnvironmentVariables["SUPER_MOTION_DATA"] = Dir;
        Estado = "Arrancando DLSS 5 en toda la pantalla…";
        Process p = Process.Start(psi);
        proc = p;
        DataReceivedEventHandler leer = (s, e) =>
        {
            string l = e.Data; if (string.IsNullOrEmpty(l)) return;
            try { File.AppendAllText(Path.Combine(Dir, "motor.log"), l + "\r\n"); } catch { }
            if (l.StartsWith("@error")) Estado = "Error: " + (l.Split(new[] { ' ' }, 3).Length > 2 ? l.Split(new[] { ' ' }, 3)[2] : l);
            else if (l.Contains("whole screen is taken") || l.Contains("network up") || l.Contains("network on")) Estado = "Activo · DLSS 5" + (Mfg > 0 ? " + MFG " + Mfgs[Mfg] : "") + " en toda la pantalla";
        };
        p.OutputDataReceived += leer; p.ErrorDataReceived += leer;
        p.EnableRaisingEvents = true;
        p.Exited += (s, e) => { if (proc == p) { Estado = Encendido || Mfg > 0 ? "El motor se paró (mira " + Path.Combine(Dir, "motor.log") + ")" : ""; } };
        p.BeginOutputReadLine(); p.BeginErrorReadLine();
    }

    public static void Parar()
    {
        try { using (var ev = EventWaitHandle.OpenExisting(@"Local\SuperMotionEngineStop")) ev.Set(); } catch { }
        Process p = proc; proc = null;
        // (1.0.26) Antes se esperaba hasta 4 s a que soltara todo; ahora 0,6 s y, si no, se cierra (Windows libera la tarjeta).
        if (p != null) try { if (!p.WaitForExit(600)) { p.Kill(); p.WaitForExit(1500); } } catch { }
        Estado = "";
    }

    // Cambiar un ajuste con el motor puesto: se guarda y se vuelve a arrancar en segundo plano.
    // (1.0.26) Varios cambios seguidos se juntan en un solo arranque (el último), y nunca dos a la vez.
    static int turno; static readonly object cerrojo = new object();
    public static void Aplicar(Action<Exception> mal)
    {
        Guardar();
        int mio = Interlocked.Increment(ref turno);
        Estado = Encendido || Mfg > 0 ? "Aplicando…" : "";
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Thread.Sleep(120);
            if (mio != turno) return;
            lock (cerrojo)
            {
                if (mio != turno) return;
                try { if (Encendido || Mfg > 0) Encender(); else Parar(); } catch (Exception ex) { if (mal != null) mal(ex); }
            }
        });
    }
}

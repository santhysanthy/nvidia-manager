using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

// DLSS 5 por encima, dentro de NVIDIA MANAGER (1.0.20).
// Usa el motor de UniShade (OMouta/Unishade, licencia MIT): copia la ventana del juego y la vuelve a dibujar encima con
// su complemento DLSS5, que pasa el modelo de DLSS 5 de verdad por la imagen en la tarjeta. No se instala nada en el
// juego. NVIDIA MANAGER lo baja en su propia carpeta (versión portátil, cada archivo comprobado con su SHA-256), lo
// arranca escondido en la bandeja y lo para al apagarlo: no hace falta DLSS 5 MANAGER ni abrir otro programa.
static class Unishade
{
    const string Rel = "https://github.com/OMouta/Unishade/releases/download/";
    static readonly string[][] Archivos =
    {
        new[] { "", "Unishade.exe", Rel + "v0.6.4/Unishade.exe", "789c94eddc45b1883af6990eaec8353030969eb53899b5db994a923381e96c5f" },
        new[] { "", "UnishadeUi.dll", Rel + "v0.6.4/UnishadeUi.dll", "44d2355b2cc4b0f929a4dedfcf07057a519e09c70cfc883e4ce33f9a8696e24b" },
        new[] { "", "LICENSE.txt", Rel + "v0.6.4/LICENSE", "7792367578c84750b90fc412da3444d13ed6f05db08d20d931f8e26038833e78" },
        new[] { @"Addons\dlss5", "addon.ini", Rel + "unishade.dlss5-v1.0.0-beta.3/addon.ini", "3ce488bd59c2cdab1333bbc56aaf4814c30936b3862ec1483d052486ed31e2a8" },
        new[] { @"Addons\dlss5", "files.ini", Rel + "unishade.dlss5-v1.0.0-beta.3/files.ini", "2340b18fa7c87a584079dcb7450ad1fdb3de77f6357a754c0518ffd88aebda99" },
        new[] { @"Addons\dlss5", "icon.png", Rel + "unishade.dlss5-v1.0.0-beta.3/icon.png", "8ae77f4a2de2bfbf2a19ec492c074a0c8338a99402a1abd1e2cbb879b281bd89" },
        new[] { @"Addons\dlss5", "Unishade_nvngx.dll", Rel + "unishade.dlss5-v1.0.0-beta.3/Unishade_nvngx.dll", "ed505d64bafea0376b88fc24a5bc3713dc9b96fbe5c2b9a05d81769f70aef25c" },
        new[] { @"Addons\dlss5", "nvngx_dlssnr.dll", Rel + "dlss5-assets/nvngx_dlssnr-310.9.16.dll", "cdfa6c1ec784867182164c7836f324f087b5c9f374d0c9fe46f54999feabf3ed" },
    };

    public static string Dir { get { return Path.Combine(App.Cache, "unishade"); } }
    public static string Exe { get { return Path.Combine(Dir, "Unishade.exe"); } }
    public static volatile string Estado = "";
    public static volatile bool Preparando;

    public static bool Listo()
    {
        foreach (string[] a in Archivos) if (!File.Exists(Path.Combine(Dir, a[0], a[1]))) return false;
        return true;
    }

    // Baja lo que falte (unos 280 MB la primera vez, casi todo el modelo de DLSS 5) y deja los efectos instalados.
    public static void Preparar()
    {
        Preparando = true;
        try
        {
            int i = 0;
            foreach (string[] a in Archivos)
            {
                i++;
                string carp = Path.Combine(Dir, a[0]); Directory.CreateDirectory(carp);
                string f = Path.Combine(carp, a[1]);
                Estado = "Instalando DLSS 5 por encima (" + i + "/" + Archivos.Length + ")…";
                if (File.Exists(f) && Red.Sha256(f).Equals(a[3], StringComparison.OrdinalIgnoreCase)) continue;
                int n = i;
                Red.Bajar(a[2], f, a[3], p => { Estado = "Instalando DLSS 5 por encima (" + n + "/" + Archivos.Length + ") · " + (int)(p * 100) + " %"; });
            }
            string marca = Path.Combine(Dir, "efectos-instalados");
            if (!File.Exists(marca))
            {
                Estado = "Instalando los efectos de UniShade…";
                using (Process p = Process.Start(new ProcessStartInfo(Exe, "--install-effects") { WorkingDirectory = Dir, UseShellExecute = false, CreateNoWindow = true }))
                    if (p != null && p.WaitForExit(10 * 60 * 1000) && p.ExitCode == 0) File.WriteAllText(marca, "1");
            }
            Estado = "Listo";
        }
        finally { Preparando = false; }
    }

    public static bool Activo()
    {
        foreach (Process p in Process.GetProcessesByName("Unishade"))
            try { if (string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) return true; } catch { } finally { p.Dispose(); }
        return false;
    }

    public static void Encender() { Encender(false); }
    public static void Encender(bool abrir)
    {
        if (!Listo()) Preparar();
        Guardar();
        if (Activo()) return;
        CerrarOtras();
        Process.Start(new ProcessStartInfo(Exe, "--minimized") { WorkingDirectory = Dir, UseShellExecute = false }); // siempre escondido: solo se ve el filtro encima del juego
        Estado = "Activo · DLSS 5 se pone solo al abrir el juego (Inicio abre su menú)";
    }

    // UniShade 0.6.4 solo deja uno abierto a la vez (mutex «RobloxShadeHost»): si hay otro (por ejemplo uno instalado
    // aparte), el nuestro le enseña su ventana y se cierra. Por eso se cierra el otro antes.
    static void CerrarOtras()
    {
        foreach (Process p in Process.GetProcessesByName("Unishade"))
            try
            {
                string ruta = ""; try { ruta = p.MainModule.FileName; } catch { }
                if (string.Equals(ruta, Exe, StringComparison.OrdinalIgnoreCase)) continue;
                p.Kill(); p.WaitForExit(5000);
            }
            catch { }
            finally { p.Dispose(); }
    }

    // (1.0.30) Abre la ventana de UniShade: si ya va escondido, al arrancarlo otra vez él mismo enseña la suya.
    public static void Abrir()
    {
        if (!Listo()) Preparar();
        Guardar();
        if (!Activo()) CerrarOtras();
        Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = Dir, UseShellExecute = false });
    }

    public static void Apagar()
    {
        foreach (Process p in Process.GetProcessesByName("Unishade"))
            try { if (string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(1500); } } catch { } finally { p.Dispose(); }   // (1.0.26) sin esperar 3 s
        Estado = "";
    }
    // ===== Ajustes que se ven en NVIDIA MANAGER (se guardan en unishade.txt y se escriben en los archivos de UniShade) =====
    public static readonly string[] Estilos = { "Natural", "Cine", "Suave" };
    public static readonly int[] Intensidades = { 25, 50, 75, 100 };
    public static readonly int[] Resoluciones = { 100, 75, 50 };
    public static readonly int[] Fps = { 0, 144, 120, 60 };
    public static int Estilo, Intensidad = 100, Pasadas = 1, Resolucion = 100, FpsSel, Tono = 1, Estructura = 1;
    public static bool Encendido, Mascara = true;
    static string Txt { get { return Path.Combine(App.Cache, "unishade.txt"); } }

    public static void Cargar()
    {
        try
        {
            string[] p = File.ReadAllText(Txt).Split(';');
            Estilo = int.Parse(p[0]); Intensidad = int.Parse(p[1]); Pasadas = int.Parse(p[2]); Resolucion = int.Parse(p[3]);
            FpsSel = int.Parse(p[4]); Encendido = p[5] == "1"; Tono = int.Parse(p[6]); Estructura = int.Parse(p[7]); Mascara = p[8] == "1";
            if (Intensidad <= 3) Intensidad = Intensidades[Intensidad];   // (1.0.25) antes era la posición en la lista
            if (Resolucion <= 2) Resolucion = Resoluciones[Resolucion];
        }
        catch { }
    }

    static string F(float v) { return v.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture); }
    static readonly float[] Fuerzas = { 0.5f, 1f, 1.5f };

    // Escribe la configuración de UniShade: complemento DLSS5 aceptado y activo, el preset con sus ajustes, la
    // lista de juegos (los de NVIDIA MANAGER, más Roblox y Minecraft) y el rendimiento. Así no hay que tocar UniShade.
    public static void Guardar()
    {
        try
        {
            Directory.CreateDirectory(App.Cache);
            File.WriteAllText(Txt, string.Join(";", new[] { Estilo, Intensidad, Pasadas, Resolucion, FpsSel, Encendido ? 1 : 0, Tono, Estructura, Mascara ? 1 : 0 }.Select(x => x.ToString()).ToArray()));
            Directory.CreateDirectory(Path.Combine(Dir, "presets"));
            File.WriteAllText(Path.Combine(Dir, @"presets\NVIDIA MANAGER.ini"),
                "Addons=unishade.dlss5\r\nTechniques=\r\nTechniqueSorting=\r\n\r\n[unishade.dlss5]\r\n" +
                "Style=" + Estilo + "\r\nIntensity=" + F(Math.Max(0, Math.Min(100, Intensidad)) / 100f) + "\r\n" +
                "LocalToneStrength=" + F(Fuerzas[Tono]) + "\r\nLocalStructureStrength=" + F(Fuerzas[Estructura]) + "\r\nSkinStructureStrength=" + F(Fuerzas[Estructura]) + "\r\n" +
                "AutoMask=" + (Mascara ? 1 : 0) + "\r\nPassCount=" + Pasadas + "\r\n");
            Ini ini = new Ini(Path.Combine(Dir, "Unishade.ini"));
            ini.Set("ADDONS", "unishade.dlss5", "1");
            ini.Set("GENERAL", "PresetPath", @"presets\NVIDIA MANAGER.ini");
            ini.Set("PERFORMANCE", "FrameRateLimit", Fps[FpsSel].ToString());
            ini.Set("PERFORMANCE", "EffectResolution", Math.Max(25, Math.Min(100, Resolucion)).ToString());
            ini.Set("HOST", "CheckForUpdates", "0");
            ini.Set("HOST", "DiscordPresence", "0");
            ini.Guardar();
            // (1.0.25) El programa de verdad de los juegos online (no su launcher): Fortnite se abre desde Epic, pero la ventana
            // del juego es FortniteClient-Win64-Shipping.exe.
            var juegos = new System.Collections.Generic.List<string[]> { new[] { "RobloxPlayerBeta.exe", "Roblox" }, new[] { "Minecraft.Windows.exe", "Minecraft" }, new[] { "javaw.exe", "Minecraft Java" },
                new[] { "FortniteClient-Win64-Shipping.exe", "Fortnite" }, new[] { "RocketLeague.exe", "Rocket League" }, new[] { "VALORANT-Win64-Shipping.exe", "VALORANT" },
                new[] { "r5apex.exe", "Apex Legends" }, new[] { "r5apex_dx12.exe", "Apex Legends (DX12)" }, new[] { "cs2.exe", "Counter-Strike 2" }, new[] { "Overwatch.exe", "Overwatch 2" },
                new[] { "cod.exe", "Call of Duty" }, new[] { "TslGame.exe", "PUBG" }, new[] { "RainbowSix.exe", "Rainbow Six Siege" }, new[] { "Marvel-Win64-Shipping.exe", "Marvel Rivals" },
                new[] { "FiveM.exe", "FiveM" }, new[] { "GTA5.exe", "Modo historia" }, new[] { "League of Legends.exe", "League of Legends" }, new[] { "dota2.exe", "Dota 2" } };
            foreach (Juego j in Datos.D.Juegos)
            {
                string exe = Path.GetFileName(j.Exe ?? "");
                if (exe.Length > 0 && !juegos.Any(x => x[0].Equals(exe, StringComparison.OrdinalIgnoreCase))) juegos.Add(new[] { exe, j.Nombre ?? exe });
            }
            var sb = new System.Text.StringBuilder("[Games]\r\nCount=" + juegos.Count + "\r\n");
            for (int i = 0; i < juegos.Count; i++)
                sb.Append("\r\n[Game" + i + "]\r\nExecutable=" + juegos[i][0] + "\r\nName=" + juegos[i][1].Replace("\r", "").Replace("\n", " ") + "\r\nEnabled=1\r\n");
            File.WriteAllText(Path.Combine(Dir, "games.ini"), sb.ToString());
        }
        catch { }
    }

    // Cambiar un ajuste con UniShade encendido: se guarda y se reinicia en segundo plano para que lo coja.
    static int turno; static readonly object cerrojo = new object();
    public static void Aplicar()
    {
        Guardar();
        if (!Encendido) return;
        int mio = System.Threading.Interlocked.Increment(ref turno);
        System.Threading.ThreadPool.QueueUserWorkItem(_ =>
        {
            System.Threading.Thread.Sleep(120);
            if (mio != turno) return;   // (1.0.26) varios cambios seguidos: un solo reinicio
            lock (cerrojo) { if (mio != turno) return; try { if (Activo()) { Apagar(); Encender(); } } catch { } }
        });
    }

    // INI mínimo que conserva lo que UniShade ya haya escrito.
    class Ini
    {
        readonly string ruta; readonly System.Collections.Generic.List<string> l;
        public Ini(string r) { ruta = r; l = File.Exists(r) ? File.ReadAllLines(r).ToList() : new System.Collections.Generic.List<string>(); }
        public void Set(string sec, string k, string v)
        {
            int s = l.FindIndex(x => x.Trim().Equals("[" + sec + "]", StringComparison.OrdinalIgnoreCase));
            if (s < 0) { if (l.Count > 0 && l[l.Count - 1].Trim().Length > 0) l.Add(""); l.Add("[" + sec + "]"); l.Add(k + "=" + v); return; }
            int i = s + 1;
            for (; i < l.Count && !l[i].TrimStart().StartsWith("["); i++)
            {
                int e = l[i].IndexOf('=');
                if (e > 0 && l[i].Substring(0, e).Trim().Equals(k, StringComparison.OrdinalIgnoreCase)) { l[i] = k + "=" + v; return; }
            }
            while (i > s + 1 && l[i - 1].Trim().Length == 0) i--;
            l.Insert(i, k + "=" + v);
        }
        public void Guardar() { File.WriteAllLines(ruta, l.ToArray()); }
    }
}
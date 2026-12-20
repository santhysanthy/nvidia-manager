// NVIDIA MANAGER - gestor de Reflex 2, DLSS 5 y Multi Frame Generation para juegos de PC.
// Datos: juegos, tecnologías (catálogo) y ajustes. C# 5 / .NET 4 (csc).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

static class App
{
    public const string Version = "1.0.26";
    public const string Repo = "santhysanthy/nvidia-manager";
    public const string Nombre = "NVIDIA MANAGER";
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NvidiaManager");
    public static readonly string Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NvidiaManager");
    public static string Portadas { get { return Sub(Cache, "portadas"); } }
    public static string Descargas { get { return Sub(Cache, "descargas"); } }
    public static string MisArchivos { get { return Sub(Dir, "mis-archivos"); } }

    static string Sub(string a, string b) { string p = Path.Combine(a, b); Directory.CreateDirectory(p); return p; }

    public static JavaScriptSerializer Json()
    {
        JavaScriptSerializer js = new JavaScriptSerializer();
        js.MaxJsonLength = int.MaxValue;
        return js;
    }

    static readonly object logLock = new object();
    public static void Log(string s)
    {
        try
        {
            lock (logLock)
            {
                Directory.CreateDirectory(Dir);
                string f = Path.Combine(Dir, "registro.txt");
                if (File.Exists(f) && new FileInfo(f).Length > 2000000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + "\r\n", Encoding.UTF8);
            }
        }
        catch { }
    }

    // Guardado seguro: se escribe en .tmp y se cambia de golpe (si se va la luz no se pierde la lista).
    public static void GuardarTexto(string ruta, string txt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ruta));
        string tmp = ruta + ".tmp";
        File.WriteAllText(tmp, txt, new UTF8Encoding(false));
        if (File.Exists(ruta)) File.Replace(tmp, ruta, null); else File.Move(tmp, ruta);
    }

    public static int CompararVersion(string a, string b)
    {
        Func<string, int[]> p = s =>
        {
            s = (s ?? "").Trim().TrimStart('v', 'V');
            return s.Split('.').Select(x => { int n; int.TryParse(new string(x.TakeWhile(char.IsDigit).ToArray()), out n); return n; }).Concat(new[] { 0, 0, 0 }).Take(3).ToArray();
        };
        int[] x1 = p(a), x2 = p(b);
        for (int i = 0; i < 3; i++) if (x1[i] != x2[i]) return x1[i].CompareTo(x2[i]);
        return 0;
    }
}

// Una opción configurable de una tecnología. Destino dice dónde se escribe:
//   reshade:Seccion|Clave      -> ReShade.ini junto al juego
//   ini:ruta\archivo.ini|Seccion|Clave -> otro .ini relativo a la carpeta del .exe
//   txt:ruta\archivo.txt       -> el valor es todo el archivo
//   drs:0x104D6667             -> perfil del driver NVIDIA (NVAPI) para ese .exe
// Tipo: bool, lista, numero, fijo (no se ve: se escribe siempre al activar).
public class Opcion
{
    public string Clave, Nombre, Tipo = "bool", Valores, Def, Destino, Ayuda, Grupo;
    public double Min, Max = 1, Paso = 0.05;
    public int Decimales = 2;

    public List<KeyValuePair<string, string>> Lista()
    {
        List<KeyValuePair<string, string>> r = new List<KeyValuePair<string, string>>();
        foreach (string p in (Valores ?? "").Split(';'))
        {
            string t = p.Trim(); if (t.Length == 0) continue;
            int i = t.IndexOf('=');
            r.Add(i < 0 ? new KeyValuePair<string, string>(t, t) : new KeyValuePair<string, string>(t.Substring(0, i).Trim(), t.Substring(i + 1).Trim()));
        }
        return r;
    }
}

// Un archivo que se mete en la carpeta del juego.
//   github: el asset de la última release (o Tag) de Repo, comprobado con el SHA-256 que da GitHub.
//   zip:    como github, pero se saca Entrada de dentro del zip.
//   url:    Url + Sha obligatorio (lo que sube el administrador a la release "archivos").
//   local:  se busca en el PC (Buscar = nombres; SteamRel = ruta dentro de una biblioteca de Steam). Nunca se descarga.
//   mio:    archivo que añadió el propio usuario (Ruta), solo en su PC.
public class Archivo
{
    public string Nombre, Origen = "github", Repo, Asset, Tag, Entrada, Url, Sha, Destino = "", Buscar, SteamRel, Ruta, Ayuda, SteamApp, EntradaNo50, NombresAlt;
    public bool Opcional, SoloSiFalta, SaltarSiSdk, ShaSoloAviso;
}

public class Tec
{
    public string Id, Nombre, Corto, Desc, Color = "#FF46AA", SoloExe, Aviso, Autor = "oficial", Version = "1", Excluye;
    public bool ReShade, Mia, Oculta;
    public List<Archivo> Archivos = new List<Archivo>();
    public List<Opcion> Opciones = new List<Opcion>();

    public bool Compatible(Juego j)
    {
        if (string.IsNullOrEmpty(SoloExe)) return true;
        string n = Path.GetFileName(j.Exe ?? "");
        foreach (string s in SoloExe.Split(';')) if (string.Equals(s.Trim(), n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public Tec Copia() { JavaScriptSerializer js = App.Json(); return js.Deserialize<Tec>(js.Serialize(this)); }
}

public class EstadoMod
{
    public bool On;
    public Dictionary<string, string> Val = new Dictionary<string, string>();
    public List<string> Puestos = new List<string>();   // archivos que pusimos (rutas completas)
    public List<string> Copias = new List<string>();    // originales guardados (.vicefx-bak)
    public List<string> Escritos = new List<string>();  // destinos de opciones escritos
    public string Fecha;
}

public class Juego
{
    public string Id, Nombre, Exe, Origen = "manual", AppId, Portada, Añadido;
    public bool ReShadeNuestro, ReShadeIniNuevo;
    public Dictionary<string, EstadoMod> Mods = new Dictionary<string, EstadoMod>();

    public string Carpeta { get { return Path.GetDirectoryName(Exe); } }
    public EstadoMod Mod(string id)
    {
        EstadoMod m;
        if (!Mods.TryGetValue(id, out m)) { m = new EstadoMod(); Mods[id] = m; }
        return m;
    }
    public bool Activo(string id) { EstadoMod m; return Mods.TryGetValue(id, out m) && m.On; }
    public bool AlgoActivo { get { return Mods.Values.Any(m => m.On); } }
    public bool TieneArchivos { get { return Mods.Values.Any(m => m.On || m.Puestos.Count > 0 || m.Copias.Count > 0 || m.Escritos.Count > 0); } }
}

public class Datos
{
    public List<Juego> Juegos = new List<Juego>();
    public Dictionary<string, string> Ajustes = new Dictionary<string, string>();

    static string Ruta { get { return Path.Combine(App.Dir, "juegos.json"); } }
    public static Datos D = new Datos();

    public static void Cargar()
    {
        try
        {
            if (File.Exists(Ruta)) D = App.Json().Deserialize<Datos>(File.ReadAllText(Ruta, Encoding.UTF8)) ?? new Datos();
        }
        catch (Exception e)
        {
            App.Log("juegos.json roto: " + e.Message);
            try { File.Copy(Ruta, Ruta + ".roto", true); } catch { }
            D = new Datos();
        }
        if (D.Juegos == null) D.Juegos = new List<Juego>();
        if (D.Ajustes == null) D.Ajustes = new Dictionary<string, string>();
        foreach (Juego j in D.Juegos) if (j.Mods == null) j.Mods = new Dictionary<string, EstadoMod>();
        // Lo que se detectó solo y no es un juego (versiones viejas añadían launchers): fuera, si no tiene mods puestos.
        D.Juegos.RemoveAll(j => j.Origen != "manual" && !j.TieneArchivos && Detector.NoEsJuego(j.Nombre, j.Exe));
        // Nombres raros de carpeta (fechas, códigos de descarga): se cambian por el del juego y se busca otra vez su portada.
        bool cambiado = false;
        foreach (Juego j in D.Juegos)
            if (Detector.ArreglarNombre(j)) { cambiado = true; try { File.Delete(Portadas.Ruta(j)); } catch { } j.Portada = null; if (!string.Equals(j.Origen, "Steam", StringComparison.OrdinalIgnoreCase)) j.AppId = null; }
        if (cambiado) Guardar();
    }

    static readonly object gl = new object();
    public static void Guardar()
    {
        try { lock (gl) App.GuardarTexto(Ruta, App.Json().Serialize(D)); }
        catch (Exception e) { App.Log("No se pudo guardar: " + e.Message); }
    }

    public static string A(string k, string def) { string v; return D.Ajustes.TryGetValue(k, out v) && v != null ? v : def; }
    public static bool AB(string k, bool def) { string v = A(k, null); return v == null ? def : v == "1"; }
    public static void Set(string k, string v) { D.Ajustes[k] = v; Guardar(); }
}

// Catálogo de tecnologías: las de serie + las del repositorio (las publica el administrador) + las mías.
static class Catalogo
{
    public static List<Tec> Todas = new List<Tec>();
    public static List<Tec> Remotas = new List<Tec>();
    public static List<Tec> Mias = new List<Tec>();
    public static string Sha; // sha del catalogo.json en GitHub (para actualizarlo)
    // Apariencia que elige el administrador para todos (cada uno puede cambiarla en Ajustes).
    public const string ColorSerie = "#2EE59D";
    public static string ColorDef = ColorSerie, IconoUrl, IconoSha;

    static string RutaMias { get { return Path.Combine(App.Dir, "mis-tecnologias.json"); } }
    static string RutaCache { get { return Path.Combine(App.Cache, "catalogo.json"); } }

    public static Tec Buscar(string id) { return Todas.FirstOrDefault(t => t.Id == id); }

    public static void CargarLocal()
    {
        try { if (File.Exists(RutaMias)) Mias = App.Json().Deserialize<List<Tec>>(File.ReadAllText(RutaMias, Encoding.UTF8)) ?? new List<Tec>(); } catch { Mias = new List<Tec>(); }
        foreach (Tec t in Mias) t.Mia = true;
        try { if (File.Exists(RutaCache)) Remotas = LeerJson(File.ReadAllText(RutaCache, Encoding.UTF8)); } catch { }
        Unir();
    }

    public static List<Tec> LeerJson(string s)
    {
        Dictionary<string, object> d = App.Json().Deserialize<Dictionary<string, object>>(s);
        object v;
        if (d != null && d.TryGetValue("color", out v) && v is string) ColorDef = (string)v;
        if (d != null && d.TryGetValue("icono", out v) && v is string) IconoUrl = (string)v;
        if (d != null && d.TryGetValue("iconoSha", out v) && v is string) IconoSha = (string)v;
        if (d == null || !d.TryGetValue("tecnologias", out v)) return new List<Tec>();
        JavaScriptSerializer js = App.Json();
        return js.Deserialize<List<Tec>>(js.Serialize(v)) ?? new List<Tec>();
    }

    public static string EscribirJson(List<Tec> l)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["formato"] = 1;
        d["actualizado"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        d["color"] = ColorDef;
        if (!string.IsNullOrEmpty(IconoUrl)) { d["icono"] = IconoUrl; d["iconoSha"] = IconoSha; }
        d["tecnologias"] = l;
        return Bonito(App.Json().Serialize(d));
    }

    public static void GuardarRemotasCache(string json) { try { App.GuardarTexto(RutaCache, json); } catch { } }
    public static void GuardarMias() { App.GuardarTexto(RutaMias, Bonito(App.Json().Serialize(Mias))); Unir(); }

    // Las de serie se pueden sobrescribir desde el repositorio (mismo Id) para corregirlas sin sacar versión nueva.
    public static void Unir()
    {
        List<Tec> r = new List<Tec>();
        foreach (Tec t in DeSerie.Lista())
        {
            Tec rem = Remotas.FirstOrDefault(x => x.Id == t.Id);
            r.Add(rem ?? t);
        }
        foreach (Tec t in Remotas) if (!r.Any(x => x.Id == t.Id) && !t.Oculta) r.Add(t);
        foreach (Tec t in Mias) if (!r.Any(x => x.Id == t.Id)) r.Add(t);
        r.RemoveAll(t => t.Oculta);
        Todas = r;
    }

    // JSON con sangría para que el catálogo de GitHub se pueda leer y comparar.
    public static string Bonito(string json)
    {
        StringBuilder sb = new StringBuilder(); int ind = 0; bool str = false;
        for (int i = 0; i < json.Length; i++)
        {
            char c = json[i];
            if (str) { sb.Append(c); if (c == '\\' && i + 1 < json.Length) { sb.Append(json[++i]); } else if (c == '"') str = false; continue; }
            switch (c)
            {
                case '"': str = true; sb.Append(c); break;
                case '{': case '[': sb.Append(c); ind++; sb.Append('\n').Append(' ', ind * 2); break;
                case '}': case ']': ind--; sb.Append('\n').Append(' ', ind * 2).Append(c); break;
                case ',': sb.Append(c).Append('\n').Append(' ', ind * 2); break;
                case ':': sb.Append(": "); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }
}

// Las tres tecnologías de serie. Todo sale de sus releases oficiales de GitHub (con SHA-256) o de archivos que ya
// tienes en el PC: nunca se reparten ReShade ni archivos de NVIDIA.
static class DeSerie
{
    static Opcion O(string clave, string nombre, string tipo, string destino, string def, string valores = null, double min = 0, double max = 1, double paso = 0.05, int dec = 2, string ayuda = null, string grupo = null)
    {
        return new Opcion { Clave = clave, Nombre = nombre, Tipo = tipo, Destino = destino, Def = def, Valores = valores, Min = min, Max = max, Paso = paso, Decimales = dec, Ayuda = ayuda, Grupo = grupo };
    }

    // (1.0.11) Teclas para abrir el menú de DLSS 5 (OptiScaler) y de ReShade: las de siempre y muchas más.
    static readonly string TeclasOpti = "Insert=0x2D;Inicio=0x24;Fin=0x23;Supr=0x2E;Re Pág=0x21;Av Pág=0x22;F1=0x70;F2=0x71;F3=0x72;F4=0x73;F5=0x74;F6=0x75;F7=0x76;F8=0x77;F9=0x78;F10=0x79;F11=0x7A;F12=0x7B;Pausa=0x13;Bloq Despl=0x91;Num 0=0x60;Num 5=0x65;Num /=0x6F;Num *=0x6A;Num -=0x6D;Num +=0x6B;º (izq. del 1)=0xDC";
    static readonly string TeclasReShade = "Inicio=36,0,0,0;Fin=35,0,0,0;Insert=45,0,0,0;Re Pág=33,0,0,0;Av Pág=34,0,0,0;F12=123,0,0,0;Pausa=19,0,0,0;Ctrl + Inicio=36,1,0,0;Supr=46,0,0,0;F1=112,0,0,0;F2=113,0,0,0;F3=114,0,0,0;F4=115,0,0,0;F5=116,0,0,0;F6=117,0,0,0;F7=118,0,0,0;F8=119,0,0,0;F9=120,0,0,0;F10=121,0,0,0;F11=122,0,0,0;Bloq Despl=145,0,0,0;Num 0=96,0,0,0;Num 5=101,0,0,0;Num /=111,0,0,0;Num *=106,0,0,0";

    public static List<Tec> Lista()
    {
        List<Tec> l = new List<Tec>();

        // ---------- Reflex 2 (Frame Warp de chasmlol) ----------
        Tec r = new Tec
        {
            Id = "reflex2", Nombre = "Reflex 2 · Frame Warp", Corto = "R2", Color = "#46E6A0", ReShade = true, Excluye = "dlss5swapper;dlss5opti;dlss5f5;dlss5optinuevo",
            Desc = "Mueve la imagen con tu ratón justo antes de mostrarla: los giros se notan al instante aunque el juego vaya a pocos FPS. Complemento de ReShade de chasmlol (reflex2-framewarp-reshade). En el juego activa DLSS y DLSS Frame Generation; F10 lo enciende y apaga.",
            Aviso = "(1.0.11) Ya se puede poner en cualquier juego, no solo en Cyberpunk 2077: va mejor en juegos DirectX 12 con DLSS y DLSS Frame Generation, y en alguno puede no hacer nada o fallar (si pasa, quítalo). Nunca en juegos online ni con antitrampas: te podrían banear. Necesita nvngx_latewarp.dll de THE FINALS: si no lo tienes, NVIDIA MANAGER instala THE FINALS (gratis) con Steam y lo coge solo.",
        };
        r.Archivos.Add(new Archivo { Nombre = "FrameWarp.addon64", Origen = "github", Repo = "chasmlol/reflex2-framewarp-reshade", Asset = "FrameWarp.addon64" });
        r.Archivos.Add(new Archivo
        {
            Nombre = "nvngx_latewarp.dll", Origen = "local", Buscar = "nvngx_latewarp.dll", Sha = "4CD075C1602458F731480DB39C8C84965FB15C36E77C5ECC3304A6C199A893D2", ShaSoloAviso = true,
            SteamRel = @"THE FINALS\Engine\Plugins\Runtime\Nvidia\StreamlineCore\Binaries\ThirdParty\Win64\nvngx_latewarp.dll",
            // (1.0.26) Ya no hace falta THE FINALS: se baja el mismo archivo (mismo SHA-256, firmado por NVIDIA) de
            // skuza-oss/vodka-runtimes. Si ya lo tienes en el PC (THE FINALS u otro), se usa ese.
            Url = "https://github.com/skuza-oss/vodka-runtimes/releases/download/latewarp-310.7/nvngx_latewarp.dll",
            Ayuda = "Se descarga solo (de vodka-runtimes, comprobado con su SHA-256). No hace falta instalar THE FINALS."
        });
        r.Archivos.Add(new Archivo { Nombre = "dxcompiler.dll", Origen = "zip", Repo = "microsoft/DirectXShaderCompiler", Tag = "v1.10.2611", Asset = "dxc_2026_11_26.zip", Entrada = "bin/x64/dxcompiler.dll", SaltarSiSdk = true });
        r.Archivos.Add(new Archivo { Nombre = "dxil.dll", Origen = "zip", Repo = "microsoft/DirectXShaderCompiler", Tag = "v1.10.2611", Asset = "dxc_2026_11_26.zip", Entrada = "bin/x64/dxil.dll", SaltarSiSdk = true });
        string fw = "reshade:FrameWarp|";
        r.Opciones.Add(O("TeclaMenu", "Tecla que abre el menú de ReShade", "lista", "reshade:INPUT|KeyOverlay", "36,0,0,0", TeclasReShade, ayuda: "Pulsa esa tecla dentro del juego para ver y cambiar los ajustes (pestaña Add-ons).", grupo: "Menú"));
        r.Opciones.Add(O("FrameGen", "Generación de fotogramas con Warp", "bool", fw + "FrameGen", "0", ayuda: "Muestra también los fotogramas generados con el warp. Deja DLSS FG encendido en el juego.", grupo: "Generación"));
        r.Opciones.Add(O("FrameGenMult", "Multiplicador", "lista", fw + "FrameGenMult", "2", "2x=2;3x=3;4x=4", grupo: "Generación"));
        r.Opciones.Add(O("FrameGenTiming", "Ritmo de los fotogramas", "lista", fw + "FrameGenTiming", "0", "Original=0;Espaciado=1", ayuda: "Si ves contornos o tirones al girar, prueba Espaciado.", grupo: "Generación"));
        r.Opciones.Add(O("Ahead", "Adelantar el dibujo", "numero", "txt:framewarp-ahead.txt", "", null, 0, 1, 0.05, 2, "Predicción del giro (0,70 por defecto). Bájalo si la imagen se pasa al parar.", "Imagen"));
        r.Opciones.Add(O("InputDelay", "Retraso de entrada (ms)", "numero", fw + "InputDelay", "0", null, 0, 30, 1, 0, "Más retraso = menos borde emborronado, giro algo más lento.", "Imagen"));
        r.Opciones.Add(O("EdgeBlur", "Difuminar bordes", "numero", fw + "EdgeBlur", "0", null, 0, 2, 0.1, 1, "Suaviza la franja del borde al girar rápido. 0 = apagado.", "Imagen"));
        r.Opciones.Add(O("Controller", "Mando (stick derecho)", "bool", fw + "Controller", "1", grupo: "Control"));
        r.Opciones.Add(O("Movement", "Incluir movimiento", "bool", fw + "Movement", "0", ayuda: "Corrige también los pasos en primera persona.", grupo: "Control"));
        r.Opciones.Add(O("ExtraFps", "Fotogramas extra (FPS)", "numero", fw + "ExtraFps", "0", null, 0, 240, 10, 0, "Reutiliza el último fotograma con la mira al día. 0 = apagado. No va con generación.", "Control"));
        r.Opciones.Add(O("BigCounter", "Contador grande de FPS y latencia", "bool", fw + "BigCounter", "0", grupo: "Pantalla"));
        r.Opciones.Add(O("HideCounters", "Ocultar contadores pequeños", "bool", fw + "HideCounters", "0", grupo: "Pantalla"));
        l.Add(r);

        // ---------- DLSS 5 (Neural Rendering con el complemento RenoDX) ----------
        Tec d = new Tec
        {
            Id = "dlss5", Nombre = "DLSS 5 · ReShade", Corto = "D5", Color = "#76B900", ReShade = true,
            Desc = "Pasa la imagen del juego por la red neuronal de DLSS 5 (luz, piel y materiales más realistas). Usa ReShade + el complemento RenoDX DLSS 5. Funciona en juegos DX11/DX12 que ya tengan DLSS. En el juego, la tecla del menú (Inicio si no la cambias) abre ReShade: los ajustes de DLSS 5 están en la pestaña Add-ons.",
            Aviso = "Usa los archivos que ya tienes en el PC (renodx-dlss5.addon64 y nvngx_dlssnr.dll, por ejemplo en Escritorio\\Dlls5): no se descargan porque no tienen licencia para repartirse.",
        };
        d.Archivos.Add(new Archivo { Nombre = "renodx-dlss5.addon64", Origen = "local", Buscar = "renodx-dlss5.addon64", Ayuda = "Pon renodx-dlss5.addon64 en la carpeta de archivos de Ajustes." });
        d.Archivos.Add(new Archivo { Nombre = "nvngx_dlssnr.dll", Origen = "local", Buscar = "nvngx_dlssnr.dll", Ayuda = "Pon nvngx_dlssnr.dll (el modelo de DLSS 5) en la carpeta de archivos de Ajustes." });
        d.Archivos.Add(new Archivo { Nombre = "nvngx_dlss.dll", Origen = "local", Buscar = "nvngx_dlss.dll", SoloSiFalta = true, Opcional = true });
        string nr = "reshade:RenoDX.DLSS5|";
        d.Opciones.Add(O("TeclaMenu", "Tecla que abre el menú de ReShade", "lista", "reshade:INPUT|KeyOverlay", "36,0,0,0", TeclasReShade, ayuda: "Pulsa esa tecla dentro del juego para ver y cambiar los ajustes (pestaña Add-ons).", grupo: "Menú"));
        d.Opciones.Add(O("NeuralUplift", "DLSS 5 encendido", "bool", nr + "NeuralUplift", "1", grupo: "Efecto"));
        d.Opciones.Add(O("NRPreset", "Preset", "lista", nr + "NRPreset", "", "Sin tocar=;Por defecto=0;Preset 1=1;Preset 2=2;Preset 3=3", grupo: "Efecto"));
        d.Opciones.Add(O("NRStyle", "Estilo", "lista", nr + "NRStyle", "", "Sin tocar=;Natural=0;Cinemático=1", grupo: "Efecto"));
        d.Opciones.Add(O("NRIntensity", "Intensidad", "numero", nr + "NRIntensity", "", null, 0, 2, 0.05, 2, "Vacío = lo que diga el complemento.", "Efecto"));
        d.Opciones.Add(O("NRLocalTone", "Tono local", "numero", nr + "NRLocalTone", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        d.Opciones.Add(O("NRLocalStructure", "Estructura local", "numero", nr + "NRLocalStructure", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        d.Opciones.Add(O("NRSkinStructure", "Estructura de la piel", "numero", nr + "NRSkinStructure", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        d.Opciones.Add(O("NRColorStrength", "Fuerza del color", "numero", nr + "NRColorStrength", "", null, 0, 2, 0.05, 2, null, "Color"));
        d.Opciones.Add(O("NRTransferStrength", "Fuerza HDR", "numero", nr + "NRTransferStrength", "", null, 0, 2, 0.05, 2, null, "Color"));
        d.Opciones.Add(O("NRAutoMask", "Máscara automática", "bool", nr + "NRAutoMask", "", grupo: "Interfaz"));
        d.Opciones.Add(O("NRUICorrection", "Corregir la interfaz (HUD)", "bool", nr + "NRUICorrection", "", grupo: "Interfaz"));
        d.Opciones.Add(O("NREnableUpscaling", "Reescalado con DLSS 5", "bool", nr + "NREnableUpscaling", "0", ayuda: "Experimental.", grupo: "Interfaz"));
        d.Excluye = "dlss5swapper;dlss5opti;dlss5f5;dlss5optinuevo";
        l.Add(d);

        // ---------- DLSS 5 con OptiScaler (versión de y4my4m): también en juegos sin DLSS ----------
        Tec o = new Tec
        {
            Id = "dlss5opti", Nombre = "DLSS 5 · OptiScaler viejo", Corto = "OS", Color = "#9BE23C", Excluye = "dlss5swapper;dlss5;reflex2;dlss5f5;dlss5optinuevo",
            Desc = "DLSS 5 con OptiScaler (versión de y4my4m), para juegos que traen DLSS, FSR 2/3 o XeSS: OptiScaler lo cambia por DLSS y le añade DLSS 5. Para juegos sin nada de eso, usa «OptiScaler sin DLSS». Para el de DLSS 5 MANAGER, usa «OptiScaler nuevo». Juegos DX12 y DX11. Se deja todo configurado; en el juego, la tecla del menú (Insert si no la cambias) abre OptiScaler.",
            Aviso = "Usa el paquete de OptiScaler con DLSS 5 que tengas en el PC (por ejemplo Optiscaler_MFG_Super_DLSS5_RTX30.rar en Descargas): NVIDIA MANAGER lo descomprime y elige solo los archivos de tu gráfica. No se descarga porque DLSS 5 no se puede repartir. Nunca en juegos online. No va a la vez que DLSS 5 con ReShade.",
        };
        string pq = "nvngx.dll_dlssnr.dll";
        Func<string, string, string, Archivo> A = (nombre, entrada, destino) => new Archivo { Nombre = nombre, Origen = "paquete", Buscar = pq, Asset = "optiscaler", Entrada = entrada, Destino = destino, Ayuda = "Deja el paquete de OptiScaler con DLSS 5 (.rar, .zip o la carpeta) en Descargas o en el Escritorio." };
        Archivo od = A("dxgi.dll", "OptiScaler.dll", ""); od.NombresAlt = "winmm.dll;version.dll"; o.Archivos.Add(od);
        o.Archivos.Add(A("OptiScaler.ini", "OptiScaler.ini", ""));
        o.Archivos.Add(A("nvngx.dll_dlssnr.dll", "nvngx.dll_dlssnr.dll", ""));
        Archivo onr = A("nvngx_dlssnr.dll", "nvngx_dlssnr.dll", ""); onr.EntradaNo50 = "../5 - RTX 20-30-40/nvngx_dlssnr.dll"; o.Archivos.Add(onr);
        foreach (string f in new[] { "amd_fidelityfx_framegeneration_dx12.dll", "amd_fidelityfx_loader_dx12.dll", "amd_fidelityfx_upscaler_dx12.dll", "amd_fidelityfx_vk.dll", "dlss-enabler-headless.dll", "libxell.dll", "libxess.dll", "libxess_dx11.dll", "libxess_fg.dll", "nvngx_dlss.dll", "nvngx_dlssd.dll", "nvngx_dlssg.dll" })
            o.Archivos.Add(A(f, "OptiScaler/" + f, "OptiScaler"));
        o.Archivos.Add(A("D3D12Core.dll", "OptiScaler/D3D12_OptiScaler/D3D12Core.dll", "OptiScaler\\D3D12_OptiScaler"));
        foreach (string f in new[] { "sl.common.dll", "sl.deepdvc.dll", "sl.dlss.dll", "sl.dlss_d.dll", "sl.dlss_g.dll", "sl.dlss_nr.dll", "sl.interposer.dll", "sl.nis.dll", "sl.pcl.dll", "sl.reflex.dll" })
            o.Archivos.Add(A(f, "OptiScaler/streamline/" + f, "OptiScaler\\streamline"));
        string oi = "ini:OptiScaler.ini|", on = oi + "DlssNr|";
        o.Opciones.Add(O("SinReShade", "Sin ReShade", "bool", "", "1", ayuda: "Si el juego tiene ReShade (por ejemplo de DLSS 5 Swapper), se aparta mientras OptiScaler esté puesto y vuelve al apagarlo. Para cambiarlo, apaga y enciende DLSS 5 · OptiScaler.", grupo: "General"));
        o.Opciones.Add(O("Api", "API del juego", "lista", "", "dx", "DirectX 12 / 11=dx;Vulkan=vk", ayuda: "Vulkan pone OptiScaler como winmm.dll. Para cambiarlo, apaga y enciende.", grupo: "General"));
        o.Opciones.Add(O("TeclaMenu", "Tecla que abre el menú de OptiScaler", "lista", oi + "Menu|ShortcutKey", "0x2D", TeclasOpti, ayuda: "Pulsa esa tecla dentro del juego para ver y cambiar los ajustes de OptiScaler y DLSS 5.", grupo: "General"));
        o.Opciones.Add(O("Enabled", "DLSS 5 encendido", "bool", on + "Enabled", "1", grupo: "Efecto"));
        o.Opciones.Add(O("Captura", "Sin capturas de prueba", "fijo", on + "AutoCapture", "false"));
        o.Opciones.Add(O("Log", "Registro", "fijo", oi + "Log|LogToFile", "true"));
        o.Opciones.Add(O("LogNivel", "Registro: nivel", "fijo", oi + "Log|LogLevel", "2"));
        o.Opciones.Add(O("Fuerza", "Fuerza del efecto", "numero", on + "TransferStrength", "1", null, 0, 1.5, 0.05, 2, "0 = juego original, 1 = DLSS 5 completo.", "Efecto"));
        o.Opciones.Add(O("Color", "Fuerza del color", "numero", on + "ColourStrength", "1", null, 0, 1, 0.05, 2, "0 = colores del juego, solo cambia la luz.", "Efecto"));
        o.Opciones.Add(O("Intensidad", "Intensidad", "numero", on + "Intensity", "1", null, 0, 2, 0.05, 2, null, "Efecto"));
        o.Opciones.Add(O("Preset", "Preset", "lista", on + "Preset", "", "Por defecto=;Preset 1=1;Preset 2=2;Preset 3=3", ayuda: "Se aplica al reiniciar el juego.", grupo: "Efecto"));
        o.Opciones.Add(O("Estilo", "Estilo", "lista", on + "Style", "", "Por defecto=;Natural=0;Cinemático=1", grupo: "Efecto"));
        o.Opciones.Add(O("Estructura", "Estructura local", "numero", on + "LocalStructure", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        o.Opciones.Add(O("Tono", "Tono local", "numero", on + "LocalTone", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        o.Opciones.Add(O("Piel", "Estructura de la piel", "numero", on + "SkinStructure", "", null, 0, 2, 0.05, 2, "Vacío = igual que la estructura local.", "Detalle"));
        o.Opciones.Add(O("Mascara", "Máscara automática (protege la interfaz)", "bool", on + "AutoMask", "1", grupo: "Detalle"));
        o.Opciones.Add(O("Dx12", "Reescalado en DX12", "lista", oi + "Upscalers|Dx12Upscaler", "dlss", "DLSS=dlss;FSR=ffx;XeSS=xess", ayuda: "OptiScaler cambia el reescalado del juego por este. DLSS va mejor en NVIDIA.", grupo: "Reescalado"));
        o.Opciones.Add(O("Dx11", "Reescalado en DX11", "lista", oi + "Upscalers|Dx11Upscaler", "dlss_12", "OptiScaler + DLSS 5=dlss_12;Solo DLSS=dlss;FSR 2.2=fsr22", ayuda: "En DX11 solo «OptiScaler + DLSS 5» puede usar DLSS 5.", grupo: "Reescalado"));
        o.Opciones.Add(O("Dual", "Modo rápido (DLSS 5 antes de agrandar)", "bool", on + "DualFeature", "1", ayuda: "DLSS 5 trabaja a la resolución interna: muchísimos más FPS. En DLAA no cambia nada.", grupo: "Rendimiento"));
        o.Opciones.Add(O("Pasadas", "Pasadas", "lista", on + "Passes", "1", "1 (normal)=1;2=2;3=3;4=4;5=5", ayuda: "Cada pasada cuesta lo mismo que la primera.", grupo: "Rendimiento"));
        o.Opciones.Add(O("Escala", "Escala de trabajo", "lista", on + "WorkingScale", "", "Completa=;75 %=0.75;50 %=0.5", ayuda: "Más baja = más FPS y algo menos de detalle.", grupo: "Rendimiento"));
        o.Opciones.Add(O("FgIn", "Generación de fotogramas: de dónde", "lista", oi + "FrameGen|FGInput", "nofg", "Ninguna=nofg;DLSS FG del juego=dlssg;FSR FG del juego=fsrfg;Del reescalado=upscaler", ayuda: "Para juegos sin generación de fotogramas usa «Del reescalado» o Multi Frame Generation / Smooth Motion.", grupo: "Generación"));
        o.Opciones.Add(O("FgOut", "Generación de fotogramas: cuál", "lista", oi + "FrameGen|FGOutput", "nofg", "Ninguna=nofg;DLSS FG=dlssg;FSR FG=fsrfg;XeSS FG=xefg", grupo: "Generación"));
        o.Opciones.Add(O("FgMult", "Multiplicador", "lista", oi + "DLSSG|OverrideInterpolationCount", "", "El del juego=;2x=1;3x=2;4x=3;5x=4;6x=5", ayuda: "3x y más necesitan una RTX 50.", grupo: "Generación"));
        l.Add(o);

        // ---------- DLSS 5 con el OptiScaler nuevo (el que trae DLSS 5 MANAGER: neural-upstream v3.0) ----------
        Tec on2 = new Tec
        {
            Id = "dlss5optinuevo", Nombre = "DLSS 5 · OptiScaler nuevo", Corto = "OS2", Color = "#7CF0A0", Excluye = "dlss5swapper;dlss5;reflex2;dlss5opti;dlss5f5",
            Desc = "DLSS 5 con el OptiScaler nuevo, el mismo que pone DLSS 5 MANAGER (OptiScaler neural-upstream v3.0): DLSS 5 antes o después del reescalado, Ray Reconstruction, generación de fotogramas y precisión híbrida NVFP4 en las RTX 50. Para juegos que traen DLSS, FSR 2/3 o XeSS. Juegos DX12 y DX11. En el juego, la tecla del menú (Insert si no la cambias) abre OptiScaler.",
            Aviso = "Usa los archivos de tu DLSS 5 MANAGER (por ejemplo Descargas\\DLSS.5.MANAGER, su carpeta «mod files»): NVIDIA MANAGER coge su OptiScaler nuevo y el nvngx_dlssnr.dll. No se descarga porque DLSS 5 no se puede repartir. Nunca en juegos online. La primera carga puede tardar y parecer congelada: espera.",
        };
        string pn = "nvngx.dll_dlssnr.dll";
        Func<string, string, string, Archivo> N = (nombre, entrada, destino) => new Archivo { Nombre = nombre, Origen = "paquete", Buscar = pn, Asset = "optinuevo", Entrada = entrada, Destino = destino, Ayuda = "Deja la carpeta de DLSS 5 MANAGER (con «mod files\\if OptiScaler neural-upstream») en Descargas o en el Escritorio." };
        Archivo nd = N("dxgi.dll", "OptiScaler.dll", ""); nd.NombresAlt = "winmm.dll;version.dll"; on2.Archivos.Add(nd);
        on2.Archivos.Add(N("OptiScaler.ini", "OptiScaler.ini", ""));
        on2.Archivos.Add(N("nvngx.dll_dlssnr.dll", "nvngx.dll_dlssnr.dll", ""));
        Archivo nnr = N("nvngx_dlssnr.dll", "../dlss 5/new/nvngx_dlssnr.dll", ""); nnr.EntradaNo50 = "../dlss 5/old/nvngx_dlssnr.dll"; on2.Archivos.Add(nnr);
        on2.Archivos.Add(N("*", "OptiScaler/nvfp4/hybrid/weights.bin", "OptiScaler"));   // marca: se copia toda la carpeta OptiScaler
        string ni = "ini:OptiScaler.ini|", nn = ni + "DlssNr|";
        on2.Opciones.Add(O("SinReShade", "Sin ReShade", "bool", "", "1", ayuda: "Si el juego tiene ReShade (por ejemplo de DLSS 5 Swapper), se aparta mientras OptiScaler esté puesto y vuelve al apagarlo. Para cambiarlo, apaga y enciende.", grupo: "General"));
        on2.Opciones.Add(O("Api", "API del juego", "lista", "", "dx", "DirectX 12 / 11=dx;Vulkan=vk", ayuda: "Vulkan pone OptiScaler como winmm.dll. Para cambiarlo, apaga y enciende.", grupo: "General"));
        on2.Opciones.Add(O("TeclaMenu", "Tecla que abre el menú de OptiScaler", "lista", ni + "Menu|ShortcutKey", "0x2D", TeclasOpti, ayuda: "Pulsa esa tecla dentro del juego para ver y cambiar los ajustes de OptiScaler y DLSS 5.", grupo: "General"));
        on2.Opciones.Add(O("Enabled", "DLSS 5 encendido", "bool", nn + "Enabled", "1", grupo: "Efecto"));
        on2.Opciones.Add(O("Captura", "Sin capturas de prueba", "fijo", nn + "AutoCapture", "false"));
        on2.Opciones.Add(O("Log", "Registro", "fijo", ni + "Log|LogToFile", "true"));
        on2.Opciones.Add(O("LogNivel", "Registro: nivel", "fijo", ni + "Log|LogLevel", "2"));
        on2.Opciones.Add(O("Fuerza", "Fuerza del efecto", "numero", nn + "TransferStrength", "1", null, 0, 1.5, 0.05, 2, "0 = juego original, 1 = DLSS 5 completo.", "Efecto"));
        on2.Opciones.Add(O("Color", "Fuerza del color", "numero", nn + "ColourStrength", "1", null, 0, 1, 0.05, 2, "0 = colores del juego, solo cambia la luz.", "Efecto"));
        on2.Opciones.Add(O("Intensidad", "Intensidad", "numero", nn + "Intensity", "1", null, 0, 2, 0.05, 2, null, "Efecto"));
        on2.Opciones.Add(O("Preset", "Preset", "lista", nn + "Preset", "", "Por defecto=;Preset 1=1;Preset 2=2;Preset 3=3", ayuda: "Se aplica al reiniciar el juego.", grupo: "Efecto"));
        on2.Opciones.Add(O("Estilo", "Estilo", "lista", nn + "Style", "", "Por defecto=;Natural=0;Cinemático=1", grupo: "Efecto"));
        on2.Opciones.Add(O("Estructura", "Estructura local", "numero", nn + "LocalStructure", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        on2.Opciones.Add(O("Tono", "Tono local", "numero", nn + "LocalTone", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        on2.Opciones.Add(O("Piel", "Estructura de la piel", "numero", nn + "SkinStructure", "", null, 0, 2, 0.05, 2, "Vacío = igual que la estructura local.", "Detalle"));
        on2.Opciones.Add(O("Mascara", "Máscara automática (protege la interfaz)", "bool", nn + "AutoMask", "1", grupo: "Detalle"));
        on2.Opciones.Add(O("ProtegerPiel", "Proteger la piel (filtro de color)", "bool", nn + "SkinProtection", "0", ayuda: "Filtro opcional por color: mira la vista previa antes de dejarlo puesto.", grupo: "Detalle"));
        on2.Opciones.Add(O("Dx12", "Reescalado en DX12", "lista", ni + "Upscalers|Dx12Upscaler", "dlss", "DLSS=dlss;FSR=ffx;XeSS=xess", ayuda: "OptiScaler cambia el reescalado del juego por este. DLSS va mejor en NVIDIA.", grupo: "Reescalado"));
        on2.Opciones.Add(O("Dx11", "Reescalado en DX11", "lista", ni + "Upscalers|Dx11Upscaler", "dlss_12", "OptiScaler + DLSS 5=dlss_12;Solo DLSS=dlss;FSR 2.2=fsr22", ayuda: "En DX11 solo «OptiScaler + DLSS 5» puede usar DLSS 5.", grupo: "Reescalado"));
        on2.Opciones.Add(O("Antes", "Modo rápido (DLSS 5 antes de agrandar)", "bool", nn + "RunBeforeSR", "1", ayuda: "DLSS 5 trabaja a la resolución interna: muchos más FPS.", grupo: "Rendimiento"));
        on2.Opciones.Add(O("Final", "DLSS 5 sobre la imagen terminada", "bool", nn + "FinishedPicture", "0", ayuda: "Lo aplica cuando el juego ya ha puesto luces y efectos. Solo DX12; puede tocar el HUD.", grupo: "Rendimiento"));
        on2.Opciones.Add(O("Precision", "Precisión", "lista", nn + "Precision", "0", "NVIDIA (FP8)=0;Híbrida NVFP4 (RTX 50)=4", ayuda: "La híbrida es experimental y mejora muy poco en las RTX 50.", grupo: "Rendimiento"));
        on2.Opciones.Add(O("Pasadas", "Pasadas", "lista", nn + "Passes", "1", "1 (normal)=1;2=2;3=3", ayuda: "Cada pasada cuesta lo mismo que la primera.", grupo: "Rendimiento"));
        on2.Opciones.Add(O("Escala", "Escala de trabajo", "lista", nn + "WorkingScale", "", "Completa=;75 %=0.75;50 %=0.5", ayuda: "Más baja = más FPS y algo menos de detalle.", grupo: "Rendimiento"));
        on2.Opciones.Add(O("FgIn", "Generación de fotogramas: de dónde", "lista", ni + "FrameGen|FGInput", "nofg", "Ninguna=nofg;DLSS FG del juego=dlssg;FSR FG del juego=fsrfg;Del reescalado=upscaler", ayuda: "Para juegos sin generación de fotogramas usa «Del reescalado» o Multi Frame Generation / Smooth Motion.", grupo: "Generación"));
        on2.Opciones.Add(O("FgOut", "Generación de fotogramas: cuál", "lista", ni + "FrameGen|FGOutput", "nofg", "Ninguna=nofg;DLSS FG=dlssg;FSR FG=fsrfg;XeSS FG=xefg", grupo: "Generación"));
        on2.Opciones.Add(O("FgMult", "Multiplicador", "lista", ni + "DLSSG|OverrideInterpolationCount", "", "El del juego=;2x=1;3x=2;4x=3;5x=4;6x=5", ayuda: "3x y más necesitan una RTX 50.", grupo: "Generación"));
        l.Add(on2);

        // ---------- (1.0.11) DLSS 5 con el OptiScaler de DLSS 5 Swapper ----------
        // DLSS 5 Swapper guarda en %APPDATA%\dlss5-swapper\components el OptiScaler 0.2.0-patch1 con «DLSS Neural Rendering»
        // de dag. NVIDIA MANAGER lo coge de ahí (o de su .zip en Descargas) y le pone el nvngx_dlssnr.dll de tu paquete de DLSS 5.
        Tec sw = new Tec
        {
            Id = "dlss5swapper", Nombre = "DLSS 5 · OptiScaler de DLSS 5 Swapper", Corto = "SW", Color = "#5FE0C8", Excluye = "dlss5;reflex2;dlss5opti;dlss5optinuevo;dlss5f5",
            Desc = "DLSS 5 con el mismo OptiScaler que usa DLSS 5 Swapper (OptiScaler 0.2.0-patch1 con «DLSS Neural Rendering» de dag): lee la profundidad y el movimiento que el juego ya le da a DLSS, así que va en cualquier juego con DLSS en DX12 (y DX11 por el puente a DX12, y Vulkan). En el juego, la tecla del menú (Insert si no la cambias) abre OptiScaler.",
            Aviso = "Usa el OptiScaler que DLSS 5 Swapper ya descargó en tu PC (abre DLSS 5 Swapper una vez si no lo encuentra) y el nvngx_dlssnr.dll de tu paquete de DLSS 5. Según su autor el modelo solo va en las RTX 50. Nunca en juegos online. No va a la vez que los otros DLSS 5.",
        };
        string ps = "READ ME - DLSS Neural Rendering.txt";
        Func<string, string, string, Archivo> S = (nombre, entrada, destino) => new Archivo { Nombre = nombre, Origen = "paquete", Buscar = ps, Asset = "0.2.0", Entrada = entrada, Destino = destino, Ayuda = "Abre DLSS 5 Swapper una vez (descarga su OptiScaler) o deja OptiScaler-0.2.0-patch1.zip en Descargas." };
        Archivo sd = S("dxgi.dll", "OptiScaler.dll", ""); sd.NombresAlt = "winmm.dll;version.dll"; sw.Archivos.Add(sd);
        sw.Archivos.Add(S("OptiScaler.ini", "OptiScaler.ini", ""));
        sw.Archivos.Add(S("nvngx.dll_dlssnr.dll", "nvngx.dll_dlssnr.dll", ""));
        sw.Archivos.Add(S("*", "OptiScaler/libxess.dll", "OptiScaler"));   // marca: se copia toda la carpeta OptiScaler
        Archivo snr = new Archivo { Nombre = "nvngx_dlssnr.dll", Origen = "paquete", Buscar = pq, Asset = "optiscaler", Entrada = "nvngx_dlssnr.dll", Ayuda = "Es el modelo de DLSS 5 (no se puede repartir): viene en tu paquete de OptiScaler con DLSS 5 (.rar o carpeta en Descargas)." };
        snr.EntradaNo50 = "../5 - RTX 20-30-40/nvngx_dlssnr.dll"; sw.Archivos.Add(snr);
        string si = "ini:OptiScaler.ini|", sn = si + "DlssNr|";
        sw.Opciones.Add(O("SinReShade", "Sin ReShade", "bool", "", "1", ayuda: "Si el juego tiene ReShade (por ejemplo de DLSS 5 Swapper), se aparta mientras OptiScaler esté puesto y vuelve al apagarlo. Para cambiarlo, apaga y enciende.", grupo: "General"));
        sw.Opciones.Add(O("Api", "API del juego", "lista", "", "dx", "DirectX 12 / 11=dx;Vulkan=vk", ayuda: "Vulkan pone OptiScaler como winmm.dll. Para cambiarlo, apaga y enciende.", grupo: "General"));
        sw.Opciones.Add(O("TeclaMenu", "Tecla que abre el menú de OptiScaler", "lista", si + "Menu|ShortcutKey", "0x2D", TeclasOpti, ayuda: "Pulsa esa tecla dentro del juego para ver y cambiar los ajustes de OptiScaler y DLSS 5.", grupo: "General"));
        sw.Opciones.Add(O("Enabled", "DLSS 5 encendido", "bool", sn + "Enabled", "1", grupo: "Efecto"));
        sw.Opciones.Add(O("Captura", "Sin capturas de prueba", "fijo", sn + "AutoCapture", "false"));
        sw.Opciones.Add(O("Log", "Registro", "fijo", si + "Log|LogToFile", "true"));
        sw.Opciones.Add(O("LogNivel", "Registro: nivel", "fijo", si + "Log|LogLevel", "2"));
        sw.Opciones.Add(O("Fuerza", "Fuerza del efecto", "numero", sn + "TransferStrength", "1", null, 0, 1.5, 0.05, 2, "0 = juego original, 1 = DLSS 5 completo.", "Efecto"));
        sw.Opciones.Add(O("Color", "Fuerza del color", "numero", sn + "ColourStrength", "1", null, 0, 1, 0.05, 2, "0 = colores del juego, solo cambia la luz.", "Efecto"));
        sw.Opciones.Add(O("Intensidad", "Intensidad", "numero", sn + "Intensity", "1", null, 0, 2, 0.05, 2, null, "Efecto"));
        sw.Opciones.Add(O("Preset", "Preset", "lista", sn + "Preset", "", "Por defecto=;Preset 1=1;Preset 2=2;Preset 3=3", ayuda: "Se aplica al reiniciar el juego.", grupo: "Efecto"));
        sw.Opciones.Add(O("Estilo", "Estilo", "lista", sn + "Style", "", "Por defecto=;Natural=0;Cinemático=1", grupo: "Efecto"));
        sw.Opciones.Add(O("Estructura", "Estructura local", "numero", sn + "LocalStructure", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        sw.Opciones.Add(O("Tono", "Tono local", "numero", sn + "LocalTone", "", null, 0, 2, 0.05, 2, null, "Detalle"));
        sw.Opciones.Add(O("Piel", "Estructura de la piel", "numero", sn + "SkinStructure", "", null, 0, 2, 0.05, 2, "Vacío = igual que la estructura local.", "Detalle"));
        sw.Opciones.Add(O("Mascara", "Máscara automática (protege la interfaz)", "bool", sn + "AutoMask", "1", grupo: "Detalle"));
        sw.Opciones.Add(O("Escala", "Escala de trabajo", "lista", sn + "WorkingScale", "", "Completa=;75 %=0.75;50 %=0.5", ayuda: "Más baja = más FPS y algo menos de detalle.", grupo: "Rendimiento"));
        sw.Opciones.Add(O("Dx12", "Reescalado en DX12", "lista", si + "Upscalers|Dx12Upscaler", "dlss", "DLSS=dlss;FSR=ffx;XeSS=xess", ayuda: "OptiScaler cambia el reescalado del juego por este. DLSS va mejor en NVIDIA.", grupo: "Reescalado"));
        l.Add(sw);

        // ---------- DLSS 5 con OptiScaler F5 (janblade): también en juegos SIN DLSS, FSR ni XeSS ----------
        Tec f5 = new Tec
        {
            Id = "dlss5f5", Nombre = "DLSS 5 · OptiScaler sin DLSS", Corto = "F5", Color = "#B6F04A", Excluye = "dlss5swapper;dlss5;dlss5opti;reflex2;dlss5optinuevo",
            Desc = "DLSS 5 para juegos que no tienen DLSS, FSR ni XeSS, con OptiScaler F5 (janblade): saca el movimiento de la propia imagen (Optical F5Low) y le pasa DLSS 5. Juegos de 64 bits DX11, DX12 y Vulkan. Mejor en ventana sin bordes. En el juego, Insert abre OptiScaler.",
            Aviso = "Usa tu carpeta de DLSS 5 (por ejemplo Descargas\\dlss5 con v0.1.42-Optiscaler-F5 y las carpetas RTX 20-30 / RTX 40 / RTX 50): NVIDIA MANAGER coge solo el nvngx_dlssnr.dll de tu gráfica. No se descarga porque DLSS 5 no se puede repartir. Nunca en juegos online.",
        };
        string pf = "OptiScaler.ini";
        Func<string, string, string, Archivo> B = (nombre, entrada, destino) => new Archivo { Nombre = nombre, Origen = "paquete", Buscar = pf, Asset = "f5", Entrada = entrada, Destino = destino, Ayuda = "Deja la carpeta de OptiScaler F5 (v0.1.42-Optiscaler-F5) en Descargas o en el Escritorio, por ejemplo en Descargas\\dlss5." };
        Archivo fd = B("dxgi.dll", "OptiScaler.dll", ""); fd.NombresAlt = "winmm.dll;version.dll"; f5.Archivos.Add(fd);
        f5.Archivos.Add(B("OptiScaler.ini", "OptiScaler.ini", ""));
        f5.Archivos.Add(B("nvngx.dll_dlssnr.dll", "nvngx.dll_dlssnr.dll", ""));
        f5.Archivos.Add(B("*", "OptiScaler/plugins/f5low.dll", "OptiScaler"));   // marca: se copia toda la carpeta OptiScaler
        f5.Archivos.Add(new Archivo { Nombre = "nvngx_dlssnr.dll", Origen = "gpu", Buscar = "nvngx_dlssnr.dll", Asset = "50=RTX 50;4090=RTX 4090;40=4060;30=20-30;20=20-30", Ayuda = "Falta el nvngx_dlssnr.dll de tu gráfica: deja las carpetas «RTX 50», «RTX 40» o «RTX 20-30» con su nvngx_dlssnr.dll en Descargas (por ejemplo en Descargas\\dlss5)." });
        string fi = "ini:OptiScaler.ini|", fn = fi + "DlssNr|";
        f5.Opciones.Add(O("SinReShade", "Sin ReShade", "bool", "", "1", ayuda: "Si el juego tiene ReShade, se aparta mientras esté puesto y vuelve al apagarlo.", grupo: "General"));
        f5.Opciones.Add(O("Api", "API del juego", "lista", "", "dx", "DirectX 12 / 11=dx;Vulkan=vk", ayuda: "Vulkan pone OptiScaler como winmm.dll. Para cambiarlo, apaga y enciende.", grupo: "General"));
        f5.Opciones.Add(O("TeclaMenu", "Tecla que abre el menú de OptiScaler", "lista", fi + "Menu|ShortcutKey", "0x2D", TeclasOpti, ayuda: "Pulsa esa tecla dentro del juego para ver y cambiar los ajustes.", grupo: "General"));
        f5.Opciones.Add(O("Enabled", "DLSS 5 encendido", "bool", fn + "Enabled", "1", grupo: "Efecto"));
        f5.Opciones.Add(O("Log", "Registro", "fijo", fi + "Log|LogToFile", "true"));
        f5.Opciones.Add(O("LogNivel", "Registro: nivel", "fijo", fi + "Log|LogLevel", "2"));
        f5.Opciones.Add(O("ModoF5", "Modo", "lista", "inimulti:OptiScaler.ini", "nr",
            "Solo DLSS 5=nr;DLSS 5 + generación de fotogramas=fg",
            ayuda: "«Solo DLSS 5» gasta menos. Con generación de fotogramas usa XeSS FG en los núcleos tensor (reinicia el juego al cambiarlo).", grupo: "Efecto"));
        f5.Opciones.Add(O("Fuerza", "Fuerza del efecto", "numero", fn + "TransferStrength", "1", null, 0, 1.5, 0.05, 2, "0 = juego original, 1 = DLSS 5 completo.", "Efecto"));
        f5.Opciones.Add(O("Color", "Fuerza del color", "numero", fn + "ColourStrength", "1", null, 0, 1, 0.05, 2, "0 = colores del juego, solo cambia la luz.", "Efecto"));
        f5.Opciones.Add(O("Intensidad", "Intensidad", "numero", fn + "Intensity", "1", null, 0, 2, 0.05, 2, null, "Efecto"));
        f5.Opciones.Add(O("Pasadas", "Pasadas", "lista", fn + "Passes", "1", "1 (normal)=1;2=2;3=3", ayuda: "Cada pasada cuesta lo mismo que la primera.", grupo: "Rendimiento"));
        f5.Opciones.Add(O("Escala", "Escala de trabajo", "lista", fn + "WorkingScale", "", "Completa=;75 %=0.75;50 %=0.5", ayuda: "Más baja = más FPS. En RTX 20/30 prueba 50 %.", grupo: "Rendimiento"));
        f5.Opciones.Add(O("Profundidad", "Usar la profundidad del juego", "bool", fn + "NativeDepthFinder", "1", ayuda: "Si ves manchas negras, apágalo.", grupo: "Rendimiento"));
        l.Add(f5);

        // ---------- Multi Frame Generation (perfil del driver NVIDIA) ----------
        Tec m = new Tec
        {
            Id = "mfg", Nombre = "Multi Frame Generation", Corto = "MFG", Color = "#3CB4FF",
            Desc = "Fuerza la generación de fotogramas múltiple de DLSS 4 (hasta 6x) y la última versión de DLSS en el perfil del driver NVIDIA para este juego, como la sustitución de la app de NVIDIA. No toca los archivos del juego. Para juegos sin Frame Generation, activa Smooth Motion.",
            Aviso = "Necesita una RTX 40/50 y un driver reciente. MFG 3x/4x es de las RTX 50; 5x/6x solo con drivers que lo admitan.",
        };
        m.Opciones.Add(O("FgDll", "DLSS Frame Generation: última versión", "fijo", "drs:0x10E41E03", "1"));
        m.Opciones.Add(O("SrDll", "DLSS Super Resolution: última versión", "bool", "drs:0x10E41E01", "1", grupo: "DLSS"));
        m.Opciones.Add(O("Modo", "Modo", "lista", "drs:0x10308298", "2", "Fijo=2;Dinámico=4", ayuda: "Dinámico sube o baja el multiplicador para llegar a tu objetivo de FPS.", grupo: "Generación"));
        m.Opciones.Add(O("Mult", "Multiplicador fijo", "lista", "drs:0x104D6667", "3", "2x=1;3x=2;4x=3;5x=4;6x=5", grupo: "Generación"));
        m.Opciones.Add(O("MultDin", "Máximo dinámico", "lista", "drs:0x10562D0F", "3", "Hasta 2x=1;Hasta 3x=2;Hasta 4x=3;Hasta 5x=4;Hasta 6x=5", grupo: "Generación"));
        m.Opciones.Add(O("Objetivo", "FPS objetivo (dinámico)", "lista", "drs:0x10CF4125", "16777216", "Refresco máx.=16777216;60=60;90=90;120=120;144=144;165=165;240=240", grupo: "Generación"));
        m.Opciones.Add(O("Preset", "Preset de DLSS", "lista", "drs:0x10E41DF3", "", "Sin tocar=;Recomendado=16777215;K (Transformer)=11;L (Transformer 2)=12;M (Transformer 2)=13", grupo: "DLSS"));
        m.Opciones.Add(O("Calidad", "Calidad de DLSS", "lista", "drs:0x10AFB768", "", "Sin tocar=;DLAA=4;Calidad=2;Equilibrado=1;Rendimiento=0;Ultra rendimiento=5", grupo: "DLSS"));
        m.Opciones.Add(O("Smooth", "Smooth Motion (juegos sin FG)", "bool", "drs:0xB0D384C0", "0", ayuda: "Generación de fotogramas del driver para juegos DX11/DX12/Vulkan que no tienen DLSS FG.", grupo: "Smooth Motion"));
        m.Opciones.Add(O("SmoothApis", "APIs de Smooth Motion", "fijo", "drs:0xB0CC0875", "7"));
        l.Add(m);
        int i5 = l.FindIndex(x => x.Id == "dlss5"), io = l.FindIndex(x => x.Id == "dlss5opti");
        if (i5 >= 0 && io > i5) { Tec ot = l[io]; l.RemoveAt(io); l.Insert(i5, ot); }
        i5 = l.FindIndex(x => x.Id == "dlss5"); int if5 = l.FindIndex(x => x.Id == "dlss5f5");
        if (i5 >= 0 && if5 > i5) { Tec ft = l[if5]; l.RemoveAt(if5); l.Insert(i5, ft); }
        i5 = l.FindIndex(x => x.Id == "dlss5"); int ion = l.FindIndex(x => x.Id == "dlss5optinuevo");
        if (i5 >= 0 && ion > i5) { Tec nt = l[ion]; l.RemoveAt(ion); l.Insert(i5, nt); }
        return l;
    }
}

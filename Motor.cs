// NVIDIA MANAGER - motor: descargas comprobadas, ReShade, instalación con copia de seguridad, perfil del driver NVIDIA,
// detección de juegos, portadas, GitHub (catálogo del administrador) y actualización automática.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

static class Red
{
    static Red()
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
        ServicePointManager.DefaultConnectionLimit = 8;
    }

    public static HttpWebRequest Req(string url, string metodo = "GET", string token = null)
    {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
        r.Method = metodo;
        r.UserAgent = "NvidiaManager/" + App.Version;
        r.Timeout = 30000; r.ReadWriteTimeout = 60000;
        r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        if (url.Contains("api.github.com")) r.Accept = "application/vnd.github+json";
        if (token != null && (url.Contains("api.github.com") || url.Contains("uploads.github.com"))) r.Headers["Authorization"] = "Bearer " + token;
        return r;
    }

    public static string Texto(string url, string token = null)
    {
        using (WebResponse w = Req(url, "GET", token).GetResponse())
        using (StreamReader sr = new StreamReader(w.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
    }

    public static Dictionary<string, object> JsonObj(string url, string token = null)
    {
        return App.Json().Deserialize<Dictionary<string, object>>(Texto(url, token));
    }

    public static string Enviar(string url, string metodo, string token, byte[] cuerpo, string tipo = "application/json")
    {
        HttpWebRequest r = Req(url, metodo, token);
        r.Timeout = 300000; r.ReadWriteTimeout = 300000;
        if (cuerpo != null)
        {
            r.ContentType = tipo; r.ContentLength = cuerpo.Length;
            using (Stream s = r.GetRequestStream()) s.Write(cuerpo, 0, cuerpo.Length);
        }
        try
        {
            using (WebResponse w = r.GetResponse())
            using (StreamReader sr = new StreamReader(w.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
        }
        catch (WebException e)
        {
            string det = "";
            try { if (e.Response != null) using (StreamReader sr = new StreamReader(e.Response.GetResponseStream())) det = sr.ReadToEnd(); } catch { }
            throw new Exception(e.Message + " " + (det.Length > 300 ? det.Substring(0, 300) : det));
        }
    }

    // Descarga a un archivo temporal y lo mueve al final solo si el SHA-256 coincide.
    public static void Bajar(string url, string destino, string sha, Action<float> prog)
    {
        string tmp = destino + ".part";
        HttpWebRequest r = Req(url);
        r.Timeout = 60000;
        using (WebResponse w = r.GetResponse())
        using (Stream s = w.GetResponseStream())
        using (FileStream f = File.Create(tmp))
        {
            long total = w.ContentLength, hecho = 0; byte[] buf = new byte[81920]; int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                f.Write(buf, 0, n); hecho += n;
                if (prog != null && total > 0) prog((float)hecho / total);
            }
        }
        string h = Sha256(tmp);
        if (!string.IsNullOrEmpty(sha) && !h.Equals(sha, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(tmp);
            throw new Exception("El archivo descargado no coincide con su SHA-256 (" + Path.GetFileName(destino) + "). No se ha instalado nada.");
        }
        if (File.Exists(destino)) File.Delete(destino);
        File.Move(tmp, destino);
    }

    public static string Sha256(string archivo)
    {
        using (SHA256 s = SHA256.Create())
        using (FileStream f = File.OpenRead(archivo))
            return BitConverter.ToString(s.ComputeHash(f)).Replace("-", "");
    }
}

static class GitHubRel
{
    static readonly Dictionary<string, Dictionary<string, object>> cache = new Dictionary<string, Dictionary<string, object>>();

    public static Dictionary<string, object> Release(string repo, string tag)
    {
        string k = repo + "@" + (tag ?? "latest");
        lock (cache)
        {
            Dictionary<string, object> d;
            if (cache.TryGetValue(k, out d)) return d;
        }
        string url = "https://api.github.com/repos/" + repo + "/releases/" + (string.IsNullOrEmpty(tag) ? "latest" : "tags/" + tag);
        Dictionary<string, object> r = Red.JsonObj(url, GitHub.TokenSiHay());
        lock (cache) cache[k] = r;
        return r;
    }

    // Devuelve (url, sha) del asset; el SHA-256 lo da GitHub (campo digest).
    public static string[] Asset(string repo, string tag, string nombre)
    {
        Dictionary<string, object> r = Release(repo, tag);
        foreach (object o in (System.Collections.ArrayList)r["assets"])
        {
            Dictionary<string, object> a = (Dictionary<string, object>)o;
            if (!string.Equals((string)a["name"], nombre, StringComparison.OrdinalIgnoreCase)) continue;
            object dg; string sha = a.TryGetValue("digest", out dg) && dg is string ? ((string)dg).Replace("sha256:", "") : null;
            return new[] { (string)a["browser_download_url"], sha, Convert.ToString(r["tag_name"]) };
        }
        throw new Exception("No encuentro " + nombre + " en la release de " + repo + ".");
    }
}

// ---------- Buscar archivos que ya están en el PC ----------
static class Locales
{
    public static List<string> Raices()
    {
        List<string> r = new List<string>();
        string c = Datos.A("CarpetaArchivos", "");
        if (c.Length > 0) r.Add(c);
        string esc = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        r.Add(Path.Combine(esc, "Dlls5"));
        r.Add(Path.Combine(esc, "DLSS5"));
        r.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\DLSS 5 MANAGER"));
        r.Add(Path.Combine(user, "Downloads"));
        r.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"dlss5-swapper\components"));   // (1.0.11) el OptiScaler de DLSS 5 Swapper
        r.Add(esc);
        r.Add(App.MisArchivos);
        r.Add(Paquetes);
        return r.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string Buscar(string nombre, string steamRel)
    {
        if (!string.IsNullOrEmpty(steamRel))
            foreach (string lib in Detector.SteamLibs())
            {
                string p = Path.Combine(lib, "steamapps", "common", steamRel);
                if (File.Exists(p)) return p;
            }
        // Si hay varias copias (Escritorio, Descargas…), se usa la más nueva: así nunca se pone una versión vieja.
        List<string> todas = new List<string>();
        foreach (string raiz in Raices()) BuscarTodas(raiz, nombre, 0, todas);
        return todas.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(f => Nueva(f)).FirstOrDefault();
    }

    public static string Paquetes { get { string d = Path.Combine(App.Cache, "paquetes"); Directory.CreateDirectory(d); return d; } }
    static Dictionary<string, Tuple<string, DateTime>> paqCache = new Dictionary<string, Tuple<string, DateTime>>();

    // Carpeta de un paquete (la que contiene el archivo «marca»). Si solo está comprimido (.rar, .zip, .7z con
    // «clave» en el nombre) en Descargas o el Escritorio, se descomprime una vez con el tar de Windows.
    public static string Paquete(string marca, string clave, IEnumerable<string> requeridos, Action<string, float> prog)
    {
        string k = marca + "|" + clave;
        Tuple<string, DateTime> c;
        if (paqCache.TryGetValue(k, out c) && (DateTime.Now - c.Item2).TotalMinutes < 2 && File.Exists(Path.Combine(c.Item1, marca))) return c.Item1;
        List<string> req = (requeridos ?? new string[0]).ToList();
        // Solo vale una copia del paquete que traiga todos los archivos (puede haber otros paquetes parecidos).
        Func<string> buscar = () =>
        {
            List<string> todas = new List<string>();
            foreach (string raiz in Raices()) BuscarTodas(raiz, marca, 0, todas);
            return todas.Distinct(StringComparer.OrdinalIgnoreCase).Where(f => req.All(e => File.Exists(Path.Combine(Path.GetDirectoryName(f), e.Replace('/', '\\')))))
                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        };
        string p = buscar();
        if (p == null && !string.IsNullOrEmpty(clave))
        {
            string tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
            foreach (string raiz in Raices())
            {
                if (raiz.Equals(Paquetes, StringComparison.OrdinalIgnoreCase)) continue;
                string[] arch;
                try { arch = Directory.GetFiles(raiz).Where(f => new[] { ".rar", ".zip", ".7z" }.Contains(Path.GetExtension(f).ToLowerInvariant()) && Path.GetFileName(f).IndexOf(clave, StringComparison.OrdinalIgnoreCase) >= 0 && Path.GetFileName(f).IndexOf("opti", StringComparison.OrdinalIgnoreCase) >= 0).OrderByDescending(File.GetLastWriteTimeUtc).ToArray(); }
                catch { continue; }
                foreach (string a in arch)
                {
                    if (!File.Exists(tar)) throw new Exception("Windows no tiene tar.exe para descomprimir " + Path.GetFileName(a) + ". Descomprímelo tú en Descargas.");
                    string sal = Path.Combine(Paquetes, Path.GetFileNameWithoutExtension(a));
                    Directory.CreateDirectory(sal);
                    if (prog != null) prog("Descomprimiendo " + Path.GetFileName(a) + " (solo la primera vez)", 0.05f);
                    ProcessStartInfo si = new ProcessStartInfo(tar, "-xf \"" + a + "\" -C \"" + sal + "\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
                    using (Process pr = Process.Start(si))
                    {
                        string err = pr.StandardError.ReadToEnd();
                        pr.WaitForExit();
                        if (pr.ExitCode != 0) App.Log("tar " + a + ": " + err);
                    }
                    p = buscar();
                    if (p != null) break;
                }
                if (p != null) break;
            }
        }
        if (p == null) return null;
        string dir = Path.GetDirectoryName(p);
        paqCache[k] = Tuple.Create(dir, DateTime.Now);
        return dir;
    }

    static string gpuClase;
    // «50», «4090», «40», «30», «20» o «» según la gráfica NVIDIA (nombre del registro de Windows).
    public static string GpuClase()
    {
        if (gpuClase != null) return gpuClase;
        gpuClase = "";
        try
        {
            using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                foreach (string s in cls.GetSubKeyNames())
                    try
                    {
                        using (RegistryKey k = cls.OpenSubKey(s))
                        {
                            string n = k == null ? null : k.GetValue("DriverDesc") as string;
                            System.Text.RegularExpressions.Match mm = System.Text.RegularExpressions.Regex.Match(n ?? "", @"RTX\s*(?:PRO\s*)?(\d{2})(\d{2})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            if (!mm.Success) continue;
                            string serie = mm.Groups[1].Value;
                            gpuClase = serie == "40" && mm.Groups[2].Value == "90" ? "4090" : serie;
                            break;
                        }
                    }
                    catch { }
        }
        catch { }
        return gpuClase;
    }

    // Busca «nombre» en carpetas por gráfica (p. ej. «RTX 50», «RTX 4090», «RTX 20-30») y elige la de esta gráfica.
    public static string PorGpu(string nombre, string mapa)
    {
        string clase = GpuClase();
        string carpeta = null;
        foreach (string p in (mapa ?? "").Split(';'))
        {
            int i = p.IndexOf('=');
            if (i > 0 && p.Substring(0, i).Trim() == clase) { carpeta = p.Substring(i + 1).Trim(); break; }
        }
        if (carpeta == null) return null;
        List<string> todas = new List<string>();
        foreach (string raiz in Raices()) BuscarHondo(raiz, nombre, 0, 5, todas);
        return todas.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f => Path.GetDirectoryName(f).Split('\\').Any(d => d.IndexOf(carpeta, StringComparison.OrdinalIgnoreCase) >= 0))
            // Mejor la carpeta que se llama justo así («RTX 50») que una que solo lo lleva en el nombre de más arriba.
            .OrderByDescending(f => Path.GetFileName(Path.GetDirectoryName(f)).Equals(carpeta, StringComparison.OrdinalIgnoreCase) ? 2 : Path.GetFileName(Path.GetDirectoryName(f)).IndexOf(carpeta, StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0)
            .ThenByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    static void BuscarHondo(string dir, string nombre, int prof, int max, List<string> r)
    {
        try
        {
            string p = Path.Combine(dir, nombre);
            if (File.Exists(p)) r.Add(p);
            if (prof >= max || r.Count > 40) return;
            foreach (string d in Directory.GetDirectories(dir))
            {
                string n = Path.GetFileName(d);
                if (n.StartsWith(".") || n.Equals("node_modules", StringComparison.OrdinalIgnoreCase) || n.StartsWith("streamline-sdk", StringComparison.OrdinalIgnoreCase)) continue;
                BuscarHondo(d, nombre, prof + 1, max, r);
            }
        }
        catch { }
    }

    static int rtx50 = -1;
    // ¿La gráfica NVIDIA es una RTX 50? (se mira el nombre en el registro de Windows)
    public static bool EsRtx50()
    {
        if (rtx50 >= 0) return rtx50 == 1;
        rtx50 = 0;
        try
        {
            using (RegistryKey cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                foreach (string s in cls.GetSubKeyNames())
                    try
                    {
                        using (RegistryKey k = cls.OpenSubKey(s))
                        {
                            string n = k == null ? null : k.GetValue("DriverDesc") as string;
                            if (n != null && System.Text.RegularExpressions.Regex.IsMatch(n, @"RTX\s*(PRO\s*)?50\d\d|RTX\s*PRO\s*\d+\s*Blackwell", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) { rtx50 = 1; break; }
                        }
                    }
                    catch { }
        }
        catch { }
        return rtx50 == 1;
    }

    // Para comparar versiones de un archivo: la versión que lleva dentro y, si no tiene, la fecha.
    public static Tuple<Version, DateTime> Nueva(string f)
    {
        Version v = new Version(0, 0);
        try { FileVersionInfo fv = FileVersionInfo.GetVersionInfo(f); Version.TryParse((fv.FileVersion ?? "").Split(' ')[0].Replace(',', '.'), out v); if (v == null) v = new Version(0, 0); } catch { }
        DateTime d = DateTime.MinValue; try { d = File.GetLastWriteTimeUtc(f); } catch { }
        return Tuple.Create(v, d);
    }
    public static bool MasNueva(string a, string b)   // ¿a es más nueva que b?
    {
        Tuple<Version, DateTime> x = Nueva(a), y = Nueva(b);
        int c = x.Item1.CompareTo(y.Item1);
        return c != 0 ? c > 0 : x.Item2 > y.Item2;
    }

    static void BuscarTodas(string dir, string nombre, int prof, List<string> r)
    {
        try
        {
            string p = Path.Combine(dir, nombre);
            if (File.Exists(p)) r.Add(p);
            if (prof >= 3 || r.Count > 20) return;
            foreach (string d in Directory.GetDirectories(dir))
            {
                string n = Path.GetFileName(d);
                if (n.StartsWith(".") || n.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) continue;
                BuscarTodas(d, nombre, prof + 1, r);
            }
        }
        catch { }
    }

    static string Buscar(string dir, string nombre, int prof)
    {
        try
        {
            string p = Path.Combine(dir, nombre);
            if (File.Exists(p)) return p;
            if (prof >= 3) return null;
            foreach (string d in Directory.GetDirectories(dir))
            {
                string n = Path.GetFileName(d);
                if (n.StartsWith(".") || n.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) continue;
                string r = Buscar(d, nombre, prof + 1);
                if (r != null) return r;
            }
        }
        catch { }
        return null;
    }

    // (1.0.17) DLSS 5 MANAGER (su LIVE FLOW pasa el modelo de DLSS 5 y MFG por la imagen de la pantalla).
    public static string Dlss5Manager()
    {
        string pf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        foreach (string c in new[] { Path.Combine(pf, "DLSS 5 MANAGER", "DLSS 5 MANAGER.exe"), Path.Combine(dl, "DLSS.5.MANAGER", "DLSS 5 MANAGER.exe"),
                                     Path.Combine(dl, "DLSS 5 MANAGER", "DLSS 5 MANAGER.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "DLSS.5.MANAGER", "DLSS 5 MANAGER.exe") })
            if (File.Exists(c)) return c;
        try
        {
            foreach (string raiz in Raices())
                foreach (string dd in Directory.GetDirectories(raiz, "*DLSS*5*MANAGER*"))
                { string f = Path.Combine(dd, "DLSS 5 MANAGER.exe"); if (File.Exists(f)) return f; }
        }
        catch { }
        return null;
    }

    // (1.0.18) UniShade (OMouta/Unishade): dónde está y su instalador oficial (SHA-256 fijo).
    public static string Unishade()
    {
        string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (string c in new[] { Path.Combine(la, @"Programs\Unishade\Unishade.exe"), Path.Combine(la, @"Unishade\Unishade.exe"),
                                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Unishade\Unishade.exe") })
            if (File.Exists(c)) return c;
        return null;
    }
    const string UsUrl = "https://github.com/OMouta/Unishade/releases/download/v0.6.4/Unishade-Setup-0.6.4.exe";
    const string UsSha = "32e13d4d17a65cac67edbc0dab0081cdf3863d5c0e703338b87f98ef015209e3";
    public static string BajarUnishade()
    {
        string f = Path.Combine(App.Descargas, "Unishade-Setup-0.6.4.exe");
        if (!File.Exists(f) || !Red.Sha256(f).Equals(UsSha, StringComparison.OrdinalIgnoreCase)) Red.Bajar(UsUrl, f, UsSha, null);
        return f;
    }

    // El instalador de ReShade con complementos (ReShade_Setup_x.y.z_Addon.exe) que tengas descargado de reshade.me.
    public static string InstaladorReShade()
    {
        string c = Datos.A("ReShadeSetup", "");
        if (c.Length > 0 && File.Exists(c)) return c;
        string mejor = null, verMejor = "0";
        foreach (string raiz in Raices())
        {
            try
            {
                foreach (string f in Directory.EnumerateFiles(raiz, "ReShade_Setup_*_Addon.exe", SearchOption.TopDirectoryOnly)
                    .Concat(Directory.GetDirectories(raiz).SelectMany(d => { try { return Directory.GetFiles(d, "ReShade_Setup_*_Addon.exe"); } catch { return new string[0]; } })))
                {
                    Match m = Regex.Match(Path.GetFileName(f), @"ReShade_Setup_([\d\.]+)_Addon", RegexOptions.IgnoreCase);
                    string v = m.Success ? m.Groups[1].Value : "0";
                    if (mejor == null || App.CompararVersion(v, verMejor) > 0) { mejor = f; verMejor = v; }
                }
            }
            catch { }
        }
        if (mejor == null)
        {
            // (1.0.15) Los que ya bajó NVIDIA MANAGER
            try
            {
                foreach (string f in Directory.GetFiles(App.Descargas, "ReShade_Setup_*_Addon.exe"))
                {
                    Match m = Regex.Match(Path.GetFileName(f), @"ReShade_Setup_([\d\.]+)_Addon", RegexOptions.IgnoreCase);
                    string v = m.Success ? m.Groups[1].Value : "0";
                    if (mejor == null || App.CompararVersion(v, verMejor) > 0) { mejor = f; verMejor = v; }
                }
            }
            catch { }
        }
        return mejor;
    }

    // (1.0.15) Si no lo tienes, se baja solo el instalador oficial de reshade.me (el de complementos), firmado por ReShade.
    // NVIDIA MANAGER no lo reparte: lo descarga cada uno de su web, igual que si lo bajaras tú.
    static readonly object rsCerrojo = new object();
    public static string BajarReShade()
    {
        lock (rsCerrojo)
        {
            string ya = InstaladorReShade();
            if (ya != null) return ya;
            string web = Red.Texto("https://reshade.me/");
            Match m = Regex.Match(web ?? "", @"/downloads/(ReShade_Setup_([\d\.]+)_Addon\.exe)");
            if (!m.Success) throw new Exception("No encuentro la descarga de ReShade en reshade.me.");
            string dest = Path.Combine(App.Descargas, m.Groups[1].Value);
            Red.Bajar("https://reshade.me" + m.Value, dest, null, null);
            string firma = null;
            try { firma = new System.Security.Cryptography.X509Certificates.X509Certificate(System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(dest)).Subject; } catch { }
            if (firma == null || firma.IndexOf("reshade.me", StringComparison.OrdinalIgnoreCase) < 0)
            {
                try { File.Delete(dest); } catch { }
                throw new Exception("El instalador de ReShade descargado no viene firmado por ReShade; no se usa.");
            }
            App.Log("ReShade descargado de reshade.me: " + m.Groups[1].Value);
            return dest;
        }
    }

    public static bool SdkDxc()
    {
        try
        {
            string b = @"C:\Program Files (x86)\Windows Kits\10\bin";
            return Directory.Exists(b) && Directory.GetDirectories(b).Any(d => File.Exists(Path.Combine(d, @"x64\dxcompiler.dll")));
        }
        catch { return false; }
    }
}

// ---------- ReShade: se saca ReShade64.dll del instalador oficial que tengas (no se reparte) ----------
static class ReShade
{
    public static byte[] Dll64()
    {
        string setup = Locales.InstaladorReShade();
        if (setup == null) try { setup = Locales.BajarReShade(); } catch (Exception ex) { App.Log("ReShade: " + ex.Message); }
        if (setup == null) throw new Exception("Falta ReShade. Descarga «ReShade with full add-on support» de reshade.me y déjalo en Descargas (o elígelo en Ajustes).");
        byte[] b = File.ReadAllBytes(setup);
        int e = -1;
        for (int i = b.Length - 22; i >= Math.Max(0, b.Length - 70000); i--)
            if (b[i] == 0x50 && b[i + 1] == 0x4B && b[i + 2] == 5 && b[i + 3] == 6) { e = i; break; }
        if (e < 0) throw new Exception("El instalador de ReShade no es válido: " + Path.GetFileName(setup));
        long cdSize = BitConverter.ToUInt32(b, e + 12), cdOff = BitConverter.ToUInt32(b, e + 16);
        int cl = BitConverter.ToUInt16(b, e + 20);
        long bas = e - cdSize - cdOff;
        using (MemoryStream ms = new MemoryStream(b, (int)bas, (int)(e + 22 + cl - bas)))
        using (ZipArchive z = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            ZipArchiveEntry en = z.GetEntry("ReShade64.dll");
            if (en == null) throw new Exception("El instalador de ReShade no trae ReShade64.dll.");
            using (Stream s = en.Open()) using (MemoryStream o = new MemoryStream()) { s.CopyTo(o); return o.ToArray(); }
        }
    }

    public static bool EsReShade(string dll)
    {
        try
        {
            if (!File.Exists(dll)) return false;
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(dll);
            return (v.ProductName ?? "").IndexOf("ReShade", StringComparison.OrdinalIgnoreCase) >= 0 || (v.FileDescription ?? "").IndexOf("ReShade", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch { return false; }
    }
}

// ---------- .ini sencillo (conserva el resto del archivo tal cual) ----------
static class Ini
{
    public static void Escribir(string archivo, string seccion, string clave, string valor)
    {
        List<string> l = File.Exists(archivo) ? File.ReadAllLines(archivo).ToList() : new List<string>();
        int ini = -1, fin = l.Count;
        for (int i = 0; i < l.Count; i++)
        {
            string t = l[i].Trim();
            if (t.StartsWith("[") && t.EndsWith("]"))
            {
                if (ini >= 0) { fin = i; break; }
                if (t.Substring(1, t.Length - 2).Equals(seccion, StringComparison.OrdinalIgnoreCase)) ini = i;
            }
        }
        if (ini < 0)
        {
            if (l.Count > 0 && l[l.Count - 1].Trim().Length > 0) l.Add("");
            l.Add("[" + seccion + "]"); l.Add(clave + "=" + valor);
        }
        else
        {
            int pos = -1;
            for (int i = ini + 1; i < fin; i++)
            {
                int k = l[i].IndexOf('=');
                if (k > 0 && l[i].Substring(0, k).Trim().Equals(clave, StringComparison.OrdinalIgnoreCase)) { pos = i; break; }
            }
            if (pos >= 0) l[pos] = clave + "=" + valor;
            else
            {
                int ins = fin; while (ins > ini + 1 && l[ins - 1].Trim().Length == 0) ins--;
                l.Insert(ins, clave + "=" + valor);
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(archivo));
        File.WriteAllLines(archivo, l);
    }

    public static void Quitar(string archivo, string seccion, string clave)
    {
        if (!File.Exists(archivo)) return;
        List<string> l = File.ReadAllLines(archivo).ToList();
        bool dentro = false;
        for (int i = 0; i < l.Count; i++)
        {
            string t = l[i].Trim();
            if (t.StartsWith("[") && t.EndsWith("]")) { dentro = t.Substring(1, t.Length - 2).Equals(seccion, StringComparison.OrdinalIgnoreCase); continue; }
            int k = l[i].IndexOf('=');
            if (dentro && k > 0 && l[i].Substring(0, k).Trim().Equals(clave, StringComparison.OrdinalIgnoreCase)) { l.RemoveAt(i); i--; }
        }
        File.WriteAllLines(archivo, l);
    }
}

// ---------- Perfil del driver NVIDIA (NVAPI DRS), igual que hacen la app de NVIDIA y Profile Inspector ----------
static class Drs
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string f);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr m, string n);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr QI(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int F0();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FSesP(ref IntPtr h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FSes(IntPtr h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FFindApp(IntPtr s, [MarshalAs(UnmanagedType.LPWStr)] string app, ref IntPtr prof, byte[] appInfo);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FFindProf(IntPtr s, [MarshalAs(UnmanagedType.LPWStr)] string name, ref IntPtr prof);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FCreateProf(IntPtr s, byte[] info, ref IntPtr prof);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FCreateApp(IntPtr s, IntPtr prof, byte[] app);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FSet(IntPtr s, IntPtr prof, byte[] setting, uint x, uint y);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FDel(IntPtr s, IntPtr prof, uint id);

    static QI qi; static bool listo;
    static readonly object l = new object();

    static T Fn<T>(uint id, uint alt = 0) where T : class
    {
        IntPtr p = qi(id);
        if (p == IntPtr.Zero && alt != 0) p = qi(alt);
        if (p == IntPtr.Zero) throw new Exception("El driver NVIDIA no tiene la función 0x" + id.ToString("X8") + ".");
        return Marshal.GetDelegateForFunctionPointer(p, typeof(T)) as T;
    }

    public static bool Disponible
    {
        get
        {
            lock (l)
            {
                if (listo) return true;
                try
                {
                    IntPtr lib = LoadLibrary("nvapi64.dll");
                    if (lib == IntPtr.Zero) return false;
                    IntPtr q = GetProcAddress(lib, "nvapi_QueryInterface");
                    if (q == IntPtr.Zero) return false;
                    qi = (QI)Marshal.GetDelegateForFunctionPointer(q, typeof(QI));
                    listo = Fn<F0>(0x0150E828)() == 0;
                }
                catch { listo = false; }
                return listo;
            }
        }
    }

    const int SetSize = 12320, AppSize = 20492, ProfSize = 4116;

    static void Str(byte[] b, int off, string s)
    {
        byte[] u = Encoding.Unicode.GetBytes(s ?? "");
        Array.Copy(u, 0, b, off, Math.Min(u.Length, 4094));
    }
    static void U32(byte[] b, int off, uint v) { BitConverter.GetBytes(v).CopyTo(b, off); }

    static void Sesion(Action<IntPtr> a)
    {
        if (!Disponible) throw new Exception("No hay driver NVIDIA (nvapi64.dll). MFG necesita una gráfica NVIDIA RTX.");
        lock (l)
        {
            IntPtr s = IntPtr.Zero;
            int st = Fn<FSesP>(0x0694D52E)(ref s);
            if (st != 0) throw new Exception("NVAPI no abre la sesión (" + st + ").");
            try
            {
                st = Fn<FSes>(0x375DBD6B)(s);
                if (st != 0) throw new Exception("NVAPI no carga los perfiles (" + st + ").");
                a(s);
            }
            finally { Fn<FSes>(0xDAD9CFF8)(s); }
        }
    }

    static IntPtr Perfil(IntPtr s, string exe, string nombre, bool crear)
    {
        string app = Path.GetFileName(exe).ToLowerInvariant();
        IntPtr p = IntPtr.Zero;
        byte[] info = new byte[AppSize];
        U32(info, 0, (uint)(AppSize | (4 << 16)));
        int st = Fn<FFindApp>(0xEEE566B2)(s, app, ref p, info);
        if (st == 0 && p != IntPtr.Zero) return p;
        if (!crear) return IntPtr.Zero;
        string pn = "NVIDIA MANAGER - " + (nombre ?? app);
        st = Fn<FFindProf>(0x7E4A9A0B)(s, pn, ref p);
        if (st != 0 || p == IntPtr.Zero)
        {
            byte[] prof = new byte[ProfSize];
            U32(prof, 0, (uint)(ProfSize | (1 << 16)));
            Str(prof, 4, pn);
            U32(prof, 4100, 1); // geforce
            st = Fn<FCreateProf>(0xCC176068)(s, prof, ref p);
            if (st != 0) throw new Exception("NVAPI no crea el perfil (" + st + ").");
        }
        byte[] a = new byte[AppSize];
        U32(a, 0, (uint)(AppSize | (4 << 16)));
        Str(a, 8, app); Str(a, 4104, nombre ?? app);
        st = Fn<FCreateApp>(0x4347A9DE)(s, p, a);
        if (st != 0) throw new Exception("NVAPI no añade " + app + " al perfil (" + st + ").");
        return p;
    }

    public static void Poner(string exe, string nombre, Dictionary<uint, uint> valores)
    {
        Sesion(s =>
        {
            IntPtr p = Perfil(s, exe, nombre, true);
            FSet set = Fn<FSet>(0x8A2CF5F5, 0x577DD202);
            foreach (KeyValuePair<uint, uint> kv in valores)
            {
                byte[] b = new byte[SetSize];
                U32(b, 0, (uint)(SetSize | (1 << 16)));
                U32(b, 4100, kv.Key);
                U32(b, 4104, 0); // DWORD
                U32(b, 8220, kv.Value);
                int st = set(s, p, b, 0, 0);
                if (st != 0) App.Log("NVAPI SetSetting 0x" + kv.Key.ToString("X8") + " = " + kv.Value + " -> " + st);
            }
            int sv = Fn<FSes>(0xFCBC7E14)(s);
            if (sv != 0) throw new Exception("NVAPI no guarda los perfiles (" + sv + "). Prueba a abrir NVIDIA MANAGER como administrador.");
        });
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FProfInfo(IntPtr s, IntPtr prof, byte[] info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FDelProf(IntPtr s, IntPtr prof);

    // Quita los ajustes; si el perfil lo creó NVIDIA MANAGER y ya no queda nada nuestro, se borra entero.
    public static void Quitar(string exe, IEnumerable<uint> ids, bool borrarPerfilPropio = false)
    {
        Sesion(s =>
        {
            IntPtr p = Perfil(s, exe, null, false);
            if (p == IntPtr.Zero) return;
            FDel del = Fn<FDel>(0xD20D29DF, 0xE4A26362);
            foreach (uint id in ids) del(s, p, id);
            if (borrarPerfilPropio)
            {
                byte[] info = new byte[ProfSize];
                U32(info, 0, (uint)(ProfSize | (1 << 16)));
                if (Fn<FProfInfo>(0x61CD6FD6)(s, p, info) == 0)
                {
                    string n = Encoding.Unicode.GetString(info, 4, 4096).TrimEnd((char)0);
                    int z = n.IndexOf((char)0); if (z >= 0) n = n.Substring(0, z);
                    if (n.StartsWith("NVIDIA MANAGER - ")) Fn<FDelProf>(0x17093206)(s, p);
                }
            }
            Fn<FSes>(0xFCBC7E14)(s);
        });
    }

    public static bool Tiene(string exe, uint id, out uint valor)
    {
        uint v = 0; bool r = false;
        Sesion(s =>
        {
            IntPtr p = Perfil(s, exe, null, false);
            if (p == IntPtr.Zero) return;
            byte[] b = new byte[SetSize];
            U32(b, 0, (uint)(SetSize | (1 << 16)));
            uint x = 0;
            if (Fn<FGet>(0xEA99498D, 0x73BF8338)(s, p, id, b, ref x) == 0) { v = BitConverter.ToUInt32(b, 8220); r = true; }
        });
        valor = v; return r;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int FGet(IntPtr s, IntPtr prof, uint id, byte[] setting, ref uint x);
}

// ---------- Instalar y quitar ----------
static class Instalador
{
    const string Bak = ".vicefx-bak";

    static string Ext(string ruta) { return ruta; }

    public static bool EsX64(string exe)
    {
        try
        {
            using (FileStream f = File.OpenRead(exe))
            using (BinaryReader r = new BinaryReader(f))
            {
                f.Seek(0x3C, SeekOrigin.Begin); int pe = r.ReadInt32();
                f.Seek(pe + 4, SeekOrigin.Begin); ushort m = r.ReadUInt16();
                return m == 0x8664;
            }
        }
        catch { return true; }
    }

    // (1.0.11) Fortnite, Roblox y otros con antitrampas a nivel de núcleo: detectan cualquier archivo metido en el juego
    // (dxgi.dll, ReShade, OptiScaler...) y banean. En ellos NVIDIA MANAGER va en modo seguro: solo lo que va por el
    // perfil del driver NVIDIA (Multi Frame Generation, Smooth Motion, DLSS más nuevo), que no toca nada del juego.
    static readonly string[] ExesBlindados = { "FortniteClient-Win64-Shipping", "FortniteLauncher", "FortniteClient-Win64-Shipping_EAC_EOS",
        "RobloxPlayerBeta", "RobloxPlayerLauncher", "RobloxStudioBeta", "VALORANT", "VALORANT-Win64-Shipping", "cs2", "FC25", "FC26",
        // (1.0.17) Juegos online con antitrampas: en ellos solo sale «Por encima de la pantalla» (nada en sus archivos).
        "RocketLeague", "r5apex", "r5apex_dx12", "cod", "ModernWarfare", "BlackOps6", "Overwatch", "TslGame", "RainbowSix", "RainbowSix_Vulkan",
        "RainbowSixSiege", "destiny2", "Marvel-Win64-Shipping", "MarvelRivals_Launcher", "League of Legends", "dota2", "RustClient",
        "EscapeFromTarkov", "Discovery", "bf6", "BF2042", "NarakaBladepoint", "deadlock", "FC27", "FIFA23", "eFootball", "Spectre-Win64-Shipping",
        "Splitgate-Win64-Shipping", "XDefiant", "TheDivision2", "PioneerGame", "ArcRaiders", "DeltaForceClient-Win64-Shipping", "HuntGame",
        "FragPunk", "Paladins", "Smite2", "Warframe.x64", "WorldOfTanks", "WorldOfWarships64", "wows", "PathOfExile", "PathOfExile_x64",
        "Wow", "FortniteClient-Win64-Shipping_BE", "BlackDesert64", "lostark", "NewWorld", "TheFinals" };
    // Por si el exe se llama distinto: también por el nombre del juego.
    static readonly string[] NombresOnline = { "fortnite", "roblox", "rocket league", "valorant", "counter-strike", "apex legends", "call of duty",
        "warzone", "overwatch", "pubg", "battlegrounds", "rainbow six", "destiny 2", "marvel rivals", "league of legends", "dota 2", "rust",
        "escape from tarkov", "the finals", "battlefield", "naraka", "deadlock", "ea sports fc", "efootball", "splitgate", "xdefiant",
        "the division 2", "arc raiders", "delta force", "hunt: showdown", "fragpunk", "paladins", "smite", "warframe", "world of tanks",
        "world of warships", "path of exile", "world of warcraft", "black desert", "lost ark", "new world", "rocketleague" };
    public static string Blindado(Juego j)
    {
        if (j == null || string.IsNullOrEmpty(j.Exe)) return null;
        string n = Path.GetFileNameWithoutExtension(j.Exe), todo = (j.Nombre + " " + j.Exe).ToLowerInvariant();
        if (todo.Contains("fortnite")) return "Fortnite";
        if (todo.Contains("roblox")) return "Roblox";
        foreach (string o in NombresOnline) if (Regex.IsMatch((j.Nombre ?? "").ToLowerInvariant(), @"(^|[^a-z])" + Regex.Escape(o) + @"([^a-z]|$)")) return j.Nombre;
        foreach (string e in ExesBlindados) if (string.Equals(n, e, StringComparison.OrdinalIgnoreCase)) return j.Nombre;
        return null;
    }
    // Lo que mete archivos en la carpeta del juego (lo que un antitrampas ve). Lo del driver no.
    public static bool TocaArchivos(Tec t) { return t != null && (t.ReShade || t.Archivos.Count > 0); }

    public static string Antitrampas(Juego j)
    {
        try
        {
            string c = j.Carpeta; DirectoryInfo d = new DirectoryInfo(c);
            for (int i = 0; i < 4 && d != null; i++, d = d.Parent)
            {
                foreach (string n in new[] { "EasyAntiCheat", "BattlEye", "EasyAntiCheat_EOS", "Vanguard", "FACEIT", "PunkBuster", "nProtect", "XIGNCODE" })
                    if (Directory.Exists(Path.Combine(d.FullName, n)) || Directory.GetFiles(d.FullName, n + "*.exe").Length > 0) return n;
                if (i >= 2 && d.GetFiles("*.exe").Length > 0) break;
            }
        }
        catch { }
        return null;
    }

    static void Poner(Juego j, EstadoMod m, string destino, Action<string> copiar)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destino));
        if (File.Exists(destino) && !m.Puestos.Contains(destino, StringComparer.OrdinalIgnoreCase) && !OtroMioPuso(j, destino))
        {
            if (!File.Exists(destino + Bak)) { File.Move(destino, destino + Bak); m.Copias.Add(destino); }
            else File.Delete(destino);
        }
        copiar(destino);
        if (!m.Puestos.Contains(destino, StringComparer.OrdinalIgnoreCase)) m.Puestos.Add(destino);
    }

    static bool EsDe(string dll, string producto)
    {
        try { FileVersionInfo v = FileVersionInfo.GetVersionInfo(dll); return (v.ProductName ?? "").IndexOf(producto, StringComparison.OrdinalIgnoreCase) >= 0 || (v.FileDescription ?? "").IndexOf(producto, StringComparison.OrdinalIgnoreCase) >= 0 || (v.OriginalFilename ?? "").IndexOf(producto, StringComparison.OrdinalIgnoreCase) >= 0; }
        catch { return false; }
    }

    static bool OtroMioPuso(Juego j, string ruta)
    {
        return j.Mods.Values.Any(x => x.Puestos.Contains(ruta, StringComparer.OrdinalIgnoreCase));
    }

    // (1.0.15) El modelo de DLSS 5 (nvngx_dlssnr.dll): si no está en tu PC, se baja una vez de GitHub (RankFTW/rhi-repo,
    // dlssnr-310.9.16-nvidia), comprobado con su SHA-256 fijo y la firma de NVIDIA. No se sube a ningún sitio.
    const string NrUrl = "https://github.com/RankFTW/rhi-repo/releases/download/dlssnr-310.9.16-nvidia/nvngx_dlssnr_310.9.16-nvidia.zip";
    const string NrZipSha = "5277355f0578d36f2a25413d8c7ff4c6f9966cea5bad714305f23b20173e09f6";
    const string NrDllSha = "2BC19BC09A7B89DD44F73E2AC0108FCC586E2154BDD0830F242F4F040E28789F";
    static readonly object nrCerrojo = new object();
    public static string BajarDlssNr(Action<string, float> prog)
    {
        lock (nrCerrojo)
        {
            string dir = Path.Combine(App.Descargas, "dlssnr-310.9.16"); Directory.CreateDirectory(dir);
            string dll = Path.Combine(dir, "nvngx_dlssnr.dll");
            if (File.Exists(dll) && Red.Sha256(dll).Equals(NrDllSha, StringComparison.OrdinalIgnoreCase)) return dll;
            string zip = Path.Combine(App.Descargas, "nvngx_dlssnr_310.9.16-nvidia.zip");
            if (!File.Exists(zip) || !Red.Sha256(zip).Equals(NrZipSha, StringComparison.OrdinalIgnoreCase))
                Red.Bajar(NrUrl, zip, NrZipSha, p => { if (prog != null) prog("Descargando el modelo de DLSS 5 (185 MB)", p); });
            using (ZipArchive z = ZipFile.OpenRead(zip))
            {
                ZipArchiveEntry e = z.Entries.FirstOrDefault(x => x.Name.Equals("nvngx_dlssnr.dll", StringComparison.OrdinalIgnoreCase));
                if (e == null) throw new Exception("El paquete del modelo de DLSS 5 no trae nvngx_dlssnr.dll.");
                e.ExtractToFile(dll + ".part", true);
            }
            if (!Red.Sha256(dll + ".part").Equals(NrDllSha, StringComparison.OrdinalIgnoreCase)) { File.Delete(dll + ".part"); throw new Exception("nvngx_dlssnr.dll descargado no es el esperado; no se usa."); }
            if (File.Exists(dll)) File.Delete(dll);
            File.Move(dll + ".part", dll);
            try { File.Delete(zip); } catch { }
            App.Log("Modelo de DLSS 5 descargado (310.9.16)");
            return dll;
        }
    }

    public static string Obtener(Archivo a, Action<string, float> prog, Tec t = null)
    {
        string r = ObtenerLocal(a, prog, t);
        if (r == null && a != null && string.Equals(a.Nombre, "nvngx_dlssnr.dll", StringComparison.OrdinalIgnoreCase))
            r = BajarDlssNr(prog);
        return r;
    }

    static string ObtenerLocal(Archivo a, Action<string, float> prog, Tec t = null)
    {
        switch ((a.Origen ?? "").ToLowerInvariant())
        {
            case "github":
            case "zip":
            {
                string[] asset = GitHubRel.Asset(a.Repo, a.Tag, a.Asset);
                string sha = asset[1] ?? a.Sha;
                if (string.IsNullOrEmpty(sha)) throw new Exception(a.Asset + " no tiene SHA-256 en GitHub; no se instala.");
                if (!string.IsNullOrEmpty(a.Sha) && !a.Sha.Equals(sha, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(a.Tag))
                    throw new Exception("El SHA-256 de " + a.Asset + " no es el esperado.");
                string f = Path.Combine(App.Descargas, sha.Substring(0, 16) + "-" + a.Asset);
                if (!File.Exists(f) || !Red.Sha256(f).Equals(sha, StringComparison.OrdinalIgnoreCase))
                    Red.Bajar(asset[0], f, sha, p => prog("Descargando " + a.Asset, p));
                if (a.Origen.ToLowerInvariant() == "github") return f;
                string sal = Path.Combine(App.Descargas, sha.Substring(0, 16) + "-" + a.Entrada.Replace('/', '_'));
                if (!File.Exists(sal))
                    using (ZipArchive z = ZipFile.OpenRead(f))
                    {
                        ZipArchiveEntry e = z.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals(a.Entrada, StringComparison.OrdinalIgnoreCase));
                        if (e == null) throw new Exception("El zip no trae " + a.Entrada);
                        e.ExtractToFile(sal, true);
                    }
                return sal;
            }
            case "url":
            {
                if (string.IsNullOrEmpty(a.Sha)) throw new Exception(a.Nombre + " no tiene SHA-256; no se instala.");
                if (!a.Url.StartsWith("https://github.com/") && !a.Url.StartsWith("https://objects.githubusercontent.com/"))
                    throw new Exception(a.Nombre + ": solo se descargan archivos de GitHub.");
                string f = Path.Combine(App.Descargas, a.Sha.Substring(0, 16) + "-" + a.Nombre);
                if (!File.Exists(f) || !Red.Sha256(f).Equals(a.Sha, StringComparison.OrdinalIgnoreCase))
                    Red.Bajar(a.Url, f, a.Sha, p => prog("Descargando " + a.Nombre, p));
                return f;
            }
            case "paquete":
            {
                string raiz = Locales.Paquete(a.Buscar, a.Asset, t == null ? null : t.Archivos.Where(x => x.Origen == "paquete" && x.Buscar == a.Buscar && x.Asset == a.Asset).Select(x => x.Entrada), prog);
                if (raiz == null) return null;
                string ent = (!string.IsNullOrEmpty(a.EntradaNo50) && !Locales.EsRtx50()) ? a.EntradaNo50 : a.Entrada;
                string f = Path.GetFullPath(Path.Combine(raiz, ent.Replace('/', '\\')));
                return File.Exists(f) ? f : null;
            }
            case "gpu":
                return Locales.PorGpu(a.Buscar, a.Asset);
            case "mio":
                if (!File.Exists(a.Ruta)) throw new Exception("Ya no existe tu archivo " + a.Ruta);
                return a.Ruta;
            default:
            {
                string p = Locales.Buscar(a.Buscar ?? a.Nombre, a.SteamRel);
                // (1.0.13) Si no esta en el PC y tiene enlace de GitHub con su SHA-256, se baja de ahi (sin instalar ningun juego).
                if (p == null && !string.IsNullOrEmpty(a.Url) && !string.IsNullOrEmpty(a.Sha) && a.Url.StartsWith("https://github.com/"))
                {
                    string f = Path.Combine(App.Descargas, a.Sha.Substring(0, 16) + "-" + a.Nombre);
                    if (!File.Exists(f) || !Red.Sha256(f).Equals(a.Sha, StringComparison.OrdinalIgnoreCase))
                        Red.Bajar(a.Url, f, a.Sha, pp => prog("Descargando " + a.Nombre, pp));
                    return f;
                }
                if (p == null) return null;
                if (!string.IsNullOrEmpty(a.Sha) && !Red.Sha256(p).Equals(a.Sha, StringComparison.OrdinalIgnoreCase))
                {
                    if (!a.ShaSoloAviso) throw new Exception(a.Nombre + " no es la versión esperada (SHA-256 distinto).");
                    App.Log(a.Nombre + ": versión distinta a la probada (" + p + ")");
                }
                return p;
            }
        }
    }

    public static void Instalar(Juego j, Tec t, Action<string, float> prog)
    {
        if (!t.Compatible(j)) throw new Exception(t.Nombre + " no es compatible con este juego.");
        if (!File.Exists(j.Exe)) throw new Exception("No encuentro el juego: " + j.Exe);
        foreach (string x in (t.Excluye ?? "").Split(';').Select(s => s.Trim()).Where(s => s.Length > 0))
        {
            EstadoMod om;
            if (j.Mods.TryGetValue(x, out om) && om.On)
            {
                Tec ot = Catalogo.Buscar(x);
                throw new Exception(t.Nombre + " no puede ir a la vez que " + (ot != null ? ot.Nombre : x) + ". Apaga primero " + (ot != null ? ot.Nombre : x) + ".");
            }
        }
        EstadoMod m = j.Mod(t.Id);
        string dir = j.Carpeta;
        try
        {
            Opcion sinRs = t.Opciones.FirstOrDefault(x => x.Clave == "SinReShade");
            if (sinRs != null && Valor(j, t, sinRs) != "0")
            {
                // Modo sin ReShade: el ReShade que tenga el juego (de otro programa) se aparta con copia y vuelve al quitar.
                foreach (string nom in new[] { "dxgi.dll", "d3d11.dll", "d3d12.dll", "dinput8.dll", "opengl32.dll" })
                {
                    string f = Path.Combine(dir, nom);
                    if (!File.Exists(f) || m.Puestos.Contains(f, StringComparer.OrdinalIgnoreCase) || OtroMioPuso(j, f) || !ReShade.EsReShade(f)) continue;
                    if (File.Exists(f + Bak)) throw new Exception("No puedo apartar ReShade (" + nom + "): ya hay una copia " + nom + Bak + " en la carpeta del juego.");
                    prog("Apartando ReShade", 0.04f);
                    File.Move(f, f + Bak);
                    if (!m.Copias.Contains(f, StringComparer.OrdinalIgnoreCase)) m.Copias.Add(f);
                    App.Log("ReShade apartado: " + f);
                }
            }
            if (t.ReShade)
            {
                if (!EsX64(j.Exe)) throw new Exception("Es un juego de 32 bits: los complementos de ReShade de " + t.Nombre + " son solo de 64 bits.");
                prog("Preparando ReShade", 0.05f);
                string dxgi = Path.Combine(dir, "dxgi.dll");
                if (!ReShade.EsReShade(dxgi))
                {
                    byte[] rs = ReShade.Dll64();
                    if (File.Exists(dxgi) && !File.Exists(dxgi + Bak)) File.Move(dxgi, dxgi + Bak);
                    j.ReShadeIniNuevo = !File.Exists(Path.Combine(dir, "ReShade.ini"));
                    File.WriteAllBytes(dxgi, rs);
                    j.ReShadeNuestro = true;
                }
            }
            // «*» = copiar entera la carpeta (Destino) del paquete donde está Entrada.
            List<Archivo> lista = new List<Archivo>();
            foreach (Archivo a in t.Archivos)
            {
                if (a.Nombre != "*" || a.Origen != "paquete") { lista.Add(a); continue; }
                string raiz = Locales.Paquete(a.Buscar, a.Asset, t.Archivos.Where(x => x.Origen == "paquete" && x.Buscar == a.Buscar && x.Asset == a.Asset).Select(x => x.Entrada), prog);
                if (raiz == null) throw new FaltaArchivo(a, "Falta el paquete de " + t.Nombre + ". " + a.Ayuda);
                string carp = Path.Combine(raiz, a.Destino);
                foreach (string f in Directory.GetFiles(carp, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(raiz.Length).TrimStart('\\');
                    lista.Add(new Archivo { Nombre = Path.GetFileName(f), Origen = "paquete", Buscar = a.Buscar, Asset = a.Asset, Entrada = rel.Replace('\\', '/'), Destino = Path.GetDirectoryName(rel) });
                }
            }
            int n = 0;
            foreach (Archivo a in lista)
            {
                n++;
                prog(a.Nombre, 0.1f + 0.75f * n / Math.Max(1, lista.Count));
                string dest = Path.Combine(dir, a.Destino ?? "", a.Nombre);
                if (!string.IsNullOrEmpty(a.NombresAlt))
                {
                    // Si ese nombre ya lo usa otra cosa (por ejemplo ReShade como dxgi.dll), se usa el siguiente.
                    List<string> nombres = new[] { a.Nombre }.Concat(a.NombresAlt.Split(';')).Select(x => x.Trim()).ToList();
                    Opcion api = t.Opciones.FirstOrDefault(x => x.Clave == "Api");
                    if (api != null && Valor(j, t, api) == "vk") { nombres.Remove("winmm.dll"); nombres.Insert(0, "winmm.dll"); }   // Vulkan no carga dxgi.dll
                    List<string> cand = nombres.Select(x => Path.Combine(dir, a.Destino ?? "", x)).ToList();
                    string ya = cand.FirstOrDefault(x => m.Puestos.Contains(x, StringComparer.OrdinalIgnoreCase));
                    dest = ya ?? cand.FirstOrDefault(x => !File.Exists(x) || EsDe(x, "OptiScaler"));
                    if (dest == null) throw new Exception("Ya hay " + string.Join(", ", cand.Select(Path.GetFileName)) + " en la carpeta del juego (de ReShade u otro programa). Quita uno para poder usar " + t.Nombre + ".");
                }
                if (a.SaltarSiSdk && Locales.SdkDxc()) continue;
                if (a.SoloSiFalta && File.Exists(dest) && !m.Puestos.Contains(dest, StringComparer.OrdinalIgnoreCase)) continue;
                string src = Obtener(a, prog, t);
                if (src == null)
                {
                    if (a.Opcional) continue;
                    throw new FaltaArchivo(a, "Falta " + a.Nombre + ". " + (a.Ayuda ?? "Ponlo en la carpeta de archivos de Ajustes."));
                }
                // El juego ya trae ese archivo (lo puso el usuario u otro programa) y es igual o más nuevo
                // que el que tenemos: se respeta y no se cambia por una versión más vieja.
                if ((a.Origen == "local" || a.Origen == "paquete" || a.Origen == "gpu") && string.IsNullOrEmpty(a.NombresAlt) && File.Exists(dest) && !m.Puestos.Contains(dest, StringComparer.OrdinalIgnoreCase) && !Locales.MasNueva(src, dest))
                {
                    prog(a.Nombre + ": se deja el que ya tiene el juego (es igual o más nuevo)", 0.1f + 0.75f * n / Math.Max(1, t.Archivos.Count));
                    App.Log("Se respeta " + dest + " (igual o más nuevo que " + src + ")");
                    continue;
                }
                Poner(j, m, dest, d => File.Copy(src, d, true));
            }
            m.On = true;
            m.Fecha = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            prog("Aplicando ajustes", 0.92f);
            AplicarOpciones(j, t);
            prog("Listo", 1f);
        }
        catch
        {
            try { Quitar(j, t); } catch (Exception e2) { App.Log("Deshacer falló: " + e2.Message); }
            throw;
        }
    }

    // Claves que escribe cada valor de una opción «inimulti».
    static string[] ValoresMulti(string tec, string clave, string v)
    {
        if (clave == "ModoF5")
        {
            string[] comun = { "DlssNr.NativeMotion=true", "DlssNr.NativeDepthFinder=true", "DlssNr.AutoCapture=false" };
            if (v == "fg") return comun.Concat(new[] { "DlssNr.NativeUpscaler=true", "DlssNr.NativeInput=false", "DlssNr.FinishedPicture=false", "FrameGen.Enabled=true", "FrameGen.FGInput=upscaler", "FrameGen.FGOutput=xefg" }).ToArray();
            return comun.Concat(new[] { "DlssNr.NativeInput=true", "DlssNr.FinishedPicture=true", "DlssNr.NativeUpscaler=false", "FrameGen.Enabled=false" }).ToArray();
        }
        return new string[0];
    }

    public static string Valor(Juego j, Tec t, Opcion o)
    {
        string v;
        if (j.Mod(t.Id).Val.TryGetValue(o.Clave, out v)) return v;
        return o.Def ?? "";
    }

    public static void AplicarOpciones(Juego j, Tec t)
    {
        EstadoMod m = j.Mod(t.Id);
        if (!m.On) return;
        Dictionary<uint, uint> drs = new Dictionary<uint, uint>();
        List<uint> drsQuitar = new List<uint>();
        foreach (Opcion o in t.Opciones)
        {
            if (string.IsNullOrEmpty(o.Destino)) continue;
            string v = Valor(j, t, o);
            if (o.Tipo == "bool" && v.Length > 0) v = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) ? "1" : "0";
            string dst = o.Destino;
            if (dst.StartsWith("ini:") && o.Tipo == "bool" && v.Length > 0) v = v == "1" ? "true" : "false";
            if (dst.StartsWith("ini:") && o.Tipo == "numero") v = v.Replace(',', '.');
            try
            {
                if (dst.StartsWith("drs:"))
                {
                    uint id = Convert.ToUInt32(dst.Substring(4).Trim().Replace("0x", ""), 16);
                    uint n;
                    if (v.Length == 0 || !uint.TryParse(v, out n)) { drsQuitar.Add(id); continue; }
                    drs[id] = n;
                }
                else if (dst.StartsWith("reshade:") || dst.StartsWith("ini:"))
                {
                    string[] p = dst.Substring(dst.IndexOf(':') + 1).Split('|');
                    string file = dst.StartsWith("reshade:") ? Path.Combine(j.Carpeta, "ReShade.ini") : Path.Combine(j.Carpeta, p[0]);
                    string sec = dst.StartsWith("reshade:") ? p[0] : p[1], key = dst.StartsWith("reshade:") ? p[1] : p[2];
                    if (v.Length == 0) { Ini.Quitar(file, sec, key); if (sec.StartsWith("RenoDX")) for (int k = 1; k <= 3; k++) Ini.Quitar(file, sec + "-preset" + k, key); continue; }
                    Ini.Escribir(file, sec, key, v);
                    if (sec.StartsWith("RenoDX")) for (int k = 1; k <= 3; k++) Ini.Escribir(file, sec + "-preset" + k, key, v);
                }
                else if (dst.StartsWith("inimulti:"))
                {
                    string file = Path.Combine(j.Carpeta, dst.Substring(9));
                    string[] val = ValoresMulti(t.Id, o.Clave, v);
                    foreach (string kv in val)
                    {
                        int p1 = kv.IndexOf('.'), p2 = kv.IndexOf('=');
                        if (p1 > 0 && p2 > p1) Ini.Escribir(file, kv.Substring(0, p1), kv.Substring(p1 + 1, p2 - p1 - 1), kv.Substring(p2 + 1));
                    }
                }
                else if (dst.StartsWith("txt:"))
                {
                    string file = Path.Combine(j.Carpeta, dst.Substring(4));
                    if (v.Length == 0) { if (File.Exists(file) && m.Escritos.Contains(dst)) File.Delete(file); m.Escritos.Remove(dst); continue; }
                    File.WriteAllText(file, v.Replace(',', '.'));
                }
                else continue;
                if (!m.Escritos.Contains(dst)) m.Escritos.Add(dst);
            }
            catch (Exception e) { App.Log("Opción " + o.Clave + ": " + e.Message); }
        }
        if (drs.Count > 0 || drsQuitar.Count > 0)
        {
            if (drs.Count > 0) Drs.Poner(j.Exe, j.Nombre, drs);
            if (drsQuitar.Count > 0) Drs.Quitar(j.Exe, drsQuitar);
        }
        Datos.Guardar();
    }

    public static void Quitar(Juego j, Tec t)
    {
        EstadoMod m = j.Mod(t.Id);
        List<string> errores = new List<string>();
        List<uint> drsIds = new List<uint>();
        foreach (string dst in m.Escritos.ToList())
        {
            try
            {
                if (dst.StartsWith("drs:")) drsIds.Add(Convert.ToUInt32(dst.Substring(4).Trim().Replace("0x", ""), 16));
                else if (dst.StartsWith("reshade:") || dst.StartsWith("ini:"))
                {
                    string[] p = dst.Substring(dst.IndexOf(':') + 1).Split('|');
                    string file = dst.StartsWith("reshade:") ? Path.Combine(j.Carpeta, "ReShade.ini") : Path.Combine(j.Carpeta, p[0]);
                    string sec = dst.StartsWith("reshade:") ? p[0] : p[1], key = dst.StartsWith("reshade:") ? p[1] : p[2];
                    Ini.Quitar(file, sec, key);
                    if (sec.StartsWith("RenoDX")) for (int k = 1; k <= 3; k++) Ini.Quitar(file, sec + "-preset" + k, key);
                }
                else if (dst.StartsWith("txt:")) { string f = Path.Combine(j.Carpeta, dst.Substring(4)); if (File.Exists(f)) File.Delete(f); }
                m.Escritos.Remove(dst);
            }
            catch (Exception e) { errores.Add(e.Message); }
        }
        if (drsIds.Count > 0)
        {
            try
            {
                bool otros = j.Mods.Any(kv => kv.Value != m && kv.Value.Escritos.Any(x => x.StartsWith("drs:")));
                Drs.Quitar(j.Exe, drsIds, !otros);
            }
            catch (Exception e) { errores.Add(e.Message); m.Escritos.AddRange(drsIds.Select(i => "drs:0x" + i.ToString("X8")).Where(x => !m.Escritos.Contains(x))); }
        }
        foreach (string f in m.Puestos.ToList())
        {
            try { if (File.Exists(f)) File.Delete(f); m.Puestos.Remove(f); }
            catch (Exception e) { errores.Add(Path.GetFileName(f) + ": " + e.Message); }
            // Carpetas que quedaron vacías (p. ej. OptiScaler\streamline), hasta la del juego.
            try
            {
                for (DirectoryInfo dd = new DirectoryInfo(Path.GetDirectoryName(f)); dd != null && dd.FullName.Length > j.Carpeta.TrimEnd('\\').Length && dd.FullName.StartsWith(j.Carpeta, StringComparison.OrdinalIgnoreCase); dd = dd.Parent)
                {
                    if (!dd.Exists || dd.EnumerateFileSystemInfos().Any()) break;
                    dd.Delete();
                }
            }
            catch { }
        }
        foreach (string lg in new[] { "OptiScaler.log" }) try { string pl = Path.Combine(j.Carpeta, lg); if (File.Exists(pl) && !j.Mods.Any(kv => kv.Value != m && kv.Value.On && kv.Value.Puestos.Any(x => x.EndsWith("OptiScaler.ini", StringComparison.OrdinalIgnoreCase)))) File.Copy(pl, Path.Combine(App.Cache, "ultimo-" + j.Id + "-OptiScaler.log"), true); } catch { }
        foreach (string f in m.Copias.ToList())
        {
            try { if (File.Exists(f + Bak) && !File.Exists(f)) File.Move(f + Bak, f); m.Copias.Remove(f); }
            catch (Exception e) { errores.Add(Path.GetFileName(f) + ": " + e.Message); }
        }
        m.On = false;
        // ReShade se quita solo si lo pusimos nosotros y ya no lo usa ninguna otra tecnología.
        if (j.ReShadeNuestro && !j.Mods.Any(kv => kv.Value.On && Catalogo.Buscar(kv.Key) != null && Catalogo.Buscar(kv.Key).ReShade))
        {
            try
            {
                string dxgi = Path.Combine(j.Carpeta, "dxgi.dll");
                if (ReShade.EsReShade(dxgi)) File.Delete(dxgi);
                if (File.Exists(dxgi + Bak) && !File.Exists(dxgi)) File.Move(dxgi + Bak, dxgi);
                if (j.ReShadeIniNuevo)
                    foreach (string x in new[] { "ReShade.ini", "ReShade.log", "ReShadePreset.ini" })
                    { string p = Path.Combine(j.Carpeta, x); if (File.Exists(p)) File.Delete(p); }
                j.ReShadeNuestro = false;
            }
            catch (Exception e) { errores.Add("ReShade: " + e.Message); }
        }
        Datos.Guardar();
        if (errores.Count > 0) throw new Exception("No se pudo quitar todo (¿está el juego abierto?): " + string.Join("; ", errores.Take(3)));
    }

    public static void QuitarTodo(Juego j)
    {
        List<string> err = new List<string>();
        foreach (string id in j.Mods.Keys.ToList())
        {
            Tec t = Catalogo.Buscar(id) ?? new Tec { Id = id, Nombre = id };
            try { Quitar(j, t); } catch (Exception e) { err.Add(e.Message); }
        }
        if (err.Count > 0) throw new Exception(err[0]);
    }
}

// ---------- Detectar juegos: Steam, Epic, GOG, Xbox, Ubisoft, EA, otros launchers y carpetas ----------
static class Detector
{
    public class Hallado { public string Nombre, Exe, Origen, AppId; }

    public static List<string> SteamLibs()
    {
        List<string> r = new List<string>();
        try
        {
            string sp = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (sp == null) sp = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            if (sp == null) return r;
            sp = sp.Replace('/', '\\');
            r.Add(sp);
            string vdf = Path.Combine(sp, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    r.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        catch { }
        return r.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static readonly string[] Malos = { "unins", "setup", "install", "crash", "report", "helper", "redist", "vc_", "vcredist", "dxsetup", "dotnet", "ue4prereq", "ueprereq", "cef", "update", "patch", "config", "settings", "server", "editor", "touchup", "cleanup", "gamelaunchhelper", "easyanticheat", "battleye", "activation", "uploader", "benchmark", "register", "7z", "python", "ffmpeg", "notification", "overlay", "webhelper", "dowser", "quicksfv", "launcherpatcher" };
    static readonly string[] CarpetasMalas = { "_commonredist", "redist", "redistributables", "directx", "__installer", "support", "easyanticheat", "battleye", "prereq", "prerequisites", "dotnet", "vcredist", "thirdparty", "tools", "docs", "_redist", "installers", "crashreporter", "msvc" };

    public static string ElegirExe(string dir)
    {
        List<string> exes = new List<string>();
        Recoger(dir, 0, exes);
        if (exes.Count == 0) return null;
        string ship = exes.Where(e => Regex.IsMatch(Path.GetFileName(e), @"-Win64-Shipping\.exe$", RegexOptions.IgnoreCase)).OrderByDescending(Tam).FirstOrDefault();
        if (ship != null) return ship;
        return exes.OrderByDescending(e =>
        {
            string n = Path.GetFileNameWithoutExtension(e).ToLowerInvariant();
            double s = Tam(e);
            if (Malos.Any(m => n.Contains(m))) s /= 50;
            if (n.Contains("launcher")) s /= 4;
            if (n.EndsWith("32") || n.Contains("x86")) s /= 2;
            string carpeta = Path.GetFileName(dir).ToLowerInvariant().Replace(" ", "");
            if (carpeta.Length > 2 && (carpeta.Contains(n.Replace(" ", "")) || n.Replace(" ", "").Contains(carpeta))) s *= 2;
            return s;
        }).First();
    }

    static long Tam(string f) { try { return new FileInfo(f).Length; } catch { return 0; } }

    static void Recoger(string dir, int prof, List<string> exes)
    {
        try
        {
            foreach (string f in Directory.GetFiles(dir, "*.exe")) if (Tam(f) > 300000) exes.Add(f);
            if (prof >= 5) return;
            foreach (string d in Directory.GetDirectories(dir))
            {
                string n = Path.GetFileName(d).ToLowerInvariant();
                if (CarpetasMalas.Contains(n) || n.StartsWith(".") || n.StartsWith("$")) continue;
                Recoger(d, prof + 1, exes);
            }
        }
        catch { }
    }

    static bool TieneExe(string dir, int prof)
    {
        try
        {
            if (Directory.GetFiles(dir, "*.exe").Any(f => Tam(f) > 300000)) return true;
            if (prof >= 4) return false;
            return Directory.GetDirectories(dir).Any(d => !CarpetasMalas.Contains(Path.GetFileName(d).ToLowerInvariant()) && TieneExe(d, prof + 1));
        }
        catch { return false; }
    }

    // Una carpeta: si tiene .exe propios es un juego; si no, cada subcarpeta con un juego se añade por separado.
    public static List<Hallado> Carpeta(string dir)
    {
        List<Hallado> r = new List<Hallado>();
        bool propios = false;
        try { propios = Directory.GetFiles(dir, "*.exe").Any(f => Tam(f) > 300000) || Directory.Exists(Path.Combine(dir, "Binaries")) || Directory.Exists(Path.Combine(dir, "bin")); } catch { }
        if (propios)
        {
            string e = ElegirExe(dir);
            if (e != null) r.Add(new Hallado { Nombre = NombreDe(dir, e), Exe = e, Origen = "carpeta" });
            return r;
        }
        string[] subs; try { subs = Directory.GetDirectories(dir); } catch { return r; }
        foreach (string s in subs)
        {
            string n = Path.GetFileName(s).ToLowerInvariant();
            if (CarpetasMalas.Contains(n) || n.StartsWith(".") || n.StartsWith("$")) continue;
            if (!TieneExe(s, 0)) continue;
            string e = ElegirExe(s);
            if (e != null && !NoEsJuego(Path.GetFileName(s), e)) r.Add(new Hallado { Nombre = NombreDe(s, e), Exe = e, Origen = "carpeta" });
        }
        return r;
    }

    public static string Limpiar(string n)
    {
        n = Regex.Replace(n ?? "", @"\b([A-Z])\.([A-Z])\.", "$1§$2§");     // siglas como L.A. se respetan
        n = Regex.Replace(n, @"[_\.]+", " ").Replace('§', '.');
        n = Regex.Replace(n, @"\[.*?\]|\(.*?\)", " ");
        n = Regex.Replace(n, @"[-\s]+(steamrip|fitgirl|repack|dodi|elamigos|codex|plaza|empress|tenoke|rune|skidrow|razor1911|gog|www|com|net|org|rip|portable|multi\d*|x64|win64)\b.*$", "", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"\s+(v|build|ver)\s*\d[\d\s]*$", "", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"\s+\d+(\s+\d+)+$", "");
        n = Regex.Replace(n, @"\s{2,}", " ").Trim(' ', '-');
        return n.Length == 0 ? "Juego" : n;
    }

    // Si la carpeta tiene un nombre raro (números, códigos), se usa la carpeta de dentro donde está el juego.
    public static string NombreDe(string raiz, string exe)
    {
        string r = raiz.TrimEnd('\\'), n = Path.GetFileName(r);
        if (!NombreRaro(n))
        {
            // Carpeta puesta a mano con una sola palabra en minúsculas (p. ej. «duck»): si dentro está la carpeta
            // del juego con su nombre completo («Untitled Goose Game»), se usa esa.
            if (Regex.IsMatch(n, @"^[a-z0-9]+$"))
                try
                {
                    DirectoryInfo dd = new DirectoryInfo(Path.GetDirectoryName(exe)), h = null;
                    while (dd != null && !dd.FullName.TrimEnd('\\').Equals(r, StringComparison.OrdinalIgnoreCase)) { h = dd; dd = dd.Parent; }
                    string[] genericas = { "bin", "binaries", "win64", "x64", "game", "pc", "juego", "files" };
                    if (dd != null && h != null && !NombreRaro(h.Name) && !genericas.Contains(h.Name.ToLowerInvariant()) && Limpiar(h.Name).Contains(" ")) return Limpiar(h.Name);
                }
                catch { }
            return Limpiar(n);
        }
        // Carpeta con nombre raro (fecha, código de la descarga…): mejor el nombre de la subcarpeta del juego.
        DirectoryInfo d = new DirectoryInfo(Path.GetDirectoryName(exe)), hijo = null;
        while (d != null && !d.FullName.TrimEnd('\\').Equals(r, StringComparison.OrdinalIgnoreCase)) { hijo = d; d = d.Parent; }
        if (d != null && hijo != null && !NombreRaro(hijo.Name)) return Limpiar(hijo.Name);
        try { string pn = FileVersionInfo.GetVersionInfo(exe).ProductName; if (!string.IsNullOrWhiteSpace(pn) && pn.Length < 60 && !NombreRaro(pn)) return Limpiar(pn); } catch { }
        return Limpiar(n);
    }
    public static bool NombreRaro(string n) { return Regex.IsMatch(n ?? "", @"\d{5,}|^[A-Z0-9]{10,}$"); }

    // Arregla el nombre de un juego ya guardado si es raro. true si lo ha cambiado.
    public static bool ArreglarNombre(Juego j)
    {
        if (string.Equals(j.Origen, "carpeta", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(j.Nombre) && !string.IsNullOrEmpty(j.Exe) && Regex.IsMatch(j.Nombre, @"^[a-z0-9]+$"))
            try
            {
                for (DirectoryInfo d = new DirectoryInfo(Path.GetDirectoryName(j.Exe)); d != null && d.Parent != null; d = d.Parent)
                    if (d.Name.Equals(j.Nombre, StringComparison.OrdinalIgnoreCase))
                    {
                        string nuevo = NombreDe(d.FullName, j.Exe);
                        if (nuevo != j.Nombre && !NombreRaro(nuevo)) { j.Nombre = nuevo; j.AppId = null; return true; }
                        break;
                    }
            }
            catch { }
        if (string.Equals(j.Origen, "carpeta", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(j.Nombre) && !NombreRaro(j.Nombre) && !string.IsNullOrEmpty(j.Exe))
        {
            // Se busca la carpeta de la que salió el nombre y se limpia otra vez con las reglas nuevas.
            Func<string, string> norm = s => Regex.Replace(s ?? "", @"[^A-Za-z0-9]", "").ToLowerInvariant();
            string ns = norm(j.Nombre);
            try
            {
                for (DirectoryInfo d = new DirectoryInfo(Path.GetDirectoryName(j.Exe)); d != null && d.Parent != null; d = d.Parent)
                {
                    string l = Limpiar(d.Name), nl = norm(l);
                    if (nl.Length >= 3 && ns.StartsWith(nl) && l != j.Nombre) { j.Nombre = l; return true; }
                }
            }
            catch { }
        }
        if (j.Origen == "manual" || !NombreRaro(j.Nombre) || string.IsNullOrEmpty(j.Exe)) return false;
        try
        {
            DirectoryInfo d = new DirectoryInfo(Path.GetDirectoryName(j.Exe)), hijo = null;
            while (d != null && !Limpiar(d.Name).Equals(j.Nombre, StringComparison.OrdinalIgnoreCase)) { hijo = d; d = d.Parent; }
            string nuevo = d != null ? NombreDe(d.FullName, j.Exe) : null;
            if (nuevo == null || nuevo == j.Nombre || NombreRaro(nuevo)) return false;
            j.Nombre = nuevo;
            return true;
        }
        catch { return false; }
    }

    // Programas que no son juegos (launchers, servicios, redistribuibles...).
    static readonly Regex NoJuego = new Regex(@"(ubisoft connect|uplay|\blauncher\b|\bservices?\b|redistributable|vc_?redist|directx|easyanticheat|battleye|steamworks|\bsdk\b|dedicated server|benchmark|\bsetup\b|installer|epic online services|ea app|origin\b|battle\.net|rockstar games launcher|social club|gog galaxy|xbox app|game ?bar)", RegexOptions.IgnoreCase);
    public static bool NoEsJuego(string nombre, string exe)
    {
        if (NoJuego.IsMatch(nombre ?? "") || NoJuego.IsMatch(Path.GetFileNameWithoutExtension(exe ?? "")) || Regex.IsMatch(Path.GetFileName(exe ?? ""), @"(whql|setup|install|driver)", RegexOptions.IgnoreCase)) return true;
        try
        {
            // Instaladores y programas de los fabricantes de gráficas o de Windows.
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(exe);
            string emp = v.CompanyName ?? "", des = (v.FileDescription ?? "") + " " + (v.ProductName ?? "");
            if (Regex.IsMatch(emp, "^(NVIDIA|Advanced Micro Devices|AMD|Intel|Microsoft Corporation)", RegexOptions.IgnoreCase) && !Regex.IsMatch(des, "game|juego", RegexOptions.IgnoreCase)) return true;
            if (Regex.IsMatch(des, @"(setup|installer|install|package launcher|uninstall|bootstrapper)", RegexOptions.IgnoreCase)) return true;
        }
        catch { }
        return false;
    }

    public static List<Hallado> Todo(Action<string> estado)
    {
        List<Hallado> r = new List<Hallado>();
        Action<string, Action> paso = (nombre, a) => { estado(nombre); try { a(); } catch (Exception e) { App.Log("Detectar " + nombre + ": " + e.Message); } };

        paso("Steam", () =>
        {
            foreach (string lib in SteamLibs())
            {
                string apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (string acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    string t = File.ReadAllText(acf);
                    Func<string, string> v = k => { Match m = Regex.Match(t, "\"" + k + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value : null; };
                    string name = v("name"), dir = v("installdir"), id = v("appid");
                    if (name == null || dir == null) continue;
                    if (Regex.IsMatch(name, "Proton|Steam Linux Runtime|Steamworks|Redistributable|SteamVR|Wallpaper Engine|Soundtrack|Dedicated Server|SDK|Benchmark", RegexOptions.IgnoreCase)) continue;
                    string full = Path.Combine(apps, "common", dir);
                    if (!Directory.Exists(full)) continue;
                    string exe = ElegirExe(full);
                    if (exe != null) r.Add(new Hallado { Nombre = name, Exe = exe, Origen = "Steam", AppId = id });
                }
            }
        });

        paso("Epic Games", () =>
        {
            string man = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
            if (!Directory.Exists(man)) return;
            foreach (string f in Directory.GetFiles(man, "*.item"))
            {
                Dictionary<string, object> d = App.Json().Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
                object o;
                string name = d.TryGetValue("DisplayName", out o) ? o as string : null;
                string loc = d.TryGetValue("InstallLocation", out o) ? o as string : null;
                string le = d.TryGetValue("LaunchExecutable", out o) ? o as string : null;
                if (name == null || loc == null || !Directory.Exists(loc)) continue;
                if (d.TryGetValue("AppCategories", out o) && o is System.Collections.ArrayList && !((System.Collections.ArrayList)o).Contains("games")) continue;
                string exe = !string.IsNullOrEmpty(le) && File.Exists(Path.Combine(loc, le)) ? Path.Combine(loc, le) : null;
                string mejor = ElegirExe(loc);
                if (exe == null || (mejor != null && Regex.IsMatch(mejor, "-Shipping\\.exe$", RegexOptions.IgnoreCase))) exe = mejor;
                if (exe != null) r.Add(new Hallado { Nombre = name, Exe = exe, Origen = "Epic" });
            }
        });

        paso("GOG", () =>
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games"))
                if (k != null)
                    foreach (string s in k.GetSubKeyNames())
                        using (RegistryKey g = k.OpenSubKey(s))
                        {
                            string name = g.GetValue("gameName") as string, exe = g.GetValue("exe") as string, path = g.GetValue("path") as string;
                            if (name == null || path == null || !Directory.Exists(path)) continue;
                            if (exe == null || !File.Exists(exe)) exe = ElegirExe(path);
                            if (exe != null) r.Add(new Hallado { Nombre = name, Exe = exe, Origen = "GOG" });
                        }
        });

        paso("Ubisoft", () =>
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs"))
                if (k != null)
                    foreach (string s in k.GetSubKeyNames())
                        using (RegistryKey g = k.OpenSubKey(s))
                        {
                            string path = (g.GetValue("InstallDir") as string ?? "").Replace('/', '\\').TrimEnd('\\');
                            if (!Directory.Exists(path)) continue;
                            string exe = ElegirExe(path);
                            if (exe != null) r.Add(new Hallado { Nombre = Limpiar(Path.GetFileName(path)), Exe = exe, Origen = "Ubisoft" });
                        }
        });

        paso("EA y otros launchers", () =>
        {
            foreach (string clave in new[] { @"SOFTWARE\WOW6432Node\Rockstar Games", @"SOFTWARE\WOW6432Node\EA Games", @"SOFTWARE\WOW6432Node\Electronic Arts" })
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(clave))
                    if (k != null)
                        foreach (string s in k.GetSubKeyNames())
                            using (RegistryKey g = k.OpenSubKey(s))
                            {
                                string path = (g.GetValue("InstallFolder") ?? g.GetValue("Install Dir") ?? g.GetValue("InstallLocation")) as string;
                                if (path == null || !Directory.Exists(path)) continue;
                                if (Regex.IsMatch(s, "Launcher|Social Club|EA app|EA Desktop|Origin", RegexOptions.IgnoreCase)) continue;
                                string exe = ElegirExe(path);
                                if (exe != null) r.Add(new Hallado { Nombre = s, Exe = exe, Origen = clave.Contains("Electronic") || clave.Contains("EA Games") ? "EA" : "Launcher" });
                            }
        });

        paso("Xbox y carpetas de juegos", () =>
        {
            foreach (DriveInfo dr in DriveInfo.GetDrives())
            {
                if (dr.DriveType != DriveType.Fixed || !dr.IsReady) continue;
                string x = Path.Combine(dr.RootDirectory.FullName, "XboxGames");
                if (Directory.Exists(x))
                    foreach (string g in Directory.GetDirectories(x))
                    {
                        string c = Path.Combine(g, "Content");
                        string exe = ElegirExe(Directory.Exists(c) ? c : g);
                        if (exe != null) r.Add(new Hallado { Nombre = Limpiar(Path.GetFileName(g)), Exe = exe, Origen = "Xbox" });
                    }
                foreach (string n in new[] { "Games", "Juegos", @"Program Files\Epic Games", @"Program Files\EA Games", @"Program Files (x86)\Battle.net", @"Program Files\GOG Galaxy\Games", @"GOG Games" })
                {
                    string p = Path.Combine(dr.RootDirectory.FullName, n);
                    if (Directory.Exists(p)) r.AddRange(Carpeta(p).Select(h => { h.Origen = "Carpeta"; return h; }));
                }
            }
        });

        r.RemoveAll(h => NoEsJuego(h.Nombre, h.Exe));
        // Sin repetidos (el mismo .exe por dos sitios).
        return r.GroupBy(h => h.Exe.ToLowerInvariant()).Select(g => g.OrderBy(h => h.Origen == "Carpeta" ? 1 : 0).First()).ToList();
    }
}

// ---------- Portadas: Steam (vertical 600x900) o una propia generada ----------
static class Portadas
{
    public static string Ruta(Juego j) { return Path.Combine(App.Portadas, j.Id + ".jpg"); }

    static System.Collections.ArrayList epicCat; static DateTime epicLeido;
    static string EpicPortada(string nombre)
    {
        string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Catalog\catcache.bin");
        if (!File.Exists(f)) return null;
        lock (typeof(Portadas))
        {
            if (epicCat == null || File.GetLastWriteTimeUtc(f) > epicLeido)
            {
                string json = Encoding.UTF8.GetString(Convert.FromBase64String(File.ReadAllText(f).Trim()));
                System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
                object raiz = js.DeserializeObject(json); epicCat = raiz is object[] ? new System.Collections.ArrayList((object[])raiz) : (raiz as System.Collections.ArrayList ?? new System.Collections.ArrayList());
                epicLeido = File.GetLastWriteTimeUtc(f);
            }
        }
        string nom = Norm(nombre); string mejor = null; int pun = 0;
        foreach (object o in epicCat)
        {
            Dictionary<string, object> it = o as Dictionary<string, object>; if (it == null) continue;
            object t, ki; if (!it.TryGetValue("title", out t) || !it.TryGetValue("keyImages", out ki)) continue;
            string n = Norm(Convert.ToString(t));
            int p = n == nom ? 100 : (n.Length > 3 && (n.StartsWith(nom) || nom.StartsWith(n))) ? 50 : 0;
            if (p <= pun) continue;
            System.Collections.IEnumerable imgs = ki as System.Collections.IEnumerable; if (imgs == null) continue;
            foreach (object io in imgs)
            {
                Dictionary<string, object> im = io as Dictionary<string, object>; if (im == null) continue;
                string tipo = Convert.ToString(im.ContainsKey("type") ? im["type"] : "");
                if (tipo == "DieselGameBoxTall" || tipo == "OfferImageTall") { string u = Convert.ToString(im["url"]); if (u.StartsWith("https://")) { mejor = u; pun = p; } if (tipo == "DieselGameBoxTall") break; }
            }
        }
        return mejor;
    }

    public static string Buscar(Juego j)
    {
        string dst = Ruta(j);
        if (File.Exists(dst)) return dst;
        string id = j.AppId;
        if (string.IsNullOrEmpty(id))
        {
            try
            {
                // Se prueba el nombre entero y, si Steam no da nada, sin «The Complete Edition» y similares
                // y con menos palabras (Steam no encuentra «L A Noire The Complete Edition» pero sí «L.A. Noire»).
                List<string> qs = new List<string> { j.Nombre };
                string sinEd = Regex.Replace(j.Nombre, @"[\s:\-–]*(The\s+)?(Complete|Definitive|Ultimate|Deluxe|Digital Deluxe|GOTY|Game of the Year|Remastered|Enhanced|Gold|Premium|Anniversary|Director's Cut|Complete Edition)\b.*$", "", RegexOptions.IgnoreCase).Trim();
                if (sinEd.Length > 1) qs.Add(sinEd);
                string[] pal = sinEd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int k = pal.Length - 1; k >= 2; k--) qs.Add(string.Join(" ", pal.Take(k)));
                System.Collections.ArrayList items = null;
                foreach (string qq in qs.Distinct())
                {
                    string q = Uri.EscapeDataString(qq.Trim());
                    Dictionary<string, object> d = Red.JsonObj("https://store.steampowered.com/api/storesearch/?term=" + q + "&l=spanish&cc=ES");
                    items = d["items"] as System.Collections.ArrayList;
                    if (items != null && items.Count > 0) break;
                }
                if (items != null && items.Count > 0)
                {
                    Dictionary<string, object> mejor = null; int pun = -1;
                    string nom = Norm(j.Nombre);
                    foreach (object o in items)
                    {
                        Dictionary<string, object> it = (Dictionary<string, object>)o;
                        string n = Norm(Convert.ToString(it["name"]));
                        int p = n == nom ? 100 : (n.StartsWith(nom) || nom.StartsWith(n)) ? 60 : n.Contains(nom) || nom.Contains(n) ? 30 : 0;
                        if (p > pun) { pun = p; mejor = it; }
                    }
                    if (pun > 0 || items.Count == 1) id = Convert.ToString(mejor["id"]);
                }
            }
            catch (Exception e) { App.Log("Portada (búsqueda) " + j.Nombre + ": " + e.Message); }
        }
        List<string> urls = new List<string>();
        if (!string.IsNullOrEmpty(id))
        {
            // Steam guarda las portadas con un código en la ruta: se pide a su API cuál es.
            try
            {
                string q = "{\"ids\":[{\"appid\":" + id + "}],\"context\":{\"language\":\"spanish\",\"country_code\":\"ES\"},\"data_request\":{\"include_assets\":true}}";
                Dictionary<string, object> d = Red.JsonObj("https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(q));
                Dictionary<string, object> it = (Dictionary<string, object>)((System.Collections.ArrayList)((Dictionary<string, object>)d["response"])["store_items"])[0];
                object ao;
                if (it.TryGetValue("assets", out ao))
                {
                    Dictionary<string, object> a = (Dictionary<string, object>)ao;
                    string fmt = Convert.ToString(a["asset_url_format"]);
                    foreach (string k in new[] { "library_capsule_2x", "library_capsule" })
                        if (a.ContainsKey(k)) urls.Add("https://shared.steamstatic.com/store_item_assets/" + fmt.Replace("${FILENAME}", Convert.ToString(a[k])));
                }
            }
            catch (Exception e) { App.Log("Portada (Steam) " + j.Nombre + ": " + e.Message); }
            urls.Add("https://shared.steamstatic.com/store_item_assets/steam/apps/" + id + "/library_600x900_2x.jpg");
            urls.Add("https://cdn.cloudflare.steamstatic.com/steam/apps/" + id + "/library_600x900.jpg");
        }
        if (Bajar(urls, dst)) { if (string.IsNullOrEmpty(j.AppId)) j.AppId = id; return dst; }

        // Juegos de Epic (Fortnite…): el propio launcher de Epic guarda en tu PC su catálogo con las portadas.
        try { string eu = EpicPortada(j.Nombre); if (eu != null && Bajar(new List<string> { eu }, dst)) return dst; }
        catch (Exception e) { App.Log("Portada (Epic) " + j.Nombre + ": " + e.Message); }

        // Reserva: SteamGridDB (necesita la clave gratuita de cada uno, en Ajustes).
        string clave = Datos.A("SgdbClave", "");
        if (clave.Length > 0)
        {
            try
            {
                Func<string, Dictionary<string, object>> api = u =>
                {
                    HttpWebRequest r = Red.Req("https://www.steamgriddb.com/api/v2/" + u);
                    r.Headers["Authorization"] = "Bearer " + clave;
                    using (WebResponse w = r.GetResponse()) using (StreamReader sr = new StreamReader(w.GetResponseStream())) return App.Json().Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                };
                string gid = null;
                if (!string.IsNullOrEmpty(id)) try { gid = Convert.ToString(((Dictionary<string, object>)api("games/steam/" + id)["data"])["id"]); } catch { }
                if (gid == null)
                {
                    System.Collections.ArrayList res = api("search/autocomplete/" + Uri.EscapeDataString(j.Nombre))["data"] as System.Collections.ArrayList;
                    if (res != null && res.Count > 0) gid = Convert.ToString(((Dictionary<string, object>)res[0])["id"]);
                }
                if (gid != null)
                {
                    System.Collections.ArrayList gr = api("grids/game/" + gid + "?dimensions=600x900,342x482,660x930&types=static&nsfw=false")["data"] as System.Collections.ArrayList;
                    List<string> su = new List<string>();
                    if (gr != null) foreach (object o in gr.Cast<object>().Take(3)) su.Add(Convert.ToString(((Dictionary<string, object>)o)["url"]));
                    if (Bajar(su, dst)) return dst;
                }
            }
            catch (Exception e) { App.Log("Portada (SteamGridDB) " + j.Nombre + ": " + e.Message); }
        }
        return null;
    }

    static bool Bajar(List<string> urls, string dst)
    {
        foreach (string u in urls)
        {
            try
            {
                using (WebResponse w = Red.Req(u).GetResponse())
                using (Stream s = w.GetResponseStream())
                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    if (ms.Length < 5000) continue;
                    ms.Position = 0;
                    using (Image im = Image.FromStream(ms)) { if (im.Height < im.Width) continue; }
                    File.WriteAllBytes(dst, ms.ToArray());
                    return true;
                }
            }
            catch { }
        }
        return false;
    }

    static string Norm(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9]", ""); }

    // Portada propia: degradado neón con el icono del .exe y el nombre.
    public static Bitmap Generar(Juego j, int w, int h)
    {
        Bitmap b = new Bitmap(w, h);
        int hash = (j.Nombre ?? "").Aggregate(7, (a, c) => a * 31 + c);
        float tono = Math.Abs(hash % 360);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Color c1 = Ui.Hsv(tono, 0.75f, 0.55f), c2 = Ui.Hsv((tono + 60) % 360, 0.85f, 0.18f);
            using (LinearGradientBrush lg = new LinearGradientBrush(new Rectangle(0, 0, w, h), c1, c2, 70f)) g.FillRectangle(lg, 0, 0, w, h);
            for (int i = 0; i < 8; i++)
                using (Pen p = new Pen(Color.FromArgb(18, 255, 255, 255), 1)) g.DrawLine(p, 0, h * 0.62f + i * i * 4, w, h * 0.62f + i * i * 4);
            Ui.Glow(g, w * 0.5f, h * 0.36f, w * 0.55f, w * 0.55f, Color.White, 50);
            try
            {
                using (Icon ic = Icon.ExtractAssociatedIcon(j.Exe))
                using (Bitmap ib = ic.ToBitmap())
                    g.DrawImage(ib, new RectangleF(w / 2f - w * 0.17f, h * 0.36f - w * 0.17f, w * 0.34f, w * 0.34f));
            }
            catch { }
            // El nombre se encoge hasta que cabe entero (nombres largos como «L.A. Noire The Complete Edition»).
            string nom = (j.Nombre ?? "").ToUpperInvariant();
            RectangleF tr = new RectangleF(10, h * 0.6f, w - 20, h * 0.34f);
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord })
            {
                float tam = Math.Max(9, w / 12f);
                Font f = new Font("Segoe UI Black", tam, FontStyle.Bold);
                while (tam > 8)
                {
                    SizeF sz = g.MeasureString(nom, f, (int)tr.Width, sf);
                    bool cortaPalabra = nom.Split(' ').Any(p => g.MeasureString(p, f).Width > tr.Width);
                    if (sz.Height <= tr.Height && !cortaPalabra) break;
                    tam -= 1; f.Dispose(); f = new Font("Segoe UI Black", tam, FontStyle.Bold);
                }
                using (SolidBrush sombra = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                    g.DrawString(nom, f, sombra, new RectangleF(tr.X + 1.5f, tr.Y + 2, tr.Width, tr.Height), sf);
                g.DrawString(nom, f, Brushes.White, tr, sf);
                f.Dispose();
            }
        }
        return b;
    }
}

// ---------- GitHub: administrador (publica el catálogo) ----------
static class GitHub
{
    static string token; static bool buscado;
    public static bool EsAdmin;
    public static string Usuario;

    // El token sale de la sesión de GitHub CLI (gh) de este PC o del que se guardó en Ajustes (cifrado con DPAPI).
    public static string TokenSiHay()
    {
        if (buscado) return token;
        buscado = true;
        try
        {
            string g = Datos.A("GhToken", "");
            if (g.Length > 0) token = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(g), null, DataProtectionScope.CurrentUser));
        }
        catch { }
        if (string.IsNullOrEmpty(token))
        {
            try
            {
                ProcessStartInfo p = new ProcessStartInfo("gh", "auth token") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (Process pr = Process.Start(p))
                {
                    string o = pr.StandardOutput.ReadToEnd().Trim();
                    pr.WaitForExit(8000);
                    if (pr.ExitCode == 0 && o.Length > 10) token = o;
                }
            }
            catch { }
        }
        return token;
    }

    public static void GuardarToken(string t)
    {
        Datos.Set("GhToken", Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(t.Trim()), null, DataProtectionScope.CurrentUser)));
        buscado = false; token = null;
    }

    // Admin = quien tenga permiso de escritura en el repositorio. Nadie más ve los botones de publicar.
    public static void ComprobarAdmin()
    {
        EsAdmin = false;
        string t = TokenSiHay();
        if (string.IsNullOrEmpty(t)) return;
        try
        {
            Dictionary<string, object> r = Red.JsonObj("https://api.github.com/repos/" + App.Repo, t);
            Dictionary<string, object> p = r["permissions"] as Dictionary<string, object>;
            EsAdmin = p != null && p.ContainsKey("push") && (bool)p["push"];
            if (EsAdmin) Usuario = Convert.ToString(Red.JsonObj("https://api.github.com/user", t)["login"]);
        }
        catch (Exception e) { App.Log("Admin: " + e.Message); }
    }

    public static void CargarCatalogo()
    {
        string json = null;
        try
        {
            Dictionary<string, object> r = Red.JsonObj("https://api.github.com/repos/" + App.Repo + "/contents/catalogo.json", TokenSiHay());
            Catalogo.Sha = Convert.ToString(r["sha"]);
            json = Encoding.UTF8.GetString(Convert.FromBase64String(Convert.ToString(r["content"]).Replace("\n", "")));
        }
        catch
        {
            try { json = Red.Texto("https://raw.githubusercontent.com/" + App.Repo + "/main/catalogo.json"); } catch (Exception e) { App.Log("Catálogo: " + e.Message); }
        }
        if (json == null) return;
        Catalogo.Remotas = Catalogo.LeerJson(json);
        Catalogo.GuardarRemotasCache(json);
        Catalogo.Unir();
    }

    // Archivos que no se pueden repartir: se marcan como "local" (cada uno usa el suyo).
    public static bool NoRepartible(string archivo)
    {
        string n = Path.GetFileName(archivo).ToLowerInvariant();
        if (n.StartsWith("nvngx") || n.StartsWith("sl.") || n.StartsWith("reshade") || n.StartsWith("_nvngx") || n.StartsWith("nvapi")) return true;
        if ((n == "dxgi.dll" || n.EndsWith(".dll")) && ReShade.EsReShade(archivo)) return true;
        try
        {
            FileVersionInfo v = FileVersionInfo.GetVersionInfo(archivo);
            if ((v.CompanyName ?? "").IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        catch { }
        return false;
    }

    static Dictionary<string, object> ReleaseArchivos(string t)
    {
        try { return Red.JsonObj("https://api.github.com/repos/" + App.Repo + "/releases/tags/archivos", t); }
        catch
        {
            string body = App.Json().Serialize(new Dictionary<string, object> { { "tag_name", "archivos" }, { "name", "Archivos de las tecnologías" }, { "body", "Archivos que reparte NVIDIA MANAGER (cada uno con su SHA-256 en catalogo.json)." } });
            return App.Json().Deserialize<Dictionary<string, object>>(Red.Enviar("https://api.github.com/repos/" + App.Repo + "/releases", "POST", t, Encoding.UTF8.GetBytes(body)));
        }
    }

    // Sube los archivos nuevos de la tecnología a la release "archivos" y publica catalogo.json.
    public static void Publicar(Tec tec, Action<string> estado)
    {
        string t = TokenSiHay();
        if (!EsAdmin || t == null) throw new Exception("Solo el administrador puede publicar.");
        Tec pub = tec.Copia(); pub.Mia = false; pub.Autor = Usuario ?? "admin";
        Dictionary<string, object> rel = null;
        foreach (Archivo a in pub.Archivos)
        {
            if (a.Origen != "mio") continue;
            if (NoRepartible(a.Ruta)) { a.Origen = "local"; a.Buscar = a.Nombre; a.Sha = null; a.Ruta = null; a.Ayuda = a.Ayuda ?? ("Pon " + a.Nombre + " en la carpeta de archivos de Ajustes (no se puede repartir)."); continue; }
            estado("Subiendo " + a.Nombre);
            if (rel == null) rel = ReleaseArchivos(t);
            string sha = Red.Sha256(a.Ruta);
            string nombre = pub.Id + "-" + sha.Substring(0, 8).ToLowerInvariant() + "-" + Regex.Replace(a.Nombre, "[^A-Za-z0-9._-]", "_");
            string url = null;
            foreach (object o in (System.Collections.ArrayList)rel["assets"])
            {
                Dictionary<string, object> x = (Dictionary<string, object>)o;
                if ((string)x["name"] == nombre) url = (string)x["browser_download_url"];
            }
            if (url == null)
            {
                string up = Convert.ToString(rel["upload_url"]); up = up.Substring(0, up.IndexOf('{')) + "?name=" + Uri.EscapeDataString(nombre);
                Dictionary<string, object> r = App.Json().Deserialize<Dictionary<string, object>>(Red.Enviar(up, "POST", t, File.ReadAllBytes(a.Ruta), "application/octet-stream"));
                url = Convert.ToString(r["browser_download_url"]);
            }
            a.Origen = "url"; a.Url = url; a.Sha = sha; a.Ruta = null;
        }
        estado("Publicando el catálogo");
        CargarCatalogo();
        List<Tec> l = Catalogo.Remotas.Where(x => x.Id != pub.Id).ToList();
        l.Add(pub);
        Subir(l, "Catálogo: " + pub.Nombre);
    }

    public static void Retirar(Tec tec)
    {
        string t = TokenSiHay();
        if (!EsAdmin || t == null) throw new Exception("Solo el administrador puede publicar.");
        CargarCatalogo();
        List<Tec> l = Catalogo.Remotas.Where(x => x.Id != tec.Id).ToList();
        if (DeSerie.Lista().Any(x => x.Id == tec.Id)) { Tec o = tec.Copia(); o.Oculta = true; l.Add(o); }
        Subir(l, "Catálogo: retirar " + tec.Nombre);
    }

    // Color e icono predeterminados para todos (cada uno puede cambiarlos en su Ajustes).
    public static void PublicarApariencia(string color, string ico)
    {
        string t = TokenSiHay();
        if (!EsAdmin || t == null) throw new Exception("Solo el administrador puede publicar.");
        CargarCatalogo();
        Catalogo.ColorDef = color;
        if (ico != null)
        {
            Dictionary<string, object> rel = ReleaseArchivos(t);
            string sha = Red.Sha256(ico);
            string nombre = "icono-" + sha.Substring(0, 8).ToLowerInvariant() + ".ico", url = null;
            foreach (object o in (System.Collections.ArrayList)rel["assets"])
            {
                Dictionary<string, object> x = (Dictionary<string, object>)o;
                if ((string)x["name"] == nombre) url = (string)x["browser_download_url"];
            }
            if (url == null)
            {
                string up = Convert.ToString(rel["upload_url"]); up = up.Substring(0, up.IndexOf('{')) + "?name=" + nombre;
                url = Convert.ToString(App.Json().Deserialize<Dictionary<string, object>>(Red.Enviar(up, "POST", t, File.ReadAllBytes(ico), "application/octet-stream"))["browser_download_url"]);
            }
            Catalogo.IconoUrl = url; Catalogo.IconoSha = sha;
        }
        Subir(Catalogo.Remotas.ToList(), "Apariencia predeterminada: " + color + (ico != null ? " + icono" : ""));
    }

    static void Subir(List<Tec> l, string msg)
    {
        string json = Catalogo.EscribirJson(l);
        Dictionary<string, object> body = new Dictionary<string, object> { { "message", msg }, { "content", Convert.ToBase64String(Encoding.UTF8.GetBytes(json)) } };
        if (!string.IsNullOrEmpty(Catalogo.Sha)) body["sha"] = Catalogo.Sha;
        Dictionary<string, object> r = App.Json().Deserialize<Dictionary<string, object>>(
            Red.Enviar("https://api.github.com/repos/" + App.Repo + "/contents/catalogo.json", "PUT", TokenSiHay(), Encoding.UTF8.GetBytes(App.Json().Serialize(body))));
        Catalogo.Sha = Convert.ToString(((Dictionary<string, object>)r["content"])["sha"]);
        Catalogo.Remotas = Catalogo.LeerJson(json);
        Catalogo.GuardarRemotasCache(json);
        Catalogo.Unir();
    }
}

// ---------- Actualización automática (release más nueva del repositorio, comprobada con SHA-256) ----------
static class Actualizador
{
    public static string Nueva, Url, Sha;

    public static bool Hay()
    {
        try
        {
            Dictionary<string, object> r = Red.JsonObj("https://api.github.com/repos/" + App.Repo + "/releases/latest", GitHub.TokenSiHay());
            string tag = Convert.ToString(r["tag_name"]);
            if (App.CompararVersion(tag, App.Version) <= 0) return false;
            foreach (object o in (System.Collections.ArrayList)r["assets"])
            {
                Dictionary<string, object> a = (Dictionary<string, object>)o;
                if (!string.Equals((string)a["name"], "NvidiaManager.exe", StringComparison.OrdinalIgnoreCase)) continue;
                object dg;
                Sha = a.TryGetValue("digest", out dg) && dg is string ? ((string)dg).Replace("sha256:", "") : null;
                Url = (string)a["browser_download_url"]; Nueva = tag;
                return Sha != null;
            }
        }
        catch (Exception e) { App.Log("Actualizar: " + e.Message); }
        return false;
    }

    // Se baja junto al .exe, se comprueba y se cambia; los juegos y ajustes están en %APPDATA%, no se tocan.
    public static void Aplicar(Action<float> prog)
    {
        string exe = System.Windows.Forms.Application.ExecutablePath;
        string nuevo = exe + ".nuevo", viejo = exe + ".viejo";
        Red.Bajar(Url, nuevo, Sha, prog);
        if (File.Exists(viejo)) File.Delete(viejo);
        File.Move(exe, viejo);
        try { File.Move(nuevo, exe); }
        catch { File.Move(viejo, exe); throw; }
        Process.Start(new ProcessStartInfo(exe, "--actualizado") { UseShellExecute = false });
    }

    public static void Limpiar()
    {
        try { string v = System.Windows.Forms.Application.ExecutablePath + ".viejo"; if (File.Exists(v)) File.Delete(v); } catch { }
    }
}

// Falta un archivo que no se puede descargar (se saca de un juego o del PC del usuario).
public class FaltaArchivo : Exception
{
    public readonly Archivo A;
    public FaltaArchivo(Archivo a, string msg) : base(msg) { A = a; }
}

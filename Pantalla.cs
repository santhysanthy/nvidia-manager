using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Por encima de la pantalla (1.0.16), para los juegos con antitrampas (Fortnite, Rocket League, Roblox...).
// Coge la imagen de la ventana del juego como una captura de pantalla (igual que OBS o Discord), le pasa un
// reescalado y/o nitidez adaptativa (tipo CAS: refuerza los bordes sin halos) y la enseña en una ventana encima, que
// deja pasar el ratón y el teclado al juego. No mete nada en el juego ni lee su memoria: su antitrampas no lo ve.
// No es DLSS 5 (eso necesita la profundidad y el movimiento que da el propio juego, y Roblox no los da) y añade algo
// de retraso (un fotograma más o menos). Roblox tiene que ir en ventana o pantalla completa sin bordes.
static class Pantalla
{
    public static readonly string[] Modos = { "Apagado", "Nitidez", "Escalado" };
    public static readonly string[] ModosDesc = {
        "Apagado.",
        "Encima de la ventana del juego, al mismo tamaño, con más nitidez.",
        "Pon el juego en una ventana más pequeña (va a más FPS): se agranda a toda la pantalla y se le da nitidez." };
    public static readonly int[] Intensidades = { 25, 50, 75, 100 };

    static readonly string Archivo = Path.Combine(App.Cache, "encima.txt");
    public static int Modo, Intensidad = 50, Pasadas = 1;
    public static string Proceso = "", JuegoId = "";
    // (1.0.17) «Directo»: a toda la pantalla, sea lo que sea lo que tengas delante.
    public static bool Directo; public static int DirIntensidad = 50, DirPasadas = 1, DirModo = 1;
    public static readonly string[] DirModos = { "Apagado", "Nitidez", "Nitidez fuerte" };
    static readonly string ArchivoDir = Path.Combine(App.Cache, "directo.txt");
    public static void PonerDirecto(int modo, int intensidad, int pasadas)
    {
        Cargar();
        DirModo = Math.Max(0, Math.Min(2, modo)); Directo = DirModo > 0; DirIntensidad = intensidad; DirPasadas = Math.Max(1, Math.Min(10, pasadas));
        try { Directory.CreateDirectory(Path.GetDirectoryName(ArchivoDir)); File.WriteAllText(ArchivoDir, DirModo + ";" + DirIntensidad + ";" + DirPasadas); } catch { }
        if (Directo || Modo != 0) Arrancar(); else Parar();
    } // el juego en el que está puesto (uno a la vez)
    static bool cargado;
    public static string Estado = "";

    public static void Cargar()
    {
        if (cargado) return; cargado = true;
        try
        {
            if (File.Exists(ArchivoDir))
            {
                string[] q = File.ReadAllText(ArchivoDir).Split(';'); int w;
                if (q.Length > 0 && int.TryParse(q[0], out w) && w >= 0 && w <= 2) { DirModo = w == 0 ? 1 : w; Directo = w > 0; }
                if (q.Length > 1 && int.TryParse(q[1], out w) && w >= 0 && w <= 100) DirIntensidad = w;
                if (q.Length > 2 && int.TryParse(q[2], out w) && w >= 1 && w <= 10) DirPasadas = w;
            }
            if (!File.Exists(Archivo)) return;
            string[] p = File.ReadAllText(Archivo).Split(';');
            int v;
            if (p.Length > 0 && int.TryParse(p[0], out v) && v >= 0 && v < Modos.Length) Modo = v;
            if (p.Length > 1 && int.TryParse(p[1], out v) && v >= 0 && v <= 100) Intensidad = v;
            if (p.Length > 2 && int.TryParse(p[2], out v) && v >= 1 && v <= 10) Pasadas = v;
            if (p.Length > 3) Proceso = p[3];
            if (p.Length > 4) JuegoId = p[4];
        }
        catch { }
    }

    public static int ModoDe(Juego j) { Cargar(); return j != null && j.Id == JuegoId ? Modo : 0; }
    public static void Poner(Juego j, int modo, int intensidad, int pasadas)
    {
        Cargar();
        Modo = modo; Intensidad = intensidad; Pasadas = Math.Max(1, Math.Min(10, pasadas));
        JuegoId = j.Id; Proceso = Path.GetFileNameWithoutExtension(j.Exe ?? "");
        try { Directory.CreateDirectory(Path.GetDirectoryName(Archivo)); File.WriteAllText(Archivo, Modo + ";" + Intensidad + ";" + Pasadas + ";" + Proceso + ";" + JuegoId); } catch { }
        if (Modo == 0 && !Directo) Parar(); else Arrancar();
    }

    // Sale en los juegos donde no se puede tocar nada (antitrampas): Fortnite, Rocket League, Roblox...
    public static bool Admite(Juego j)
    {
        if (j == null) return false;
        if (Instalador.Blindado(j) != null) return true;
        string n = (Path.GetFileNameWithoutExtension(j.Exe ?? "") + " " + (j.Nombre ?? "")).ToLowerInvariant();
        return n.Contains("roblox") || n.Contains("rocketleague") || n.Contains("rocket league") || n.Contains("fortnite") || EsMinecraft(j);
    }
    // (1.0.19) Minecraft: Java va en OpenGL (OptiScaler y RenoDX no sirven) y Bedrock es una app protegida de la tienda:
    // por encima de la pantalla (y UniShade) es lo que funciona en los dos. Sus otras opciones siguen saliendo.
    public static bool EsMinecraft(Juego j)
    {
        if (j == null) return false;
        string n = (Path.GetFileNameWithoutExtension(j.Exe ?? "") + " " + (j.Nombre ?? "")).ToLowerInvariant();
        return n.Contains("minecraft") || n.Contains("javaw") || n.Contains("prismlauncher") || n.Contains("tlauncher") || n.Contains("lunarclient") || n.Contains("badlion");
    }

    // ---------- la ventana de encima ----------
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Point p);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    sealed class Capa : Form
    {
        public Bitmap Cuadro; readonly object cerrojo = new object();
        public Capa()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black; DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8000000 | 0x8; // capas, deja pasar el ratón, sin barra de tareas, sin foco, encima
                return cp;
            }
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetLayeredWindowAttributes(Handle, 0, 255, 2);
            try { SetWindowDisplayAffinity(Handle, 0x11); } catch { } // WDA_EXCLUDEFROMCAPTURE: la captura ve el juego, no esta capa
        }
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        public void Poner(Bitmap b) { lock (cerrojo) { if (Cuadro != null) Cuadro.Dispose(); Cuadro = b; } Invalidate(); }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            lock (cerrojo)
            {
                if (Cuadro == null) { e.Graphics.Clear(Color.Black); return; }
                e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor; e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                e.Graphics.CompositingMode = CompositingMode.SourceCopy;
                e.Graphics.DrawImage(Cuadro, 0, 0, ClientSize.Width, ClientSize.Height);
            }
        }
    }

    static Thread hilo; static volatile bool seguir; static Capa capa; static SynchronizationContext ui;

    public static void Iniciar() { ui = SynchronizationContext.Current; Cargar(); if (Modo != 0 || Directo) Arrancar(); }

    static void Arrancar()
    {
        if (hilo != null && hilo.IsAlive) return;
        if (ui == null) ui = SynchronizationContext.Current;
        seguir = true;
        hilo = new Thread(Bucle) { IsBackground = true, Name = "encima", Priority = ThreadPriority.AboveNormal };
        hilo.Start();
    }

    public static void Parar()
    {
        seguir = false;
        EnUi(() => { if (capa != null) { capa.Hide(); } });
        Estado = "";
    }

    static void EnUi(Action a) { try { if (ui != null) ui.Post(_ => { try { a(); } catch { } }, null); } catch { } }

    static IntPtr VentanaRoblox()
    {
        List<string> ns = new List<string>();
        if (Proceso.Length > 0) ns.Add(Proceso);
        if (Proceso.StartsWith("Fortnite", StringComparison.OrdinalIgnoreCase)) ns.AddRange(new[] { "FortniteClient-Win64-Shipping", "FortniteClient-Win64-Shipping_EAC_EOS" });
        if (Proceso.StartsWith("Roblox", StringComparison.OrdinalIgnoreCase)) ns.AddRange(new[] { "RobloxPlayerBeta", "RobloxPlayer" });
        string pl = Proceso.ToLowerInvariant();
        if (pl.Contains("minecraft") || pl.Contains("launcher") || pl.Contains("lunar") || pl.Contains("badlion") || pl == "javaw" || pl == "java")
            ns.AddRange(new[] { "Minecraft.Windows", "javaw", "java", "Lunar Client", "Badlion Client" }); // la ventana del juego es de Java o de Bedrock, no del launcher
        foreach (string n in ns)
            foreach (Process p in Process.GetProcessesByName(n))
                try { if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; } catch { } finally { p.Dispose(); }
        return IntPtr.Zero;
    }

    static void Bucle()
    {
        Stopwatch sw = Stopwatch.StartNew(); int cuadros = 0; double ultimo = 0;
        IntPtr rob = IntPtr.Zero; double buscado = -10;
        while (seguir)
        {
            double t0 = sw.Elapsed.TotalSeconds;
            try
            {
                if (Directo)
                {
                    // A toda la pantalla principal: no hace falta que haya ningún juego delante.
                    Rectangle sb = Screen.PrimaryScreen.Bounds;
                    Bitmap dc = new Bitmap(sb.Width, sb.Height, PixelFormat.Format32bppRgb);
                    using (Graphics g = Graphics.FromImage(dc)) g.CopyFromScreen(sb.Location, Point.Empty, sb.Size, CopyPixelOperation.SourceCopy);
                    float kd = DirIntensidad / 100f;
                    for (int i = 0; i < DirPasadas + (DirModo == 2 ? 1 : 0); i++) Nitidez(dc, kd, i); // «fuerte»: una pasada más
                    Encima.Aplicar(dc);
                    Rectangle dd = sb;
                    EnUi(() =>
                    {
                        if (!seguir || !Directo) { dc.Dispose(); return; }
                        if (capa == null || capa.IsDisposed) capa = new Capa();
                        if (capa.Bounds != dd) capa.Bounds = dd;
                        if (!capa.Visible) capa.Show();
                        capa.Poner(dc);
                    });
                    cuadros++;
                    if (t0 - ultimo >= 1) { Estado = "Directo · " + Math.Round(cuadros / (t0 - ultimo)) + " FPS · " + sb.Width + "×" + sb.Height; cuadros = 0; ultimo = t0; }
                    double dtd = sw.Elapsed.TotalSeconds - t0; int fd = (int)((Encima.Intervalo - dtd) * 1000);
                    if (fd > 0) Thread.Sleep(fd);
                    continue;
                }
                if (Modo == 0) { EnUi(() => { if (capa != null && capa.Visible) capa.Hide(); }); Thread.Sleep(250); continue; }
                if (rob == IntPtr.Zero || t0 - buscado > 3) { rob = VentanaRoblox(); buscado = t0; }
                uint pidFg, pidRob; GetWindowThreadProcessId(GetForegroundWindow(), out pidFg);
                GetWindowThreadProcessId(rob, out pidRob);
                if (rob == IntPtr.Zero || IsIconic(rob) || pidFg != pidRob)
                {
                    Estado = rob == IntPtr.Zero ? "Esperando a que abras el juego…" : "En pausa (el juego no está delante)";
                    EnUi(() => { if (capa != null && capa.Visible) capa.Hide(); });
                    Thread.Sleep(250); continue;
                }
                RECT rc; GetClientRect(rob, out rc); Point o = new Point(0, 0); ClientToScreen(rob, ref o);
                Rectangle src = new Rectangle(o.X, o.Y, rc.R - rc.L, rc.B - rc.T);
                if (src.Width < 64 || src.Height < 64) { Thread.Sleep(200); continue; }
                Rectangle dst = Modo == 2 ? Screen.FromHandle(rob).Bounds : src;
                // En «Escalado» la imagen final no pasa de 1440p de alto: la nitidez en el procesador tiene un límite.
                int ow = dst.Width, oh = dst.Height;
                if (Modo == 2 && oh > 1440) { ow = ow * 1440 / oh; oh = 1440; }
                if (Modo == 1) { ow = src.Width; oh = src.Height; }

                Bitmap cap = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppRgb);
                using (Graphics g = Graphics.FromImage(cap)) g.CopyFromScreen(src.Location, Point.Empty, src.Size, CopyPixelOperation.SourceCopy);
                Bitmap fin = cap;
                if (ow != src.Width || oh != src.Height)
                {
                    fin = new Bitmap(ow, oh, PixelFormat.Format32bppRgb);
                    using (Graphics g = Graphics.FromImage(fin))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.DrawImage(cap, new Rectangle(0, 0, ow, oh));
                    }
                    cap.Dispose();
                }
                for (int i = 0; i < Pasadas; i++) Nitidez(fin, Intensidad / 100f, i);
                Encima.Aplicar(fin);   // (1.0.27) estilo, contraste, saturación y brillo
                Rectangle donde = dst;
                EnUi(() =>
                {
                    if (!seguir) { fin.Dispose(); return; }
                    if (capa == null || capa.IsDisposed) capa = new Capa();
                    if (capa.Bounds != donde) capa.Bounds = donde;
                    if (!capa.Visible) capa.Show();
                    capa.Poner(fin);
                });
                cuadros++;
                if (t0 - ultimo >= 1) { Estado = "Activo · " + Math.Round(cuadros / (t0 - ultimo)) + " FPS · " + ow + "×" + oh; cuadros = 0; ultimo = t0; }
            }
            catch (Exception ex) { Estado = "Error: " + ex.Message; Thread.Sleep(500); }
            double dt = sw.Elapsed.TotalSeconds - t0;
            int falta = (int)((Encima.Intervalo - dt) * 1000);   // (1.0.27) FPS máx. elegido (menos FPS = menos procesador)
            if (falta > 0) Thread.Sleep(falta);
        }
        EnUi(() => { if (capa != null) capa.Hide(); });
    }

    // Nitidez adaptativa (como AMD CAS): cada píxel se separa de la media de sus 4 vecinos, con un límite que sale del
    // contraste de su zona (en zonas ya contrastadas se refuerza menos: sin halos ni ruido).
    // (1.0.29) Sin granulado: lo que apenas cambia (ruido, degradados) no se toca, y cada pasada de más es más suave y
    // pide más contraste para actuar. Así se puede llegar a x10 sin que la imagen se llene de grano.
    static void Nitidez(Bitmap b, float k, int pasada)
    {
        if (k <= 0) return;
        int umbral = 10 + 4 * pasada;
        k = k / (1 + 0.35f * pasada);
        Rectangle r = new Rectangle(0, 0, b.Width, b.Height);
        BitmapData bd = b.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        int w = b.Width, h = b.Height, st = bd.Stride / 4;
        int[] px = new int[st * h], o = new int[st * h];
        Marshal.Copy(bd.Scan0, px, 0, px.Length);
        // (1.0.24) Como CAS: el peso no pasa de -1/5. Antes podía pasar de -1/4 (Nitidez fuerte a 75-100 %)
        // y el divisor (1 + 4·peso) llegaba a 0 o menos: la pantalla se quedaba en blanco.
        float amt = 0.2f * Math.Max(0.15f, Math.Min(1f, k));
        Parallel.For(0, h, y =>
        {
            int fila = y * st;
            for (int x = 0; x < w; x++)
            {
                int i = fila + x, c = px[i];
                if (x == 0 || y == 0 || x == w - 1 || y == h - 1) { o[i] = c; continue; }
                int n = px[i - st], s = px[i + st], e = px[i + 1], wv = px[i - 1];
                int res = 0;
                for (int sh = 0; sh <= 16; sh += 8)
                {
                    int cc = (c >> sh) & 255, a1 = (n >> sh) & 255, a2 = (s >> sh) & 255, a3 = (e >> sh) & 255, a4 = (wv >> sh) & 255;
                    int mn = Math.Min(cc, Math.Min(Math.Min(a1, a2), Math.Min(a3, a4))), mx = Math.Max(cc, Math.Max(Math.Max(a1, a2), Math.Max(a3, a4)));
                    if (mx - mn < umbral) { res |= cc << sh; continue; }   // casi plano: es ruido, no un borde
                    float lim = Math.Min(mn, 255 - mx) / (float)Math.Max(1, mx);            // CAS: menos donde ya hay contraste
                    float peso = -amt * (float)Math.Sqrt(Math.Max(0f, Math.Min(1f, lim)));
                    float v = (cc + peso * (a1 + a2 + a3 + a4)) / (1 + 4 * peso);
                    int vi = v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5f);
                    res |= vi << sh;
                }
                o[i] = res | unchecked((int)0xFF000000);
            }
        });
        Marshal.Copy(o, 0, bd.Scan0, o.Length);
        b.UnlockBits(bd);
    }
}

// NVIDIA MANAGER - instalador. Lleva el programa dentro (recurso "app.exe"), lo copia a
// %LOCALAPPDATA%\Programs\NVIDIA MANAGER, crea el acceso directo del escritorio y del menú Inicio
// y lo registra en "Aplicaciones instaladas" de Windows para poder desinstalarlo. No pide administrador.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class SetupMain
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Setup());
    }
}

sealed class Setup : Form
{
    static readonly Color Verde = Color.FromArgb(0x2E, 0xE5, 0x9D), Fondo = Color.FromArgb(10, 14, 13), Texto = Color.FromArgb(232, 240, 236), Gris = Color.FromArgb(140, 156, 150);
    static readonly Font FT = new Font("Segoe UI Semibold", 20f), FS = new Font("Segoe UI", 9.5f), FB = new Font("Segoe UI Semibold", 10.5f), FP = new Font("Segoe UI", 8.5f);
    const string Nombre = "NVIDIA MANAGER";
    static string Carpeta { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\NVIDIA MANAGER"); } }
    static string Exe { get { return Path.Combine(Carpeta, "NVIDIA MANAGER.exe"); } }
    static string AccesoEscritorio { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NVIDIA MANAGER.lnk"); } }
    static string AccesoInicio { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NVIDIA MANAGER.lnk"); } }

    readonly Bitmap logo;
    readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer { Interval = 15 };
    readonly Stopwatch reloj = Stopwatch.StartNew();
    bool escritorio = true, abrir = true;
    int estado; // 0 = listo para instalar, 1 = instalando, 2 = hecho, 3 = error
    volatile bool preparando;
    float progreso, progresoVisto, intro, hovI, hovE, hovA, hovX, hecho;
    string error = "";
    string hov = "";

    public Setup()
    {
        Text = "Instalar " + Nombre;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(520, 360);
        BackColor = Fondo;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png")) logo = new Bitmap(s);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        tm.Tick += (s, e) => Paso();
        tm.Start();
    }

    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { int r = 2; DwmSetWindowAttribute(Handle, 33, ref r, 4); } catch { } }

    static float Ir(float v, float t, float vel, float dt) { return v + (t - v) * (1 - (float)Math.Exp(-vel * dt)); }
    double ultimo;
    void Paso()
    {
        double now = reloj.Elapsed.TotalSeconds; float dt = (float)Math.Min(0.05, now - ultimo); ultimo = now;
        intro = Ir(intro, 1, 7, dt);
        hovI = Ir(hovI, hov == "i" ? 1 : 0, 14, dt); hovE = Ir(hovE, hov == "e" ? 1 : 0, 14, dt);
        hovA = Ir(hovA, hov == "a" ? 1 : 0, 14, dt); hovX = Ir(hovX, hov == "x" ? 1 : 0, 14, dt);
        progresoVisto = Ir(progresoVisto, progreso, 6, dt);
        hecho = Ir(hecho, estado == 2 ? 1 : 0, 6, dt);
        Invalidate();
    }

    RectangleF RBoton { get { return new RectangleF(40, 286, 440, 46); } }
    RectangleF RCerrar { get { return new RectangleF(ClientSize.Width - 44, 10, 32, 32); } }
    RectangleF RChk(int i) { return new RectangleF(40, 196 + i * 34, 300, 26); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        string h = RCerrar.Contains(e.Location) ? "x" : RBoton.Contains(e.Location) && estado != 1 ? "i" : estado == 0 && RChk(0).Contains(e.Location) ? "e" : estado == 0 && RChk(1).Contains(e.Location) ? "a" : "";
        hov = h; Cursor = h.Length > 0 ? Cursors.Hand : Cursors.Default;
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hov = ""; }

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, int w, int l);
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (hov == "" && e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (hov == "x") { if (estado != 1) Close(); return; }
        if (hov == "e") escritorio = !escritorio;
        if (hov == "a") abrir = !abrir;
        if (hov == "i")
        {
            if (estado == 0 || estado == 3) Instalar();
            else if (estado == 2) { if (abrir) Abrir(); Close(); }
        }
    }

    void Abrir() { try { Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = Carpeta, UseShellExecute = true }); } catch { } }

    void Instalar()
    {
        estado = 1; progreso = 0.05f; error = "";
        bool esc = escritorio;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                // Si está abierto, se cierra (si no, no se puede reemplazar el archivo).
                foreach (Process p in Process.GetProcessesByName("NVIDIA MANAGER"))
                    try { if (string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) { p.CloseMainWindow(); if (!p.WaitForExit(4000)) p.Kill(); } } catch { }
                Fijar(0.2f);
                Directory.CreateDirectory(Carpeta);
                string tmp = Exe + ".nuevo";
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.exe"))
                using (FileStream f = File.Create(tmp))
                {
                    byte[] buf = new byte[81920]; long total = s.Length, hechoB = 0; int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) { f.Write(buf, 0, n); hechoB += n; Fijar(0.2f + 0.45f * hechoB / Math.Max(1, total)); }
                }
                if (File.Exists(Exe)) File.Delete(Exe);
                File.Move(tmp, Exe);
                Thread.Sleep(150);
                // Si el usuario no quiere acceso en el escritorio, la app tampoco lo vuelve a crear.
                string marca = Path.Combine(Carpeta, "sin-acceso-escritorio");
                if (esc) { if (File.Exists(marca)) File.Delete(marca); Acceso(AccesoEscritorio); }
                else { File.WriteAllText(marca, "1"); if (File.Exists(AccesoEscritorio)) File.Delete(AccesoEscritorio); }
                Fijar(0.8f);
                Acceso(AccesoInicio);
                Registrar();
                SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
                // (1.0.16) Lo necesario para funcionar: ReShade (de reshade.me) y el modelo de DLSS 5, ya bajados.
                Fijar(0.85f); preparando = true;
                try
                {
                    using (Process pp = Process.Start(new ProcessStartInfo(Exe, "--preparar") { WorkingDirectory = Carpeta, UseShellExecute = false, CreateNoWindow = true }))
                        if (pp != null && !pp.WaitForExit(10 * 60 * 1000)) { try { pp.Kill(); } catch { } }
                }
                catch { }
                preparando = false;
                Fijar(1f);
                Thread.Sleep(250);
                BeginInvoke((Action)(() => { estado = 2; Tono(); }));
            }
            catch (Exception e) { BeginInvoke((Action)(() => { estado = 3; error = e.Message; progreso = 0; })); }
        });
    }

    void Fijar(float p) { try { BeginInvoke((Action)(() => progreso = Math.Max(progreso, p))); } catch { } }

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);

    static void Acceso(string lnkRuta)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object sh = Activator.CreateInstance(t);
        try
        {
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkRuta });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { Exe });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Carpeta });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "NVIDIA MANAGER - Reflex 2, DLSS 5 y Multi Frame Generation" });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { Exe + ",0" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            Marshal.ReleaseComObject(lnk);
        }
        finally { Marshal.ReleaseComObject(sh); }
    }

    static void Registrar()
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\NVIDIA MANAGER"))
        {
            string ver = FileVersionInfo.GetVersionInfo(Exe).ProductVersion ?? "1.0.0";
            k.SetValue("DisplayName", Nombre);
            k.SetValue("DisplayVersion", ver);
            k.SetValue("Publisher", "Comunidad (sin relación con NVIDIA Corporation)");
            k.SetValue("DisplayIcon", Exe + ",0");
            k.SetValue("InstallLocation", Carpeta);
            k.SetValue("UninstallString", "\"" + Exe + "\" --desinstalar");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            long kb = new FileInfo(Exe).Length / 1024;
            k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
        }
    }

    // Sonidito corto y bajito al terminar.
    static void Tono()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                int sr = 44100; double dur = 0.5; int n = (int)(sr * dur);
                double[] f = { 659.25, 830.61, 987.77, 1318.5 };
                short[] d = new short[n];
                for (int i = 0; i < n; i++)
                {
                    double t = i / (double)sr, v = 0;
                    for (int k = 0; k < f.Length; k++)
                    {
                        double t0 = k * 0.075; if (t < t0) continue;
                        double tt = t - t0, env = Math.Min(1, tt * 200) * Math.Exp(-tt * 7);
                        v += (Math.Sin(2 * Math.PI * f[k] * tt) + 0.25 * Math.Sin(4 * Math.PI * f[k] * tt)) * env;
                    }
                    d[i] = (short)(Math.Max(-1, Math.Min(1, v * 0.11)) * 32767);
                }
                using (MemoryStream ms = new MemoryStream())
                using (BinaryWriter w = new BinaryWriter(ms))
                {
                    w.Write("RIFF".ToCharArray()); w.Write(36 + n * 2); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
                    w.Write(sr); w.Write(sr * 2); w.Write((short)2); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(n * 2);
                    foreach (short s in d) w.Write(s);
                    ms.Position = 0;
                    using (System.Media.SoundPlayer sp = new System.Media.SoundPlayer(ms)) sp.PlaySync();
                }
            }
            catch { }
        });
    }

    // ---------- dibujo ----------
    static GraphicsPath Round(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath(); rad = Math.Max(0.5f, Math.Min(rad, Math.Min(r.Width, r.Height) / 2)); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
    static Color Al(Color c, float a) { return Color.FromArgb(Math.Max(0, Math.Min(255, (int)(255 * a))), c); }
    static Color Mix(Color a, Color b, float t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
    static void Fill(Graphics g, RectangleF r, float rad, Color c) { using (GraphicsPath p = Round(r, rad)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p); }
    static void Txt(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h = StringAlignment.Near)
    {
        using (StringFormat sf = new StringFormat { Alignment = h, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter }) using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, r, sf);
    }

    Bitmap fondoCache;
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; int W = ClientSize.Width, H = ClientSize.Height;
        if (fondoCache == null)
        {
            fondoCache = new Bitmap(W, H);
            using (Graphics f = Graphics.FromImage(fondoCache))
            {
                f.SmoothingMode = SmoothingMode.AntiAlias;
                using (LinearGradientBrush lg = new LinearGradientBrush(new Rectangle(0, 0, W, H), Mix(Fondo, Verde, 0.07f), Color.FromArgb(5, 8, 7), 90f)) f.FillRectangle(lg, 0, 0, W, H);
                using (GraphicsPath gp = new GraphicsPath())
                {
                    gp.AddEllipse(-W * 0.3f, -H * 0.6f, W * 1.1f, H * 1.1f);
                    using (PathGradientBrush pg = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(40, Verde), SurroundColors = new[] { Color.FromArgb(0, Verde) } }) f.FillPath(pg, gp);
                }
                using (Pen p = new Pen(Al(Verde, 0.35f))) f.DrawRectangle(p, 0, 0, W - 1, H - 1);
            }
        }
        g.DrawImageUnscaled(fondoCache, 0, 0);
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        float t = (float)reloj.Elapsed.TotalSeconds;
        float sube = (1 - intro) * 14;
        // Logo (respira suave) y título.
        float ls = 74 + (float)Math.Sin(t * 2) * 1.2f + 6 * hecho;
        g.DrawImage(logo, new RectangleF(40 + 37 - ls / 2, 42 + 37 - ls / 2 + sube, ls, ls));
        Txt(g, Nombre, FT, Al(Texto, intro), new RectangleF(130, 44 + sube, 360, 40));
        Txt(g, estado == 2 ? "Instalado. Ya lo tienes en el escritorio." : "Reflex 2, DLSS 5 y Multi Frame Generation para tus juegos", FS, Al(Gris, intro), new RectangleF(132, 82 + sube, 370, 24));

        // Dónde se instala.
        Fill(g, new RectangleF(40, 136, 440, 44), 10, Color.FromArgb(120, 0, 0, 0));
        Txt(g, "Se instala en", FP, Gris, new RectangleF(54, 138, 400, 18));
        Txt(g, Carpeta, FS, Texto, new RectangleF(54, 155, 420, 22));

        if (estado == 0 || estado == 3)
        {
            Check(g, RChk(0), "Crear acceso directo en el escritorio", escritorio, hovE);
            Check(g, RChk(1), "Abrir NVIDIA MANAGER al terminar", abrir, hovA);
            if (estado == 3) Txt(g, "No se pudo instalar: " + error, FP, Color.FromArgb(255, 110, 110), new RectangleF(40, 262, 440, 20));
        }
        else
        {
            // Barra de progreso con brillo que pasa.
            RectangleF pr = new RectangleF(40, 222, 440, 10);
            Fill(g, pr, 5, Color.FromArgb(40, 255, 255, 255));
            float w = Math.Max(10, pr.Width * progresoVisto);
            using (GraphicsPath p = Round(new RectangleF(pr.X, pr.Y, w, pr.Height), 5))
            using (LinearGradientBrush lg = new LinearGradientBrush(pr, Mix(Verde, Color.White, 0.25f), Mix(Verde, Color.Black, 0.2f), 0f)) g.FillPath(lg, p);
            float sx = pr.X + ((t * 260) % (pr.Width + 120)) - 60;
            if (estado == 1)
            {
                g.SetClip(new RectangleF(pr.X, pr.Y, w, pr.Height));
                using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(sx - 40, 0, 80, 10), Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0f))
                {
                    lg.InterpolationColors = new ColorBlend { Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(120, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) }, Positions = new[] { 0f, 0.5f, 1f } };
                    g.FillRectangle(lg, sx - 40, pr.Y, 80, pr.Height);
                }
                g.ResetClip();
            }
            Txt(g, estado == 1 ? (preparando ? "Bajando ReShade y el modelo de DLSS 5 (unos 190 MB)…" : "Instalando… " + (int)(progresoVisto * 100) + " %") : "✓  Todo listo", FB, estado == 2 ? Verde : Texto, new RectangleF(40, 240, 440, 26));
        }

        // Botón principal.
        RectangleF b = RBoton;
        float bh = estado == 1 ? 0 : hovI;
        b.Inflate(2 * bh, 2 * bh);
        Color c1 = estado == 1 ? Color.FromArgb(50, 62, 58) : Mix(Verde, Color.White, 0.12f * bh), c2 = estado == 1 ? Color.FromArgb(40, 50, 47) : Mix(Verde, Color.Black, 0.3f);
        using (GraphicsPath p = Round(b, 12)) using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(b.X, b.Y - 1, b.Width, b.Height + 2), c1, c2, 90f)) g.FillPath(lg, p);
        string bt = estado == 0 ? "Instalar" : estado == 1 ? "Instalando…" : estado == 2 ? (abrir ? "Abrir NVIDIA MANAGER" : "Cerrar") : "Reintentar";
        Txt(g, bt, FB, estado == 1 ? Gris : Color.FromArgb(8, 20, 14), b, StringAlignment.Center);

        // Cerrar.
        RectangleF x = RCerrar;
        Fill(g, x, 16, Color.FromArgb((int)(20 + 60 * hovX), 255, 90, 90));
        using (Pen p = new Pen(Mix(Gris, Color.White, hovX), 1.6f)) { float cx = x.X + 16, cy = x.Y + 16; g.DrawLine(p, cx - 5, cy - 5, cx + 5, cy + 5); g.DrawLine(p, cx + 5, cy - 5, cx - 5, cy + 5); }

        Txt(g, "Proyecto de la comunidad, sin relación con NVIDIA Corporation.", FP, Al(Gris, 0.7f), new RectangleF(0, H - 22, W, 18), StringAlignment.Center);

        if (intro < 0.995f) using (SolidBrush vb = new SolidBrush(Color.FromArgb((int)(255 * (1 - intro)), 6, 9, 8))) g.FillRectangle(vb, 0, 0, W, H);
    }

    void Check(Graphics g, RectangleF r, string texto, bool on, float h)
    {
        RectangleF bx = new RectangleF(r.X, r.Y + 3, 20, 20);
        Fill(g, bx, 6, on ? Verde : Color.FromArgb((int)(40 + 30 * h), 255, 255, 255));
        if (on) using (Pen p = new Pen(Color.FromArgb(8, 20, 14), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(bx.X + 5, bx.Y + 10.5f), new PointF(bx.X + 8.5f, bx.Y + 14), new PointF(bx.X + 15, bx.Y + 6.5f) });
        Txt(g, texto, FS, Mix(Texto, Color.White, h), new RectangleF(r.X + 30, r.Y, r.Width - 30, r.Height));
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// (1.0.27) Más ajustes para «Por encima de la pantalla» y un menú encima del juego que se abre con una tecla (Insert de
// serie). La tecla se lee con GetAsyncKeyState solo cuando el juego está delante: no se le quita a nadie ni se mete
// nada en el juego. El menú tampoco sale en la captura (WDA_EXCLUDEFROMCAPTURE), así que no se le pasa el filtro.
static class Encima
{
    public static readonly string[] Estilos = { "Normal", "Natural", "Cinemático" };
    public static readonly int[] Fps = { 30, 60, 120, 144, 0 };   // 0 = ilimitado (1.0.28)
    public static string[] FpsNombres { get { return Fps.Select(f => f == 0 ? "Ilimitado" : f + " FPS").ToArray(); } }
    public static int Estilo, Contraste, Saturacion = 100, Brillo, FpsSel = 1, Tecla = (int)Keys.Insert;
    static readonly string Archivo = Path.Combine(App.Cache, "encima2.txt");
    static bool cargado;

    public static void Cargar()
    {
        if (cargado) return; cargado = true;
        try
        {
            int[] v = File.ReadAllText(Archivo).Split(';').Select(int.Parse).ToArray();
            Estilo = Math.Max(0, Math.Min(2, v[0])); Contraste = Math.Max(0, Math.Min(50, v[1])); Saturacion = Math.Max(0, Math.Min(200, v[2]));
            Brillo = Math.Max(-50, Math.Min(50, v[3])); FpsSel = Math.Max(0, Math.Min(Fps.Length - 1, v[4])); if (v[5] > 0) Tecla = v[5];
        }
        catch { }
    }
    public static void Guardar()
    {
        try { Directory.CreateDirectory(App.Cache); File.WriteAllText(Archivo, Estilo + ";" + Contraste + ";" + Saturacion + ";" + Brillo + ";" + FpsSel + ";" + Tecla); } catch { }
        tablas = null;
    }
    public static string NombreTecla(int k)
    {
        Keys t = (Keys)k;
        switch (t) { case Keys.Insert: return "Insert"; case Keys.Home: return "Inicio"; case Keys.End: return "Fin"; case Keys.PageUp: return "Re Pág"; case Keys.PageDown: return "Av Pág"; case Keys.Delete: return "Supr"; }
        return t.ToString();
    }
    public static double Intervalo { get { int f = Fps[Math.Max(0, Math.Min(Fps.Length - 1, FpsSel))]; return f == 0 ? 0 : 1.0 / f; } }

    // ---------- color: estilo, contraste, saturación y brillo ----------
    static byte[][] tablas; static float satTabla;
    static void Hacer()
    {
        // Estilo: Natural = algo más de vida y un pelín cálido; Cinemático = más contraste, menos color y tono de cine
        // (sombras frías, luces cálidas).
        float con = 1 + Contraste / 100f, sat = Saturacion / 100f, bri = Brillo;
        float[] tinteSombra = { 0, 0, 0 }, tinteLuz = { 0, 0, 0 };
        if (Estilo == 1) { con *= 1.04f; sat *= 1.08f; tinteLuz = new float[] { 4, 2, -2 }; }
        if (Estilo == 2) { con *= 1.16f; sat *= 0.86f; tinteSombra = new float[] { -6, 2, 8 }; tinteLuz = new float[] { 10, 4, -6 }; }
        byte[][] t = new byte[3][];
        for (int c = 0; c < 3; c++)
        {
            t[c] = new byte[256];
            for (int v = 0; v < 256; v++)
            {
                float x = (v - 128) * con + 128 + bri;
                float w = v / 255f;
                x += tinteSombra[c] * (1 - w) * (1 - w) + tinteLuz[c] * w * w;
                t[c][v] = (byte)(x < 0 ? 0 : x > 255 ? 255 : x + 0.5f);
            }
        }
        satTabla = sat; tablas = t;
    }
    public static bool Neutro { get { return Estilo == 0 && Contraste == 0 && Saturacion == 100 && Brillo == 0; } }
    public static void Aplicar(Bitmap b)
    {
        if (Neutro) return;
        if (tablas == null) Hacer();
        byte[] tr = tablas[0], tg = tablas[1], tb = tablas[2]; float s = satTabla;
        Rectangle r = new Rectangle(0, 0, b.Width, b.Height);
        BitmapData bd = b.LockBits(r, ImageLockMode.ReadWrite, PixelFormat.Format32bppRgb);
        int st = bd.Stride / 4, w = b.Width, h = b.Height;
        int[] px = new int[st * h];
        Marshal.Copy(bd.Scan0, px, 0, px.Length);
        bool conSat = Math.Abs(s - 1) > 0.005f;
        Parallel.For(0, h, y =>
        {
            int f = y * st;
            for (int x = 0; x < w; x++)
            {
                int c = px[f + x];
                int R = tr[(c >> 16) & 255], G = tg[(c >> 8) & 255], B = tb[c & 255];
                if (conSat)
                {
                    int l = (R * 77 + G * 150 + B * 29) >> 8;
                    R = (int)(l + (R - l) * s); G = (int)(l + (G - l) * s); B = (int)(l + (B - l) * s);
                    R = R < 0 ? 0 : R > 255 ? 255 : R; G = G < 0 ? 0 : G > 255 ? 255 : G; B = B < 0 ? 0 : B > 255 ? 255 : B;
                }
                px[f + x] = unchecked((int)0xFF000000) | (R << 16) | (G << 8) | B;
            }
        });
        Marshal.Copy(px, 0, bd.Scan0, px.Length);
        b.UnlockBits(bd);
    }

    // ---------- la tecla y el menú ----------
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    static SynchronizationContext ui; static Thread hilo; static MenuEncima menu; static IntPtr juegoVentana;
    public static Func<string, Juego> JuegoDe;   // nombre del proceso -> juego de la lista que admite «por encima»

    public static void Iniciar()
    {
        Cargar();
        ui = SynchronizationContext.Current;
        if (hilo != null) return;
        hilo = new Thread(() =>
        {
            bool antes = false;
            while (true)
            {
                Thread.Sleep(30);
                try
                {
                    bool ahora = (GetAsyncKeyState(Tecla) & 0x8000) != 0;
                    if (ahora && !antes)
                    {
                        IntPtr fg = GetForegroundWindow(); uint pid; GetWindowThreadProcessId(fg, out pid);
                        bool esMenu = pid == (uint)Process.GetCurrentProcess().Id;
                        string nombre = ""; try { using (Process p = Process.GetProcessById((int)pid)) nombre = p.ProcessName; } catch { }
                        Juego j = esMenu || JuegoDe == null ? null : JuegoDe(nombre);
                        if (esMenu && menu != null && menu.Visible) Post(() => Cerrar());
                        else if (j != null) { juegoVentana = fg; Post(() => Abrir(j, fg)); }
                    }
                    antes = ahora;
                }
                catch { }
            }
        }) { IsBackground = true, Name = "tecla-encima" };
        hilo.Start();
    }
    static void Post(Action a) { try { if (ui != null) ui.Post(_ => { try { a(); } catch { } }, null); } catch { } }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECTW r);
    [StructLayout(LayoutKind.Sequential)] struct RECTW { public int L, T, R, B; }

    static void Abrir(Juego j, IntPtr fg)
    {
        if (menu == null || menu.IsDisposed) menu = new MenuEncima();
        menu.Juego = j;
        RECTW r; Rectangle zona = Screen.FromHandle(fg).Bounds;
        if (GetWindowRect(fg, out r) && r.R - r.L > 200) zona = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        menu.Location = new Point(zona.X + Math.Max(16, (zona.Width - menu.Width) / 2), zona.Y + Math.Max(16, (zona.Height - menu.Height) / 2));
        menu.Show(); menu.Activate(); menu.Invalidate();
        Sonido.Abrir();
    }
    public static void Cerrar()
    {
        if (menu != null && menu.Visible) { menu.Hide(); Sonido.Clic(); }
        if (juegoVentana != IntPtr.Zero) SetForegroundWindow(juegoVentana);
    }
}

// El menú que sale encima del juego: mismos ajustes que la caja de NVIDIA MANAGER.
sealed class MenuEncima : Form
{
    public Juego Juego;
    readonly List<KeyValuePair<RectangleF, Action<float>>> zonas = new List<KeyValuePair<RectangleF, Action<float>>>();
    Action<float> arrastre; RectangleF arrastreR;
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);

    public MenuEncima()
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
        Size = new Size(560, 560); BackColor = Color.FromArgb(14, 20, 19); DoubleBuffered = true; KeyPreview = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Deactivate += (s, e) => { if (Visible) Hide(); };
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape || (int)e.KeyCode == Encima.Tecla) { e.SuppressKeyPress = true; Encima.Cerrar(); } };
    }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x8; return cp; } }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { SetWindowDisplayAffinity(Handle, 0x11); } catch { }
        try { System.Drawing.Drawing2D.GraphicsPath gp = new System.Drawing.Drawing2D.GraphicsPath(); int r = 18; gp.AddArc(0, 0, r * 2, r * 2, 180, 90); gp.AddArc(Width - r * 2, 0, r * 2, r * 2, 270, 90); gp.AddArc(Width - r * 2, Height - r * 2, r * 2, r * 2, 0, 90); gp.AddArc(0, Height - r * 2, r * 2, r * 2, 90, 90); gp.CloseFigure(); Region = new Region(gp); } catch { }
    }

    void Poner(int modo, int inten, int pas) { if (Juego != null) Pantalla.Poner(Juego, modo, inten, pas); Invalidate(); }
    int ModoActual { get { return Juego == null ? 0 : Pantalla.ModoDe(Juego); } }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        zonas.Clear();
        g.Clear(Color.FromArgb(14, 20, 19));
        Ui.Borde(g, new RectangleF(1, 1, Width - 3, Height - 3), 18, Ui.Al(Ui.Ac, 0.55f), 1.5f);
        Ui.Glow(g, 120, 0, 260, 40, Ui.Ac, 60);
        Ui.Txt(g, "Por encima de la pantalla", Ui.F12b, Color.White, new RectangleF(22, 14, Width - 44, 26));
        Ui.Txt(g, (Juego != null ? Juego.Nombre + " · " : "") + Encima.NombreTecla(Encima.Tecla) + " o Esc para cerrar", Ui.F8, Ui.Gris, new RectangleF(22, 40, Width - 44, 18));
        float y = 70, lx = 22, cx = 140, an = Width - 22 - cx;
        int m = ModoActual;
        Seg(g, ref y, lx, cx, an, "Modo", Pantalla.Modos, m, k => Poner(k, Pantalla.Intensidad, Pantalla.Pasadas));
        Seg(g, ref y, lx, cx, an, "Estilo", Encima.Estilos, Encima.Estilo, k => { Encima.Estilo = k; Encima.Guardar(); });
        Barra(g, ref y, lx, cx, an, "Intensidad", Pantalla.Intensidad, 1, 100, "%", v => Poner(Math.Max(1, m), v, Pantalla.Pasadas));
        Barra(g, ref y, lx, cx, an, "Pasadas", Pantalla.Pasadas, 1, 10, "x", v => Poner(Math.Max(1, m), Pantalla.Intensidad, v));
        Barra(g, ref y, lx, cx, an, "Contraste", Encima.Contraste, 0, 50, "%", v => { Encima.Contraste = v; Encima.Guardar(); });
        Barra(g, ref y, lx, cx, an, "Saturación", Encima.Saturacion, 0, 200, "%", v => { Encima.Saturacion = v; Encima.Guardar(); });
        Barra(g, ref y, lx, cx, an, "Brillo", Encima.Brillo, -50, 50, "", v => { Encima.Brillo = v; Encima.Guardar(); });
        Seg(g, ref y, lx, cx, an, "FPS máx.", Encima.FpsNombres, Encima.FpsSel, k => { Encima.FpsSel = k; Encima.Guardar(); });
        // DLSS 5 de verdad por encima (UniShade): en Roblox es lo que más se nota.
        Seg(g, ref y, lx, cx, an, "DLSS 5", new[] { "Apagado", Unishade.Preparando ? "Instalando…" : "Encendido (UniShade)" }, Unishade.Encendido ? 1 : 0, k =>
        {
            Unishade.Encendido = k == 1; Unishade.Guardar();
            ThreadPool.QueueUserWorkItem(_ => { try { if (k == 1) Unishade.Encender(); else Unishade.Apagar(); } catch { } });
        });
        Barra(g, ref y, lx, cx, an, "DLSS 5 fuerza", Unishade.Intensidad, 0, 100, "%", v => { Unishade.Intensidad = v; Unishade.Aplicar(); });
        Ui.Txt(g, m == 0 ? "Apagado: elige Nitidez o Escalado." : Pantalla.Estado, Ui.F9, m == 0 ? Ui.Gris : Ui.Verde, new RectangleF(lx, y + 2, Width - 44, 20));
    }

    void Etiqueta(Graphics g, float y, float lx, float cx, string t) { Ui.Txt(g, t.ToUpperInvariant(), Ui.F7b, Ui.Al(Ui.Ac, 0.9f), new RectangleF(lx, y, cx - lx - 4, 32)); }
    void Seg(Graphics g, ref float y, float lx, float cx, float an, string t, string[] ops, int sel, Action<int> poner)
    {
        Etiqueta(g, y, lx, cx, t);
        RectangleF s = new RectangleF(cx, y, an, 32);
        Ui.Fill(g, s, 16, Ui.Al(Color.Black, 0.4f));
        float w = (s.Width - 4) / ops.Length;
        for (int i = 0; i < ops.Length; i++)
        {
            RectangleF r = new RectangleF(s.X + 2 + i * w, s.Y + 2, w, s.Height - 4);
            if (i == sel) Ui.Grad(g, r, 14, Ui.Mix(Ui.Ac, Color.White, 0.1f), Ui.Mix(Ui.Ac, Color.Black, 0.3f), 90);
            Ui.Txt(g, ops[i], Ui.F9b, i == sel ? Color.FromArgb(8, 16, 12) : Ui.Gris, r, StringAlignment.Center);
            int k = i;
            zonas.Add(new KeyValuePair<RectangleF, Action<float>>(r, _ => { if (k != sel) { poner(k); Sonido.Clic(); Invalidate(); } }));
        }
        y += 42;
    }
    void Barra(Graphics g, ref float y, float lx, float cx, float an, string t, int val, int min, int max, string suf, Action<int> poner)
    {
        Etiqueta(g, y, lx, cx, t);
        RectangleF s = new RectangleF(cx, y, an, 32);
        Ui.Fill(g, s, 16, Ui.Al(Color.Black, 0.4f));
        RectangleF tr = new RectangleF(cx + 12, y + 14, an - 100, 5);
        float f = (val - min) / (float)Math.Max(1, max - min);
        Ui.Fill(g, tr, 2.5f, Ui.Al(Color.White, 0.1f));
        Ui.Grad(g, new RectangleF(tr.X, tr.Y, Math.Max(5, tr.Width * f), tr.Height), 2.5f, Ui.Mix(Ui.Ac, Color.Black, 0.2f), Ui.Mix(Ui.Ac, Color.White, 0.2f));
        Ui.Fill(g, new RectangleF(tr.X + tr.Width * f - 8, tr.Y - 5.5f, 16, 16), 8, Color.White);
        Ui.Txt(g, suf == "x" ? "x" + val : val + (suf.Length > 0 ? " " + suf : ""), Ui.F9b, Color.White, new RectangleF(s.Right - 80, y, 72, 32), StringAlignment.Center);
        RectangleF zona = new RectangleF(tr.X - 10, y, tr.Width + 20, 32);
        zonas.Add(new KeyValuePair<RectangleF, Action<float>>(zona, mx =>
        {
            int nv = (int)Math.Round(min + Math.Max(0, Math.Min(1, (mx - tr.X) / tr.Width)) * (max - min));
            if (nv != val) { val = nv; poner(nv); Invalidate(); }
        }));
        y += 42;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        foreach (var z in zonas) if (z.Key.Contains(e.Location)) { arrastre = z.Value; arrastreR = z.Key; z.Value(e.X); return; }
        if (e.Y < 60) { Capture = false; SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); }   // arrastrar el menú por arriba
    }
    protected override void OnMouseMove(MouseEventArgs e) { if (arrastre != null && e.Button == MouseButtons.Left && arrastreR.Height == 32 && arrastreR.Width > 200) arrastre(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { arrastre = null; }
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
}

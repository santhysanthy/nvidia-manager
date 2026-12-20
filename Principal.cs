// NVIDIA MANAGER - ventana principal. Todo se dibuja a mano y todo se anima: cada valor visible es un AF que se acerca a su
// objetivo; el temporizador solo repinta mientras algo se mueve (en reposo no gasta CPU).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

class Principal : Form
{
    class Zona { public RectangleF R; public string Id; public Action Clic; public Action<float> Arrastrar; public Action Soltar; public Action ClicDer; public Cursor Cur = Cursors.Hand; }
    class Toast { public string Id, Texto; public Color C; public DateTime Hasta; }
    class Trabajo { public string Texto = "Preparando"; public float P; }

    readonly Dictionary<string, AF> an = new Dictionary<string, AF>();
    readonly List<Zona> zonas = new List<Zona>();
    readonly System.Windows.Forms.Timer tm = new System.Windows.Forms.Timer();
    readonly Stopwatch reloj = Stopwatch.StartNew();
    double ultimo;
    string hovId; Zona apretada; Point raton;

    int pagina;
    Juego abierto, abiertoAntes;
    bool popMas;
    string dialogo = "";   // "", "quitar", "confirmar", "texto"
    string confTitulo, confTexto; List<KeyValuePair<string, Action>> confBotones = new List<KeyValuePair<string, Action>>();
    readonly HashSet<string> marcados = new HashSet<string>();
    readonly HashSet<string> abiertasOpc = new HashSet<string>();

    readonly TextBox buscar = new TextBox();
    string filtro = "";
    readonly Dictionary<string, Bitmap> portadas = new Dictionary<string, Bitmap>();
    readonly Dictionary<string, TextureBrush> pinceles = new Dictionary<string, TextureBrush>();
    readonly Dictionary<string, Trabajo> trabajos = new Dictionary<string, Trabajo>();
    readonly Dictionary<string, DateTime> pendientes = new Dictionary<string, DateTime>();
    readonly HashSet<string> quitando = new HashSet<string>();
    readonly List<Toast> toasts = new List<Toast>();
    readonly Dictionary<int, float> scrollT = new Dictionary<int, float>();
    readonly Dictionary<int, float> altoContenido = new Dictionary<int, float>();
    float scrollDrawerT, altoDrawer;
    bool detectando; string estadoDetectar = "";
    bool cerrando, cerrar;
    Bitmap fondo; Size fondoTam; Color fondoColor; string fondoClave = "";
    VideoFondo video; Bitmap fotoFondo, veloBmp; string fotoRuta, veloClave; double ultimoFrame;
    Color colorDesde = Ui.Ac, colorHacia = Ui.Ac;
    Bitmap pagBuf;
    string actualizando;

    static readonly Font Emoji30 = new Font("Segoe UI Emoji", 30f), Emoji12 = new Font("Segoe UI Emoji", 12f);
    bool cargandoPortadas;
    static readonly bool depurar = Environment.GetEnvironmentVariable("NM_DEPURAR") == "1"; double ultimoLog; int pintados;
    const int TopH = 64, CardW = 172, CoverH = 230, LabelH = 40, Gap = 22;

    public Principal(bool actualizado)
    {
        Text = App.Nombre;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        Size Pant = Screen.PrimaryScreen.WorkingArea.Size;
        ClientSize = new Size(Math.Min(1320, Pant.Width - 80), Math.Min(820, Pant.Height - 60));
        MinimumSize = new Size(980, 640);
        BackColor = Ui.Fondo;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        KeyPreview = true;
        Ui.Velocidad = Datos.A("Anim", "1") == "0.7" ? 0.7f : Datos.A("Anim", "1") == "1.6" ? 1.6f : 1f;
        Ui.Ac = colorDesde = colorHacia = ColorElegido();
        try { Icon = Escritorio.IconoVentana(); } catch { }

        buscar.BorderStyle = BorderStyle.None;
        buscar.Font = Ui.F10;
        buscar.ForeColor = Ui.Texto;
        buscar.BackColor = Color.FromArgb(24, 31, 30);
        buscar.TextChanged += (s, e) => { filtro = buscar.Text.Trim(); scrollT[0] = 0; Invalidate(); };
        Controls.Add(buscar);

        tm.Interval = 15;
        tm.Tick += (s, e) => { if (!VsyncManda) Tick(); };
        tm.Start();
        Shown += (s, e) => IniciarVsync();
        Shown += (s, e) => { try { Pantalla.Iniciar(); } catch { } };
        // (1.0.27) Tecla del menú encima del juego (Insert de serie), solo con un juego que admite «por encima» delante.
        Shown += (s, e) =>
        {
            try
            {
                Encima.JuegoDe = nombre =>
                {
                    if (string.IsNullOrEmpty(nombre)) return null;
                    foreach (Juego j in Datos.D.Juegos.ToList())
                        if (Pantalla.Admite(j) && string.Equals(Path.GetFileNameWithoutExtension(j.Exe ?? ""), nombre, StringComparison.OrdinalIgnoreCase)) return j;
                    return null;
                };
                Encima.Iniciar();
            }
            catch { }
        };
        // (1.0.20) DLSS 5 por encima (UniShade dentro): si estaba encendido, se vuelve a encender solo.
        Shown += (s, e) => { try { Unishade.Cargar(); if (Unishade.Encendido) EncenderDlss5(true); } catch { } };
        // (1.0.23) DLSS 5 en toda la pantalla (motor de LIVE FLOW): si estaba puesto, se vuelve a poner.
        Shown += (s, e) => { try { Liveflow.Cargar(); if ((Liveflow.Encendido || Liveflow.Mfg > 0) && Liveflow.Hay()) Liveflow.Aplicar(null); } catch { } }; // (1.0.16) por encima de la pantalla, si estaba puesto
        // (1.0.15) Al abrir: lo que se puede bajar solo (ReShade de reshade.me) se deja listo en segundo plano.
        Shown += (s, e) => ThreadPool.QueueUserWorkItem(_ => { try { Thread.Sleep(4000); if (Locales.InstaladorReShade() == null) Locales.BajarReShade(); if (Locales.Buscar("nvngx_dlssnr.dll", null) == null) Instalador.BajarDlssNr(null); } catch (Exception ex) { try { App.Log("ReShade: " + ex.Message); } catch { } } });
        // (1.0.30) UniShade también se deja instalado al abrir NVIDIA MANAGER, como ReShade (para quien no pasó por el instalador).
        Shown += (s, e) => ThreadPool.QueueUserWorkItem(_ => { try { Thread.Sleep(6000); Unishade.Cargar(); if (!Unishade.Listo() && !Unishade.Preparando) { Unishade.Preparar(); Unishade.Guardar(); } } catch (Exception ex) { try { App.Log("UniShade: " + ex.Message); } catch { } } });

        Shown += (s, e) => Arrancar(actualizado);
        KeyDown += (s, e) =>
        {
            // (1.0.25) Esc y F11 los usa NVIDIA MANAGER: sin esto, la caja de búsqueda con el foco hacía el «ding» de error de Windows.
            if (esperaTecla)
            {
                esperaTecla = false; e.Handled = true; e.SuppressKeyPress = true;
                if (e.KeyCode != Keys.Escape) { Encima.Tecla = (int)e.KeyCode; Encima.Guardar(); ToastAdd("Tecla del menú: " + Encima.NombreTecla(Encima.Tecla) + ".", Ui.Ac); Sonido.Clic(); }
                Despertar(); return;
            }
            if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.F11 || e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; }
            if (e.KeyCode == Keys.F11) { PantallaCompleta(); return; }
            if (e.KeyCode == Keys.Escape && completa && dialogo == "" && !popMas && abierto == null) { PantallaCompleta(); return; }
            if (e.KeyCode == Keys.Escape) { if (dialogo != "") dialogo = ""; else if (popMas) popMas = false; else if (abierto != null) abierto = null; Despertar(); }
            if (e.Control && e.KeyCode == Keys.F) { pagina = 0; buscar.Focus(); Despertar(); }
        };
    }

    // ---------------- arranque ----------------
    void Arrancar(bool actualizado)
    {
        int dark = 1; try { DwmSetWindowAttribute(Handle, 20, ref dark, 4); int r = 2; DwmSetWindowAttribute(Handle, 33, ref r, 4); } catch { }
        if (actualizado) ToastAdd("NVIDIA MANAGER actualizado a la v" + App.Version + ". Tus juegos y ajustes siguen igual.", Ui.Verde);
        Escritorio.Asegurar();
        Sonido.Preparar();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            foreach (Juego j in Datos.D.Juegos.ToList()) CargarPortada(j, false);
        });
        ThreadPool.QueueUserWorkItem(_ =>
        {
            GitHub.CargarCatalogo();
            GitHub.ComprobarAdmin();
            UI(() => { Ui.Ac = colorHacia = ColorElegido(); colorDesde = Ui.Ac; Despertar(); });
            Escritorio.Asegurar();
            if (Datos.AB("AutoActualizar", true) && Actualizador.Hay()) UI(() => Actualizar());
        });
        if (Datos.D.Juegos.Count == 0 && Datos.AB("DetectarAlAbrir", true)) Detectar();
    }

    Color ColorElegido() { string c = Datos.A("Color", ""); return Ui.Hex(c.Length > 0 ? c : Catalogo.ColorDef); }

    void CambiarColor(Color c) { colorDesde = Ui.Ac; colorHacia = c; an.Remove("color"); A("color", 1, 7, 0); Despertar(); }

    void UI(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { } }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    // ---------------- animación ----------------
    float A(string k, float objetivo, float vel = 12f, float ini = float.NaN)
    {
        AF a;
        if (!an.TryGetValue(k, out a)) { a = new AF { V = float.IsNaN(ini) ? objetivo : ini }; an[k] = a; }
        a.T = objetivo; a.Vel = vel * Ui.Velocidad;
        return a.V;
    }
    float H(string id) { return A("h." + id, hovId == id ? 1 : 0, 16); }

    void Despertar() { animando = true; Invalidate(); }

    // (1.0.11) A los Hz del monitor (60, 144, 165...): mientras algo se mueve, un hilo espera a cada refresco de la
    // pantalla (DwmFlush) y entonces se mueve y se pinta un fotograma. Antes era un reloj fijo de 15 ms (~64 FPS como
    // mucho y a tirones, porque WM_PAINT llegaba cuando podia). En reposo no se pinta nada y el hilo duerme.
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    volatile bool animando = true, vsPend; Thread vsHilo;
    bool VsyncManda { get { return vsHilo != null && vsHilo.IsAlive && animando && Visible && WindowState != FormWindowState.Minimized; } }
    void IniciarVsync()
    {
        try { if (DwmFlush() != 0) return; } catch { return; }
        Action paso = () =>
        {
            try { if (!IsDisposed && VsyncManda) { Tick(); Update(); } }
            catch { }
            finally { vsPend = false; }
        };
        vsHilo = new Thread(() =>
        {
            int fallos = 0;
            while (!IsDisposed)
            {
                if (!animando) { Thread.Sleep(15); continue; }       // en reposo: lo lleva el reloj de 15 ms
                int r; try { r = DwmFlush(); } catch { r = -1; }
                if (r != 0) { if (++fallos > 20) return; Thread.Sleep(15); continue; }   // sin compositor: vuelve el reloj
                fallos = 0;
                if (vsPend) continue;
                vsPend = true;
                try { BeginInvoke(paso); } catch { vsPend = false; return; }
            }
        }) { IsBackground = true, Name = "vsync", Priority = ThreadPriority.AboveNormal };
        vsHilo.Start();
    }

    void Tick()
    {
        double now = reloj.Elapsed.TotalSeconds;
        float dt = (float)Math.Min(0.05, now - ultimo); ultimo = now;
        bool mov = false;
        string movidos = null;
        foreach (KeyValuePair<string, AF> kv in an) if (kv.Value.Paso(dt)) { mov = true; if (depurar && (movidos == null || movidos.Length < 300)) movidos += kv.Key + "=" + kv.Value.V.ToString("F2") + "->" + kv.Value.T.ToString("F2") + " "; }
        if (depurar && now - ultimoLog > 1) { ultimoLog = now; App.Log("DEP mov=" + movidos + " pintados=" + pintados + " trab=" + trabajos.Count + " det=" + detectando + " carg=" + cargandoPortadas + " upd=" + (actualizando != null)); pintados = 0; }

        // Entrar y salir con fundido (se pinta encima un velo negro: la ventana no se vuelve transparente, que es lento).
        AF intro; if (an.TryGetValue("intro", out intro)) { intro.T = cerrando ? 0 : 1; if (cerrando && intro.V < 0.03f && !cerrar) { cerrar = true; Close(); return; } }

        // Color: mezcla suave al cambiarlo.
        AF ca; if (an.TryGetValue("color", out ca)) { Color c = Ui.Mix(colorDesde, colorHacia, ca.V); if (c != Ui.Ac) { Ui.Ac = c; mov = true; } }

        foreach (string id in quitando.ToList())
        {
            AF r; if (an.TryGetValue("rm." + id, out r) && r.V > 0.97f)
            {
                quitando.Remove(id);
                Datos.D.Juegos.RemoveAll(j => j.Id == id);
                Datos.Guardar(); mov = true;
            }
        }
        foreach (Toast t in toasts.ToList())
        {
            AF ta; an.TryGetValue("toast." + t.Id, out ta);
            if (DateTime.Now > t.Hasta && ta != null && ta.T > 0) ta.T = 0;
            if (DateTime.Now > t.Hasta && ta != null && ta.V < 0.02f) { toasts.Remove(t); an.Remove("toast." + t.Id); mov = true; }
        }
        foreach (KeyValuePair<string, DateTime> p in pendientes.ToList())
            if (DateTime.Now >= p.Value) { pendientes.Remove(p.Key); AplicarYa(p.Key); }

        // Vídeo de fondo: un fotograma cada ~33 ms (30 por segundo); en pausa si la ventana está minimizada.
        if (video != null)
        {
            video.Pausa(WindowState == FormWindowState.Minimized);
            if (now - ultimoFrame >= 0.032) { ultimoFrame = now; if (video.Tick()) mov = true; }
            if (video.Fallo) { video.Dispose(); video = null; FondoPropio.Quitar(); ToastAdd("No se pudo reproducir ese vídeo (prueba con un MP4 H.264). Vuelve el fondo normal.", Ui.Rojo); mov = true; }
        }

        TickLanzar();
        if (ondas.Count > 0) mov = true;

        // Solo se repinta si algo se mueve o hay una rueda de carga; en reposo no se gasta nada.
        bool continuo = trabajos.Count > 0 || detectando || actualizando != null || cargandoPortadas || lanzando != null;
        animando = mov || continuo;
        if (WindowState == FormWindowState.Minimized || !Visible) { animando = false; return; } // minimizado no se pinta nada (el juego va a tope)
        if (mov || continuo) Invalidate();
    }

    // ---------------- ratón ----------------
    Zona Tocada(Point p)
    {
        for (int i = zonas.Count - 1; i >= 0; i--) if (zonas[i].R.Contains(p)) return zonas[i];
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        raton = e.Location;
        if (apretada != null && apretada.Arrastrar != null) { apretada.Arrastrar(e.X); Despertar(); return; }
        Zona z = Tocada(e.Location);
        string id = z != null ? z.Id : null;
        Cursor c = z != null ? z.Cur : Cursors.Default;
        if (Cursor != c) Cursor = c;
        if (id != hovId) { hovId = id; Despertar(); }
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hovId != null) { hovId = null; Despertar(); } }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Zona z = Tocada(e.Location);
        if (e.Button == MouseButtons.Right) { if (z != null && z.ClicDer != null) { z.ClicDer(); Despertar(); } return; }
        if (e.Button != MouseButtons.Left) return;
        if (z == null)
        {
            if (e.Y < TopH && WindowState != FormWindowState.Maximized || e.Y < TopH) { ReleaseCapture(); SendMessage(Handle, 0xA1, 2, 0); }
            return;
        }
        apretada = z;
        if (z.Arrastrar != null) { z.Arrastrar(e.X); Despertar(); }
        A("p." + z.Id, 1, 30);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        Zona z = apretada; apretada = null;
        if (z == null) return;
        A("p." + z.Id, 0, 14);
        if (z.Arrastrar != null) { if (z.Soltar != null) z.Soltar(); Despertar(); return; }
        if (z.R.Contains(e.Location) && z.Clic != null)
        {
            // (1.0.16) Cada clic suena (bajito) y deja una onda que se abre donde pulsas.
            if (z.Id != "drawer") { Sonido.Clic(); ondas.Add(new float[] { e.X, e.Y, 0, Math.Max(z.R.Width, z.R.Height) }); }
            z.Clic(); Despertar();
        }
    }
    static int Pasadas() { return Pantalla.Pasadas; }
    // (1.0.25) Barra que se arrastra, con el porcentaje al lado: al hacer clic en él se escribe el que quieras.
    // Mientras se arrastra solo cambia el dibujo; al soltar se aplica (así no se reinicia el motor a cada píxel).
    readonly Dictionary<string, int> barraViva = new Dictionary<string, int>();
    void FilaBarra(Graphics g, float lx, float cx0, float ancho, float fy, string titulo, string id, int val, int min, int max, Action<int> poner, string suf = " %")
    {
        Ui.Txt(g, titulo.ToUpperInvariant(), Ui.F7b, Ui.Al(Ui.Ac, 0.9f), new RectangleF(lx, fy, cx0 - lx - 4, 30), StringAlignment.Near, StringAlignment.Center);
        int vivo; bool arrastrando = barraViva.TryGetValue(id, out vivo);
        int v = arrastrando ? vivo : Math.Max(min, Math.Min(max, val));
        RectangleF tr = new RectangleF(cx0 + 10, fy + 13, ancho - 110, 5);
        float fv = A("bar." + id, (v - min) / (float)Math.Max(1, max - min), 18);
        float h = Math.Max(H("bar." + id), apretada != null && apretada.Id == "bar." + id ? 1 : 0);
        Ui.Fill(g, new RectangleF(cx0, fy, ancho, 30), 15, Ui.Al(Color.Black, 0.35f));
        Ui.Fill(g, tr, 2.5f, Ui.Al(Color.White, 0.1f));
        Ui.Grad(g, new RectangleF(tr.X, tr.Y, Math.Max(5, tr.Width * fv), tr.Height), 2.5f, Ui.Mix(Ui.Ac, Color.Black, 0.2f), Ui.Mix(Ui.Ac, Color.White, 0.2f));
        float kx = tr.X + tr.Width * fv, kr = 7 + 2 * h;
        if (h > 0.01f) Ui.Glow(g, kx, tr.Y + 2.5f, 18, 18, Ui.Ac, (int)(100 * h));
        Ui.Fill(g, new RectangleF(kx - kr, tr.Y + 2.5f - kr, kr * 2, kr * 2), kr, Color.White);
        RectangleF vr = new RectangleF(cx0 + ancho - 84, fy + 3, 78, 24);
        float vh = H("bar." + id + ".v");
        Ui.Fill(g, vr, 12, Ui.Al(Ui.Mix(Color.Black, Ui.Ac, 0.25f * vh), 0.5f));
        Ui.Borde(g, vr, 12, Ui.Al(Ui.Ac, 0.25f + 0.5f * vh), 1f);
        Ui.Txt(g, suf == "x" ? "x" + v : v + suf, Ui.F9b, Color.White, vr, StringAlignment.Center);
        Z(vr, "bar." + id + ".v", () =>
        {
            string s = Escritorio.Pedir(this, titulo, "Escribe un valor entre " + min + " y " + max + ":");
            int n; if (s != null && int.TryParse(s.Trim().TrimEnd('%').TrimStart('x', 'X').Trim(), out n)) { poner(Math.Max(min, Math.Min(max, n))); Despertar(); }
        }, Cursors.IBeam);
        Zona z = Z(new RectangleF(tr.X - 10, fy, tr.Width + 20, 30), "bar." + id, null);
        z.Arrastrar = mx => { barraViva[id] = (int)Math.Round(min + Math.Max(0, Math.Min(1, (mx - tr.X) / tr.Width)) * (max - min)); };
        z.Soltar = () => { int fin; if (barraViva.TryGetValue(id, out fin)) { barraViva.Remove(id); if (fin != val) poner(fin); } Despertar(); };
        z.Cur = Cursors.SizeWE;
    }

    // (1.0.18) Selector de una pieza (como «Modo de instalación»): la pastilla de color se desliza a la opción elegida.
    void Segmentado(Graphics g, RectangleF seg, string id, string[] ops, int sel, Action<int> poner)
    {
        Ui.Fill(g, seg, seg.Height / 2, Ui.Al(Color.Black, 0.35f));
        Ui.Borde(g, seg, seg.Height / 2, Ui.Al(Color.White, 0.06f), 1f);
        float segW = (seg.Width - 4) / ops.Length;
        float ix = A("seg." + id, Math.Max(0, sel), 14);
        if (sel >= 0)
        {
            RectangleF pr = new RectangleF(seg.X + 2 + ix * segW, seg.Y + 2, segW, seg.Height - 4);
            Ui.Glow(g, pr.X + pr.Width / 2, pr.Y + pr.Height / 2, pr.Width * 0.6f, pr.Height, Ui.Ac, 50);
            Ui.Grad(g, pr, pr.Height / 2, Ui.Mix(Ui.Ac, Color.White, 0.1f), Ui.Mix(Ui.Ac, Color.Black, 0.3f), 90);
        }
        for (int i = 0; i < ops.Length; i++)
        {
            RectangleF sr = new RectangleF(seg.X + 2 + i * segW, seg.Y, segW, seg.Height);
            float s = sel < 0 ? 0 : Math.Max(0, 1 - Math.Abs(ix - i));
            float hh = H("seg." + id + i);
            if (hh > 0.01f && i != sel) Ui.Fill(g, RectangleF.Inflate(sr, -3, -4), (sr.Height - 8) / 2, Ui.Al(Color.White, 0.05f * hh));
            Ui.Txt(g, ops[i], segW < 100 ? Ui.F8b : Ui.F9b, Ui.Mix(Ui.Mix(Ui.Gris, Color.White, hh), Color.FromArgb(8, 16, 12), s), sr, StringAlignment.Center);
            int k = i;
            Z(sr, "seg." + id + i, () => { if (k != sel) { poner(k); Despertar(); } });
        }
    }
    readonly List<float[]> ondas = new List<float[]>(); // x, y, avance 0..1, tamaño
    void DibujarOndas(Graphics g)
    {
        for (int i = ondas.Count - 1; i >= 0; i--)
        {
            float[] o = ondas[i];
            o[2] += 0.07f;
            if (o[2] >= 1) { ondas.RemoveAt(i); continue; }
            float k = 1 - (float)Math.Pow(1 - o[2], 3), rad = 6 + o[3] * 0.55f * k;
            int al = (int)(110 * (1 - o[2]));
            using (Pen p = new Pen(Color.FromArgb(al, Ui.Mix(Ui.Ac, Color.White, 0.35f)), 2f - 1.2f * o[2]))
                g.DrawEllipse(p, o[0] - rad, o[1] - rad, rad * 2, rad * 2);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(al / 4, Ui.Ac))) g.FillEllipse(b, o[0] - rad * 0.6f, o[1] - rad * 0.6f, rad * 1.2f, rad * 1.2f);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Y < TopH && Tocada(e.Location) == null) Maximizar();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (dialogo != "") return;
        if (abierto != null && e.X > ClientSize.Width - AnchoDrawer()) scrollDrawerT = Math.Max(0, Math.Min(Math.Max(0, altoDrawer), scrollDrawerT - e.Delta * 0.9f));
        else
        {
            float t; scrollT.TryGetValue(pagina, out t);
            float max; altoContenido.TryGetValue(pagina, out max);
            scrollT[pagina] = Math.Max(0, Math.Min(Math.Max(0, max), t - e.Delta * 0.9f));
        }
        Despertar();
    }

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, int w, int l);

    // Bordes para cambiar el tamaño de la ventana sin marco.
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84 && WindowState == FormWindowState.Normal && !completa)
        {
            base.WndProc(ref m);
            Point p = PointToClient(new Point(m.LParam.ToInt32() & 0xFFFF, (short)(m.LParam.ToInt32() >> 16)));
            int b = 7; bool l = p.X < b, r = p.X > ClientSize.Width - b, t = p.Y < b, d = p.Y > ClientSize.Height - b;
            if (t && l) m.Result = (IntPtr)13; else if (t && r) m.Result = (IntPtr)14; else if (d && l) m.Result = (IntPtr)16; else if (d && r) m.Result = (IntPtr)17;
            else if (l) m.Result = (IntPtr)10; else if (r) m.Result = (IntPtr)11; else if (t) m.Result = (IntPtr)12; else if (d) m.Result = (IntPtr)15;
            return;
        }
        base.WndProc(ref m);
    }

    protected override CreateParams CreateParams
    {
        get { CreateParams cp = base.CreateParams; cp.Style |= 0x20000 | 0x40000; cp.ClassStyle |= 0x20000; return cp; } // minimizar desde la barra, borde de tamaño, sombra
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!cerrar) { e.Cancel = true; cerrando = true; Despertar(); return; }
        Pantalla.Parar();
        try { Liveflow.Parar(); } catch { }
        base.OnFormClosing(e);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); Invalidate(); }

    // Pantalla completa de verdad: tapa también la barra de tareas. F11 o Esc para salir.
    bool completa; Rectangle antesCompleta; FormWindowState estadoAntes;
    void PantallaCompleta()
    {
        if (!completa)
        {
            estadoAntes = WindowState; antesCompleta = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            Rectangle pant = Screen.FromHandle(Handle).Bounds;
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            completa = true;
            Bounds = pant;
        }
        else
        {
            completa = false;
            Bounds = antesCompleta;
            if (estadoAntes == FormWindowState.Maximized) Maximizar();
        }
        Despertar();
    }

    // Etiqueta pequeña bajo un botón al dejar el ratón encima.
    void Pista(Graphics g, RectangleF r, string t, float k)
    {
        float a = Math.Max(0, Math.Min(1, (k - 0.6f) / 0.4f));
        float w = Ui.Ancho(g, t, Ui.F8b) + 18;
        float x = Math.Min(ClientSize.Width - w - 6, r.X + r.Width / 2 - w / 2);
        RectangleF b = new RectangleF(x, r.Bottom + 6 + 4 * (1 - a), w, 24);
        Ui.Fill(g, b, 8, Color.FromArgb((int)(235 * a), 16, 22, 20));
        Ui.Borde(g, b, 8, Ui.Al(Ui.Ac, 0.4f * a));
        Ui.Txt(g, t, Ui.F8b, Ui.Al(Ui.Texto, a), b, StringAlignment.Center);
    }

    void Maximizar()
    {
        if (completa) { completa = false; Bounds = antesCompleta; }
        if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        else { MaximizedBounds = Screen.FromHandle(Handle).WorkingArea; WindowState = FormWindowState.Maximized; }
    }

    Zona Z(RectangleF r, string id, Action clic, Cursor cur = null)
    {
        Zona z = new Zona { R = r, Id = id, Clic = clic };
        if (cur != null) z.Cur = cur;
        zonas.Add(z);
        return z;
    }

    // ---------------- pintar ----------------
    protected override void OnPaintBackground(PaintEventArgs e) { }

    // (1.0.25) Nombre de la tarjeta gráfica (la de la pantalla principal) y FPS de NVIDIA MANAGER.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE { public int cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString; public int StateFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, uint i, ref DISPLAY_DEVICE dd, uint flags);
    static string grafica;
    static string Grafica()
    {
        if (grafica != null) return grafica;
        string mejor = null;
        try
        {
            for (uint i = 0; i < 16; i++)
            {
                DISPLAY_DEVICE dd = new DISPLAY_DEVICE(); dd.cb = Marshal.SizeOf(dd);
                if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
                if (string.IsNullOrEmpty(dd.DeviceString)) continue;
                if ((dd.StateFlags & 4) != 0 || mejor == null) mejor = dd.DeviceString;   // 4 = la de la pantalla principal
                if ((dd.StateFlags & 4) != 0) break;
            }
        }
        catch { }
        mejor = (mejor ?? "Gráfica").Replace("NVIDIA ", "").Replace("GeForce ", "").Replace("(R)", "").Replace("(TM)", "").Trim();
        return grafica = mejor;
    }
    int fpsCuenta, fpsVistos; double fpsDesde; float finPestañas; bool esperaTecla;

    protected override void OnPaint(PaintEventArgs e)
    {
        pintados++;
        {
            fpsCuenta++;
            double ahora = reloj.Elapsed.TotalSeconds;
            if (ahora - fpsDesde >= 1) { if (ahora - fpsDesde < 2) fpsVistos = (int)Math.Round(fpsCuenta / (ahora - fpsDesde)); fpsCuenta = 0; fpsDesde = ahora; }
        }
        Graphics g = e.Graphics;
        zonas.Clear();
        int W = ClientSize.Width, Hh = ClientSize.Height;
        if (W < 10 || Hh < 10) return;
        Fondo(g, W, Hh);
        float ff = A("fondofade", 1, 5);
        if (ff < 0.995f) using (SolidBrush vb = new SolidBrush(Color.FromArgb((int)(230 * (1 - ff)), 6, 9, 8))) g.FillRectangle(vb, 0, 0, W, Hh);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        // Páginas con transición (se deslizan y funden).
        float pv = A("pagina", pagina, 10);
        bool buscarVisible = false;
        for (int p = 0; p < 4; p++)
        {
            float d = p - pv;
            if (Math.Abs(d) >= 0.999f) continue;
            float alpha = 1 - Math.Abs(d), dx = d * 70;
            bool activa = p == pagina;
            if (alpha > 0.995f) { PintarPagina(g, p, W, Hh, activa); if (p == 0) buscarVisible = true; continue; }
            if (pagBuf == null || pagBuf.Width != W || pagBuf.Height != Hh) { if (pagBuf != null) pagBuf.Dispose(); pagBuf = new Bitmap(W, Hh, PixelFormat.Format32bppPArgb); }
            using (Graphics bg = Graphics.FromImage(pagBuf))
            {
                bg.Clear(Color.Transparent);
                bg.SmoothingMode = SmoothingMode.AntiAlias; bg.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                bg.InterpolationMode = InterpolationMode.Bilinear; bg.PixelOffsetMode = PixelOffsetMode.Half;
                int n = zonas.Count;
                PintarPagina(bg, p, W, Hh, activa);
                if (!activa) zonas.RemoveRange(n, zonas.Count - n);
                else foreach (Zona z in zonas.Skip(n)) z.R.Offset(dx, 0);
            }
            g.SetClip(new Rectangle(0, TopH, W, Hh - TopH));
            Ui.ConAlpha(g, pagBuf, dx, 0, alpha);
            g.ResetClip();
        }
        ColocarBuscar(buscarVisible && dialogo == "" && A("drawer", abierto != null ? 1 : 0, 11) < 0.05f);

        Barra(g, W);
        Drawer(g, W, Hh);
        if (popMas || A("pop", 0, 1) > 0.01f) PopMas(g);
        if (dialogo != "" || A("dlg", 0, 1) > 0.01f) Dialogo(g, W, Hh);
        DibujarLanzar(g, W, Hh);
        DibujarOndas(g);
        Toasts(g, W, Hh);
        if (actualizando != null) Actualizando(g, W, Hh);
        float iv = A("intro", cerrando ? 0 : 1, 7, 0);
        if (iv < 0.995f) using (SolidBrush vb = new SolidBrush(Color.FromArgb((int)(255 * (1 - iv)), 6, 9, 8))) g.FillRectangle(vb, 0, 0, W, Hh);
    }

    void Fondo(Graphics g, int W, int Hh)
    {
        string ruta = FondoPropio.Ruta;
        bool esVideo = FondoPropio.EsVideo(ruta);
        if (!esVideo && video != null) { video.Dispose(); video = null; }
        if (esVideo)
        {
            int vw = Math.Min(W, Math.Max(800, W / 2)), vh = Math.Max(16, (int)(Hh * (vw / (float)W)));
            if (video != null && (video.Archivo != ruta || !video.Tam(vw, vh))) { video.Dispose(); video = null; }
            if (video == null) { try { video = new VideoFondo(ruta, vw, vh); ultimoFrame = 0; } catch (Exception e) { App.Log("vídeo de fondo: " + e.Message); FondoPropio.Quitar(); } }
            if (video != null && video.Frame != null && video.Tick())
            {
                InterpolationMode im = g.InterpolationMode; PixelOffsetMode pm = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.Bilinear; g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(video.Frame, new Rectangle(0, 0, W, Hh));
                g.InterpolationMode = im; g.PixelOffsetMode = pm;
                DibujarVelo(g, W, Hh);
                return;
            }
        }
        string clave = (ruta != null && !esVideo ? ruta : "") + "|" + FondoPropio.Oscuro;
        if (ruta != null && !esVideo && fotoRuta != ruta)
        {
            if (fotoFondo != null) fotoFondo.Dispose(); fotoFondo = null; fotoRuta = ruta;
            try { fotoFondo = FondoPropio.CargarFoto(ruta); } catch (Exception e) { App.Log("foto de fondo: " + e.Message); }
        }
        if (ruta == null || esVideo) { if (fotoFondo != null) fotoFondo.Dispose(); fotoFondo = null; fotoRuta = null; }
        Color c = Ui.Ac;
        bool rehacer = fondoClave != clave || fondo == null || fondoTam != new Size(W, Hh) || Math.Abs(fondoColor.R - c.R) + Math.Abs(fondoColor.G - c.G) + Math.Abs(fondoColor.B - c.B) > 6;
        if (rehacer)
        {
            if (fondo != null) fondo.Dispose();
            fondo = new Bitmap(W, Hh, PixelFormat.Format32bppPArgb); fondoTam = new Size(W, Hh); fondoColor = c; fondoClave = clave;
            using (Graphics f = Graphics.FromImage(fondo))
            if (fotoFondo != null)
            {
                f.InterpolationMode = InterpolationMode.HighQualityBicubic; f.PixelOffsetMode = PixelOffsetMode.Half;
                FondoPropio.Llenar(f, fotoFondo, W, Hh);
                FondoPropio.Velo(f, W, Hh, c, FondoPropio.Oscuro);
            }
            else
            {
                f.SmoothingMode = SmoothingMode.AntiAlias;
                using (LinearGradientBrush lg = new LinearGradientBrush(new Rectangle(0, 0, W, Hh), Ui.Mix(Ui.Fondo, c, 0.07f), Ui.Mix(Color.Black, c, 0.03f), 90f)) f.FillRectangle(lg, 0, 0, W, Hh);
                Ui.Glow(f, W * 0.18f, -Hh * 0.05f, W * 0.55f, Hh * 0.5f, c, 34);
                Ui.Glow(f, W * 0.95f, Hh * 1.05f, W * 0.5f, Hh * 0.45f, Ui.Mix(c, Color.FromArgb(80, 120, 255), 0.5f), 26);
                // Rejilla en perspectiva al fondo (como el horizonte del launcher de Vice).
                float hy = Hh * 0.72f;
                using (Pen p = new Pen(Color.FromArgb(14, c), 1f))
                {
                    for (int i = -20; i <= 20; i++) f.DrawLine(p, W / 2f + i * 30, hy, W / 2f + i * 260, Hh);
                    for (int i = 0; i < 9; i++) { float y = hy + (Hh - hy) * (float)Math.Pow(i / 8f, 1.8); f.DrawLine(p, 0, y, W, y); }
                }
                using (LinearGradientBrush lg = new LinearGradientBrush(new Rectangle(0, (int)hy - 40, W, 80), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
                {
                    ColorBlend cb = new ColorBlend { Colors = new[] { Color.FromArgb(0, Ui.Fondo), Color.FromArgb(120, Ui.Fondo), Color.FromArgb(0, Ui.Fondo) }, Positions = new[] { 0f, 0.5f, 1f } };
                    lg.InterpolationColors = cb; f.FillRectangle(lg, 0, hy - 40, W, 80);
                }
            }
        }
        g.DrawImageUnscaled(fondo, 0, 0);
    }

    // El velo del vídeo se pinta una vez en una imagen y luego solo se pega encima de cada fotograma.
    void DibujarVelo(Graphics g, int W, int Hh)
    {
        Color c = Ui.Ac;
        string k = W + "x" + Hh + "|" + FondoPropio.Oscuro + "|" + Ui.ToHex(c);
        if (veloBmp == null || veloClave != k)
        {
            if (veloBmp != null) veloBmp.Dispose();
            veloBmp = new Bitmap(W, Hh, PixelFormat.Format32bppPArgb); veloClave = k;
            using (Graphics f = Graphics.FromImage(veloBmp)) FondoPropio.Velo(f, W, Hh, c, FondoPropio.Oscuro);
        }
        g.DrawImageUnscaled(veloBmp, 0, 0);
    }

    void ElegirFondo()
    {
        using (OpenFileDialog d = new OpenFileDialog { Filter = "Foto o vídeo|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.webm;*.mkv|Vídeos|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.webm;*.mkv|Fotos|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp", Title = "Fondo de NVIDIA MANAGER (solo para ti)" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string orig = d.FileName;
            if (!FondoPropio.EsVideo(orig)) { try { FondoPropio.CargarFoto(orig).Dispose(); } catch { ToastAdd("Esa imagen no se puede abrir.", Ui.Rojo); return; } }
            ToastAdd("Poniendo el fondo…", Ui.Ac);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string dst = FondoPropio.Copiar(orig);
                    UI(() => { Datos.Set("Fondo", dst); an.Remove("fondofade"); A("fondofade", 1, 5, 0); ToastAdd(FondoPropio.EsVideo(dst) ? "Vídeo de fondo puesto. Solo lo ves tú." : "Foto de fondo puesta. Solo la ves tú.", Ui.Verde); Sonido.Exito(); Despertar(); });
                }
                catch (Exception e) { UI(() => ToastAdd("No se pudo copiar: " + e.Message, Ui.Rojo)); }
            });
        }
    }

    void PintarPagina(Graphics g, int p, int W, int Hh, bool activa)
    {
        if (p == 0) PaginaJuegos(g, W, Hh);
        else if (p == 1) PaginaTecnologias(g, W, Hh);
        else if (p == 2) PaginaDirecto(g, W, Hh);
        else PaginaAjustes(g, W, Hh);
    }

    // ---------------- barra superior ----------------
    Bitmap logoBmp; string logoDe;
    void Barra(Graphics g, int W)
    {
        using (LinearGradientBrush lg = new LinearGradientBrush(new Rectangle(0, 0, W, TopH), Color.FromArgb(235, 12, 17, 16), Color.FromArgb(200, 12, 17, 16), 90f)) g.FillRectangle(lg, 0, 0, W, TopH);
        using (Pen p = new Pen(Ui.Al(Ui.Ac, 0.25f))) g.DrawLine(p, 0, TopH - 1, W, TopH - 1);
        Ui.Glow(g, 150, TopH - 1, 180, 3, Ui.Ac, 120);

        // Logo
        RectangleF li = new RectangleF(20, 15, 34, 34);
        float lh = H("logo");
        Ui.Glow(g, li.X + 17, li.Y + 17, 26 + 6 * lh, 26 + 6 * lh, Ui.Ac, (int)(60 + 60 * lh));
        // El mismo logo que el icono (en el color de la app), pintado una vez y guardado.
        string lk = Ui.ToHex(Ui.Ac);
        if (logoBmp == null || logoDe != lk) { if (logoBmp != null) logoBmp.Dispose(); logoBmp = Ui.Icono(96, Ui.Ac); logoDe = lk; }
        float ls = 38 + 3 * lh;
        InterpolationMode lim = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(logoBmp, new RectangleF(li.X + 17 - ls / 2, li.Y + 17 - ls / 2, ls, ls));
        g.InterpolationMode = lim;
        using (LinearGradientBrush tg = new LinearGradientBrush(new RectangleF(62, 14, 110, 30), Color.White, Ui.Mix(Ui.Ac, Color.White, 0.25f), 0f))
            g.DrawString("NVIDIA", Ui.Logo, tg, 60, 11);
        Ui.Txt(g, "M A N A G E R", Ui.F7b, Ui.Al(Ui.Ac, 0.85f), 64, 42);
        Z(new RectangleF(16, 10, 160, 44), "logo", () => { pagina = 0; abierto = null; });

        // Pestañas con indicador que se desliza.
        // (1.0.17) Centradas en la ventana, con «DIRECTO» (por encima de toda la pantalla).
        string[] tabs = { "JUEGOS", "TECNOLOGÍAS", "DIRECTO", "AJUSTES" };
        float y0 = 15, th = 34;
        float[] xs = new float[tabs.Length], ws = new float[tabs.Length];
        float total = 8; for (int i = 0; i < tabs.Length; i++) { ws[i] = Ui.Ancho(g, tabs[i], Ui.F9b) + 30; total += ws[i]; }
        float x0 = Math.Max(200, (W - total) / 2);
        float x1 = x0 + 4;
        for (int i = 0; i < tabs.Length; i++) { xs[i] = x1; x1 += ws[i]; }
        RectangleF cont = new RectangleF(x0, y0, x1 - x0 + 4, th); finPestañas = cont.Right;
        Ui.Fill(g, cont, th / 2, Color.FromArgb(150, 8, 12, 11));
        Ui.Borde(g, cont, th / 2, Ui.Linea);
        float ix = A("tabx", xs[pagina], 13), iw = A("tabw", ws[pagina], 13);
        RectangleF ind = new RectangleF(ix, y0 + 4, iw, th - 8);
        Ui.Glow(g, ind.X + ind.Width / 2, ind.Y + ind.Height / 2, ind.Width * 0.7f, 22, Ui.Ac, 60);
        Ui.Grad(g, ind, (th - 8) / 2, Ui.Mix(Ui.Ac, Color.White, 0.1f), Ui.Mix(Ui.Ac, Color.Black, 0.25f), 90);
        for (int i = 0; i < tabs.Length; i++)
        {
            int k = i;
            RectangleF r = new RectangleF(xs[i], y0 + 4, ws[i], th - 8);
            float h = H("tab" + i);
            float sel = Math.Max(0, 1 - Math.Abs(A("pagina", pagina, 10) - i));
            Color c = Ui.Mix(Ui.Mix(Ui.Gris, Color.White, h), Color.FromArgb(10, 20, 15), sel);
            Ui.Txt(g, tabs[i], Ui.F9b, c, r, StringAlignment.Center);
            Z(r, "tab" + i, () => { if (pagina != k) { pagina = k; popMas = false; } });
        }

        // Botones de ventana.
        string[] wb = { "min", "full", "max", "cerrar" };
        for (int i = 0; i < 4; i++)
        {
            string id = wb[i];
            RectangleF r = new RectangleF(W - 4 * 40 - 14 + i * 40, 15, 34, 34);
            float h = H("w" + id);
            Color c = id == "cerrar" ? Ui.Rojo : Ui.Ac;
            Ui.Fill(g, r, 17, Ui.Al(c, 0.18f * h + 0.04f));
            Ui.Borde(g, r, 17, Ui.Al(Color.White, 0.08f + 0.1f * h));
            using (Pen p = new Pen(Ui.Mix(Ui.Gris, Color.White, h), 1.6f))
            {
                float cx = r.X + 17, cy = r.Y + 17;
                if (id == "min") g.DrawLine(p, cx - 5, cy, cx + 5, cy);
                else if (id == "max")
                {
                    if (WindowState == FormWindowState.Maximized) { g.DrawRectangle(p, cx - 5, cy - 3, 8, 8); g.DrawLines(p, new[] { new PointF(cx - 3, cy - 5), new PointF(cx + 5, cy - 5), new PointF(cx + 5, cy + 3) }); }
                    else g.DrawRectangle(p, cx - 5, cy - 5, 10, 10);
                }
                else if (id == "full")
                {
                    // Cuatro esquinas: hacia fuera para entrar en pantalla completa, hacia dentro para salir.
                    float o = completa ? 2 : 6, d = completa ? 4 : -4;
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                        {
                            PointF esq = new PointF(cx + sx * o, cy + sy * o);
                            g.DrawLines(p, new[] { new PointF(esq.X + sx * d, esq.Y), esq, new PointF(esq.X, esq.Y + sy * d) });
                        }
                }
                else { g.DrawLine(p, cx - 5, cy - 5, cx + 5, cy + 5); g.DrawLine(p, cx + 5, cy - 5, cx - 5, cy + 5); }
            }
            Z(r, "w" + id, () => { if (id == "min") WindowState = FormWindowState.Minimized; else if (id == "max") Maximizar(); else if (id == "full") PantallaCompleta(); else Close(); });
            if (hovId == "w" + id && H("w" + id) > 0.6f) Pista(g, r, id == "min" ? "Minimizar" : id == "full" ? (completa ? "Salir de pantalla completa (F11)" : "Pantalla completa (F11)") : id == "max" ? (WindowState == FormWindowState.Maximized ? "Restaurar" : "Maximizar") : "Cerrar", H("w" + id));
        }

        float derecha = W - 4 * 40 - 26;
        if (GitHub.EsAdmin)
        {
            string t = "ADMIN · " + (GitHub.Usuario ?? "");
            float w = Ui.Ancho(g, t, Ui.F7b) + 22;
            RectangleF r = new RectangleF(derecha - w, 22, w, 20);
            Ui.Fill(g, r, 10, Ui.Al(Ui.Amarillo, 0.14f));
            Ui.Borde(g, r, 10, Ui.Al(Ui.Amarillo, 0.5f));
            Ui.Txt(g, t, Ui.F7b, Ui.Amarillo, r, StringAlignment.Center);
            derecha = r.X - 8;
        }
        // (1.0.25) Tu gráfica y los FPS a los que va NVIDIA MANAGER (en reposo no pinta nada: se queda el último valor).
        {
            string t = Grafica() + "  ·  " + (fpsVistos > 0 ? fpsVistos + " FPS" : "en reposo");
            float w = Ui.Ancho(g, t, Ui.F7b) + 26;
            RectangleF r = new RectangleF(derecha - w, 22, w, 20);
            if (r.X > finPestañas + 10)
            {
                Ui.Fill(g, r, 10, Ui.Al(Ui.Ac, 0.12f));
                Ui.Borde(g, r, 10, Ui.Al(Ui.Ac, 0.45f));
                Ui.Fill(g, new RectangleF(r.X + 9, r.Y + 7, 6, 6), 3, Ui.Ac);
                Ui.Txt(g, t, Ui.F7b, Color.White, new RectangleF(r.X + 10, r.Y, r.Width - 10, r.Height), StringAlignment.Center);
            }
        }
    }

    void ColocarBuscar(bool visible)
    {
        if (buscar.Visible != visible) buscar.Visible = visible;
        if (visible)
        {
            Rectangle r = new Rectangle(54, TopH + 22, 250, 20);
            if (buscar.Bounds != r) buscar.Bounds = r;
        }
    }

    // ---------------- botón genérico ----------------
    // Botones: relieve con brillo arriba, sombra que se separa al pasar el ratón (el botón "sube"),
    // se hunde al pulsar y los iconos están dibujados a mano y se animan (la flecha gira, la papelera abre la tapa…).
    bool Boton(Graphics g, RectangleF r, string id, string texto, Action clic, bool lleno = false, Color? color = null, string icono = null, bool activo = true)
    {
        Color c = color ?? Ui.Ac;
        float h = activo ? H(id) : 0, pr = A("p." + id, 0, 14);
        RectangleF rr = r; rr.Inflate(-pr * 1.5f, -pr * 1.5f);
        rr.Offset(0, -1.5f * h + pr);
        float rad = rr.Height / 2;
        bool rojo = color.HasValue && color.Value.ToArgb() == Ui.Rojo.ToArgb();
        if (activo)
        {
            // Sombra debajo (más separada cuanto más "sube").
            Ui.Fill(g, new RectangleF(rr.X + 2, rr.Y + 3 + 2 * h, rr.Width - 4, rr.Height), rad, Color.FromArgb((int)(70 + 40 * h), 0, 0, 0));
        }
        if (lleno && activo)
        {
            if (h > 0.01f) Ui.Glow(g, rr.X + rr.Width / 2, rr.Y + rr.Height / 2 + 4, rr.Width * 0.62f, rr.Height * 1.15f, c, (int)(95 * h));
            using (GraphicsPath p = Ui.Round(rr, rad))
            using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(rr.X, rr.Y - 1, rr.Width, rr.Height + 2), Color.White, c, 90f))
            {
                lg.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Ui.Mix(c, Color.White, 0.32f + 0.12f * h), Ui.Mix(c, Color.White, 0.08f + 0.08f * h), Ui.Mix(c, Color.Black, 0.12f), Ui.Mix(c, Color.Black, 0.32f) },
                    Positions = new[] { 0f, 0.45f, 0.55f, 1f }
                };
                g.FillPath(lg, p);
            }
            // Filo de luz arriba y borde oscuro abajo: da volumen.
            Ui.Borde(g, new RectangleF(rr.X + 0.5f, rr.Y + 0.5f, rr.Width - 1, rr.Height - 1), rad, Color.FromArgb((int)(90 + 50 * h), 255, 255, 255), 1f);
            using (GraphicsPath p = Ui.Round(rr, rad))
            using (Pen pn = new Pen(Color.FromArgb(70, 0, 0, 0), 1f)) { g.SetClip(new RectangleF(rr.X, rr.Y + rr.Height * 0.6f, rr.Width, rr.Height)); g.DrawPath(pn, p); g.ResetClip(); }
        }
        else
        {
            Color base1 = Ui.Mix(Color.FromArgb(24, 32, 30), c, 0.10f + 0.16f * h), base2 = Ui.Mix(Color.FromArgb(14, 19, 18), c, 0.04f + 0.10f * h);
            if (!activo) { base1 = Color.FromArgb(22, 28, 27); base2 = Color.FromArgb(16, 21, 20); }
            Ui.Grad(g, rr, rad, base1, base2, 90);
            if (h > 0.01f) Ui.Glow(g, rr.X + rr.Width / 2, rr.Bottom, rr.Width * 0.5f, rr.Height * 0.6f, c, (int)(60 * h));
            using (GraphicsPath p = Ui.Round(new RectangleF(rr.X + 0.5f, rr.Y + 0.5f, rr.Width - 1, rr.Height - 1), rad))
            using (LinearGradientBrush bl = new LinearGradientBrush(new RectangleF(rr.X, rr.Y - 1, rr.Width, rr.Height + 2), Ui.Al(Ui.Mix(c, Color.White, 0.3f), activo ? 0.55f + 0.4f * h : 0.15f), Ui.Al(c, activo ? 0.18f + 0.3f * h : 0.08f), 90f))
            using (Pen pn = new Pen(bl, 1.2f)) g.DrawPath(pn, p);
        }
        Color tc = !activo ? Ui.Al(Ui.Gris, 0.55f) : lleno ? Color.FromArgb(6, 20, 13) : Ui.Mix(rojo ? Ui.Mix(Ui.Texto, Ui.Rojo, 0.35f) : Ui.Texto, Color.White, h);
        // Icono + texto centrados de verdad (midiendo el texto).
        float tw = Ui.Ancho(g, texto, Ui.F9b);
        bool vec = icono != null && IconoVec(null, icono, 0, 0, 0, tc, 0);
        float iw = icono == null ? 0 : vec ? 16 : Ui.Ancho(g, icono, Ui.F9b);
        float gap = icono == null ? 0 : 8;
        float x0 = rr.X + (rr.Width - (iw + gap + tw)) / 2;
        if (icono != null)
        {
            if (vec) IconoVec(g, icono, x0 + 8, rr.Y + rr.Height / 2, 14, tc, h);
            else Ui.Txt(g, icono, Ui.F9b, tc, new RectangleF(x0, rr.Y, iw + 4, rr.Height));
        }
        Ui.Txt(g, texto, Ui.F9b, tc, new RectangleF(x0 + iw + gap - 1, rr.Y, tw + 6, rr.Height));
        if (activo) Z(r, id, clic);
        return h > 0;
    }

    // Iconos dibujados con líneas (se ven nítidos a cualquier tamaño, a diferencia de los de la fuente).
    // Con g == null solo dice si sabe dibujar ese icono.
    bool IconoVec(Graphics g, string ic, float cx, float cy, float s, Color c, float h)
    {
        string[] sabe = { "⟳", "🗑", "＋", "+", "⇪", "▣", "▶", "✎", "⚙", "↻" };
        if (Array.IndexOf(sabe, ic) < 0) return false;
        if (g == null) return true;
        float k = s / 14f;
        GraphicsState st = g.Save();
        g.TranslateTransform(cx, cy);
        using (Pen p = new Pen(c, 1.7f * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        using (SolidBrush b = new SolidBrush(c))
        {
            switch (ic)
            {
                case "⟳": case "↻":
                    g.RotateTransform(200 * h);
                    g.DrawArc(p, -6 * k, -6 * k, 12 * k, 12 * k, -60, 290);
                    g.FillPolygon(b, new[] { new PointF(3.2f * k, -8.4f * k), new PointF(7.6f * k, -4.6f * k), new PointF(2.2f * k, -2.6f * k) });
                    break;
                case "🗑":
                    float tapa = -2.2f * h;
                    g.DrawLine(p, -6.5f * k, (-4.5f + tapa) * k, 6.5f * k, (-4.5f + tapa) * k);
                    g.DrawLine(p, -2f * k, (-6.5f + tapa) * k, 2f * k, (-6.5f + tapa) * k);
                    g.DrawLines(p, new[] { new PointF(-5f * k, -2.5f * k), new PointF(-4.2f * k, 6.5f * k), new PointF(4.2f * k, 6.5f * k), new PointF(5f * k, -2.5f * k) });
                    g.DrawLine(p, -1.6f * k, -0.5f * k, -1.4f * k, 4.2f * k); g.DrawLine(p, 1.6f * k, -0.5f * k, 1.4f * k, 4.2f * k);
                    break;
                case "＋": case "+":
                    g.RotateTransform(90 * h);
                    g.DrawLine(p, -6 * k, 0, 6 * k, 0); g.DrawLine(p, 0, -6 * k, 0, 6 * k);
                    break;
                case "⇪":
                    float up = -1.8f * h;
                    g.DrawLine(p, 0, (4f + up) * k, 0, (-6f + up) * k);
                    g.DrawLines(p, new[] { new PointF(-4.5f * k, (-1.8f + up) * k), new PointF(0, (-6.3f + up) * k), new PointF(4.5f * k, (-1.8f + up) * k) });
                    g.DrawLines(p, new[] { new PointF(-6.5f * k, 3f * k), new PointF(-6.5f * k, 6.5f * k), new PointF(6.5f * k, 6.5f * k), new PointF(6.5f * k, 3f * k) });
                    break;
                case "▣":
                    using (GraphicsPath rp = Ui.Round(new RectangleF(-7 * k, -5.5f * k, 14 * k, 11 * k), 2.2f * k)) g.DrawPath(p, rp);
                    g.DrawLines(p, new[] { new PointF(-4.5f * k, 3.2f * k), new PointF(-1.2f * k, -0.3f * k), new PointF(1.2f * k, 2f * k), new PointF(3f * k, 0.4f * k), new PointF(4.8f * k, 3.2f * k) });
                    g.FillEllipse(b, (2.2f - 1.3f) * k, (-3f - 1.3f) * k, 2.6f * k, 2.6f * k);
                    break;
                case "▶":
                    g.FillPolygon(b, new[] { new PointF(-4 * k, -6 * k), new PointF(6 * k, 0), new PointF(-4 * k, 6 * k) });
                    break;
                case "✎":
                    g.RotateTransform(-12 * h);
                    g.DrawLines(p, new[] { new PointF(-5.5f * k, 5.5f * k), new PointF(-5f * k, 2.5f * k), new PointF(3.5f * k, -6f * k), new PointF(6f * k, -3.5f * k), new PointF(-2.5f * k, 5f * k), new PointF(-5.5f * k, 5.5f * k) });
                    break;
                case "⚙":
                    g.RotateTransform(90 * h);
                    for (int i = 0; i < 8; i++) { g.RotateTransform(45); g.DrawLine(p, 0, -5.2f * k, 0, -7f * k); }
                    g.DrawEllipse(p, -4.6f * k, -4.6f * k, 9.2f * k, 9.2f * k);
                    g.DrawEllipse(p, -1.6f * k, -1.6f * k, 3.2f * k, 3.2f * k);
                    break;
            }
        }
        g.Restore(st);
        return true;
    }

    void Spinner(Graphics g, float cx, float cy, float r, Color c, float grosor = 2.5f)
    {
        float t = (float)(reloj.Elapsed.TotalSeconds * 360 * 1.1 % 360);
        using (Pen p = new Pen(Ui.Al(c, 0.18f), grosor)) g.DrawEllipse(p, cx - r, cy - r, r * 2, r * 2);
        using (Pen p = new Pen(c, grosor) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(p, cx - r, cy - r, r * 2, r * 2, t, 100);
    }

    // ---------------- página JUEGOS ----------------
    void PaginaJuegos(Graphics g, int W, int Hh)
    {
        cargandoPortadas = false;
        float y = TopH + 14;
        // Buscador
        RectangleF sb = new RectangleF(24, y, 300, 36);
        float bh = buscar.Focused ? 1 : H("buscar");
        Ui.Fill(g, sb, 18, Color.FromArgb(24, 31, 30));
        Ui.Borde(g, sb, 18, Ui.Al(Ui.Ac, 0.15f + 0.5f * A("bfoco", buscar.Focused ? 1 : 0, 10)));
        using (Pen p = new Pen(Ui.Gris, 1.6f)) { g.DrawEllipse(p, sb.X + 14, sb.Y + 11, 11, 11); g.DrawLine(p, sb.X + 23, sb.Y + 20, sb.X + 28, sb.Y + 25); }
        if (buscar.Text.Length == 0) Ui.Txt(g, "Buscar juego…", Ui.F10, Ui.Al(Ui.Gris, 0.8f), new RectangleF(sb.X + 32, sb.Y, 200, sb.Height));
        Z(sb, "buscar", () => buscar.Focus(), Cursors.IBeam);

        int total = Datos.D.Juegos.Count, mods = Datos.D.Juegos.Count(j => j.AlgoActivo);
        Ui.Txt(g, total + (total == 1 ? " juego" : " juegos") + (mods > 0 ? "   ·   " + mods + " con mods activos" : ""), Ui.F9, Ui.Gris, new RectangleF(sb.Right + 18, y, 300, 36));

        float bx = W - 24;
        float wq = 150; bx -= wq;
        Boton(g, new RectangleF(bx, y, wq, 36), "bquitar", "Quitar archivos", () => { marcados.Clear(); dialogo = "quitar"; }, false, Ui.Rojo, "🗑");
        bx -= 12 + 44;
        RectangleF mas = new RectangleF(bx, y - 4, 44, 44);
        float mh = H("bmas"), rot = A("masrot", popMas ? 1 : 0, 14);
        Ui.Glow(g, mas.X + 22, mas.Y + 22, 30, 30, Ui.Ac, (int)(50 + 70 * mh));
        Ui.Grad(g, mas, 22, Ui.Mix(Ui.Ac, Color.White, 0.15f * mh), Ui.Mix(Ui.Ac, Color.Black, 0.35f), 90);
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(mas.X + 22, mas.Y + 22); g.RotateTransform(45 * rot);
            using (Pen p = new Pen(Color.FromArgb(10, 22, 16), 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(p, -8, 0, 8, 0); g.DrawLine(p, 0, -8, 0, 8); }
            g.Restore(st);
        }
        Z(mas, "bmas", () => popMas = !popMas);
        bx -= 12 + 176;
        if (detectando)
        {
            RectangleF r = new RectangleF(bx, y, 176, 36);
            Ui.Fill(g, r, 18, Ui.Al(Ui.Ac, 0.12f));
            Ui.Borde(g, r, 18, Ui.Al(Ui.Ac, 0.5f));
            Spinner(g, r.X + 20, r.Y + 18, 7, Ui.Ac, 2f);
            Ui.Txt(g, estadoDetectar, Ui.F9b, Ui.Texto, new RectangleF(r.X + 34, r.Y, r.Width - 40, r.Height));
        }
        else Boton(g, new RectangleF(bx, y, 176, 36), "bdetectar", "Detectar juegos", Detectar, true, null, "⟳");

        // Rejilla
        float top = y + 58;
        RectangleF area = new RectangleF(0, top, W, Hh - top);
        List<Juego> lista = Datos.D.Juegos.Where(j => filtro.Length == 0 || (j.Nombre ?? "").IndexOf(filtro, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderByDescending(j => j.AlgoActivo).ThenBy(j => j.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (lista.Count == 0) { Vacio(g, area, total == 0); altoContenido[0] = 0; return; }

        int cols = Math.Max(1, (int)((W - 48 + Gap) / (CardW + Gap)));
        float gridW = cols * CardW + (cols - 1) * Gap, left = (W - gridW) / 2;
        int filas = (lista.Count + cols - 1) / cols;
        float contenido = filas * (CoverH + LabelH + Gap) + 30;
        altoContenido[0] = Math.Max(0, contenido - area.Height);
        float st0; scrollT.TryGetValue(0, out st0); st0 = Math.Min(st0, altoContenido[0]); scrollT[0] = st0;
        float sc = A("scroll0", st0, 14);

        g.SetClip(area);
        int zonasRejilla = zonas.Count;
        int nuevos = 0;
        for (int i = 0; i < lista.Count; i++)
        {
            Juego j = lista[i];
            float tx = left + (i % cols) * (CardW + Gap), ty = top + 14 + (i / cols) * (CoverH + LabelH + Gap) - sc;
            bool primera = !an.ContainsKey("cx." + j.Id);
            float cx = A("cx." + j.Id, tx, 11), cy = A("cy." + j.Id, ty, 11);
            float ap = A("ap." + j.Id, 1, 7, primera ? -0.12f * Math.Min(nuevos++, 14) : float.NaN);
            if (cy > Hh + 40 || cy + CoverH + LabelH < top - 40) continue;
            Tarjeta(g, j, cx, cy, Math.Max(0, Math.Min(1, ap)));
        }
        g.ResetClip();
        // Las tarjetas que pasan por debajo del buscador no se pueden pulsar: su zona se recorta a la rejilla.
        for (int i = zonas.Count - 1; i >= zonasRejilla; i--)
        {
            RectangleF r = RectangleF.Intersect(zonas[i].R, area);
            if (r.Width < 1 || r.Height < 1) zonas.RemoveAt(i); else zonas[i].R = r;
        }
        // Degradado de salida arriba.
        using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(0, top - 1, W, 18), Color.FromArgb(120, Ui.Fondo), Color.FromArgb(0, Ui.Fondo), 90f)) g.FillRectangle(lg, 0, top, W, 16);
        Scrollbar(g, new RectangleF(W - 10, top + 6, 4, area.Height - 12), sc, altoContenido[0], area.Height);
    }

    void Scrollbar(Graphics g, RectangleF r, float sc, float max, float vista)
    {
        float vis = A("sbv." + r.X, max > 1 ? 1 : 0, 8);
        if (vis < 0.01f) return;
        float h = Math.Max(30, r.Height * vista / (vista + max)), y = r.Y + (r.Height - h) * (max > 0 ? sc / max : 0);
        Ui.Fill(g, new RectangleF(r.X, y, r.Width, h), 2, Ui.Al(Ui.Ac, 0.35f * vis));
    }

    void Vacio(Graphics g, RectangleF a, bool sinJuegos)
    {
        float cx = a.X + a.Width / 2, cy = a.Y + a.Height * 0.36f;
        float t = (float)reloj.Elapsed.TotalSeconds;
        Ui.Glow(g, cx, cy, 120, 120, Ui.Ac, 40);
        RectangleF ic = new RectangleF(cx - 44, cy - 44 + (float)Math.Sin(t * 1.6) * 4, 88, 88);
        Ui.Grad(g, ic, 24, Ui.Al(Ui.Ac, 0.3f), Ui.Al(Ui.Ac, 0.05f), 90);
        Ui.Borde(g, ic, 24, Ui.Al(Ui.Ac, 0.6f), 1.5f);
        Ui.Txt(g, "🎮", Emoji30, Color.White, ic, StringAlignment.Center);
        Ui.Txt(g, sinJuegos ? "Aún no hay juegos" : "Ningún juego coincide con «" + filtro + "»", Ui.F15, Ui.Texto, new RectangleF(a.X, cy + 64, a.Width, 30), StringAlignment.Center);
        if (sinJuegos)
        {
            Ui.Txt(g, "Detecta los de Steam, Epic, GOG, Xbox, Ubisoft y EA, o añade un .exe o una carpeta con varios juegos.", Ui.F10, Ui.Gris, new RectangleF(a.X, cy + 96, a.Width, 24), StringAlignment.Center);
            Boton(g, new RectangleF(cx - 190, cy + 136, 180, 40), "vdet", "Detectar juegos", Detectar, true, null, "⟳");
            Boton(g, new RectangleF(cx + 10, cy + 136, 180, 40), "vadd", "Añadir juego", AñadirExe, false, null, "＋");
        }
    }

    Bitmap Portada(Juego j)
    {
        Bitmap b;
        lock (portadas) if (portadas.TryGetValue(j.Id, out b)) return b;
        return null;
    }

    void Tarjeta(Graphics g, Juego j, float x, float y, float ap)
    {
        string id = "card." + j.Id;
        float rm = quitando.Contains(j.Id) ? A("rm." + j.Id, 1, 9, 0) : 0;
        float h = quitando.Contains(j.Id) ? 0 : H(id);
        float vis = ap * (1 - rm);
        if (vis < 0.01f) return;
        float s = (1 + 0.075f * h) * (0.86f + 0.14f * ap) * (1 - 0.25f * rm);
        float w = CardW * s, ch = CoverH * s;
        float cx = x + CardW / 2, cyc = y + CoverH / 2 + (1 - ap) * 26 - h * 6;
        RectangleF r = new RectangleF(cx - w / 2, cyc - ch / 2, w, ch);
        bool activo = j.AlgoActivo;
        Trabajo tr = trabajos.Where(kv => kv.Key.StartsWith(j.Id + "|")).Select(kv => kv.Value).FirstOrDefault();

        // Sombra y brillo (el brillo solo en la que tiene el ratón encima).
        if (h > 0.01f) Ui.Glow(g, cx, cyc + ch * 0.1f, w * 0.75f, ch * 0.62f, Ui.Ac, (int)(75 * h * vis));

        Bitmap b = Portada(j);
        if (b == null)
        {
            // Esperando la portada: brillo que pasa.
            cargandoPortadas = true;
            using (GraphicsPath p = Ui.Round(r, 14 * s))
            {
                using (SolidBrush sb2 = new SolidBrush(Color.FromArgb((int)(255 * vis), 28, 36, 34))) g.FillPath(sb2, p);
                float t = (float)((reloj.Elapsed.TotalSeconds * 0.8 + (j.Id.GetHashCode() & 7) * 0.1) % 1.4) - 0.2f;
                using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Color.Transparent, Color.Transparent, 25f))
                {
                    ColorBlend cb = new ColorBlend { Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb((int)(22 * vis), 255, 255, 255), Color.FromArgb(0, 255, 255, 255) }, Positions = new[] { 0f, Math.Max(0.01f, Math.Min(0.99f, t)), 1f } };
                    lg.InterpolationColors = cb; g.FillPath(lg, p);
                }
            }
            Ui.Txt(g, j.Nombre, Ui.F9b, Ui.Al(Ui.Texto, vis), new RectangleF(x - 4, y + CoverH + 8 + (1 - ap) * 26, CardW + 8, 34), StringAlignment.Center, StringAlignment.Near, true);
        }
        else
        {
            // La portada con sus esquinas, el degradado, las etiquetas y el nombre se dibujan una vez en caché;
            // cada fotograma solo se copia escalada (rápido).
            float ia = A("img." + j.Id, 1, 6, 0);
            Bitmap c = CacheTarjeta(j, b);
            RectangleF dst = new RectangleF(r.X, r.Y, CardW * s, (CoverH + LabelH) * s);
            float a = vis * ia;
            // En reposo (sin zoom ni fundido) se pega la versión a tamaño real tal cual: es lo más rápido.
            if (a >= 0.99f && Math.Abs(s - 1) < 0.004f) g.DrawImageUnscaled(CacheTarjeta(j, b, 1f), (int)Math.Round(r.X), (int)Math.Round(r.Y));
            else if (a >= 0.99f) g.DrawImage(c, dst);
            else using (ImageAttributes iat = new ImageAttributes())
            {
                ColorMatrix cm = new ColorMatrix(); cm.Matrix33 = a; iat.SetColorMatrix(cm);
                g.DrawImage(c, new[] { new PointF(dst.X, dst.Y), new PointF(dst.Right, dst.Y), new PointF(dst.X, dst.Bottom) }, new RectangleF(0, 0, c.Width, c.Height), GraphicsUnit.Pixel, iat);
            }
        }
        if (h > 0.01f || activo)
            using (GraphicsPath p = Ui.Round(r, 14 * s))
            using (Pen pen = new Pen(activo ? Ui.Al(Ui.Verde, (0.35f + 0.5f * h) * vis) : Ui.Al(Ui.Mix(Color.White, Ui.Ac, h), 0.7f * h * vis), 1.2f + 1.2f * h)) g.DrawPath(pen, p);

        // Punto verde: algo activo (aparece con un destello).
        float dot = A("dot." + j.Id, activo ? 1 : 0, 6);
        if (dot > 0.01f)
        {
            float dx = r.Right - 16, dy = r.Y + 16;
            float flash = dot < 0.98f ? (1 - dot) * 14 : 0;
            Ui.Glow(g, dx, dy, 14 + flash + 3 * h, 14 + flash + 3 * h, Ui.Verde, (int)(150 * dot * vis));
            float rr = 5 * dot;
            Ui.Fill(g, new RectangleF(dx - rr, dy - rr, rr * 2, rr * 2), rr, Ui.Al(Ui.Mix(Ui.Verde, Color.White, 0.3f), vis));
            DibujarExplosion(g, "burst.card." + j.Id, dx, dy, Ui.Verde, 12);
        }

        // Trabajando (instalando/quitando)
        if (tr != null)
        {
            Ui.Fill(g, r, 14 * s, Color.FromArgb((int)(140 * vis), 0, 0, 0));
            Spinner(g, cx, cyc - 8, 16, Ui.Ac, 3f);
            Ui.Txt(g, tr.Texto, Ui.F8b, Ui.Texto, new RectangleF(r.X + 8, cyc + 14, r.Width - 16, 30), StringAlignment.Center, StringAlignment.Near, true);
        }

        // X para quitarlo de la lista (aparece al pasar el ratón).
        float xh = H("x." + j.Id);
        RectangleF xr = new RectangleF(r.X + 8, r.Y + 8, 24, 24);
        float xa = Math.Max(h, xh) * vis;
        if (xa > 0.01f && tr == null)
        {
            Ui.Fill(g, xr, 12, Color.FromArgb((int)(190 * xa), Ui.Mix(Color.FromArgb(20, 20, 20), Ui.Rojo, xh)));
            using (Pen p = new Pen(Color.FromArgb((int)(255 * xa), 255, 255, 255), 1.6f)) { g.DrawLine(p, xr.X + 8, xr.Y + 8, xr.Right - 8, xr.Bottom - 8); g.DrawLine(p, xr.Right - 8, xr.Y + 8, xr.X + 8, xr.Bottom - 8); }
        }
        // Botón de jugar abajo a la derecha de la portada: crece al pasar el ratón por encima.
        float ph = H("play." + j.Id);
        float pr = (15 + 4 * ph) * s;
        float pcx = r.Right - 24 * s, pcy = r.Y + ch - 24 * s;
        float pa = (0.78f + 0.22f * Math.Max(h, ph)) * vis;
        if (tr == null && pa > 0.02f)
        {
            if (ph > 0.01f) Ui.Glow(g, pcx, pcy, pr * 2.1f, pr * 2.1f, Ui.Ac, (int)(150 * ph * vis));
            RectangleF pb = new RectangleF(pcx - pr, pcy - pr, pr * 2, pr * 2);
            Ui.Fill(g, pb, pr, Color.FromArgb((int)(255 * pa), Ui.Mix(Ui.Mix(Color.FromArgb(14, 20, 18), Ui.Ac, 0.25f + 0.75f * ph), Color.White, 0.1f * ph)));
            Ui.Borde(g, pb, pr, Ui.Al(Ui.Mix(Ui.Ac, Color.White, 0.3f), (0.55f + 0.45f * ph) * vis), 1.4f);
            float tri = pr * 0.42f;
            Color tc = Ui.Mix(Ui.Mix(Ui.Ac, Color.White, 0.4f), Color.FromArgb(8, 20, 14), ph);
            using (SolidBrush tbr = new SolidBrush(Color.FromArgb((int)(255 * vis), tc)))
                g.FillPolygon(tbr, new[] { new PointF(pcx - tri * 0.7f, pcy - tri), new PointF(pcx + tri, pcy), new PointF(pcx - tri * 0.7f, pcy + tri) });
            DibujarExplosion(g, "burst.play." + j.Id, pcx, pcy, Ui.Ac, 16);
        }
        if (rm > 0 || tr != null) return;
        Zona zc = Z(new RectangleF(x, y, CardW, CoverH + LabelH), id, () => { abierto = j; scrollDrawerT = 0; an.Remove("scrollD"); Sonido.Abrir(); });
        zc.ClicDer = () => Confirmar("Quitar " + j.Nombre + " de la lista", "Solo se quita de NVIDIA MANAGER." + (j.TieneArchivos ? " Antes se quitan los mods que tenga puestos y se recuperan sus archivos originales." : ""), "Quitar", () => QuitarJuego(j));
        if (xa > 0.05f) Z(xr, "x." + j.Id, () => QuitarJuego(j));
        Z(new RectangleF(pcx - 20 * s, pcy - 20 * s, 40 * s, 40 * s), "play." + j.Id, () => Jugar(j, pcx, pcy));
    }

    // ---------------- jugar ----------------
    // Al darle a jugar: una onda del color de la app llena la ventana con la portada, se abre el juego
    // (en otro hilo, sin parar la ventana) y el launcher se minimiza. Si en Ajustes está activado,
    // vuelve a aparecer cuando cierras el juego.
    // (1.0.11) La animacion ya no dura un tiempo fijo: entra (1,2 s), espera respirando mientras el juego arranca y,
    // en cuanto aparece la ventana del juego, la barra se llena y todo se funde (0,5 s) y el launcher se aparta.
    Juego lanzando; PointF lanzaDesde; bool lanzado, abiertoOk, ventanaOk, ocultoPorJuego; double lanzIni, finIni = -1;
    const double EntradaLanzar = 1.2, SalidaLanzar = 0.5;
    // 0-1 de la entrada (la onda, la portada, el texto)
    float LanzK() { return lanzando == null ? 0 : (float)Math.Min(1, (reloj.Elapsed.TotalSeconds - lanzIni) / EntradaLanzar); }
    // 0-1 de la salida (0 mientras se espera al juego)
    float LanzFin() { return lanzando == null || finIni < 0 ? 0 : (float)Math.Min(1, (reloj.Elapsed.TotalSeconds - finIni) / SalidaLanzar); }

    float bkSal = -1;
    void Jugar(Juego j, float x, float y)
    {
        if (lanzando != null) return;
        if (!File.Exists(j.Exe)) { ToastAdd("No encuentro " + Path.GetFileName(j.Exe) + ". ¿Has movido o desinstalado el juego?", Ui.Rojo); Sonido.Error(); return; }
        lanzando = j; lanzaDesde = new PointF(x, y); lanzado = false; abiertoOk = false; ventanaOk = false; finIni = -1;
        lanzIni = reloj.Elapsed.TotalSeconds;
        Explosion("burst.play." + j.Id);
        Sonido.Jugar();
        Despertar();
    }

    void TickLanzar()
    {
        if (lanzando == null || ocultoPorJuego) return;
        float k = LanzK();
        if (!lanzado && k > 0.15f)   // el juego se abre casi enseguida: la animacion tapa lo que tarda
        {
            lanzado = true;
            Juego j = lanzando;
            ThreadPool.QueueUserWorkItem(_ => AbrirJuego(j));
        }
        // Ya se ve la ventana del juego (y la entrada termino): empieza la salida.
        if (finIni < 0 && ventanaOk && abiertoOk && k >= 1) finIni = reloj.Elapsed.TotalSeconds;
        // Al acabar la salida el launcher se va: se esconde si tiene que volver al cerrar el juego, o se cierra si no.
        if (finIni >= 0 && LanzFin() >= 1)
        {
            finIni = -1;
            if (completa) PantallaCompleta();
            if (Datos.AB("VolverAlCerrarJuego", true)) { ocultoPorJuego = true; Hide(); }
            else { cerrar = true; Close(); }
        }
    }

    // Si lo vuelven a abrir (acceso directo) mientras está escondido por un juego, vuelve normal.
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible && ocultoPorJuego) BeginInvoke((Action)(() => Volver(null))); }

    // Vuelve a aparecer (al cerrar el juego, o si el juego no llega a abrirse).
    void Volver(string aviso)
    {
        lanzando = null; ocultoPorJuego = false; finIni = -1; ventanaOk = false;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        an.Remove("intro"); A("intro", 1, 5, 0);
        Activate(); BringToFront();
        if (aviso != null) ToastAdd(aviso, Ui.Amarillo, 7);
        Despertar();
    }

    void AbrirJuego(Juego j)
    {
        string nombreProc = Path.GetFileNameWithoutExtension(j.Exe);
        try
        {
            int n;
            if (j.Origen == "Steam" && !string.IsNullOrEmpty(j.AppId) && int.TryParse(j.AppId, out n))
                Process.Start(new ProcessStartInfo("steam://rungameid/" + j.AppId) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(j.Exe) { WorkingDirectory = j.Carpeta, UseShellExecute = true });
            App.Log("Jugar: " + j.Nombre);
            UI(() => abiertoOk = true);
        }
        catch (Exception e)
        {
            App.Log("Jugar " + j.Nombre + ": " + e.Message);
            UI(() => { lanzando = null; ToastAdd("No se pudo abrir " + j.Nombre + ": " + e.Message, Ui.Rojo); Sonido.Error(); Despertar(); });
            return;
        }
        // Espera a que el juego arranque (Steam y algunos juegos se reinician solos) y a que se vea su ventana; si el
        // proceso esta pero no saca ventana en 25 s (lanzadores raros), se da por abierto igual. Luego espera a que se cierre.
        bool visto = false, ventana = false; DateTime vistoA = DateTime.MinValue, ini = DateTime.Now;
        while (!ventana && (DateTime.Now - ini).TotalSeconds < 90)
        {
            Thread.Sleep(200);
            int est = Ventana(nombreProc);
            if (est > 0 && !visto) { visto = true; vistoA = DateTime.Now; }
            if (est == 2 || (visto && (DateTime.Now - vistoA).TotalSeconds > 25)) ventana = true;
        }
        if (!visto)
        {
            UI(() => Volver("No he visto abrirse " + j.Nombre + ". Si tarda, puede que Steam o su launcher lo estén preparando."));
            return;
        }
        UI(() => { ventanaOk = true; Despertar(); });
        int libres = 0;
        while (libres < 3) { Thread.Sleep(1500); libres = Corriendo(nombreProc) ? 0 : libres + 1; }
        App.Log("Juego cerrado: " + j.Nombre);
        UI(() => Volver(null));
    }

    // 0: no esta; 1: el proceso esta pero aun sin ventana; 2: ya tiene su ventana visible.
    static int Ventana(string nombre)
    {
        Process[] ps = Process.GetProcessesByName(nombre);
        int r = 0;
        foreach (Process p in ps)
        {
            try { r = Math.Max(r, 1); IntPtr h = p.MainWindowHandle; if (h != IntPtr.Zero && IsWindowVisible(h)) r = 2; } catch { }
            p.Dispose();
        }
        return r;
    }
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);

    static bool Corriendo(string nombre)
    {
        Process[] ps = Process.GetProcessesByName(nombre);
        bool r = ps.Length > 0;
        foreach (Process p in ps) p.Dispose();
        return r;
    }

    void DibujarLanzar(Graphics g, int W, int Hh)
    {
        if (lanzando == null) return;
        float k = LanzK();
        float diag = (float)Math.Sqrt(W * W + Hh * Hh);
        float e = 1 - (float)Math.Pow(1 - Math.Min(1, k / 0.38f), 3);
        float rad = diag * e;
        // Onda que sale del botón.
        using (GraphicsPath p = new GraphicsPath())
        {
            p.AddEllipse(lanzaDesde.X - rad, lanzaDesde.Y - rad, rad * 2, rad * 2);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(235, Ui.Mix(Color.FromArgb(6, 10, 9), Ui.Ac, 0.12f)))) g.FillPath(b, p);
            using (Pen pen = new Pen(Ui.Al(Ui.Ac, 0.8f * (1 - e)), 3f)) g.DrawPath(pen, p);
        }
        float t = Math.Max(0, Math.Min(1, (k - 0.18f) / 0.45f));
        float sal = LanzFin(), fin = 1 - (float)Math.Pow(1 - sal, 2);   // la salida: todo se funde a negro
        if (t <= 0) return;
        double espera = reloj.Elapsed.TotalSeconds - lanzIni;
        float resp = (float)(Math.Sin(espera * 2.4) * 0.5 + 0.5) * t * (1 - sal);   // respira mientras esperamos al juego
        float cx = W / 2f, cy = Hh / 2f - 20;
        Ui.Glow(g, cx, cy, (260 + 40 * resp) * t, (260 + 40 * resp) * t, Ui.Ac, (int)((60 + 30 * resp) * t));
        Bitmap b2 = Portada(lanzando);
        float sc = 0.85f + 0.15f * t + 0.025f * resp + 0.1f * fin;   // late despacio y al final se acerca
        RectangleF pr = new RectangleF(cx - 105 * sc, cy - 140 * sc - (1 - t) * 20, 210 * sc, 280 * sc);
        if (b2 != null)
            using (GraphicsPath gp = Ui.Round(pr, 16))
            using (TextureBrush tb = new TextureBrush(b2, WrapMode.Clamp))
            {
                tb.TranslateTransform(pr.X, pr.Y); tb.ScaleTransform(pr.Width / b2.Width, pr.Height / b2.Height);
                GraphicsContainer gc = g.BeginContainer();
                g.FillPath(tb, gp);
                g.EndContainer(gc);
                if (t < 0.99f) using (SolidBrush vb = new SolidBrush(Color.FromArgb((int)(255 * (1 - t)), 6, 10, 9))) g.FillPath(vb, gp);
                Ui.Borde(g, pr, 16, Ui.Al(Ui.Ac, 0.7f * t), 2f);
            }
        Ui.Txt(g, (ventanaOk ? "¡A jugar! " : "Abriendo ") + lanzando.Nombre + (ventanaOk ? "" : "…"), Ui.F15, Ui.Al(Ui.Texto, t), new RectangleF(0, pr.Bottom + 22, W, 34), StringAlignment.Center);
        if (!ventanaOk && espera > 4) Ui.Txt(g, "Esperando a que aparezca la ventana del juego", Ui.F9, Ui.Al(Ui.Gris, t * Math.Min(1, (float)(espera - 4))), new RectangleF(0, pr.Bottom + 50, W, 20), StringAlignment.Center);
        // Barra que se llena hasta que el launcher se aparta.
        RectangleF bar = new RectangleF(cx - 110, pr.Bottom + 74, 220, 4);
        Ui.Fill(g, bar, 2, Color.FromArgb((int)(40 * t), 255, 255, 255));
        // mientras se espera se acerca al 90 % sin llegar; al verse el juego se llena en la salida
        float bEsp = 0.9f * (1 - (float)Math.Exp(-Math.Max(0, espera - 0.25) / 5.0));
        if (finIni >= 0 && bkSal < 0) bkSal = bEsp; if (finIni < 0) bkSal = -1;
        float bk = finIni >= 0 ? bkSal + (1 - bkSal) * Math.Min(1, sal * 1.6f) : bEsp;
        if (bk > 0.01f)
        {
            RectangleF bf = new RectangleF(bar.X, bar.Y, Math.Max(4, bar.Width * bk), bar.Height);
            Ui.Glow(g, bf.Right, bf.Y + 2, 14, 8, Ui.Ac, (int)(160 * t));
            Ui.Grad(g, bf, 2, Ui.Mix(Ui.Ac, Color.White, 0.3f), Ui.Ac, 0);
        }
        if (fin > 0) using (SolidBrush vb = new SolidBrush(Color.FromArgb((int)(255 * fin), 4, 6, 5))) g.FillRectangle(vb, 0, 0, W, Hh);
    }

    // Destello al terminar de instalar: anillo que se expande y chispas que salen disparadas.
    void Explosion(string k) { an.Remove(k); A(k, 1, 2.6f, 0); Despertar(); }

    void DibujarExplosion(Graphics g, string k, float cx, float cy, Color c, float tam)
    {
        AF a; if (!an.TryGetValue(k, out a) || a.V >= 0.985f) return;
        float v = a.V, e = 1 - (float)Math.Pow(1 - v, 3);
        int al = (int)(230 * (1 - v));
        Ui.Glow(g, cx, cy, tam * (0.6f + 1.4f * e), tam * (0.6f + 1.4f * e), c, (int)(120 * (1 - v)));
        using (Pen p = new Pen(Color.FromArgb(al, Ui.Mix(c, Color.White, 0.4f)), 2.5f * (1 - v) + 0.5f)) g.DrawEllipse(p, cx - tam * 1.8f * e, cy - tam * 1.8f * e, tam * 3.6f * e, tam * 3.6f * e);
        for (int i = 0; i < 14; i++)
        {
            double ang = i * Math.PI * 2 / 14 + (k.GetHashCode() & 7) * 0.2;
            float d0 = tam * (0.4f + 1.9f * e), d1 = tam * (0.25f + 1.6f * e);
            using (Pen p = new Pen(Color.FromArgb(al, i % 2 == 0 ? Color.White : c), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(p, cx + (float)Math.Cos(ang) * d1, cy + (float)Math.Sin(ang) * d1, cx + (float)Math.Cos(ang) * d0, cy + (float)Math.Sin(ang) * d0);
        }
    }

    readonly Dictionary<string, KeyValuePair<string, Bitmap>> cacheTarjetas = new Dictionary<string, KeyValuePair<string, Bitmap>>();

    // Cosas que miran el disco: se calculan aparte y se guardan unos segundos (mirar el disco en cada fotograma daba tirones).
    readonly Dictionary<string, KeyValuePair<DateTime, string>> antiCache = new Dictionary<string, KeyValuePair<DateTime, string>>();
    string Anti(Juego j)
    {
        KeyValuePair<DateTime, string> kv;
        if (antiCache.TryGetValue(j.Id, out kv) && DateTime.Now < kv.Key) return kv.Value;
        string r = Instalador.Antitrampas(j);
        antiCache[j.Id] = new KeyValuePair<DateTime, string>(DateTime.Now.AddSeconds(20), r);
        return r;
    }
    string archRs, archEst = "Comprobando…"; DateTime archHasta; bool archMirando;
    void MirarArchivos()
    {
        if (archMirando || DateTime.Now < archHasta) return;
        archMirando = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string rs = null; StringBuilder est = new StringBuilder();
            try
            {
                rs = Locales.InstaladorReShade();
                foreach (string n in new[] { "renodx-dlss5.addon64", "nvngx_dlssnr.dll", "nvngx_latewarp.dll" })
                {
                    string p = Locales.Buscar(n, n == "nvngx_latewarp.dll" ? @"THE FINALS\Engine\Plugins\Runtime\Nvidia\StreamlineCore\Binaries\ThirdParty\Win64\nvngx_latewarp.dll" : null);
                    est.Append(p != null ? "✓ " : "✗ ").Append(n).Append("   ");
                }
            }
            catch { }
            UI(() => { archRs = rs; archEst = est.ToString(); archHasta = DateTime.Now.AddSeconds(5); archMirando = false; Despertar(); });
        });
    }

    Bitmap CacheTarjeta(Juego j, Bitmap b, float E = 1.1f)
    {
        string clave = j.Id + (E == 1f ? "|1" : "");
        string firma = b.GetHashCode() + "|" + j.Nombre + "|" + string.Join(",", Catalogo.Todas.Where(t => j.Activo(t.Id)).Select(t => t.Corto + t.Color));
        KeyValuePair<string, Bitmap> kv;
        if (cacheTarjetas.TryGetValue(clave, out kv) && kv.Key == firma) return kv.Value;
        if (kv.Value != null) kv.Value.Dispose();
        Bitmap c = new Bitmap((int)Math.Ceiling(CardW * E), (int)Math.Ceiling((CoverH + LabelH) * E), PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(c))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform(E, E);
            RectangleF r = new RectangleF(0.5f, 0.5f, CardW - 1, CoverH - 1);
            using (GraphicsPath p = Ui.Round(r, 14))
            {
                using (TextureBrush tb = new TextureBrush(b, WrapMode.Clamp))
                {
                    tb.TranslateTransform(r.X, r.Y); tb.ScaleTransform(r.Width / b.Width, r.Height / b.Height);
                    g.FillPath(tb, p);
                }
                GraphicsContainer gc = g.BeginContainer(); g.SetClip(p, CombineMode.Intersect);
                using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(0, CoverH * 0.6f - 1, CardW, CoverH * 0.4f + 2), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(170, 0, 0, 0), 90f))
                    g.FillRectangle(lg, 0, CoverH * 0.6f, CardW, CoverH * 0.4f);
                g.EndContainer(gc);
                using (Pen pen = new Pen(Color.FromArgb(28, 255, 255, 255), 1.2f)) g.DrawPath(pen, p);
            }
            float chx = 10;
            foreach (Tec t in Catalogo.Todas)
            {
                if (!j.Activo(t.Id)) continue;
                string s = t.Corto ?? t.Id.ToUpperInvariant();
                float cw = Ui.Ancho(g, s, Ui.F7b) + 12;
                if (chx + cw > CardW - 46) break;
                RectangleF cr = new RectangleF(chx, CoverH - 26, cw, 17);
                Color tc = Ui.Hex(t.Color);
                Ui.Fill(g, cr, 8.5f, Ui.Al(Ui.Mix(tc, Color.Black, 0.55f), 0.9f));
                Ui.Borde(g, cr, 8.5f, Ui.Al(tc, 0.9f));
                Ui.Txt(g, s, Ui.F7b, Color.White, cr, StringAlignment.Center);
                chx += cw + 5;
            }
            Ui.Txt(g, j.Nombre, Ui.F9b, Ui.Texto, new RectangleF(-4, CoverH + 8, CardW + 8, 34), StringAlignment.Center, StringAlignment.Near, true);
        }
        cacheTarjetas[clave] = new KeyValuePair<string, Bitmap>(firma, c);
        return c;
    }

    void QuitarJuego(Juego j)
    {
        if (j.TieneArchivos)
        {
            Trabajar(j, null, "Quitando mods", () => Instalador.QuitarTodo(j), () => { quitando.Add(j.Id); Sonido.Desaparecer(); if (abierto == j) abierto = null; ToastAdd(j.Nombre + " quitado; sus archivos originales están de vuelta.", Ui.Ac); });
            return;
        }
        quitando.Add(j.Id);
        Sonido.Desaparecer();
        if (abierto == j) abierto = null;
        ToastAdd(j.Nombre + " quitado de la lista.", Ui.Gris);
    }

    // ---------------- añadir y detectar ----------------
    void PopMas(Graphics g)
    {
        float k = A("pop", popMas ? 1 : 0, 16);
        if (k < 0.01f) return;
        int W = ClientSize.Width;
        RectangleF r = new RectangleF(W - 24 - 150 - 12 - 44 - 200 + 44, TopH + 60, 260, 108);
        r.Y -= (1 - k) * 10;
        if (popMas) Z(new RectangleF(0, 0, W, ClientSize.Height), "popfondo", () => popMas = false, Cursors.Default);
        Ui.Glow(g, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width * 0.7f, r.Height, Color.Black, (int)(160 * k));
        Ui.Fill(g, r, 14, Color.FromArgb((int)(245 * k), 22, 29, 28));
        Ui.Borde(g, r, 14, Ui.Al(Ui.Ac, 0.4f * k));
        string[] t = { "Añadir juego (.exe)", "Añadir carpeta (varios juegos)" };
        string[] ic = { "🎮", "📁" };
        for (int i = 0; i < 2; i++)
        {
            int n = i;
            RectangleF ir = new RectangleF(r.X + 6, r.Y + 6 + i * 48, r.Width - 12, 44);
            float h = H("pop" + i) * k;
            Ui.Fill(g, ir, 10, Ui.Al(Ui.Ac, 0.16f * h));
            Ui.Txt(g, ic[i], Emoji12, Ui.Al(Color.White, k), new RectangleF(ir.X + 10, ir.Y, 30, ir.Height));
            Ui.Txt(g, t[i], Ui.F10b, Ui.Al(Ui.Mix(Ui.Texto, Color.White, h), k), new RectangleF(ir.X + 44, ir.Y, ir.Width - 50, ir.Height));
            if (popMas) Z(ir, "pop" + i, () => { popMas = false; if (n == 0) AñadirExe(); else AñadirCarpeta(); });
        }
    }

    void AñadirExe()
    {
        using (OpenFileDialog d = new OpenFileDialog { Filter = "Juego (*.exe)|*.exe", Title = "Elige el .exe del juego", Multiselect = true })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            int n = 0;
            foreach (string f in d.FileNames)
            {
                string nombre = FileVersionInfo.GetVersionInfo(f).ProductName;
                if (string.IsNullOrWhiteSpace(nombre) || nombre.Length > 60) nombre = Detector.Limpiar(Path.GetFileName(Path.GetDirectoryName(f)));
                if (Regex(f)) nombre = Detector.Limpiar(SubirNombre(f));
                if (Añadir(new Detector.Hallado { Nombre = nombre, Exe = f, Origen = "manual" }) != null) n++;
            }
            ToastAdd(n > 0 ? (n == 1 ? "Juego añadido." : n + " juegos añadidos.") : "Ese juego ya estaba en la lista.", n > 0 ? Ui.Ac : Ui.Gris);
        }
    }

    // Los .exe de Unreal (Binaries\Win64\X-Win64-Shipping.exe) se nombran por la carpeta del juego.
    static bool Regex(string f) { return f.IndexOf(@"\Binaries\Win64\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf(@"\bin\x64\", StringComparison.OrdinalIgnoreCase) >= 0; }
    static string SubirNombre(string f)
    {
        DirectoryInfo d = new DirectoryInfo(Path.GetDirectoryName(f));
        while (d.Parent != null && (d.Name.Equals("Win64", StringComparison.OrdinalIgnoreCase) || d.Name.Equals("Binaries", StringComparison.OrdinalIgnoreCase) || d.Name.Equals("x64", StringComparison.OrdinalIgnoreCase) || d.Name.Equals("bin", StringComparison.OrdinalIgnoreCase))) d = d.Parent;
        if (d.Parent != null && File.Exists(Path.Combine(d.Parent.FullName, d.Name + ".exe"))) d = d.Parent;
        return d.Name;
    }

    void AñadirCarpeta()
    {
        string dir = Escritorio.ElegirCarpeta(this, "Elige la carpeta del juego, o una carpeta con varios juegos");
        if (dir == null) return;
        detectando = true; estadoDetectar = "Buscando juegos…";
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<Detector.Hallado> l = Detector.Carpeta(dir);
            UI(() =>
            {
                detectando = false;
                int n = l.Count(h => Añadir(h) != null);
                ToastAdd(l.Count == 0 ? "No he encontrado ningún juego en esa carpeta." : n == 0 ? "Esos juegos ya estaban en la lista." : n + (n == 1 ? " juego añadido." : " juegos añadidos, cada uno por separado."), n > 0 ? Ui.Ac : Ui.Amarillo);
                Despertar();
            });
        });
        Despertar();
    }

    void Detectar()
    {
        if (detectando) return;
        detectando = true; estadoDetectar = "Buscando…";
        ThreadPool.QueueUserWorkItem(_ =>
        {
            List<Detector.Hallado> l;
            try { l = Detector.Todo(s => UI(() => { estadoDetectar = "Buscando en " + s + "…"; })); }
            catch (Exception e) { App.Log("Detectar: " + e); l = new List<Detector.Hallado>(); }
            UI(() =>
            {
                detectando = false;
                int n = l.Count(h => Añadir(h) != null);
                // (1.0.25) Los que ya no están (desinstalados) se quitan de la lista. Solo si su disco está: un disco
                // externo desconectado no borra sus juegos. Solo se toca la lista de NVIDIA MANAGER.
                List<Juego> idos = Datos.D.Juegos.Where(j =>
                {
                    try
                    {
                        if (string.IsNullOrEmpty(j.Exe) || File.Exists(j.Exe)) return false;
                        string raiz = Path.GetPathRoot(j.Exe);
                        return !string.IsNullOrEmpty(raiz) && Directory.Exists(raiz);
                    }
                    catch { return false; }
                }).ToList();
                foreach (Juego j in idos) Datos.D.Juegos.Remove(j);
                if (idos.Count > 0) Datos.Guardar();
                if (n > 0) Sonido.Exito();
                string quitados = idos.Count == 0 ? "" : " Quitados " + idos.Count + " que ya no están: " + string.Join(", ", idos.Take(4).Select(j => j.Nombre).ToArray()) + (idos.Count > 4 ? "…" : ".");
                ToastAdd((n > 0 ? n + (n == 1 ? " juego nuevo detectado." : " juegos nuevos detectados.") : "No hay juegos nuevos (" + l.Count + " encontrados).") + quitados, n > 0 || idos.Count > 0 ? Ui.Ac : Ui.Gris, idos.Count > 0 ? 8 : 5);
                Despertar();
            });
        });
        Despertar();
    }

    Juego Añadir(Detector.Hallado h)
    {
        if (Datos.D.Juegos.Any(j => string.Equals(j.Exe, h.Exe, StringComparison.OrdinalIgnoreCase))) return null;
        Juego nj = new Juego { Id = Guid.NewGuid().ToString("N").Substring(0, 12), Nombre = h.Nombre, Exe = h.Exe, Origen = h.Origen, AppId = h.AppId, Añadido = DateTime.Now.ToString("yyyy-MM-dd") };
        Datos.D.Juegos.Add(nj);
        Datos.Guardar();
        ThreadPool.QueueUserWorkItem(_ => CargarPortada(nj, true));
        Despertar();
        return nj;
    }

    void CargarPortada(Juego j, bool buscarSiFalta)
    {
        try
        {
            string p = Portadas.Ruta(j);
            if (!File.Exists(p) && (buscarSiFalta || Datos.AB("Portadas", true))) p = Portadas.Buscar(j);
            Bitmap esc;
            if (p != null && File.Exists(p))
                using (FileStream fs = File.OpenRead(p)) using (Image im = Image.FromStream(fs)) esc = Ui.Escalar(im, (int)(CardW * 1.12f), (int)(CoverH * 1.12f));
            else using (Bitmap gen = Portadas.Generar(j, (int)(CardW * 1.12f), (int)(CoverH * 1.12f))) esc = Ui.Escalar(gen, gen.Width, gen.Height);
            UI(() =>
            {
                lock (portadas)
                {
                    Bitmap viejo; if (portadas.TryGetValue(j.Id, out viejo)) viejo.Dispose();
                    portadas[j.Id] = esc;
                }
                TextureBrush tb; if (pinceles.TryGetValue(j.Id, out tb)) { tb.Dispose(); pinceles.Remove(j.Id); }
                Datos.Guardar();
                Despertar();
            });
        }
        catch (Exception e) { App.Log("Portada " + j.Nombre + ": " + e.Message); }
    }

    // ---------------- trabajos en segundo plano ----------------
    void Trabajar(Juego j, Tec t, string texto, Action trabajo, Action alAcabar)
    {
        string k = j.Id + "|" + (t != null ? t.Id : "*");
        if (trabajos.ContainsKey(k)) return;
        Trabajo tr = new Trabajo { Texto = texto };
        trabajos[k] = tr;
        Despertar();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Exception err = null;
            try { lock (j) trabajo(); } catch (Exception e) { err = e; App.Log(texto + " " + j.Nombre + ": " + e); }
            UI(() =>
            {
                trabajos.Remove(k);
                FaltaArchivo fa = err as FaltaArchivo;
                if (fa != null && t != null && !string.IsNullOrEmpty(fa.A.SteamApp)) ConseguirDeSteam(fa.A, j, t);
                else if (err != null) { ToastAdd(err.Message, Ui.Rojo, 7); Sonido.Error(); }
                else if (alAcabar != null) alAcabar();
                Despertar();
            });
        });
    }

    // Archivos que vienen dentro de un juego gratis de Steam (p. ej. nvngx_latewarp.dll de THE FINALS):
    // se pide a Steam que lo instale y, en cuanto el archivo aparece, la tecnología se activa sola.
    readonly HashSet<string> esperandoSteam = new HashSet<string>();
    void ConseguirDeSteam(Archivo a, Juego j, Tec t)
    {
        string juego = a.SteamRel != null ? a.SteamRel.Split('\\')[0] : "el juego";
        Confirmar("Falta " + a.Nombre, a.Nombre + " viene dentro de " + juego + ", que es gratis en Steam. NVIDIA MANAGER le pide a Steam que lo instale y, cuando acabe, activa " + t.Nombre + " en " + j.Nombre + " solo.", "Instalar con Steam", () =>
        {
            try { Process.Start(new ProcessStartInfo("steam://install/" + a.SteamApp) { UseShellExecute = true }); }
            catch { ToastAdd("No se pudo abrir Steam. Instala " + juego + " desde Steam y vuelve a activar " + t.Nombre + ".", Ui.Rojo, 8); return; }
            string clave = j.Id + "|" + t.Id;
            if (!esperandoSteam.Add(clave)) return;
            ToastAdd("Steam está instalando " + juego + ". Cuando acabe, " + t.Nombre + " se activa solo.", Ui.Ac, 8);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                DateTime hasta = DateTime.Now.AddHours(4);
                while (DateTime.Now < hasta)
                {
                    Thread.Sleep(15000);
                    string p = null;
                    try { p = Locales.Buscar(a.Buscar ?? a.Nombre, a.SteamRel); } catch { }
                    if (p != null)
                    {
                        Thread.Sleep(5000); // que Steam acabe de escribirlo
                        UI(() => { esperandoSteam.Remove(clave); ToastAdd(a.Nombre + " encontrado. Activando " + t.Nombre + "…", Ui.Verde); Activar(j, t, true); });
                        return;
                    }
                }
                UI(() => esperandoSteam.Remove(clave));
            });
        });
    }

    void Activar(Juego j, Tec t, bool on)
    {
        if (on)
        {
            string bl = Instalador.Blindado(j);
            if (bl != null && Instalador.TocaArchivos(t))
            {
                // Modo seguro: nunca se meten archivos en Fortnite, Roblox y compañía (su antitrampas banea por eso).
                ToastAdd(bl + " va en modo seguro: " + t.Nombre + " mete archivos en el juego y su antitrampas te banearía. Aquí usa Multi Frame Generation (con Smooth Motion), que va por el driver NVIDIA y no toca el juego.", Ui.Amarillo, 9);
                Sonido.Error();
                return;
            }
            string ac = Instalador.TocaArchivos(t) ? Anti(j) : null;   // (1.0.11) también avisa con OptiScaler, no solo con ReShade
            Action ir = () =>
            {
                string k = j.Id + "|" + t.Id;
                Trabajar(j, t, "Instalando " + t.Nombre, () => Instalador.Instalar(j, t, (s, p) => UI(() => { Trabajo tr; if (trabajos.TryGetValue(k, out tr)) { tr.Texto = s; tr.P = p; } })),
                    () => { ToastAdd(t.Nombre + " activado en " + j.Nombre + ".", Ui.Verde); Sonido.Exito(); Explosion("burst." + k); Explosion("burst.card." + j.Id); });
            };
            if (ac != null) Confirmar("Este juego tiene antitrampas (" + ac + ")", "Meter ReShade o complementos en un juego con antitrampas puede hacer que te baneen o que no arranque. Úsalo solo si juegas sin conexión.", "Instalar igualmente", ir);
            else ir();
        }
        else Trabajar(j, t, "Quitando " + t.Nombre, () => Instalador.Quitar(j, t), () => { ToastAdd(t.Nombre + " quitado de " + j.Nombre + "; archivos originales recuperados.", Ui.Ac); Sonido.Quitado(); });
    }

    void CambiarOpcion(Juego j, Tec t, Opcion o, string v, bool ya)
    {
        j.Mod(t.Id).Val[o.Clave] = v;
        if (!j.Activo(t.Id)) { Datos.Guardar(); return; }
        pendientes[j.Id + "|" + t.Id] = DateTime.Now.AddMilliseconds(ya ? 60 : 450);
        Despertar();
    }

    void AplicarYa(string k)
    {
        string[] p = k.Split('|');
        Juego j = Datos.D.Juegos.FirstOrDefault(x => x.Id == p[0]); Tec t = Catalogo.Buscar(p[1]);
        if (j == null || t == null) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { lock (j) Instalador.AplicarOpciones(j, t); }
            catch (Exception e) { UI(() => ToastAdd(e.Message, Ui.Rojo, 6)); }
        });
    }

    // ---------------- panel del juego ----------------
    float AnchoDrawer() { return Math.Min(600, Math.Max(470, ClientSize.Width * 0.46f)); }

    void Drawer(Graphics g, int W, int Hh)
    {
        float d = A("drawer", abierto != null ? 1 : 0, 11);
        if (abierto != null) abiertoAntes = abierto;
        Juego j = abierto ?? abiertoAntes;
        if (d < 0.005f || j == null) return;
        float dw = AnchoDrawer();
        float ease = 1 - (float)Math.Pow(1 - d, 2);
        using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(150 * d), 0, 0, 0))) g.FillRectangle(b, 0, TopH, W, Hh - TopH);
        if (abierto != null) Z(new RectangleF(0, TopH, W - dw, Hh - TopH), "drawerfondo", () => abierto = null, Cursors.Default);
        float x = W - dw * ease;
        RectangleF pr = new RectangleF(x, TopH, dw + 20, Hh - TopH);
        Ui.Glow(g, x, Hh / 2f, 40, Hh * 0.6f, Ui.Ac, (int)(60 * d));
        using (LinearGradientBrush lg = new LinearGradientBrush(pr, Color.FromArgb(250, 16, 22, 21), Color.FromArgb(250, 11, 15, 14), 90f)) g.FillRectangle(lg, pr);
        using (Pen p = new Pen(Ui.Al(Ui.Ac, 0.4f))) g.DrawLine(p, x, TopH, x, Hh);
        if (abierto != null) Z(pr, "drawer", null, Cursors.Default);

        GraphicsState st = g.Save();
        g.SetClip(new RectangleF(x, TopH, dw, Hh - TopH));
        scrollDrawerT = Math.Max(0, Math.Min(Math.Max(0, altoDrawer), scrollDrawerT));
        float sc = A("scrollD", scrollDrawerT, 14);
        float y = TopH + 22 - sc;
        float L = x + 26, Wc = dw - 52;
        int zonasAntes = zonas.Count;

        // Cabecera
        Bitmap b2 = Portada(j);
        RectangleF cv = new RectangleF(L, y, 104, 138);
        Ui.Glow(g, cv.X + 52, cv.Y + 70, 80, 90, Ui.Ac, 40);
        using (GraphicsPath p = Ui.Round(cv, 12))
        {
            if (b2 != null)
            {
                using (TextureBrush tb = new TextureBrush(b2, WrapMode.Clamp))
                {
                    tb.TranslateTransform(cv.X, cv.Y); tb.ScaleTransform(cv.Width / b2.Width, cv.Height / b2.Height);
                    g.FillPath(tb, p);
                }
            }
            else using (SolidBrush sb = new SolidBrush(Ui.Panel2)) g.FillPath(sb, p);
            using (Pen pen = new Pen(Ui.Al(Ui.Ac, 0.5f), 1.2f)) g.DrawPath(pen, p);
        }
        float hx = cv.Right + 18, hw = L + Wc - hx;
        Ui.Txt(g, j.Nombre, Ui.F15, Color.White, new RectangleF(hx, y - 2, hw - 40, 56), StringAlignment.Near, StringAlignment.Near, true);
        Ui.Txt(g, j.Exe, Ui.F8, Ui.Gris, new RectangleF(hx, y + 54, hw, 32), StringAlignment.Near, StringAlignment.Near, true);
        string org = (j.Origen ?? "manual").ToUpperInvariant();
        float ow = Ui.Ancho(g, org, Ui.F7b) + 16;
        Ui.Fill(g, new RectangleF(hx, y + 88, ow, 18), 9, Ui.Al(Ui.Ac, 0.15f));
        Ui.Txt(g, org, Ui.F7b, Ui.Ac, new RectangleF(hx, y + 88, ow, 18), StringAlignment.Center);
        if (j.AlgoActivo)
        {
            float pul = 0.5f + 0.5f * (float)Math.Sin(reloj.Elapsed.TotalSeconds * 3);
            RectangleF ar = new RectangleF(hx + ow + 8, y + 88, 74, 18);
            Ui.Glow(g, ar.X + 37, ar.Y + 9, 50, 16, Ui.Verde, (int)(50 + 40 * pul));
            Ui.Fill(g, ar, 9, Ui.Al(Ui.Verde, 0.2f));
            Ui.Txt(g, "● ACTIVO", Ui.F7b, Ui.Verde, ar, StringAlignment.Center);
        }
        float by = y + 114;
        Boton(g, new RectangleF(hx, by, 120, 28), "dcarp", "Abrir carpeta", () => { try { Process.Start("explorer.exe", "\"" + j.Carpeta + "\""); } catch { } });
        Boton(g, new RectangleF(hx + 128, by, 130, 28), "dport", "Cambiar portada", () => CambiarPortada(j));
        // Cerrar
        RectangleF xr = new RectangleF(L + Wc - 30, y - 4, 30, 30);
        float xh = H("dcerrar");
        Ui.Fill(g, xr, 15, Ui.Al(Color.White, 0.05f + 0.1f * xh));
        using (Pen p = new Pen(Ui.Mix(Ui.Gris, Color.White, xh), 1.6f)) { g.DrawLine(p, xr.X + 10, xr.Y + 10, xr.Right - 10, xr.Bottom - 10); g.DrawLine(p, xr.Right - 10, xr.Y + 10, xr.X + 10, xr.Bottom - 10); }
        Z(xr, "dcerrar", () => abierto = null);
        y += 160;

        string blind = Instalador.Blindado(j);
        if (blind != null && false)
        {
            RectangleF wr = new RectangleF(L, y, Wc, 66);
            Ui.Fill(g, wr, 10, Ui.Al(Ui.Verde, 0.1f));
            Ui.Borde(g, wr, 10, Ui.Al(Ui.Verde, 0.45f));
            Ui.Txt(g, "Modo seguro para " + blind + ": no se mete ningún archivo en el juego (su antitrampas banea por eso). Aquí usa Multi Frame Generation: DLSS más nuevo, generación de fotogramas y Smooth Motion por el driver NVIDIA, sin riesgo de baneo.", Ui.F9, Ui.Verde, new RectangleF(wr.X + 12, wr.Y + 4, wr.Width - 22, wr.Height - 8), StringAlignment.Near, StringAlignment.Center, true);
            y += 74;
        }
        // (1.0.16) Por encima de la pantalla: en Fortnite, Rocket League, Roblox... (no se toca el juego).
        if (Pantalla.Admite(j))
        {
            int pm = Pantalla.ModoDe(j);
            RectangleF pr2 = new RectangleF(L, y, Wc, 102 + 14 + 9 * 38 + 24);
            Ui.Fill(g, pr2, 12, Ui.Al(Color.White, 0.035f));
            Ui.Borde(g, pr2, 12, Ui.Al(pm > 0 ? Ui.Ac : Color.White, pm > 0 ? 0.5f : 0.1f));
            Ui.Txt(g, blind != null ? "Por encima de la pantalla · juego online" : "Por encima de la pantalla", Ui.F12b, Color.White, new RectangleF(pr2.X + 14, pr2.Y + 8, pr2.Width - 28, 22), StringAlignment.Near, StringAlignment.Center);
            Ui.Txt(g, (blind != null ? "En juegos online solo sale esta opción: no se mete nada en sus archivos. " : Pantalla.EsMinecraft(j) ? "En Minecraft (Java va en OpenGL y Bedrock es de la tienda) esto y UniShade son lo que funciona. " : "") + "Captura la imagen de " + j.Nombre + " y la enseña encima con más nitidez o agrandada, sin tocar ni leer el juego: sin riesgo de baneo. No es DLSS 5 de verdad (el juego no da lo que necesita) y añade algo de retraso. " + Pantalla.ModosDesc[pm], Ui.F9, Ui.Gris, new RectangleF(pr2.X + 14, pr2.Y + 30, pr2.Width - 28, 84), StringAlignment.Near, StringAlignment.Near, true);
            Juego jj = j;
            float fy = pr2.Y + 116, lx = pr2.X + 14, cx0 = pr2.X + 110, anchoB = pr2.Right - 14 - cx0;
            Action<string, string[], int, Action<int>, string> fila = (titulo, ops, sel, poner, pre) =>
            {
                Ui.Txt(g, titulo.ToUpperInvariant(), Ui.F7b, Ui.Al(Ui.Ac, 0.9f), new RectangleF(lx, fy, 96, 30), StringAlignment.Near, StringAlignment.Center);
                Segmentado(g, new RectangleF(cx0, fy, anchoB, 30), pre + jj.Id, ops, sel, poner);
                fy += 38;
            };
            fila("Modo", Pantalla.Modos, pm, k =>
            {
                Pantalla.Poner(jj, k, Pantalla.Intensidad, Pasadas());
                ToastAdd(k == 0 ? "Por encima de la pantalla: apagado." : "Por encima de la pantalla en «" + Pantalla.Modos[k] + "»: se pone al tener " + jj.Nombre + " delante.", Ui.Ac);
            }, "encm");
            string[] ints = Pantalla.Intensidades.Select(v => v + " %").ToArray();
            FilaBarra(g, lx, cx0, anchoB, fy, "Intensidad", "enci" + jj.Id, Pantalla.Intensidad, 1, 100, k => Pantalla.Poner(jj, Math.Max(1, pm), k, Pasadas())); fy += 38;
            FilaBarra(g, lx, cx0, anchoB, fy, "Pasadas", "encp" + jj.Id, Pasadas(), 1, 10, k => Pantalla.Poner(jj, Math.Max(1, pm), Pantalla.Intensidad, k), "x"); fy += 38;
            // (1.0.27) Más ajustes y la tecla del menú encima del juego.
            fila("Estilo", Encima.Estilos, Encima.Estilo, k => { Encima.Estilo = k; Encima.Guardar(); }, "ence");
            FilaBarra(g, lx, cx0, anchoB, fy, "Contraste", "encc", Encima.Contraste, 0, 50, k => { Encima.Contraste = k; Encima.Guardar(); }); fy += 38;
            FilaBarra(g, lx, cx0, anchoB, fy, "Saturación", "encs", Encima.Saturacion, 0, 200, k => { Encima.Saturacion = k; Encima.Guardar(); }); fy += 38;
            fila("FPS máx.", Encima.FpsNombres, Encima.FpsSel, k => { Encima.FpsSel = k; Encima.Guardar(); }, "encf");
            Ui.Txt(g, "TECLA DEL MENÚ", Ui.F7b, Ui.Al(Ui.Ac, 0.9f), new RectangleF(lx, fy, 96, 30), StringAlignment.Near, StringAlignment.Center);
            Boton(g, new RectangleF(cx0, fy, 220, 30), "enctecla", esperaTecla ? "Pulsa una tecla… (Esc: cancelar)" : Encima.NombreTecla(Encima.Tecla) + "  ·  cambiar", () => { esperaTecla = !esperaTecla; Despertar(); }, esperaTecla);
            Ui.Txt(g, "Con el juego delante, pulsa la tecla para abrir el menú encima del juego.", Ui.F8, Ui.Gris, new RectangleF(cx0 + 232, fy, anchoB - 232, 30), StringAlignment.Near, StringAlignment.Center);
            fy += 38;
            if (pm > 0 && Pantalla.Estado.Length > 0) Ui.Txt(g, Pantalla.Estado, Ui.F9, Ui.Verde, new RectangleF(lx, fy - 4, pr2.Width - 28, 20), StringAlignment.Near, StringAlignment.Center);
            y += pr2.Height + 12;
            y = CajaUnishade(g, j, L, y, Wc);
        }        string anti = blind != null ? null : Anti(j);
        if (anti != null)
        {
            RectangleF wr = new RectangleF(L, y, Wc, 46);
            Ui.Fill(g, wr, 10, Ui.Al(Ui.Amarillo, 0.1f));
            Ui.Borde(g, wr, 10, Ui.Al(Ui.Amarillo, 0.4f));
            Ui.Txt(g, "⚠  Antitrampas detectado (" + anti + "). No metas ReShade ni OptiScaler si juegas online: te pueden banear.", Ui.F9, Ui.Amarillo, new RectangleF(wr.X + 12, wr.Y, wr.Width - 20, wr.Height), StringAlignment.Near, StringAlignment.Center, true);
            y += 58;
        }

        string modo5 = Modo5(j);
        // (1.0.13) El OptiScaler de DLSS 5 Swapper, el primero de los DLSS 5.
        List<Tec> orden = new List<Tec>(Catalogo.Todas);
        // (1.0.22) DLSS 5 Swapper ya no va aparte: es un modo de instalación más.
        // (1.0.17) Juego online: solo «Por encima de la pantalla»; nada que se meta en sus archivos.
        if (blind != null) orden.Clear();
        foreach (Tec t in orden)
        {
            if (EsDlss5(t) && t.Id != TecDeModo(modo5) && Catalogo.Buscar(TecDeModo(modo5)) != null) continue;
            y = CajaTec(g, j, t, L, y, Wc) + 14;
        }

        if (j.TieneArchivos)
        {
            Boton(g, new RectangleF(L, y + 4, Wc, 38), "dquitar", "Quitar todos los mods de este juego", () => Trabajar(j, null, "Quitando mods", () => Instalador.QuitarTodo(j), () => ToastAdd("Mods quitados de " + j.Nombre + ".", Ui.Ac)), false, Ui.Rojo, "🗑");
            y += 50;
        }
        y += 20;
        altoDrawer = (y + sc) - (Hh - 10);
        g.Restore(st);
        Scrollbar(g, new RectangleF(x + dw - 8, TopH + 8, 4, Hh - TopH - 16), sc, Math.Max(0, altoDrawer), Hh - TopH);
        if (d < 0.98f || abierto == null) { if (zonas.Count > zonasAntes) zonas.RemoveRange(zonasAntes, zonas.Count - zonasAntes); if (abierto != null) Z(pr, "drawer", null, Cursors.Default); }
        // Zonas fuera de la parte visible no cuentan.
        RectangleF vis = new RectangleF(x, TopH, dw, Hh - TopH);
        for (int i = zonasAntes; i < zonas.Count; i++) if (zonas[i].Id != "drawer" && !vis.IntersectsWith(zonas[i].R)) { zonas.RemoveAt(i); i--; }
    }

    void CambiarPortada(Juego j)
    {
        using (OpenFileDialog d = new OpenFileDialog { Filter = "Imagen|*.jpg;*.jpeg;*.png;*.bmp;*.webp", Title = "Portada para " + j.Nombre })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                using (Image im = Image.FromFile(d.FileName)) im.Save(Portadas.Ruta(j), ImageFormat.Jpeg);
                an.Remove("img." + j.Id);
                ThreadPool.QueueUserWorkItem(_ => CargarPortada(j, false));
            }
            catch (Exception e) { ToastAdd("No se pudo usar esa imagen: " + e.Message, Ui.Rojo); }
        }
    }

    // DLSS 5 tiene dos modos (OptiScaler sin ReShade, por defecto, o ReShade) en una sola tarjeta.
    string Modo5(Juego j)
    {
        if (j.Activo("dlss5")) return "reshade";
        if (j.Activo("dlss5opti")) return "opti";
        if (j.Activo("dlss5f5")) return "f5";
        if (j.Activo("dlss5optinuevo")) return "optinuevo";
        if (j.Activo("dlss5swapper")) return "swapper";
        // Con DLSS en el juego: OptiScaler normal. Sin DLSS: OptiScaler sin DLSS (F5). Mientras se mira, el normal.
        string[] inf = InfoJuego(j);
        string def = inf.Length == 0 || inf.Contains("DLSS") ? "opti" : "f5";
        return Datos.A("modo5." + j.Id, def);
    }
    static bool EsDlss5(Tec t) { return t.Id == "dlss5" || t.Id == "dlss5opti" || t.Id == "dlss5f5" || t.Id == "dlss5optinuevo" || t.Id == "dlss5swapper"; }
    static string TecDeModo(string m) { return m == "reshade" ? "dlss5" : m == "f5" ? "dlss5f5" : m == "optinuevo" ? "dlss5optinuevo" : m == "swapper" ? "dlss5swapper" : "dlss5opti"; }

    // Lo que tiene el juego (como DLSS Swapper): API, 64 bits y reescalados. Se mira una vez en segundo plano.
    readonly Dictionary<string, string[]> infoJuego = new Dictionary<string, string[]>();
    string[] InfoJuego(Juego j)
    {
        string[] r;
        lock (infoJuego) if (infoJuego.TryGetValue(j.Id, out r)) return r;
        lock (infoJuego) infoJuego[j.Id] = new string[0];
        System.Threading.ThreadPool.QueueUserWorkItem(_ =>
        {
            List<string> l = new List<string>();
            try
            {
                string apis = "";
                byte[] b = File.ReadAllBytes(j.Exe);
                string s = System.Text.Encoding.ASCII.GetString(b).ToLowerInvariant();
                if (s.Contains("d3d12.dll")) apis = "DirectX 12";
                else if (s.Contains("d3d11.dll")) apis = "DirectX 11";
                else if (s.Contains("d3d9.dll")) apis = "DirectX 9";
                if (s.Contains("vulkan-1.dll")) apis = apis.Length > 0 ? apis + " · Vulkan" : "Vulkan";
                if (apis.Length > 0) l.Add(apis);
                l.Add(Instalador.EsX64(j.Exe) ? "64-bit" : "32-bit");
                string raiz = j.Carpeta;
                DirectoryInfo d = new DirectoryInfo(j.Carpeta);
                for (DirectoryInfo x = d; x != null && x.Parent != null; x = x.Parent) if (x.Name.Equals("Binaries", StringComparison.OrdinalIgnoreCase)) { raiz = x.Parent.Parent != null ? x.Parent.Parent.FullName : x.Parent.FullName; break; }
                HashSet<string> nuestros = new HashSet<string>(j.Mods.Values.SelectMany(m => m.Puestos), StringComparer.OrdinalIgnoreCase);
                bool dlss = s.Contains("nvsdk_ngx"), fsr = false, xess = false; int n = 0;   // NGX dentro del .exe = DLSS de serie
                Dictionary<string, bool> deMod = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                // Carpeta con mods de inyección (OptiScaler, ReShade, DLSS 5 Swapper…): sus DLSS no cuentan como del juego.
                Func<string, bool> carpetaMod = dir =>
                {
                    bool esMod;
                    if (deMod.TryGetValue(dir, out esMod)) return esMod;
                    esMod = File.Exists(Path.Combine(dir, "OptiScaler.ini")) || File.Exists(Path.Combine(dir, "ReShade.ini")) || File.Exists(Path.Combine(dir, "dlss5-feed.cfg"))
                        || Directory.GetFiles(dir, "*.vicefx-bak").Length > 0 || Directory.GetFiles(dir, "*.addon64").Length > 0;
                    deMod[dir] = esMod;
                    return esMod;
                };
                foreach (string f in Directory.EnumerateFiles(raiz, "*.dll", SearchOption.AllDirectories))
                {
                    if (++n > 20000) break;
                    if (nuestros.Contains(f) || f.IndexOf("\\OptiScaler\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string nm = Path.GetFileName(f).ToLowerInvariant();
                    if ((nm == "nvngx_dlss.dll" || nm == "sl.dlss.dll") && !carpetaMod(Path.GetDirectoryName(f))) dlss = true;
                    if (nm.StartsWith("ffx_fsr") || nm.StartsWith("amd_fidelityfx") || nm.Contains("fsr2") || nm.Contains("fsr3")) fsr = true;
                    if (nm.StartsWith("libxess")) xess = true;
                }
                if (dlss) l.Add("DLSS"); if (fsr) l.Add("FSR"); if (xess) l.Add("XeSS");
                if (!dlss && !fsr && !xess) l.Add("Sin DLSS/FSR/XeSS");
            }
            catch { }
            lock (infoJuego) infoJuego[j.Id] = l.ToArray();
        });
        return new string[0];
    }

    float CajaTec(Graphics g, Juego j, Tec t, float L, float y, float Wc)
    {
        Color tc = Ui.Hex(t.Color);
        bool compat = t.Compatible(j), on = j.Activo(t.Id);
        string key = j.Id + "|" + t.Id;
        Trabajo tr; trabajos.TryGetValue(key, out tr);
        float kOn = A("sw." + key, on ? 1 : 0, 12);
        bool abiertaOpc = abiertasOpc.Contains(t.Id) && compat;

        float descH = Ui.Alto(g, t.Desc, Ui.F9, Wc - 32);
        float avisoH = string.IsNullOrEmpty(t.Aviso) ? 0 : Ui.Alto(g, t.Aviso, Ui.F8, Wc - 32) + 8;
        bool hayOpc = compat && t.Opciones.Any(o => o.Tipo != "fijo");
        bool d5 = EsDlss5(t) && compat && Catalogo.Todas.Count(EsDlss5) > 1;
        float modoH = d5 ? 102 : 0;
        float cabH = 70 + modoH + descH + 4 + avisoH + (tr != null ? 34 : 0) + (!compat ? 26 : 0) + 14;
        float opcH = abiertaOpc ? AltoOpciones(g, t, Wc - 32) : 0;
        float ok = A("opc." + key, abiertaOpc ? 1 : 0, 11);
        float altoOpc = A("opch." + key, opcH, 11);
        if (!abiertaOpc) altoOpc = Math.Max(0, altoOpc * ok);
        RectangleF box = new RectangleF(L, y, Wc, cabH + altoOpc);

        float hb = H("box." + key);
        if (kOn > 0.01f) Ui.Glow(g, box.X + box.Width / 2, box.Y + 30, box.Width * 0.55f, 60, tc, (int)(40 * kOn));
        Ui.Fill(g, box, 14, Color.FromArgb(230, Ui.Mix(Color.FromArgb(24, 31, 30), tc, 0.04f + 0.04f * kOn)));
        Ui.Borde(g, box, 14, Ui.Al(Ui.Mix(Color.White, tc, kOn), 0.08f + 0.35f * kOn + 0.08f * hb), 1.2f);
        Ui.Fill(g, new RectangleF(box.X, box.Y + 16, 4, 30), 2, Ui.Al(tc, 0.5f + 0.5f * kOn));
        Z(box, "box." + key, null, Cursors.Default);

        float cx = box.X + 16, cy = box.Y + 16;
        // Botón «Configurar» arriba, junto al interruptor
        string otxt = abiertaOpc ? "Ocultar" : "Configurar";
        float obw = hayOpc ? Ui.Ancho(g, otxt, Ui.F8b) + 56 : 0;
        RectangleF ob = new RectangleF(box.Right - 66 - 12 - obw, cy + 6, obw, 26);
        Ui.Txt(g, t.Nombre, Ui.F12b, compat ? Color.White : Ui.Gris, new RectangleF(cx, cy, Wc - 100 - obw, 26));
        // Estado
        string soloJuego = string.IsNullOrEmpty(t.SoloExe) ? "" : System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(t.SoloExe.Split(';', ',')[0]), @"(?<=[a-z])(?=\d)", " ");
        string est = !compat ? (soloJuego.Length > 0 ? "SOLO " + soloJuego.ToUpperInvariant() : "NO COMPATIBLE") : tr != null ? "TRABAJANDO" : on ? "ACTIVO" : "APAGADO";
        Color ec = !compat ? Ui.Gris : tr != null ? Ui.Amarillo : on ? Ui.Verde : Ui.Gris;
        float ew = Ui.Ancho(g, est, Ui.F7b) + 16;
        RectangleF er = new RectangleF(cx, cy + 28, ew, 18);
        if (on && compat && tr == null) Ui.Glow(g, er.X + ew / 2, er.Y + 9, ew * 0.8f, 14, Ui.Verde, (int)(40 + 30 * Math.Sin(reloj.Elapsed.TotalSeconds * 3)));
        Ui.Fill(g, er, 9, Ui.Al(ec, 0.15f));
        Ui.Txt(g, est, Ui.F7b, ec, er, StringAlignment.Center);
        string aut = t.Mia ? "TUYA" : t.Autor == "oficial" ? "DE SERIE" : "CATÁLOGO";
        float aw = Ui.Ancho(g, aut, Ui.F7b) + 14;
        Ui.Fill(g, new RectangleF(er.Right + 6, er.Y, aw, 18), 9, Ui.Al(Color.White, 0.05f));
        Ui.Txt(g, aut, Ui.F7b, Ui.Gris, new RectangleF(er.Right + 6, er.Y, aw, 18), StringAlignment.Center);

        // Interruptor
        RectangleF sw = new RectangleF(box.Right - 66, cy + 6, 50, 26);
        Ui.Switch(g, sw, kOn, H("sw." + key), tc, compat && tr == null);
        DibujarExplosion(g, "burst." + key, sw.X + sw.Width - 13, sw.Y + 13, tc, 16);
        if (compat && tr == null) Z(new RectangleF(sw.X - 6, sw.Y - 6, sw.Width + 12, sw.Height + 12), "sw." + key, () => Activar(j, t, !on));

        float yy = cy + 54;
        if (d5)
        {
            // Lo que tiene el juego
            float chx = cx;
            foreach (string inf in InfoJuego(j))
            {
                float iw = Ui.Ancho(g, inf, Ui.F7b) + 16;
                bool malo = inf.StartsWith("Sin ");
                RectangleF ir = new RectangleF(chx, yy, iw, 20);
                Ui.Fill(g, ir, 10, Ui.Al(malo ? Ui.Amarillo : Color.White, malo ? 0.12f : 0.06f));
                Ui.Borde(g, ir, 10, Ui.Al(malo ? Ui.Amarillo : Color.White, 0.18f), 1f);
                Ui.Txt(g, inf, Ui.F7b, malo ? Ui.Amarillo : Ui.Al(Ui.Texto, 0.85f), ir, StringAlignment.Center);
                chx += iw + 6;
            }
            yy += 28;
            Ui.Txt(g, "MODO DE INSTALACIÓN", Ui.F7b, Ui.Al(tc, 0.9f), new RectangleF(cx, yy, 200, 16));
            yy += 18;
            string[] mods = { "opti", "optinuevo", "swapper", "f5", "reshade" }, nms = { "OptiScaler viejo", "OptiScaler nuevo", "DLSS 5 Swapper", "Sin DLSS", "ReShade" };
            string actual = Modo5(j);
            RectangleF seg = new RectangleF(cx, yy, Wc - 32, 30);
            Ui.Fill(g, seg, 15, Ui.Al(Color.Black, 0.35f));
            float segW = (seg.Width - 4) / mods.Length;
            float ix = A("modo5." + j.Id, Array.IndexOf(mods, actual), 14);
            Ui.Grad(g, new RectangleF(seg.X + 2 + ix * segW, seg.Y + 2, segW, seg.Height - 4), 13, Ui.Mix(tc, Color.White, 0.1f), Ui.Mix(tc, Color.Black, 0.3f), 90);
            for (int i = 0; i < mods.Length; i++)
            {
                RectangleF sr = new RectangleF(seg.X + 2 + i * segW, seg.Y, segW, seg.Height);
                float sel = Math.Max(0, 1 - Math.Abs(ix - i));
                float hh = H("m5." + key + i);
                Ui.Txt(g, nms[i], segW < 112 ? Ui.F7b : Ui.F8b, Ui.Mix(Ui.Mix(Ui.Gris, Color.White, hh), Color.FromArgb(8, 16, 12), sel), sr, StringAlignment.Center);
                string mm = mods[i];
                Z(sr, "m5." + key + i, () =>
                {
                    if (mm == Modo5(j)) return;
                    if (j.Activo("dlss5") || j.Activo("dlss5opti") || j.Activo("dlss5f5") || j.Activo("dlss5optinuevo") || j.Activo("dlss5swapper")) { ToastAdd("Apaga DLSS 5 antes de cambiar de modo.", Ui.Amarillo); Sonido.Error(); return; }
                    Datos.D.Ajustes["modo5." + j.Id] = mm; Datos.Guardar();
                });
            }
            yy += 34;
            Ui.Txt(g, actual == "opti" ? "OptiScaler viejo (y4my4m): se engancha directo al juego. ReShade no se usa (si el juego lo tiene, se aparta)." : actual == "optinuevo" ? "OptiScaler nuevo, el de DLSS 5 MANAGER (v3.0). ReShade no se usa (si el juego lo tiene, se aparta)." : actual == "swapper" ? "El OptiScaler de DLSS 5 Swapper (0.2.0-patch1, DLSS Neural Rendering). Usa la profundidad y el movimiento que el juego da a DLSS." : actual == "f5" ? "Para juegos sin DLSS, FSR ni XeSS: OptiScaler F5 saca el movimiento de la imagen. ReShade no se usa." : "Usa ReShade con el complemento RenoDX DLSS 5. Necesita que el juego tenga DLSS.", Ui.F8, Ui.Al(Ui.Gris, 1f), new RectangleF(cx, yy, Wc - 32, 16));
            yy += 22;
        }
        Ui.Txt(g, t.Desc, Ui.F9, Ui.Al(Ui.Texto, 0.8f), new RectangleF(cx, yy, Wc - 32, descH + 2), StringAlignment.Near, StringAlignment.Near, true);
        yy += descH + 4;
        if (avisoH > 0) { Ui.Txt(g, "⚠ " + t.Aviso, Ui.F8, Ui.Al(Ui.Amarillo, 0.85f), new RectangleF(cx, yy, Wc - 32, avisoH), StringAlignment.Near, StringAlignment.Near, true); yy += avisoH; }
        if (tr != null)
        {
            yy += 6;
            RectangleF pb = new RectangleF(cx, yy + 18, Wc - 32, 6);
            Ui.Txt(g, tr.Texto, Ui.F8b, Ui.Texto, new RectangleF(cx, yy, Wc - 32, 16));
            Ui.Fill(g, pb, 3, Ui.Al(Color.White, 0.08f));
            float pv = A("prog." + key, Math.Max(0.04f, tr.P), 6, 0);
            RectangleF pf = new RectangleF(pb.X, pb.Y, pb.Width * pv, pb.Height);
            Ui.Grad(g, pf, 3, tc, Ui.Mix(tc, Color.White, 0.4f));
            float sh = (float)(reloj.Elapsed.TotalSeconds % 1.2 / 1.2);
            Ui.Glow(g, pf.X + pf.Width * sh, pf.Y + 3, 24, 5, Color.White, 120);
            yy += 34;
        }
        // Ajustes (se despliegan con el botón de arriba)
        if (hayOpc)
        {
            float oh = H("ob." + key);
            float act = Math.Max(oh, ok);
            Ui.Fill(g, ob, 13, Ui.Al(tc, 0.10f + 0.12f * act));
            Ui.Borde(g, ob, 13, Ui.Al(tc, 0.35f + 0.4f * act), 1.1f);
            // engranaje sencillo
            float gx = ob.X + 15, gy = ob.Y + 13;
            using (Pen p = new Pen(Ui.Mix(tc, Color.White, 0.3f + 0.4f * oh), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawEllipse(p, gx - 3.2f, gy - 3.2f, 6.4f, 6.4f);
                for (int i = 0; i < 6; i++)
                {
                    double an = i * Math.PI / 3 + oh * 0.6;
                    g.DrawLine(p, gx + (float)Math.Cos(an) * 4.6f, gy + (float)Math.Sin(an) * 4.6f, gx + (float)Math.Cos(an) * 6.4f, gy + (float)Math.Sin(an) * 6.4f);
                }
            }
            Ui.Txt(g, otxt, Ui.F8b, Ui.Mix(tc, Color.White, 0.45f + 0.4f * oh), new RectangleF(ob.X + 27, ob.Y, ob.Width - 44, ob.Height), StringAlignment.Near);
            GraphicsState s2 = g.Save();
            g.TranslateTransform(ob.Right - 12, ob.Y + 13); g.RotateTransform(180 * ok);
            using (Pen p = new Pen(tc, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(p, -4, -1.5f, 0, 2.5f); g.DrawLine(p, 0, 2.5f, 4, -1.5f); }
            g.Restore(s2);
            Z(new RectangleF(ob.X - 3, ob.Y - 3, ob.Width + 6, ob.Height + 6), "ob." + key, () => { if (abiertasOpc.Contains(t.Id)) abiertasOpc.Remove(t.Id); else abiertasOpc.Add(t.Id); });
        }
        if (!compat)
        {
            ob = new RectangleF(cx, yy + 4, Wc - 32, 34);
            string otra = Catalogo.Todas.Where(x => x.Id == "mfg").Select(x => x.Nombre).FirstOrDefault();
            Ui.Txt(g, "Solo funciona en " + (soloJuego.Length > 0 ? soloJuego : t.SoloExe) + "." + (otra != null && t.Id != "mfg" ? " Aquí usa " + otra + " (abajo)." : ""), Ui.F8, Ui.Al(Ui.Texto, 0.75f), new RectangleF(ob.X, ob.Y, Wc - 32, 34), StringAlignment.Near, StringAlignment.Near, true);
        }

        if (altoOpc > 1)
        {
            GraphicsState s3 = g.Save();
            g.IntersectClip(new RectangleF(box.X, box.Y + cabH - 4, box.Width, altoOpc + 4));
            int za = zonas.Count;
            Opciones(g, j, t, cx, box.Y + cabH, Wc - 32, ok);
            if (ok < 0.9f) zonas.RemoveRange(za, zonas.Count - za);
            g.Restore(s3);
        }
        return box.Bottom;
    }

    float AltoOpciones(Graphics g, Tec t, float w)
    {
        float h = 4; string grupo = null;
        foreach (Opcion o in t.Opciones)
        {
            if (o.Tipo == "fijo") continue;
            if (o.Grupo != grupo) { grupo = o.Grupo; if (grupo != null) h += 26; }
            h += 40;
            if (!string.IsNullOrEmpty(o.Ayuda)) h += Ui.Alto(g, o.Ayuda, Ui.F8, w - 250) > 16 ? 14 : 0;
        }
        return h + 10;
    }

    void Opciones(Graphics g, Juego j, Tec t, float x, float y, float w, float k)
    {
        Color tc = Ui.Hex(t.Color);
        string grupo = null; int i = 0;
        foreach (Opcion o in t.Opciones)
        {
            if (o.Tipo == "fijo") continue;
            float dy = (1 - k) * (10 + i * 3); i++;
            if (o.Grupo != grupo)
            {
                grupo = o.Grupo;
                if (grupo != null)
                {
                    Ui.Txt(g, grupo.ToUpperInvariant(), Ui.F7b, Ui.Al(tc, 0.9f * k), new RectangleF(x + 8, y + 8 + dy, w - 8, 16));
                    using (Pen p = new Pen(Ui.Al(tc, 0.15f * k))) g.DrawLine(p, x + 8 + Ui.Ancho(g, grupo.ToUpperInvariant(), Ui.F7b) + 8, y + 16 + dy, x + w - 8, y + 16 + dy);
                    y += 26;
                }
            }
            float extra = !string.IsNullOrEmpty(o.Ayuda) && Ui.Alto(g, o.Ayuda, Ui.F8, w - 250) > 16 ? 14 : 0;
            RectangleF fila = new RectangleF(x, y + dy, w, 40 + extra);
            string id = "o." + j.Id + "." + t.Id + "." + o.Clave;
            float fh = H(id + ".fila");
            Ui.Fill(g, fila, 8, Ui.Al(Color.White, 0.025f * fh * k));
            Z(fila, id + ".fila", null, Cursors.Default);
            Ui.Txt(g, o.Nombre, Ui.F9b, Ui.Al(Ui.Texto, k), new RectangleF(fila.X + 8, fila.Y + 4, w - 250, 18));
            if (!string.IsNullOrEmpty(o.Ayuda)) Ui.Txt(g, o.Ayuda, Ui.F8, Ui.Al(Ui.Gris, k), new RectangleF(fila.X + 8, fila.Y + 21, w - 250, 16 + extra), StringAlignment.Near, StringAlignment.Near, true);
            string v = Instalador.Valor(j, t, o);
            RectangleF ctl = new RectangleF(fila.Right - 228, fila.Y + 7, 220, 26);
            if (o.Tipo == "bool")
            {
                bool b = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
                RectangleF s = new RectangleF(ctl.Right - 46, ctl.Y + 2, 44, 22);
                Ui.Switch(g, s, A(id + ".k", b ? 1 : 0, 14), H(id), tc);
                Z(new RectangleF(s.X - 6, s.Y - 4, s.Width + 12, s.Height + 8), id, () => CambiarOpcion(j, t, o, b ? "0" : "1", true));
            }
            else if (o.Tipo == "lista") Lista(g, j, t, o, v, ctl, id, tc, k);
            else if (o.Tipo == "numero") Deslizador(g, j, t, o, v, ctl, id, tc, k);
            y += 40 + extra;
        }
    }

    void Lista(Graphics g, Juego j, Tec t, Opcion o, string v, RectangleF ctl, string id, Color tc, float k)
    {
        List<KeyValuePair<string, string>> l = o.Lista();
        int sel = Math.Max(0, l.FindIndex(p => p.Value == v));
        float tw = l.Sum(p => Ui.Ancho(g, p.Key, Ui.F8b) + 14);
        if (l.Count <= 4 && tw <= ctl.Width)
        {
            // Botones segmentados con indicador deslizante.
            Ui.Fill(g, ctl, 13, Ui.Al(Color.Black, 0.35f * k));
            float sx = ctl.X + 2, libre = (ctl.Width - 4 - (tw - 0)) / l.Count;
            float[] ws = l.Select(p => Ui.Ancho(g, p.Key, Ui.F8b) + 14 + libre).ToArray();
            float[] xs = new float[l.Count]; for (int q = 0; q < l.Count; q++) xs[q] = q == 0 ? sx : xs[q - 1] + ws[q - 1];
            float ix = A(id + ".ix", xs[sel], 14), iw = A(id + ".iw", ws[sel], 14);
            Ui.Grad(g, new RectangleF(ix, ctl.Y + 2, iw, ctl.Height - 4), 11, Ui.Al(Ui.Mix(tc, Color.White, 0.1f), k), Ui.Al(Ui.Mix(tc, Color.Black, 0.3f), k), 90);
            for (int i = 0; i < l.Count; i++)
            {
                string val = l[i].Value;
                RectangleF r = new RectangleF(xs[i], ctl.Y, ws[i], ctl.Height);
                float h = H(id + "." + i);
                float on = Math.Max(0, 1 - Math.Abs(ix - r.X) / ws[i]);
                Ui.Txt(g, l[i].Key, Ui.F8b, Ui.Al(Ui.Mix(Ui.Mix(Ui.Gris, Color.White, h), Color.FromArgb(8, 16, 12), on), k), r, StringAlignment.Center);
                Z(r, id + "." + i, () => CambiarOpcion(j, t, o, val, true));
            }
        }
        else
        {
            // Selector con flechas.
            Ui.Fill(g, ctl, 13, Ui.Al(Color.Black, 0.35f * k));
            Ui.Borde(g, ctl, 13, Ui.Al(tc, 0.3f * k));
            float sv = A(id + ".sv", sel, 14);
            float off = (sv - sel) * 18;
            GraphicsState st = g.Save();
            g.IntersectClip(new RectangleF(ctl.X + 28, ctl.Y, ctl.Width - 56, ctl.Height));
            Ui.Txt(g, l.Count > 0 ? l[sel].Key : "", Ui.F8b, Ui.Al(Color.White, k * (1 - Math.Min(1, Math.Abs(off) / 18))), new RectangleF(ctl.X + 28 - off, ctl.Y, ctl.Width - 56, ctl.Height), StringAlignment.Center);
            g.Restore(st);
            for (int dir = -1; dir <= 1; dir += 2)
            {
                int dd = dir;
                RectangleF ar = new RectangleF(dir < 0 ? ctl.X + 2 : ctl.Right - 26, ctl.Y + 1, 24, ctl.Height - 2);
                float h = H(id + ".a" + dir);
                Ui.Fill(g, ar, 11, Ui.Al(tc, 0.2f * h * k));
                using (Pen p = new Pen(Ui.Al(Ui.Mix(Ui.Gris, Color.White, h), k), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float mx = ar.X + 12, my = ar.Y + ar.Height / 2;
                    g.DrawLine(p, mx + 2 * dir * -1, my - 5, mx + 3 * dir, my); g.DrawLine(p, mx + 3 * dir, my, mx + 2 * dir * -1, my + 5);
                }
                Z(ar, id + ".a" + dir, () => { if (l.Count == 0) return; int n = (sel + dd + l.Count) % l.Count; CambiarOpcion(j, t, o, l[n].Value, true); });
            }
        }
    }

    void Deslizador(Graphics g, Juego j, Tec t, Opcion o, string v, RectangleF ctl, string id, Color tc, float k)
    {
        double val; bool vacio = !double.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out val);
        double def; if (vacio) val = double.TryParse((o.Def ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out def) ? def : (o.Min + o.Max) / 2;
        float frac = (float)((val - o.Min) / Math.Max(1e-9, o.Max - o.Min));
        RectangleF tr = new RectangleF(ctl.X, ctl.Y + 11, ctl.Width - 66, 4);
        float fv = A(id + ".f", frac, 18);
        float h = Math.Max(H(id), apretada != null && apretada.Id == id ? 1 : 0);
        Ui.Fill(g, tr, 2, Ui.Al(Color.White, 0.1f * k));
        if (!vacio) Ui.Grad(g, new RectangleF(tr.X, tr.Y, tr.Width * fv, tr.Height), 2, Ui.Al(tc, k), Ui.Al(Ui.Mix(tc, Color.White, 0.3f), k));
        float kx = tr.X + tr.Width * fv;
        float kr = 7 + 2 * h;
        if (h > 0.01f) Ui.Glow(g, kx, tr.Y + 2, 16, 16, tc, (int)(90 * h * k));
        Ui.Fill(g, new RectangleF(kx - kr, tr.Y + 2 - kr, kr * 2, kr * 2), kr, vacio ? Ui.Al(Ui.Gris, 0.7f * k) : Ui.Al(Color.White, k));
        string txt = vacio ? "auto" : val.ToString("F" + o.Decimales, System.Globalization.CultureInfo.InvariantCulture);
        RectangleF vr = new RectangleF(ctl.Right - 58, ctl.Y + 1, 40, 24);
        Ui.Fill(g, vr, 8, Ui.Al(Color.Black, 0.35f * k));
        Ui.Txt(g, txt, Ui.F8b, Ui.Al(vacio ? Ui.Gris : Color.White, k), vr, StringAlignment.Center);
        // Volver a "auto"/por defecto.
        RectangleF rr = new RectangleF(ctl.Right - 16, ctl.Y + 4, 18, 18);
        float rh = H(id + ".r");
        Ui.Txt(g, "↺", Ui.F10b, Ui.Al(Ui.Mix(Ui.Gris, tc, rh), k), rr, StringAlignment.Center);
        Z(rr, id + ".r", () => CambiarOpcion(j, t, o, o.Def ?? "", true));
        Zona z = Z(new RectangleF(tr.X - 8, ctl.Y, tr.Width + 16, ctl.Height), id, null);
        z.Arrastrar = mx =>
        {
            double f = Math.Max(0, Math.Min(1, (mx - tr.X) / tr.Width));
            double nv = o.Min + f * (o.Max - o.Min);
            if (o.Paso > 0) nv = Math.Round(nv / o.Paso) * o.Paso;
            nv = Math.Max(o.Min, Math.Min(o.Max, nv));
            string s = nv.ToString("F" + o.Decimales, System.Globalization.CultureInfo.InvariantCulture);
            if (s != Instalador.Valor(j, t, o)) CambiarOpcion(j, t, o, s, false);
        };
        z.Soltar = () => { };
        z.Cur = Cursors.SizeWE;
    }

    // ---------------- página TECNOLOGÍAS ----------------
    void PaginaTecnologias(Graphics g, int W, int Hh)
    {
        float cw = Math.Min(980, W - 60), L = (W - cw) / 2;
        float st0; scrollT.TryGetValue(1, out st0);
        float sc = A("scroll1", st0, 14);
        float y = TopH + 26 - sc;
        g.SetClip(new RectangleF(0, TopH, W, Hh - TopH));
        Ui.Txt(g, "Tecnologías", Ui.F20, Color.White, new RectangleF(L, y, 400, 40));
        string sub = GitHub.EsAdmin ? "Modo administrador: lo que añadas o cambies se publica en GitHub para todos." : "Las de serie y las del catálogo llegan a todos. Las que añadas tú solo te salen a ti.";
        Ui.Txt(g, sub, Ui.F9, GitHub.EsAdmin ? Ui.Amarillo : Ui.Gris, new RectangleF(L, y + 42, cw - 420, 20));
        Boton(g, new RectangleF(L + cw - 200, y + 8, 200, 38), "tnueva", GitHub.EsAdmin ? "Nueva tecnología" : "Añadir la mía", () => Editar(null), true, null, "＋");
        Boton(g, new RectangleF(L + cw - 200 - 12 - 170, y + 8, 170, 38), "tact", "Actualizar catálogo", () => ThreadPool.QueueUserWorkItem(_ => { GitHub.CargarCatalogo(); UI(() => { ToastAdd("Catálogo al día: " + Catalogo.Todas.Count + " tecnologías.", Ui.Ac); Despertar(); }); }), false, null, "⟳");
        y += 84;
        int i = 0;
        foreach (Tec t in Catalogo.Todas.ToList())
        {
            float ap = A("tap." + t.Id, 1, 8, -0.15f * i++);
            ap = Math.Max(0, Math.Min(1, ap));
            Color tc = Ui.Hex(t.Color);
            float dh = Ui.Alto(g, t.Desc, Ui.F9, cw - 260);
            float ah = string.IsNullOrEmpty(t.Aviso) ? 0 : Ui.Alto(g, t.Aviso, Ui.F8, cw - 260) + 6;
            float hgt = 70 + dh + ah + 34;
            RectangleF r = new RectangleF(L + (1 - ap) * 40, y, cw, hgt);
            float h = H("tc." + t.Id);
            if (h > 0.01f) Ui.Glow(g, r.X + 60, r.Y + 40, 160, 60, tc, (int)(50 * h * ap));
            Ui.Fill(g, r, 16, Ui.Al(Color.FromArgb(24, 31, 30), 0.92f * ap));
            Ui.Borde(g, r, 16, Ui.Al(Ui.Mix(Color.White, tc, h), (0.08f + 0.3f * h) * ap), 1.2f);
            Z(r, "tc." + t.Id, null, Cursors.Default);
            RectangleF badge = new RectangleF(r.X + 20, r.Y + 20, 56, 56);
            Ui.Grad(g, badge, 14, Ui.Al(tc, ap), Ui.Al(Ui.Mix(tc, Color.Black, 0.55f), ap), 60);
            Ui.Txt(g, t.Corto ?? "?", Ui.F12b, Ui.Al(Color.White, ap), badge, StringAlignment.Center);
            float tx = badge.Right + 18, tw = cw - 260;
            Ui.Txt(g, t.Nombre, Ui.F12b, Ui.Al(Color.White, ap), new RectangleF(tx, r.Y + 18, tw, 24));
            string aut = t.Mia ? "TUYA · solo en este PC" : t.Autor == "oficial" ? "DE SERIE" : "CATÁLOGO · " + t.Autor;
            Ui.Txt(g, aut, Ui.F7b, Ui.Al(t.Mia ? Ui.Ac : Ui.Gris, ap), new RectangleF(tx, r.Y + 44, tw, 16));
            Ui.Txt(g, t.Desc, Ui.F9, Ui.Al(Ui.Texto, 0.8f * ap), new RectangleF(tx, r.Y + 64, tw, dh + 2), StringAlignment.Near, StringAlignment.Near, true);
            if (ah > 0) Ui.Txt(g, "⚠ " + t.Aviso, Ui.F8, Ui.Al(Ui.Amarillo, 0.85f * ap), new RectangleF(tx, r.Y + 66 + dh, tw, ah), StringAlignment.Near, StringAlignment.Near, true);
            int nAct = Datos.D.Juegos.Count(jj => jj.Activo(t.Id));
            string info = t.Archivos.Count + " archivo(s) · " + t.Opciones.Count(o => o.Tipo != "fijo") + " ajuste(s)" + (t.ReShade ? " · usa ReShade" : "") + (nAct > 0 ? " · activa en " + nAct + " juego(s)" : "");
            Ui.Txt(g, info, Ui.F8, Ui.Al(tc, 0.9f * ap), new RectangleF(tx, r.Bottom - 30, tw, 18));
            bool editable = t.Mia || GitHub.EsAdmin;
            if (editable)
            {
                Tec tt = t;
                Boton(g, new RectangleF(r.Right - 150, r.Y + 20, 130, 32), "ted." + t.Id, "Editar", () => Editar(tt), false, tc, "✎");
                Boton(g, new RectangleF(r.Right - 150, r.Y + 60, 130, 32), "tdel." + t.Id, t.Mia ? "Borrar" : "Retirar", () => Confirmar((t.Mia ? "Borrar " : "Retirar del catálogo ") + tt.Nombre, t.Mia ? "Se borra de este PC. Quítala antes de los juegos donde esté activa." : "Deja de salirle a todos en su próxima apertura. Quien la tenga puesta puede quitarla igual.", t.Mia ? "Borrar" : "Retirar", () => BorrarTec(tt)), false, Ui.Rojo, "🗑");
            }
            y += hgt + 16;
        }
        altoContenido[1] = Math.Max(0, y + sc - Hh + 30);
        g.ResetClip();
        Scrollbar(g, new RectangleF(W - 10, TopH + 6, 4, Hh - TopH - 12), sc, altoContenido[1], Hh - TopH);
    }

    void Editar(Tec t)
    {
        bool admin = GitHub.EsAdmin && (t == null || !t.Mia);
        using (EditorTec ed = new EditorTec(t, admin))
        {
            if (ed.ShowDialog(this) != DialogResult.OK) return;
            Tec n = ed.Resultado;
            if (admin && !ed.SoloParaMi)
            {
                actualizando = "Publicando " + n.Nombre + "…";
                Despertar();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { GitHub.Publicar(n, s => UI(() => actualizando = s + "…")); UI(() => ToastAdd(n.Nombre + " publicada en GitHub: les sale a todos.", Ui.Verde)); }
                    catch (Exception e) { UI(() => ToastAdd("No se pudo publicar: " + e.Message, Ui.Rojo, 8)); }
                    UI(() => { actualizando = null; Despertar(); });
                });
            }
            else
            {
                n.Mia = true; n.Autor = "tú";
                Catalogo.Mias.RemoveAll(x => x.Id == n.Id);
                Catalogo.Mias.Add(n);
                Catalogo.GuardarMias();
                ToastAdd(n.Nombre + " guardada (solo en este PC).", Ui.Ac);
            }
            Despertar();
        }
    }

    void BorrarTec(Tec t)
    {
        if (t.Mia) { Catalogo.Mias.RemoveAll(x => x.Id == t.Id); Catalogo.GuardarMias(); ToastAdd(t.Nombre + " borrada.", Ui.Gris); return; }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { GitHub.Retirar(t); UI(() => ToastAdd(t.Nombre + " retirada del catálogo.", Ui.Ac)); }
            catch (Exception e) { UI(() => ToastAdd("No se pudo retirar: " + e.Message, Ui.Rojo, 8)); }
            UI(Despertar);
        });
    }

    // ---------------- página AJUSTES ----------------
    float Seccion(Graphics g, string titulo, float L, float y, float cw)
    {
        Ui.Txt(g, titulo.ToUpperInvariant(), Ui.F8b, Ui.Ac, new RectangleF(L, y, cw, 18));
        using (Pen p = new Pen(Ui.Al(Ui.Ac, 0.2f))) g.DrawLine(p, L + Ui.Ancho(g, titulo.ToUpperInvariant(), Ui.F8b) + 10, y + 9, L + cw, y + 9);
        return y + 30;
    }

    float FilaAjuste(Graphics g, string titulo, string desc, float L, float y, float cw, string id)
    {
        float dh = string.IsNullOrEmpty(desc) ? 0 : Ui.Alto(g, desc, Ui.F8, cw - 400);
        float h = Math.Max(56, 30 + dh + 10);
        RectangleF r = new RectangleF(L, y, cw, h);
        float hv = H(id + ".fila");
        Ui.Fill(g, r, 12, Color.FromArgb(220, Ui.Mix(Color.FromArgb(24, 31, 30), Ui.Ac, 0.03f * hv)));
        Ui.Borde(g, r, 12, Ui.Al(Color.White, 0.06f + 0.06f * hv));
        Z(r, id + ".fila", null, Cursors.Default);
        Ui.Txt(g, titulo, Ui.F10b, Color.White, new RectangleF(L + 18, y + 9, cw - 400, 20));
        if (dh > 0) Ui.Txt(g, desc, Ui.F8, Ui.Gris, new RectangleF(L + 18, y + 30, cw - 400, dh + 2), StringAlignment.Near, StringAlignment.Near, true);
        return h;
    }

    void AjusteBool(Graphics g, string clave, bool def, RectangleF fila, string id, Action alCambiar = null)
    {
        bool v = Datos.AB(clave, def);
        RectangleF s = new RectangleF(fila.Right - 70, fila.Y + fila.Height / 2 - 12, 48, 24);
        Ui.Switch(g, s, A(id + ".k", v ? 1 : 0, 14), H(id), Ui.Ac);
        Z(new RectangleF(s.X - 6, s.Y - 6, s.Width + 12, s.Height + 12), id, () => { Datos.Set(clave, v ? "0" : "1"); if (alCambiar != null) alCambiar(); });
    }

    static readonly string[] Paleta = { "#2EE59D", "#76B900", "#3CB4FF", "#8A7CFF", "#FF46AA", "#FF7A1A", "#FFD23C", "#FF4D5E", "#E8F0EE" };

    // (1.0.20) DLSS 5 por encima, dentro de NVIDIA MANAGER: el motor de UniShade (MIT) en su carpeta, configurado solo.
    // Copia la ventana del juego y la dibuja encima con el modelo de DLSS 5 de verdad. No entra en el juego.
    void EncenderDlss5(bool callado)
    {
        if (Unishade.Preparando) return;
        Unishade.Encendido = true; Unishade.Preparando = !Unishade.Listo(); Unishade.Guardar();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { Unishade.Encender(!callado); UI(() => { if (!callado) { ToastAdd("DLSS 5 por encima instalado y encendido: el filtro se pone solo encima del juego al abrirlo.", Ui.Ac, 7); Sonido.Abrir(); } Despertar(); }); }
            catch (Exception ex) { Unishade.Encendido = false; Unishade.Guardar(); UI(() => { ToastAdd("No se pudo encender DLSS 5 por encima: " + ex.Message, Ui.Rojo); Sonido.Error(); Despertar(); }); }
        });
    }
    float CajaUnishade(Graphics g, Juego j, float L, float y, float Wc) { return PanelDlss5(g, L, y, Wc, j == null ? "tus juegos" : j.Nombre) + 12; }
    float PanelDlss5(Graphics g, float L, float y, float Wc, string para)
    {
        bool on = Unishade.Encendido, prep = Unishade.Preparando;
        float h = 90 + 9 * 38 + 22;
        RectangleF a = new RectangleF(L, y, Wc, h);
        float glow = A("us.on", on ? 1 : 0, 8);
        Ui.Fill(g, a, 12, Ui.Al(Ui.Ac, 0.04f + 0.05f * glow)); Ui.Borde(g, a, 12, Ui.Al(Ui.Ac, 0.2f + 0.35f * glow));
        Ui.Txt(g, "DLSS 5 por encima de la pantalla", Ui.F12b, Color.White, new RectangleF(a.X + 14, a.Y + 8, a.Width - 28, 22), StringAlignment.Near, StringAlignment.Center);
        Ui.Txt(g, "Copia la imagen de " + para + " y la dibuja encima con el modelo de DLSS 5 de verdad (tarjetas RTX), sin tocar ni leer el juego. Va dentro de NVIDIA MANAGER (motor de UniShade, código abierto): no hace falta DLSS 5 MANAGER. Juego en ventana o sin bordes.",
            Ui.F9, Ui.Gris, new RectangleF(a.X + 14, a.Y + 32, a.Width - 28, 56), StringAlignment.Near, StringAlignment.Near, true);
        float fy = a.Y + 92, lx = a.X + 14, cx0 = a.X + 130, anchoB = a.Right - 14 - cx0;
        Action<string, string[], int, Action<int>, string> fila = (titulo, ops, sel, poner, pre) =>
        {
            Ui.Txt(g, titulo.ToUpperInvariant(), Ui.F7b, Ui.Al(Ui.Ac, 0.9f), new RectangleF(lx, fy, 116, 30), StringAlignment.Near, StringAlignment.Center);
            Segmentado(g, new RectangleF(cx0, fy, anchoB, 30), pre, ops, sel, poner);
            fy += 38;
        };
        fila("DLSS 5", new[] { "Apagado", prep ? "Instalando…" : "Encendido" }, on ? 1 : 0, k =>
        {
            if (k == 1) EncenderDlss5(false);
            else { Unishade.Encendido = false; Unishade.Guardar(); ThreadPool.QueueUserWorkItem(_ => { try { Unishade.Apagar(); } catch { } }); ToastAdd("DLSS 5 por encima apagado.", Ui.Ac); }
        }, "us.on");
        fila("Estilo", Unishade.Estilos, Unishade.Estilo, k => { Unishade.Estilo = k; Unishade.Aplicar(); }, "us.es");
        FilaBarra(g, lx, cx0, anchoB, fy, "Intensidad", "us.in", Unishade.Intensidad, 0, 100, k => { Unishade.Intensidad = k; Unishade.Aplicar(); }); fy += 38;
        fila("Pasadas", new[] { "1", "2", "3", "4" }, Unishade.Pasadas - 1, k => { Unishade.Pasadas = k + 1; Unishade.Aplicar(); }, "us.pa");
        fila("Tono local", new[] { "Bajo", "Normal", "Alto" }, Unishade.Tono, k => { Unishade.Tono = k; Unishade.Aplicar(); }, "us.to");
        fila("Estructura", new[] { "Baja", "Normal", "Alta" }, Unishade.Estructura, k => { Unishade.Estructura = k; Unishade.Aplicar(); }, "us.st");
        fila("Personajes", new[] { "Igual que todo", "Detectar piel" }, Unishade.Mascara ? 1 : 0, k => { Unishade.Mascara = k == 1; Unishade.Aplicar(); }, "us.ma");
        FilaBarra(g, lx, cx0, anchoB, fy, "Resolución", "us.re", Unishade.Resolucion, 25, 100, k => { Unishade.Resolucion = k; Unishade.Aplicar(); }); fy += 38;
        fila("Límite FPS", new[] { "Como el juego", "144", "120", "60" }, Unishade.FpsSel, k => { Unishade.FpsSel = k; Unishade.Aplicar(); }, "us.fp");
        // (1.0.30) Abrir UniShade (su ventana, ya configurado) para ver o tocar todo lo suyo.
        Boton(g, new RectangleF(a.Right - 14 - 200, a.Y + 8, 200, 26), "us.abrir", prep ? "Instalando UniShade…" : "Abrir UniShade", () =>
        {
            if (Unishade.Preparando) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Unishade.Abrir(); UI(() => { ToastAdd("Abriendo UniShade (ya configurado por NVIDIA MANAGER).", Ui.Ac); Sonido.Abrir(); Despertar(); }); }
                catch (Exception ex) { UI(() => { ToastAdd("No se pudo abrir UniShade: " + ex.Message, Ui.Rojo); Sonido.Error(); Despertar(); }); }
            });
        }, false, null, "↗", !prep);
        string est = prep ? Unishade.Estado : on ? (Unishade.Estado.Length > 0 ? Unishade.Estado : "Encendido") : "Más pasadas o resolución = más DLSS 5, pero pide más a la tarjeta.";
        Ui.Txt(g, est, Ui.F9, prep || on ? Ui.Verde : Ui.Gris, new RectangleF(lx, fy - 4, a.Width - 28, 20), StringAlignment.Near, StringAlignment.Center);
        if (prep) Despertar();
        return y + h;
    }
    // (1.0.23) DLSS 5 en toda la pantalla, como LIVE FLOW, sin abrir DLSS 5 MANAGER (usa su motor donde está).
    float PanelPantalla(Graphics g, float L, float y, float Wc)
    {
        bool hay = Liveflow.Hay(), on = Liveflow.Encendido;
        float h = hay ? 90 + 9 * 38 + 22 : 110;
        RectangleF a = new RectangleF(L, y, Wc, h);
        float glow = A("lf.on", on || Liveflow.Mfg > 0 ? 1 : 0, 8);
        Ui.Fill(g, a, 12, Ui.Al(Ui.Ac, 0.04f + 0.05f * glow)); Ui.Borde(g, a, 12, Ui.Al(Ui.Ac, 0.2f + 0.35f * glow));
        Ui.Txt(g, "DLSS 5 en toda la pantalla", Ui.F12b, Color.White, new RectangleF(a.X + 14, a.Y + 8, a.Width - 28, 22), StringAlignment.Near, StringAlignment.Center);
        Ui.Txt(g, hay ? "Lo mismo que LIVE FLOW: captura toda la pantalla y le pasa el modelo de DLSS 5 de verdad (y MFG si quieres), tengas delante lo que tengas. Lo pone NVIDIA MANAGER con el motor de DLSS 5 MANAGER, sin abrirlo. Va mientras NVIDIA MANAGER esté abierto."
                      : "Hace falta tener DLSS 5 MANAGER en el PC (no hace falta abrirlo): NVIDIA MANAGER usa su motor de LIVE FLOW. Déjalo en Descargas o en Programas.",
            Ui.F9, Ui.Gris, new RectangleF(a.X + 14, a.Y + 32, a.Width - 28, 56), StringAlignment.Near, StringAlignment.Near, true);
        if (!hay) return y + h;
        float fy = a.Y + 92, lx = a.X + 14, cx0 = a.X + 130, anchoB = a.Right - 14 - cx0;
        Action<Exception> mal = ex => UI(() => { ToastAdd("DLSS 5 en toda la pantalla: " + ex.Message, Ui.Rojo); Sonido.Error(); Despertar(); });
        Action<string, string[], int, Action<int>, string> fila = (titulo, ops, sel, poner, pre) =>
        {
            Ui.Txt(g, titulo.ToUpperInvariant(), Ui.F7b, Ui.Al(Ui.Ac, 0.9f), new RectangleF(lx, fy, 116, 30), StringAlignment.Near, StringAlignment.Center);
            Segmentado(g, new RectangleF(cx0, fy, anchoB, 30), pre, ops, sel, k => { poner(k); Liveflow.Aplicar(mal); });
            fy += 38;
        };
        fila("DLSS 5", new[] { "Apagado", "Encendido" }, on ? 1 : 0, k => { Liveflow.Encendido = k == 1; ToastAdd(k == 1 ? "DLSS 5 en toda la pantalla: arrancando…" : "DLSS 5 en toda la pantalla apagado.", Ui.Ac); if (k == 1) Sonido.Abrir(); }, "lf.on");
        fila("Modelo", new[] { "Nuevo", "Viejo" }, Liveflow.Modelo, k => Liveflow.Modelo = k, "lf.mo");
        fila("Estilo", Liveflow.Estilos, Liveflow.Estilo, k => Liveflow.Estilo = k, "lf.es");
        FilaBarra(g, lx, cx0, anchoB, fy, "Intensidad", "lf.in", Liveflow.Intensidad, 0, 200, k => { Liveflow.Intensidad = k; Liveflow.Aplicar(mal); }); fy += 38;
        FilaBarra(g, lx, cx0, anchoB, fy, "Multipasada", "lf.pa", Liveflow.Pasadas, 1, 6, k => { Liveflow.Pasadas = k; Liveflow.Aplicar(mal); }, "x"); fy += 38;   // el motor llega a 6
        FilaBarra(g, lx, cx0, anchoB, fy, "Resolución red", "lf.re", Liveflow.Escala, 25, 100, k => { Liveflow.Escala = k; Liveflow.Aplicar(mal); }); fy += 38;
        fila("Tono local", new[] { "Bajo", "Normal", "Alto" }, Liveflow.Tono, k => Liveflow.Tono = k, "lf.to");
        fila("Estructura", new[] { "Baja", "Normal", "Alta" }, Liveflow.Estructura, k => Liveflow.Estructura = k, "lf.st");
        fila("MFG", Liveflow.Mfgs, Liveflow.Mfg, k => Liveflow.Mfg = k, "lf.mf");
        string est = Liveflow.Estado.Length > 0 ? Liveflow.Estado : on ? "Encendido" : "Multipasada y resolución altas = más DLSS 5, pero pide más a la tarjeta.";
        Ui.Txt(g, est, Ui.F9, est.StartsWith("Error") || est.StartsWith("El motor") ? Ui.Amarillo : on ? Ui.Verde : Ui.Gris, new RectangleF(lx, fy - 4, a.Width - 28, 20), StringAlignment.Near, StringAlignment.Center);
        if (on && !Liveflow.Estado.StartsWith("Activo")) Despertar();
        return y + h;
    }

    // (1.0.17) DIRECTO: por encima de toda la pantalla.
    void PaginaDirecto(Graphics g, int W, int Hh)
    {
        float cw = Math.Min(900, W - 60), L = (W - cw) / 2;
        float st0; scrollT.TryGetValue(2, out st0);
        float sc = A("scroll2", st0, 14);
        float y = TopH + 26 - sc;
        g.SetClip(new RectangleF(0, TopH, W, Hh - TopH));
        Ui.Txt(g, "Directo", Ui.F20, Color.White, new RectangleF(L, y, 400, 40));
        Ui.Txt(g, "Por encima de toda la pantalla, tengas delante lo que tengas. No toca ningún juego: vale también en juegos online.", Ui.F9, Ui.Gris, new RectangleF(L, y + 42, cw, 20));
        y += 82;
        y = PanelPantalla(g, L, y, cw) + 14;
        // Nitidez por encima (nuestra, en el procesador): no es DLSS 5, pero va en cualquier PC.
        RectangleF b = new RectangleF(L, y, cw, 214);
        Ui.Fill(g, b, 12, Ui.Al(Color.White, 0.035f)); Ui.Borde(g, b, 12, Ui.Al(Pantalla.Directo ? Ui.Ac : Color.White, Pantalla.Directo ? 0.5f : 0.1f));
        Ui.Txt(g, "Nitidez por encima (sin DLSS 5)", Ui.F12b, Color.White, new RectangleF(b.X + 14, b.Y + 8, b.Width - 28, 22), StringAlignment.Near, StringAlignment.Center);
        Ui.Txt(g, "Nitidez adaptativa a toda la pantalla, hecha por NVIDIA MANAGER en el procesador. No es DLSS 5 y añade algo de retraso.", Ui.F9, Ui.Gris, new RectangleF(b.X + 14, b.Y + 32, b.Width - 28, 34), StringAlignment.Near, StringAlignment.Near, true);
        float fy = b.Y + 74, lx = b.X + 14, cx0 = b.X + 110, anchoB = b.Right - 14 - cx0;
        Action<string, string[], int, Action<int>, string> fila = (titulo, ops, sel, poner, pre) =>
        {
            Ui.Txt(g, titulo.ToUpperInvariant(), Ui.F7b, Ui.Al(Ui.Ac, 0.9f), new RectangleF(lx, fy, 96, 30), StringAlignment.Near, StringAlignment.Center);
            Segmentado(g, new RectangleF(cx0, fy, anchoB, 30), pre, ops, sel, poner);
            fy += 38;
        };
        int dm = Pantalla.Directo ? Pantalla.DirModo : 0;
        fila("Modo", Pantalla.DirModos, dm, k => { Pantalla.PonerDirecto(k, Pantalla.DirIntensidad, Pantalla.DirPasadas); ToastAdd(k == 0 ? "Directo apagado." : "Directo: «" + Pantalla.DirModos[k] + "» a toda la pantalla.", Ui.Ac); }, "dirm");
        FilaBarra(g, lx, cx0, anchoB, fy, "Intensidad", "diri", Pantalla.DirIntensidad, 1, 100, k => Pantalla.PonerDirecto(Math.Max(1, dm), k, Pantalla.DirPasadas)); fy += 38;
        FilaBarra(g, lx, cx0, anchoB, fy, "Pasadas", "dirp", Pantalla.DirPasadas, 1, 10, k => Pantalla.PonerDirecto(Math.Max(1, dm), Pantalla.DirIntensidad, k), "x"); fy += 38;
        if (Pantalla.Directo && Pantalla.Estado.Length > 0) Ui.Txt(g, Pantalla.Estado, Ui.F9, Ui.Verde, new RectangleF(lx, fy - 4, b.Width - 28, 20), StringAlignment.Near, StringAlignment.Center);
        altoContenido[2] = Math.Max(0, b.Bottom + sc + 24 - Hh);
        g.ResetClip();
        Scrollbar(g, new RectangleF(W - 10, TopH + 6, 4, Hh - TopH - 12), sc, altoContenido[2], Hh - TopH);
    }

    void PaginaAjustes(Graphics g, int W, int Hh)
    {
        float cw = Math.Min(900, W - 60), L = (W - cw) / 2;
        float st0; scrollT.TryGetValue(3, out st0);
        float sc = A("scroll3", st0, 14);
        float y = TopH + 26 - sc;
        g.SetClip(new RectangleF(0, TopH, W, Hh - TopH));
        Ui.Txt(g, "Ajustes", Ui.F20, Color.White, new RectangleF(L, y, 400, 40));
        Ui.Txt(g, "NVIDIA MANAGER v" + App.Version + "  ·  proyecto de la comunidad, sin relación con NVIDIA Corporation", Ui.F9, Ui.Gris, new RectangleF(L, y + 42, cw, 20));
        y += 82;

        // Apariencia
        y = Seccion(g, "Apariencia", L, y, cw);
        float h = FilaAjuste(g, "Color de la app", "El predeterminado lo pone el administrador; tú puedes elegir el que quieras.", L, y, cw, "acolor");
        float px = L + cw - 18;
        RectangleF perso = new RectangleF(px - 100, y + h / 2 - 15, 100, 30);
        Boton(g, perso, "acper", "Otro…", () =>
        {
            using (ColorDialog cd = new ColorDialog { FullOpen = true, Color = Ui.Ac })
                if (cd.ShowDialog(this) == DialogResult.OK) { Datos.Set("Color", Ui.ToHex(cd.Color)); CambiarColor(cd.Color); }
        });
        px = perso.X - 10;
        string elegido = Datos.A("Color", "");
        for (int i = Paleta.Length - 1; i >= 0; i--)
        {
            string hx = Paleta[i];
            Color c = Ui.Hex(hx);
            float sh = H("pal" + i);
            bool sel = elegido.Equals(hx, StringComparison.OrdinalIgnoreCase) || (elegido.Length == 0 && hx.Equals(Catalogo.ColorDef, StringComparison.OrdinalIgnoreCase));
            float sk = A("pals" + i, sel ? 1 : 0, 12);
            float rr = 11 + 2 * sh;
            px -= 30;
            float cx = px + 13, cy = y + h / 2;
            if (sk > 0.01f || sh > 0.01f) Ui.Glow(g, cx, cy, 20, 20, c, (int)(110 * Math.Max(sk, sh)));
            Ui.Fill(g, new RectangleF(cx - rr, cy - rr, rr * 2, rr * 2), rr, c);
            if (sk > 0.01f) using (Pen p = new Pen(Color.FromArgb((int)(255 * sk), 255, 255, 255), 2f)) g.DrawEllipse(p, cx - rr - 4, cy - rr - 4, rr * 2 + 8, rr * 2 + 8);
            Z(new RectangleF(cx - 14, cy - 14, 28, 28), "pal" + i, () => { Datos.Set("Color", hx.Equals(Catalogo.ColorDef, StringComparison.OrdinalIgnoreCase) ? "" : hx); CambiarColor(Ui.Hex(hx)); });
        }
        y += h + 10;

        h = FilaAjuste(g, "Icono del escritorio", Escritorio.IconoPropio() ? "Usas tu propio icono." : "Usas el icono predeterminado.", L, y, cw, "aicono");
        Bitmap prev = Escritorio.Vista();
        if (prev != null) g.DrawImage(prev, new RectangleF(L + cw - 400 - 10, y + h / 2 - 18, 36, 36));
        Boton(g, new RectangleF(L + cw - 18 - 150, y + h / 2 - 15, 150, 30), "aicel", "Elegir imagen…", () =>
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "Imagen o icono|*.png;*.jpg;*.jpeg;*.bmp;*.ico", Title = "Icono para el acceso directo del escritorio" })
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    try { Escritorio.PonerPropio(d.FileName); Icon = Escritorio.IconoVentana(); ToastAdd("Icono del escritorio cambiado.", Ui.Ac); }
                    catch (Exception e) { ToastAdd("No se pudo usar esa imagen: " + e.Message, Ui.Rojo); }
                }
        });
        Boton(g, new RectangleF(L + cw - 18 - 150 - 10 - 140, y + h / 2 - 15, 140, 30), "aicdef", "Predeterminado", () => { Escritorio.QuitarPropio(); try { Icon = Escritorio.IconoVentana(); } catch { } ToastAdd("Vuelves al icono predeterminado.", Ui.Ac); }, false, null, null, Escritorio.IconoPropio());
        y += h + 10;

        if (GitHub.EsAdmin)
        {
            h = FilaAjuste(g, "Predeterminados para todos (administrador)", "Publica tu color actual y tu icono como los que verán todos al abrir NVIDIA MANAGER. Cada uno puede cambiarlos.", L, y, cw, "aadm");
            Boton(g, new RectangleF(L + cw - 18 - 220, y + h / 2 - 16, 220, 32), "aadmpub", "Publicar color e icono", PublicarApariencia, true, Ui.Amarillo, "⇪");
            y += h + 10;
        }

        {
            string fr = FondoPropio.Ruta;
            h = FilaAjuste(g, "Fondo de la app", fr == null ? "Pon una foto o un vídeo (MP4…) de fondo. Solo lo ves tú." : (FondoPropio.EsVideo(fr) ? "Vídeo de fondo (sin sonido, en bucle). Solo lo ves tú." : "Foto de fondo. Solo la ves tú."), L, y, cw, "afondo");
            Boton(g, new RectangleF(L + cw - 18 - 190, y + h / 2 - 15, 190, 30), "afel", "Elegir foto o vídeo…", ElegirFondo, true, null, "▣");
            Boton(g, new RectangleF(L + cw - 18 - 190 - 10 - 110, y + h / 2 - 15, 110, 30), "afq", "Quitar", () => { FondoPropio.Quitar(); an.Remove("fondofade"); A("fondofade", 1, 5, 0); ToastAdd("Vuelve el fondo normal.", Ui.Ac); Sonido.Desaparecer(); }, false, null, null, fr != null);
            y += h + 10;
            if (fr != null)
            {
                h = FilaAjuste(g, "Oscurecer el fondo", "Más oscuro = se leen mejor los textos.", L, y, cw, "afosc");
                string[] nom = { "Poco", "Medio", "Mucho" }; string[] val = { "0.35", "0.55", "0.72" };
                string cur = Datos.A("FondoOscuro", "0.55");
                RectangleF ctl = new RectangleF(L + cw - 18 - 300, y + h / 2 - 14, 300, 28);
                Ui.Fill(g, ctl, 14, Ui.Al(Color.Black, 0.35f));
                float segW = (ctl.Width - 4) / 3; int sel = Math.Max(0, Array.IndexOf(val, cur));
                float ix = A("foscix", ctl.X + 2 + sel * segW, 14);
                Ui.Grad(g, new RectangleF(ix, ctl.Y + 2, segW, ctl.Height - 4), 12, Ui.Mix(Ui.Ac, Color.White, 0.1f), Ui.Mix(Ui.Ac, Color.Black, 0.3f), 90);
                for (int i = 0; i < 3; i++)
                {
                    int n = i;
                    RectangleF r = new RectangleF(ctl.X + 2 + i * segW, ctl.Y, segW, ctl.Height);
                    float on = Math.Max(0, 1 - Math.Abs(ix - r.X) / segW);
                    Ui.Txt(g, nom[i], Ui.F8b, Ui.Mix(Ui.Mix(Ui.Gris, Color.White, H("fo" + i)), Color.FromArgb(8, 16, 12), on), r, StringAlignment.Center);
                    Z(r, "fo" + i, () => { Datos.Set("FondoOscuro", val[n]); Despertar(); });
                }
                y += h + 10;
            }
        }

        h = FilaAjuste(g, "Velocidad de las animaciones", null, L, y, cw, "aanim");
        {
            string[] nom = { "Rápidas", "Normales", "Suaves" }; string[] val = { "1.6", "1", "0.7" };
            string cur = Datos.A("Anim", "1");
            RectangleF ctl = new RectangleF(L + cw - 18 - 300, y + h / 2 - 14, 300, 28);
            Ui.Fill(g, ctl, 14, Ui.Al(Color.Black, 0.35f));
            float segW = (ctl.Width - 4) / 3; int sel = Math.Max(0, Array.IndexOf(val, cur));
            float ix = A("animix", ctl.X + 2 + sel * segW, 14);
            Ui.Grad(g, new RectangleF(ix, ctl.Y + 2, segW, ctl.Height - 4), 12, Ui.Mix(Ui.Ac, Color.White, 0.1f), Ui.Mix(Ui.Ac, Color.Black, 0.3f), 90);
            for (int i = 0; i < 3; i++)
            {
                int n = i;
                RectangleF r = new RectangleF(ctl.X + 2 + i * segW, ctl.Y, segW, ctl.Height);
                float on = Math.Max(0, 1 - Math.Abs(ix - r.X) / segW);
                Ui.Txt(g, nom[i], Ui.F8b, Ui.Mix(Ui.Mix(Ui.Gris, Color.White, H("an" + i)), Color.FromArgb(8, 16, 12), on), r, StringAlignment.Center);
                Z(r, "an" + i, () => { Datos.Set("Anim", val[n]); Ui.Velocidad = float.Parse(val[n], System.Globalization.CultureInfo.InvariantCulture); });
            }
        }
        y += h + 22;

        // Archivos
        y = Seccion(g, "Archivos que usa cada tecnología", L, y, cw);
        MirarArchivos();
        string rs = archRs;
        h = FilaAjuste(g, "ReShade (con complementos)", archMirando && archHasta == DateTime.MinValue ? "Comprobando…" : rs != null ? "✓ " + rs : "✗ No encontrado. Descarga «ReShade with full add-on support» de reshade.me y déjalo en Descargas.", L, y, cw, "ars");
        Boton(g, new RectangleF(L + cw - 18 - 120, y + h / 2 - 15, 120, 30), "arsweb", "reshade.me", () => { try { Process.Start("https://reshade.me/"); } catch { } });
        Boton(g, new RectangleF(L + cw - 18 - 120 - 10 - 110, y + h / 2 - 15, 110, 30), "arsel", "Elegir…", () =>
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "Instalador de ReShade|ReShade_Setup_*_Addon.exe;*.exe" })
                if (d.ShowDialog(this) == DialogResult.OK) { Datos.Set("ReShadeSetup", d.FileName); archHasta = DateTime.MinValue; }
        });
        y += h + 10;

        string carpeta = Datos.A("CarpetaArchivos", "");
        string est = archEst;
        h = FilaAjuste(g, "Carpeta de archivos (DLSS 5, Reflex 2…)", (carpeta.Length > 0 ? carpeta : "Se busca en Escritorio\\Dlls5, Descargas y la carpeta de DLSS 5 MANAGER.") + "\n" + est, L, y, cw, "acarp");
        Boton(g, new RectangleF(L + cw - 18 - 150, y + h / 2 - 15, 150, 30), "acarpsel", "Elegir carpeta…", () => { string d = Escritorio.ElegirCarpeta(this, "Carpeta con renodx-dlss5.addon64, nvngx_dlssnr.dll, etc."); if (d != null) { Datos.Set("CarpetaArchivos", d); archHasta = DateTime.MinValue; } });
        y += h + 22;

        // General
        y = Seccion(g, "General", L, y, cw);
        h = FilaAjuste(g, "Buscar juegos al abrir si la lista está vacía", null, L, y, cw, "adet");
        AjusteBool(g, "DetectarAlAbrir", true, new RectangleF(L, y, cw, h), "adetk"); y += h + 10;
        h = FilaAjuste(g, "Sonidos", "Un sonidito al instalar, al quitar y si algo falla.", L, y, cw, "ason");
        AjusteBool(g, "Sonidos", true, new RectangleF(L, y, cw, h), "asonk", () => { if (Datos.AB("Sonidos", true)) Sonido.Exito(); }); y += h + 10;
        h = FilaAjuste(g, "Volver a NVIDIA MANAGER al cerrar el juego", "Al darle a jugar el launcher se minimiza; si esto está activado, vuelve a aparecer solo cuando cierras el juego.", L, y, cw, "avolver");
        AjusteBool(g, "VolverAlCerrarJuego", true, new RectangleF(L, y, cw, h), "avolverk", null); y += h + 10;
        h = FilaAjuste(g, "Portadas automáticas", "Busca la portada de cada juego en Steam al añadirlo.", L, y, cw, "aport");
        AjusteBool(g, "Portadas", true, new RectangleF(L, y, cw, h), "aportk"); y += h + 10;
        bool sg = Datos.A("SgdbClave", "").Length > 0;
        h = FilaAjuste(g, "Portadas de SteamGridDB", sg ? "Clave puesta: los juegos que no están en Steam sacan su portada de steamgriddb.com." : "Para juegos que no están en Steam. Crea una clave gratis en steamgriddb.com (Preferencias \u203a API) y pégala aquí.", L, y, cw, "asgdb");
        Boton(g, new RectangleF(L + cw - 18 - 130, y + h / 2 - 15, 130, 30), "asgdbk", sg ? "Cambiar clave" : "Poner clave", () =>
        {
            if (!sg) try { Process.Start("https://www.steamgriddb.com/profile/preferences/api"); } catch { }
            string k = Escritorio.Pedir(this, "SteamGridDB", "Tu clave de la API de SteamGridDB:");
            if (k == null) return;
            Datos.Set("SgdbClave", k.Trim());
            RebuscarPortadas();
        });
        Boton(g, new RectangleF(L + cw - 18 - 130 - 10 - 170, y + h / 2 - 15, 170, 30), "asgdbr", "Buscar portadas otra vez", RebuscarPortadas);
        y += h + 10;
        h = FilaAjuste(g, "Actualizar NVIDIA MANAGER automáticamente", "Al abrir, si hay versión nueva en GitHub se instala sola (comprobada con SHA-256). Tus juegos y ajustes se conservan.", L, y, cw, "aupd");
        AjusteBool(g, "AutoActualizar", true, new RectangleF(L, y, cw, h), "aupdk"); y += h + 10;
        h = FilaAjuste(g, "Buscar actualizaciones ahora", null, L, y, cw, "aupd2");
        Boton(g, new RectangleF(L + cw - 18 - 150, y + h / 2 - 15, 150, 30), "aupdb", "Comprobar", () => ThreadPool.QueueUserWorkItem(_ =>
        {
            bool hay = Actualizador.Hay();
            UI(() => { if (hay) Actualizar(); else ToastAdd("Ya tienes la última versión (v" + App.Version + ").", Ui.Ac); });
        }));
        y += h + 10;
        h = FilaAjuste(g, "Administrador", GitHub.EsAdmin ? "Sesión de GitHub con permiso de escritura en " + App.Repo + "." : "Solo para quien tiene permiso en " + App.Repo + " (usa la sesión de GitHub CLI o un token).", L, y, cw, "aadmin");
        if (!GitHub.EsAdmin)
            Boton(g, new RectangleF(L + cw - 18 - 150, y + h / 2 - 15, 150, 30), "aadminb", "Usar token…", () =>
            {
                string tok = Escritorio.Pedir(this, "Token de GitHub", "Pega un token con permiso sobre " + App.Repo + ":");
                if (string.IsNullOrEmpty(tok)) return;
                GitHub.GuardarToken(tok);
                ThreadPool.QueueUserWorkItem(_ => { GitHub.ComprobarAdmin(); UI(() => ToastAdd(GitHub.EsAdmin ? "Modo administrador activado." : "Ese token no tiene permiso en el repositorio.", GitHub.EsAdmin ? Ui.Verde : Ui.Rojo)); });
            });
        y += h + 10;
        h = FilaAjuste(g, "Registro y datos", App.Dir, L, y, cw, "alog");
        Boton(g, new RectangleF(L + cw - 18 - 150, y + h / 2 - 15, 150, 30), "alogb", "Abrir carpeta", () => { try { Process.Start("explorer.exe", "\"" + App.Dir + "\""); } catch { } });
        y += h + 30;

        altoContenido[3] = Math.Max(0, y + sc - Hh + 10);
        g.ResetClip();
        Scrollbar(g, new RectangleF(W - 10, TopH + 6, 4, Hh - TopH - 12), sc, altoContenido[3], Hh - TopH);
    }

    void RebuscarPortadas()
    {
        List<Juego> sin = Datos.D.Juegos.Where(j => !File.Exists(Portadas.Ruta(j))).ToList();
        ToastAdd(sin.Count == 0 ? "Todos los juegos tienen ya su portada." : "Buscando portadas para " + sin.Count + " juego(s)…", Ui.Ac);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            foreach (Juego j in sin) CargarPortada(j, true);
            int n = sin.Count(j => File.Exists(Portadas.Ruta(j)));
            if (sin.Count > 0) UI(() => ToastAdd(n + " de " + sin.Count + " portadas encontradas.", n > 0 ? Ui.Verde : Ui.Gris));
        });
    }

    void PublicarApariencia()
    {
        Color c = colorHacia;
        actualizando = "Publicando color e icono…"; Despertar();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { GitHub.PublicarApariencia(Ui.ToHex(c), Escritorio.IconoPropio() ? Escritorio.RutaPropio : null); UI(() => ToastAdd("Color " + Ui.ToHex(c) + (Escritorio.IconoPropio() ? " e icono" : "") + " publicados como predeterminados.", Ui.Verde)); }
            catch (Exception e) { UI(() => ToastAdd("No se pudo publicar: " + e.Message, Ui.Rojo, 8)); }
            UI(() => { actualizando = null; Despertar(); });
        });
    }

    // ---------------- diálogos ----------------
    void Confirmar(string titulo, string texto, string si, Action accion)
    {
        confTitulo = titulo; confTexto = texto;
        confBotones = new List<KeyValuePair<string, Action>> { new KeyValuePair<string, Action>(si, accion), new KeyValuePair<string, Action>("Cancelar", null) };
        dialogo = "confirmar";
        Despertar();
    }

    void Dialogo(Graphics g, int W, int Hh)
    {
        float k = A("dlg", dialogo != "" ? 1 : 0, 13);
        if (k < 0.01f) return;
        using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(170 * k), 0, 0, 0))) g.FillRectangle(b, 0, 0, W, Hh);
        if (dialogo != "") Z(new RectangleF(0, 0, W, Hh), "dlgfondo", () => { dialogo = ""; }, Cursors.Default);
        string tipo = dialogo != "" ? dialogo : ultimoDialogo;
        if (dialogo != "") ultimoDialogo = dialogo;
        float s = 0.92f + 0.08f * k;
        if (tipo == "confirmar")
        {
            float dw = 480 * s, th = Ui.Alto(g, confTexto, Ui.F10, 480 - 56);
            float dh = (130 + th) * s;
            RectangleF r = new RectangleF(W / 2f - dw / 2, Hh / 2f - dh / 2 + (1 - k) * 20, dw, dh);
            Panel(g, r, k);
            Z(r, "dlgpanel", null, Cursors.Default);
            Ui.Txt(g, confTitulo, Ui.F12b, Ui.Al(Color.White, k), new RectangleF(r.X + 28, r.Y + 22, r.Width - 56, 26));
            Ui.Txt(g, confTexto, Ui.F10, Ui.Al(Ui.Texto, 0.85f * k), new RectangleF(r.X + 28, r.Y + 56, r.Width - 56, th + 4), StringAlignment.Near, StringAlignment.Near, true);
            float bx = r.Right - 28;
            for (int i = confBotones.Count - 1; i >= 0; i--)
            {
                KeyValuePair<string, Action> bt = confBotones[i];
                float bw = Ui.Ancho(g, bt.Key, Ui.F9b) + 40; bx -= bw;
                if (dialogo != "") Boton(g, new RectangleF(bx, r.Bottom - 54, bw, 34), "dlgb" + i, bt.Key, () => { dialogo = ""; if (bt.Value != null) bt.Value(); }, i == 0);
                bx -= 10;
            }
        }
        else if (tipo == "quitar")
        {
            List<Juego> con = Datos.D.Juegos.Where(j => j.TieneArchivos).ToList();
            float dw = 560 * s, dh = Math.Min(Hh - 120, 170 + Math.Max(1, con.Count) * 52) * s;
            RectangleF r = new RectangleF(W / 2f - dw / 2, Hh / 2f - dh / 2 + (1 - k) * 20, dw, dh);
            Panel(g, r, k);
            Z(r, "dlgpanel", null, Cursors.Default);
            Ui.Txt(g, "Quitar archivos de mods", Ui.F12b, Ui.Al(Color.White, k), new RectangleF(r.X + 28, r.Y + 22, r.Width - 56, 26));
            Ui.Txt(g, "Elige los juegos. Se borra lo que puso NVIDIA MANAGER y vuelven sus archivos originales.", Ui.F9, Ui.Al(Ui.Gris, k), new RectangleF(r.X + 28, r.Y + 50, r.Width - 56, 20));
            float y = r.Y + 84;
            if (con.Count == 0) Ui.Txt(g, "Ningún juego tiene mods puestos.", Ui.F10, Ui.Al(Ui.Texto, k), new RectangleF(r.X + 28, y, r.Width - 56, 40));
            GraphicsState st = g.Save();
            g.IntersectClip(new RectangleF(r.X, y, r.Width, r.Bottom - 70 - y));
            int i = 0;
            foreach (Juego j in con)
            {
                RectangleF fr = new RectangleF(r.X + 20, y + (1 - k) * (8 + i * 4), r.Width - 40, 46);
                i++;
                bool m = marcados.Contains(j.Id);
                float h = H("qj." + j.Id), mk = A("qm." + j.Id, m ? 1 : 0, 16);
                Ui.Fill(g, fr, 10, Ui.Al(Ui.Mix(Color.White, Ui.Rojo, mk), 0.04f + 0.05f * h + 0.06f * mk));
                RectangleF cb = new RectangleF(fr.X + 12, fr.Y + 13, 20, 20);
                Ui.Fill(g, cb, 6, Ui.Mix(Color.FromArgb(40, 48, 46), Ui.Rojo, mk));
                if (mk > 0.05f) using (Pen p = new Pen(Color.FromArgb((int)(255 * mk), 255, 255, 255), 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) { g.DrawLine(p, cb.X + 5, cb.Y + 10, cb.X + 9, cb.Y + 14); g.DrawLine(p, cb.X + 9, cb.Y + 14, cb.X + 15, cb.Y + 6); }
                Ui.Txt(g, j.Nombre, Ui.F10b, Ui.Al(Color.White, k), new RectangleF(fr.X + 44, fr.Y, fr.Width - 200, fr.Height));
                float cx = fr.Right - 10;
                foreach (Tec t in Catalogo.Todas.Where(t => j.Mods.ContainsKey(t.Id) && (j.Mods[t.Id].On || j.Mods[t.Id].Puestos.Count > 0)).Reverse())
                {
                    string c = t.Corto ?? t.Id; float w = Ui.Ancho(g, c, Ui.F7b) + 12; cx -= w;
                    Ui.Fill(g, new RectangleF(cx, fr.Y + 14, w, 18), 9, Ui.Al(Ui.Hex(t.Color), 0.3f * k));
                    Ui.Txt(g, c, Ui.F7b, Ui.Al(Color.White, k), new RectangleF(cx, fr.Y + 14, w, 18), StringAlignment.Center);
                    cx -= 5;
                }
                string jid = j.Id;
                if (dialogo != "") Z(fr, "qj." + j.Id, () => { if (!marcados.Remove(jid)) marcados.Add(jid); });
                y += 52;
            }
            g.Restore(st);
            if (dialogo != "")
            {
                Boton(g, new RectangleF(r.X + 28, r.Bottom - 54, 150, 34), "qtodos", marcados.Count == con.Count && con.Count > 0 ? "Ninguno" : "Seleccionar todos", () => { if (marcados.Count == con.Count) marcados.Clear(); else foreach (Juego j in con) marcados.Add(j.Id); });
                Boton(g, new RectangleF(r.Right - 28 - 110, r.Bottom - 54, 110, 34), "qcanc", "Cancelar", () => dialogo = "");
                Boton(g, new RectangleF(r.Right - 28 - 110 - 10 - 190, r.Bottom - 54, 190, 34), "qok", "Quitar archivos (" + marcados.Count + ")", () =>
                {
                    dialogo = "";
                    foreach (Juego j in con.Where(x => marcados.Contains(x.Id)).ToList())
                    {
                        Juego jj = j;
                        Trabajar(jj, null, "Quitando mods", () => Instalador.QuitarTodo(jj), () => ToastAdd("Mods quitados de " + jj.Nombre + ".", Ui.Ac));
                    }
                }, true, Ui.Rojo, null, marcados.Count > 0);
            }
        }
    }
    string ultimoDialogo = "";

    void Panel(Graphics g, RectangleF r, float k)
    {
        Ui.Glow(g, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width * 0.75f, r.Height * 0.9f, Ui.Ac, (int)(40 * k));
        Ui.Fill(g, r, 18, Color.FromArgb((int)(250 * k), 18, 24, 23));
        Ui.Borde(g, r, 18, Ui.Al(Ui.Ac, 0.4f * k), 1.2f);
    }

    // ---------------- avisos ----------------
    void ToastAdd(string texto, Color c, int segundos = 4)
    {
        Toast t = new Toast { Id = Guid.NewGuid().ToString("N"), Texto = texto, C = c, Hasta = DateTime.Now.AddSeconds(segundos) };
        toasts.Add(t);
        if (toasts.Count > 4) toasts[0].Hasta = DateTime.Now;
        A("toast." + t.Id, 1, 10, 0);
        Despertar();
    }

    void Toasts(Graphics g, int W, int Hh)
    {
        float y = Hh - 20;
        foreach (Toast t in toasts.AsEnumerable().Reverse())
        {
            float k = A("toast." + t.Id, an["toast." + t.Id].T, 10);
            float w = Math.Min(460, Ui.Ancho(g, t.Texto, Ui.F9) + 60);
            float th = Math.Max(44, Ui.Alto(g, t.Texto, Ui.F9, w - 50) + 24);
            float hy = A("toasty." + t.Id, y - th, 10, y - th);
            RectangleF r = new RectangleF(W - 20 - w + (1 - k) * 60, hy, w, th);
            Ui.Glow(g, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width * 0.6f, r.Height, Color.Black, (int)(120 * k));
            Ui.Fill(g, r, 12, Color.FromArgb((int)(245 * k), 20, 27, 26));
            Ui.Borde(g, r, 12, Ui.Al(t.C, 0.5f * k));
            Ui.Fill(g, new RectangleF(r.X + 12, r.Y + th / 2 - 4, 8, 8), 4, Ui.Al(t.C, k));
            Ui.Txt(g, t.Texto, Ui.F9, Ui.Al(Ui.Texto, k), new RectangleF(r.X + 30, r.Y, r.Width - 40, r.Height), StringAlignment.Near, StringAlignment.Center, true);
            y -= (th + 10) * Math.Max(0.2f, k);
        }
    }

    void Actualizando(Graphics g, int W, int Hh)
    {
        float k = A("upd", 1, 8, 0);
        using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(190 * k), 0, 0, 0))) g.FillRectangle(b, 0, 0, W, Hh);
        Z(new RectangleF(0, 0, W, Hh), "updfondo", null, Cursors.WaitCursor);
        Spinner(g, W / 2f, Hh / 2f - 20, 24, Ui.Ac, 4f);
        Ui.Txt(g, actualizando, Ui.F12b, Ui.Al(Color.White, k), new RectangleF(0, Hh / 2f + 20, W, 30), StringAlignment.Center);
    }

    void Actualizar()
    {
        if (actualizando != null) return;
        if (trabajos.Count > 0) { ToastAdd("Hay una versión nueva (" + Actualizador.Nueva + "): se instalará al acabar lo que está haciendo.", Ui.Ac, 6); return; }
        actualizando = "Actualizando a " + Actualizador.Nueva + "…";
        Despertar();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                Actualizador.Aplicar(p => UI(() => actualizando = "Actualizando a " + Actualizador.Nueva + "… " + (int)(p * 100) + " %"));
                UI(() => { cerrar = true; Application.Exit(); });
            }
            catch (Exception e) { App.Log("Actualizar: " + e); UI(() => { actualizando = null; ToastAdd("No se pudo actualizar: " + e.Message, Ui.Rojo, 7); }); }
        });
    }
}

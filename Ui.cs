// NVIDIA MANAGER - utilidades de dibujo y animación (mismo estilo que el launcher de Proyecto Vice: degradados, brillos
// con PathGradientBrush y animaciones que se acercan suavemente a su objetivo).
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
using System.Threading;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--crear-icono") // lo usa compilar.bat para el icono del .exe
        {
            using (Bitmap b = Ui.Icono(256, Ui.Hex(Catalogo.ColorSerie))) File.WriteAllBytes(args[1], Escritorio.Ico(b));
            return;
        }
        if (args.Length == 2 && args[0] == "--crear-logo") { using (Bitmap b = Ui.Icono(1024, Ui.Hex(Catalogo.ColorSerie))) b.Save(args[1], ImageFormat.Png); return; }
        if (args.Length >= 1 && args[0] == "--desinstalar") { Escritorio.Desinstalar(); return; }
        // (1.0.16) Lo usa el instalador: deja bajado todo lo que se puede bajar (ReShade de reshade.me y el modelo de DLSS 5).
        if (args.Length >= 1 && args[0] == "--preparar")
        {
            try { Datos.Cargar(); } catch { }
            try { if (Locales.InstaladorReShade() == null) Locales.BajarReShade(); } catch (Exception e) { try { App.Log("Preparar ReShade: " + e.Message); } catch { } }
            try { if (Locales.Buscar("nvngx_dlssnr.dll", null) == null) Instalador.BajarDlssNr(null); } catch (Exception e) { try { App.Log("Preparar DLSS 5: " + e.Message); } catch { } }
            try { Unishade.Cargar(); Unishade.Preparar(); Unishade.Guardar(); } catch (Exception e) { try { App.Log("Preparar UniShade: " + e.Message); } catch { } }
            return;
        }
        bool nuevo;
        using (Mutex mx = new Mutex(true, "NvidiaManager-una-sola-vez", out nuevo))
        {
            if (!nuevo && !args.Contains("--actualizado"))
            {
                IntPtr w = FindWindow(null, App.Nombre);
                if (w != IntPtr.Zero) { ShowWindow(w, 9); SetForegroundWindow(w); }
                return;
            }
            if (!nuevo) mx.WaitOne(8000);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => { App.Log("Error: " + e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { App.Log("Error grave: " + e.ExceptionObject); };
            Actualizador.Limpiar();
            Datos.Cargar();
            Catalogo.CargarLocal();
            Application.Run(new Principal(args.Contains("--actualizado")));
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
}

// Un valor animado: se acerca a su objetivo con una curva suave (nunca salta de golpe).
class AF
{
    public float V, T, Vel = 12f;
    public bool Paso(float dt)
    {
        float d = T - V;
        float eps = Math.Abs(T) > 3 || Math.Abs(V) > 3 ? 0.2f : 0.001f; // en píxeles basta con 0,2
        if (Math.Abs(d) < eps) { V = T; return false; }
        V += d * (1f - (float)Math.Exp(-Vel * dt));
        return true;
    }
}

static class Ui
{
    public static Color Ac = Hex(Catalogo.ColorSerie);   // color principal (animado al cambiarlo)
    public static Color Fondo = Color.FromArgb(10, 14, 13), Panel = Color.FromArgb(20, 26, 25), Panel2 = Color.FromArgb(28, 36, 34),
        Texto = Color.FromArgb(236, 244, 240), Gris = Color.FromArgb(140, 158, 152), Linea = Color.FromArgb(40, 255, 255, 255),
        Verde = Color.FromArgb(60, 240, 120), Rojo = Color.FromArgb(255, 92, 110), Amarillo = Color.FromArgb(255, 205, 80);
    public static float Velocidad = 1f;

    public static readonly Font F9 = new Font("Segoe UI", 9f), F9b = new Font("Segoe UI Semibold", 9f), F8 = new Font("Segoe UI", 8f),
        F8b = new Font("Segoe UI Semibold", 8f), F10 = new Font("Segoe UI", 10f), F10b = new Font("Segoe UI Semibold", 10f),
        F12b = new Font("Segoe UI Semibold", 12f), F15 = new Font("Segoe UI Semibold", 15f), F20 = new Font("Segoe UI Black", 20f),
        Logo = new Font("Segoe UI Black", 17f, FontStyle.Italic), F7b = new Font("Segoe UI", 7f, FontStyle.Bold);

    public static Color Hex(string h)
    {
        try { h = (h ?? "").Trim().TrimStart('#'); if (h.Length == 6) return Color.FromArgb(255, Convert.ToInt32(h.Substring(0, 2), 16), Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16)); }
        catch { }
        return Color.FromArgb(46, 229, 157);
    }
    public static string ToHex(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

    public static Color Mix(Color a, Color b, float k)
    {
        k = Math.Max(0, Math.Min(1, k));
        return Color.FromArgb((int)(a.A + (b.A - a.A) * k), (int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
    }
    public static Color Al(Color c, float a) { return Color.FromArgb(Cl((int)(255 * a * c.A / 255f)), c); }
    public static int Cl(int v) { return v < 0 ? 0 : v > 255 ? 255 : v; }

    public static Color Hsv(float h, float s, float v)
    {
        int hi = (int)(h / 60) % 6; float f = h / 60 - (int)(h / 60);
        float p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
        float r, g, b;
        switch (hi) { case 0: r = v; g = t; b = p; break; case 1: r = q; g = v; b = p; break; case 2: r = p; g = v; b = t; break; case 3: r = p; g = q; b = v; break; case 4: r = t; g = p; b = v; break; default: r = v; g = p; b = q; break; }
        return Color.FromArgb((int)(r * 255), (int)(g * 255), (int)(b * 255));
    }

    // Brillo redondo. Antes era un PathGradientBrush (muy lento); ahora es una imagen pequeña ya pintada
    // (una por color y nivel de transparencia) que solo se estira: igual de bonito y muchísimo más rápido.
    static readonly Dictionary<int, Bitmap> glows = new Dictionary<int, Bitmap>();
    public static void Glow(Graphics g, float cx, float cy, float rx, float ry, Color c, int alpha)
    {
        alpha = Cl(alpha);
        if (alpha <= 2 || rx < 1 || ry < 1) return;
        int q = Math.Min(255, (alpha + 4) / 8 * 8);
        int k = (c.R << 24) ^ (c.G << 16) ^ (c.B << 8) ^ q;
        Bitmap b;
        if (!glows.TryGetValue(k, out b))
        {
            if (glows.Count > 400) { foreach (Bitmap x in glows.Values) x.Dispose(); glows.Clear(); }
            const int S = 96;
            b = new Bitmap(S, S, PixelFormat.Format32bppPArgb);
            BitmapData bd = b.LockBits(new Rectangle(0, 0, S, S), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            int[] px = new int[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float dx = (x + 0.5f) / S * 2 - 1, dy = (y + 0.5f) / S * 2 - 1;
                    float d = 1 - (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d <= 0) continue;
                    float a = q / 255f * d;                // caída lineal, como el degradado de antes
                    int A = (int)(a * 255 + 0.5f);
                    px[y * S + x] = (A << 24) | ((int)(c.R * a + 0.5f) << 16) | ((int)(c.G * a + 0.5f) << 8) | (int)(c.B * a + 0.5f);
                }
            Marshal.Copy(px, 0, bd.Scan0, px.Length);
            b.UnlockBits(bd);
            glows[k] = b;
        }
        InterpolationMode im = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.DrawImage(b, new RectangleF(cx - rx, cy - ry, rx * 2, ry * 2));
        g.InterpolationMode = im;
    }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        rad = Math.Max(0.5f, Math.Min(rad, Math.Min(r.Width, r.Height) / 2));
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Fill(Graphics g, RectangleF r, float rad, Color c)
    {
        if (c.A == 0) return;
        using (GraphicsPath p = Round(r, rad)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
    }
    public static void Borde(Graphics g, RectangleF r, float rad, Color c, float w = 1f)
    {
        if (c.A == 0) return;
        using (GraphicsPath p = Round(r, rad)) using (Pen pen = new Pen(c, w)) g.DrawPath(pen, p);
    }
    public static void Grad(Graphics g, RectangleF r, float rad, Color a, Color b, float ang = 0)
    {
        if (r.Width < 1 || r.Height < 1) return;
        using (GraphicsPath p = Round(r, rad))
        using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), a, b, ang)) g.FillPath(lg, p);
    }

    static readonly Dictionary<int, StringFormat> formatos = new Dictionary<int, StringFormat>();
    static readonly Dictionary<int, SolidBrush> pinceles = new Dictionary<int, SolidBrush>();
    public static void Txt(Graphics g, string s, Font f, Color c, RectangleF r, StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center, bool envolver = false)
    {
        if (c.A == 0 || string.IsNullOrEmpty(s)) return;
        int fk = (int)h * 16 + (int)v * 2 + (envolver ? 1 : 0);
        StringFormat sf;
        if (!formatos.TryGetValue(fk, out sf))
        {
            sf = new StringFormat { Alignment = h, LineAlignment = v, Trimming = StringTrimming.EllipsisCharacter };
            if (!envolver) sf.FormatFlags = StringFormatFlags.NoWrap;
            formatos[fk] = sf;
        }
        SolidBrush b;
        int ck = c.ToArgb();
        if (!pinceles.TryGetValue(ck, out b)) { if (pinceles.Count > 600) { foreach (SolidBrush x in pinceles.Values) x.Dispose(); pinceles.Clear(); } b = new SolidBrush(c); pinceles[ck] = b; }
        g.DrawString(s, f, b, r, sf);
    }
    public static void Txt(Graphics g, string s, Font f, Color c, float x, float y) { Txt(g, s, f, c, new RectangleF(x, y, 2000, f.Height + 4), StringAlignment.Near, StringAlignment.Near); }

    // Las medidas de texto se guardan: medir cada fotograma es de lo más caro.
    static readonly Dictionary<string, float> medidas = new Dictionary<string, float>();
    static float Medida(string k, Func<float> f)
    {
        float v;
        if (medidas.TryGetValue(k, out v)) return v;
        if (medidas.Count > 3000) medidas.Clear();
        v = f(); medidas[k] = v; return v;
    }
    public static float Alto(Graphics g, string s, Font f, float ancho)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int w = (int)Math.Max(10, ancho);
        return Medida("A" + f.GetHashCode() + "|" + w + "|" + s, () => g.MeasureString(s, f, w).Height);
    }
    public static float Ancho(Graphics g, string s, Font f) { return string.IsNullOrEmpty(s) ? 0 : Medida("W" + f.GetHashCode() + "|" + s, () => g.MeasureString(s, f, 4000, StringFormat.GenericTypographic).Width + 2); }

    // Interruptor animado (k = 0 apagado .. 1 encendido).
    public static void Switch(Graphics g, RectangleF r, float k, float hov, Color c, bool activo = true)
    {
        Color off = Color.FromArgb(52, 64, 61);
        Color fondo = Mix(off, c, k);
        if (!activo) fondo = Color.FromArgb(38, 46, 44);
        if (k > 0.02f && activo) Glow(g, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width * 0.9f, r.Height * 1.2f, c, (int)(70 * k));
        Fill(g, r, r.Height / 2, fondo);
        Borde(g, r, r.Height / 2, Al(Color.White, 0.08f + 0.12f * hov));
        float d = r.Height - 6, x = r.X + 3 + (r.Width - d - 6) * k;
        Fill(g, new RectangleF(x, r.Y + 3, d, d), d / 2, activo ? Mix(Color.FromArgb(210, 220, 216), Color.White, k) : Color.FromArgb(90, 100, 98));
    }

    public static Bitmap Escalar(Image src, int w, int h)
    {
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float s = Math.Max((float)w / src.Width, (float)h / src.Height);
            float dw = src.Width * s, dh = src.Height * s;
            using (ImageAttributes ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(src, new Rectangle((int)((w - dw) / 2), (int)((h - dh) / 2), (int)Math.Ceiling(dw), (int)Math.Ceiling(dh)), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
        }
        return b;
    }

    public static void ConAlpha(Graphics g, Bitmap b, float x, float y, float a)
    {
        if (a >= 0.995f) { g.DrawImageUnscaled(b, (int)x, (int)y); return; }
        if (a <= 0.005f) return;
        // (1.0.11) Antes con ColorMatrix (GDI+ lo hace pixel a pixel y muy lento: el cambio de pagina daba tirones).
        // Ahora la imagen (premultiplicada) se multiplica por la opacidad a la vez en todos los nucleos y se pega tal cual.
        if (b.PixelFormat == PixelFormat.Format32bppPArgb)
        {
            int w = b.Width, h = b.Height;
            if (alfaBmp == null || alfaBmp.Width != w || alfaBmp.Height != h) { if (alfaBmp != null) alfaBmp.Dispose(); alfaBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb); alfaPx = new int[w * h]; }
            BitmapData s = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(s.Scan0, alfaPx, 0, w * h); } finally { b.UnlockBits(s); }
            int ka = (int)(a * 256); int[] px = alfaPx;
            System.Threading.Tasks.Parallel.For(0, Math.Max(1, Math.Min(8, Environment.ProcessorCount)), band =>
            {
                int n = Math.Max(1, Math.Min(8, Environment.ProcessorCount)), per = (px.Length + n - 1) / n, fin = Math.Min(px.Length, (band + 1) * per);
                for (int i = band * per; i < fin; i++)
                {
                    int c = px[i]; if (c == 0) continue;
                    px[i] = (int)((((uint)c >> 24) * ka >> 8) << 24 | (((uint)c >> 16 & 255) * ka >> 8) << 16 | (((uint)c >> 8 & 255) * ka >> 8) << 8 | ((uint)c & 255) * ka >> 8);
                }
            });
            BitmapData d = alfaBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { Marshal.Copy(alfaPx, 0, d.Scan0, w * h); } finally { alfaBmp.UnlockBits(d); }
            g.DrawImageUnscaled(alfaBmp, (int)x, (int)y);
            return;
        }
        using (ImageAttributes ia = new ImageAttributes())
        {
            ColorMatrix cm = new ColorMatrix(); cm.Matrix33 = a;
            ia.SetColorMatrix(cm);
            g.DrawImage(b, new Rectangle((int)x, (int)y, b.Width, b.Height), 0, 0, b.Width, b.Height, GraphicsUnit.Pixel, ia);
        }
    }
    static Bitmap alfaBmp; static int[] alfaPx;

    // Icono de la app (dibujado: no hace falta ningún archivo). Placa oscura con una "N" inclinada en verde
    // y dos copias suyas detrás, cada vez más tenues: los fotogramas extra de la generación de fotogramas.
    public static Bitmap Icono(int s, Color c)
    {
        Bitmap b = new Bitmap(s, s, PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float k = s / 100f;
            bool detalle = s >= 48;
            RectangleF r = new RectangleF(4 * k, 4 * k, 92 * k, 92 * k);
            float rad = 25 * k;
            using (GraphicsPath placa = Round(r, rad))
            {
                using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Mix(Color.FromArgb(16, 26, 22), c, 0.16f), Color.FromArgb(4, 7, 6), 65f))
                    g.FillPath(lg, placa);

                g.SetClip(placa);
                Glow(g, 52 * k, 52 * k, 46 * k, 46 * k, c, detalle ? 70 : 50);
                if (detalle) Glow(g, 10 * k, 96 * k, 60 * k, 40 * k, c, 60);
                // Brillo de cristal arriba.
                if (detalle)
                    using (LinearGradientBrush sh = new LinearGradientBrush(new RectangleF(0, r.Y, s, 46 * k), Color.FromArgb(26, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                    using (GraphicsPath arco = new GraphicsPath())
                    {
                        arco.AddEllipse(-30 * k, -62 * k, 160 * k, 104 * k);
                        g.FillPath(sh, arco);
                    }

                // La N y sus "fotogramas" detrás.
                PointF[] n = {
                    new PointF(27, 77), new PointF(37, 23), new PointF(51, 23), new PointF(63, 50),
                    new PointF(68, 23), new PointF(82, 23), new PointF(72, 77), new PointF(58, 77),
                    new PointF(46, 50), new PointF(41, 77) };
                Func<float, PointF[]> mover = dx => n.Select(q => new PointF((q.X + dx) * k, q.Y * k)).ToArray();
                float[] tras = { -15, -7.5f };
                int[] alfa = { 45, 95 };
                for (int i = 0; i < tras.Length; i++)
                    using (GraphicsPath gp = new GraphicsPath())
                    {
                        gp.AddPolygon(mover(tras[i]));
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(alfa[i], c))) g.FillPath(sb, gp);
                    }
                using (GraphicsPath gp = new GraphicsPath())
                {
                    gp.AddPolygon(mover(0));
                    if (detalle)
                        using (GraphicsPath som = new GraphicsPath())
                        {
                            som.AddPolygon(n.Select(q => new PointF((q.X + 1.2f) * k, (q.Y + 2f) * k)).ToArray());
                            using (SolidBrush sb = new SolidBrush(Color.FromArgb(130, 0, 0, 0))) g.FillPath(sb, som);
                        }
                    using (LinearGradientBrush lg = new LinearGradientBrush(new RectangleF(0, 22 * k, s, 56 * k), Color.White, c, 90f))
                    {
                        lg.InterpolationColors = new ColorBlend
                        {
                            Colors = new[] { Mix(c, Color.White, 0.72f), Mix(c, Color.White, 0.25f), c, Mix(c, Color.Black, 0.18f) },
                            Positions = new[] { 0f, 0.35f, 0.7f, 1f }
                        };
                        g.FillPath(lg, gp);
                    }
                }
                g.ResetClip();

                // Borde: más claro arriba, como luz que viene de arriba.
                using (LinearGradientBrush bl = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Mix(c, Color.White, 0.35f), Color.FromArgb(120, c), 90f))
                using (Pen pb = new Pen(bl, Math.Max(1f, 2.2f * k))) g.DrawPath(pb, placa);
                if (detalle)
                    using (GraphicsPath inn = Round(new RectangleF(r.X + 3.5f * k, r.Y + 3.5f * k, r.Width - 7 * k, r.Height - 7 * k), rad - 3.5f * k))
                    using (Pen pi = new Pen(Color.FromArgb(22, 255, 255, 255), Math.Max(1f, 0.8f * k))) g.DrawPath(pi, inn);
            }

            // Destello de cuatro puntas arriba a la derecha.
            if (detalle)
            {
                float cx = 80 * k, cy = 19 * k, l = 7 * k, w = 1.6f * k;
                Glow(g, cx, cy, 9 * k, 9 * k, Mix(c, Color.White, 0.5f), 150);
                using (GraphicsPath st = new GraphicsPath())
                {
                    st.AddPolygon(new[] { new PointF(cx, cy - l), new PointF(cx + w, cy - w), new PointF(cx + l, cy), new PointF(cx + w, cy + w), new PointF(cx, cy + l), new PointF(cx - w, cy + w), new PointF(cx - l, cy), new PointF(cx - w, cy - w) });
                    g.FillPath(Brushes.White, st);
                }
            }
        }
        return b;
    }
}

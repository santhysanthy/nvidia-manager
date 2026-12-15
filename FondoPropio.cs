using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

// Fondo propio de cada usuario: una foto o un vídeo (MP4…). Se guarda en su %APPDATA%\NvidiaManager,
// no se publica ni lo ve nadie más.
static class FondoPropio
{
    public static readonly string[] Videos = { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".webm", ".mkv" };
    public static readonly string[] Fotos = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

    static string rutaDe; static bool rutaExiste; static DateTime rutaHasta;
    public static string Ruta
    {
        get
        {
            string r = Datos.A("Fondo", "");
            if (r.Length == 0) return null;
            if (r != rutaDe || DateTime.Now > rutaHasta) { rutaDe = r; rutaExiste = File.Exists(r); rutaHasta = DateTime.Now.AddSeconds(3); }
            return rutaExiste ? r : null;
        }
    }
    public static bool EsVideo(string f) { return f != null && Videos.Contains(Path.GetExtension(f).ToLowerInvariant()); }
    // Cuánto se oscurece para que se lea todo bien (0 = nada, 1 = negro).
    public static float Oscuro { get { float v; return float.TryParse(Datos.A("FondoOscuro", "0.55"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? Math.Max(0, Math.Min(0.9f, v)) : 0.55f; } }

    // Copia el archivo elegido a la carpeta del usuario (así sigue funcionando aunque borre el original).
    public static string Copiar(string origen)
    {
        string dir = Path.Combine(App.Dir, "fondo");
        Directory.CreateDirectory(dir);
        string dst = Path.Combine(dir, "fondo-" + DateTime.Now.Ticks + Path.GetExtension(origen).ToLowerInvariant());
        File.Copy(origen, dst, true);
        foreach (string f in Directory.GetFiles(dir)) if (!f.Equals(dst, StringComparison.OrdinalIgnoreCase)) try { File.Delete(f); } catch { }
        return dst;
    }

    public static void Quitar()
    {
        Datos.Set("Fondo", "");
        try { string dir = Path.Combine(App.Dir, "fondo"); if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir)) try { File.Delete(f); } catch { } } catch { }
    }

    // Foto: se carga sin dejar el archivo bloqueado.
    public static Bitmap CargarFoto(string f)
    {
        byte[] b = File.ReadAllBytes(f);
        using (MemoryStream ms = new MemoryStream(b))
        using (Image im = Image.FromStream(ms)) return new Bitmap(im);
    }

    // Dibuja la imagen llenando todo el rectángulo sin deformarla (recorta lo que sobre).
    public static void Llenar(Graphics g, Image im, int W, int Hh)
    {
        float k = Math.Max(W / (float)im.Width, Hh / (float)im.Height);
        float dw = im.Width * k, dh = im.Height * k;
        g.DrawImage(im, new RectangleF((W - dw) / 2, (Hh - dh) / 2, dw, dh));
    }

    // Velo encima: oscuro arriba y abajo y un toque del color de la app, para que el texto se lea.
    public static void Velo(Graphics g, int W, int Hh, Color ac, float osc)
    {
        using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * osc), 6, 9, 8))) g.FillRectangle(b, 0, 0, W, Hh);
        using (LinearGradientBrush lg = new LinearGradientBrush(new Rectangle(0, 0, W, Hh), Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90f))
        {
            ColorBlend cb = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(150, 6, 9, 8), Color.FromArgb(0, 6, 9, 8), Color.FromArgb(0, 6, 9, 8), Color.FromArgb(170, 6, 9, 8) },
                Positions = new[] { 0f, 0.22f, 0.7f, 1f }
            };
            lg.InterpolationColors = cb; g.FillRectangle(lg, 0, 0, W, Hh);
        }
        using (SolidBrush b = new SolidBrush(Color.FromArgb(14, ac))) g.FillRectangle(b, 0, 0, W, Hh);
    }
}

// Vídeo de fondo (igual que en el launcher de Vice): MediaPlayer de WPF, sin sonido y en bucle.
// Cada fotograma se pinta a media resolución y se escala: gasta poco y detrás del velo no se nota.
sealed class VideoFondo : IDisposable
{
    System.Windows.Media.MediaPlayer mp;
    System.Windows.Media.Imaging.RenderTargetBitmap rtb;
    System.Windows.Media.DrawingVisual dv;
    public Bitmap Frame; int w, h; public string Archivo; public bool Fallo;
    bool pausado;

    public VideoFondo(string f, int w, int h)
    {
        Archivo = f; this.w = Math.Max(16, w); this.h = Math.Max(16, h);
        mp = new System.Windows.Media.MediaPlayer { Volume = 0, IsMuted = true };
        mp.MediaEnded += delegate { try { mp.Position = TimeSpan.Zero; mp.Play(); } catch { } };
        mp.MediaFailed += delegate { Fallo = true; };
        mp.Open(new Uri(f));
        mp.Play();
        rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(this.w, this.h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        dv = new System.Windows.Media.DrawingVisual();
        Frame = new Bitmap(this.w, this.h, PixelFormat.Format32bppPArgb);
    }

    public bool Tam(int w, int h) { return Math.Abs(this.w - w) < 4 && Math.Abs(this.h - h) < 4; }

    // Saca el fotograma de ahora. false si aún no hay imagen.
    public bool Tick()
    {
        if (pausado || Fallo) return false;
        int vw = mp.NaturalVideoWidth, vh = mp.NaturalVideoHeight;
        if (vw <= 0 || vh <= 0) return false;
        double k = Math.Max(w / (double)vw, h / (double)vh), dw = vw * k, dh = vh * k;
        using (System.Windows.Media.DrawingContext dc = dv.RenderOpen())
            dc.DrawVideo(mp, new System.Windows.Rect((w - dw) / 2, (h - dh) / 2, dw, dh));
        rtb.Clear(); rtb.Render(dv);
        BitmapData bd = Frame.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try { rtb.CopyPixels(System.Windows.Int32Rect.Empty, bd.Scan0, bd.Stride * h, bd.Stride); }
        finally { Frame.UnlockBits(bd); }
        return true;
    }

    public void Pausa(bool p) { if (p == pausado) return; pausado = p; try { if (p) mp.Pause(); else mp.Play(); } catch { } }
    public void Dispose() { try { mp.Stop(); mp.Close(); } catch { } if (Frame != null) Frame.Dispose(); Frame = null; }
}

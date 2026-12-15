// NVIDIA MANAGER - instalación en Programas, acceso directo del escritorio con icono configurable, selector de carpetas
// (el mismo del launcher de Proyecto Vice) y una caja de texto sencilla.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class Escritorio
{
    public static string Carpeta { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\NVIDIA MANAGER"); } }
    public static string ExeInstalado { get { return Path.Combine(Carpeta, "NVIDIA MANAGER.exe"); } }
    public static string Acceso { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NVIDIA MANAGER.lnk"); } }
    public static string RutaPropio { get { return Path.Combine(App.Dir, "icono-propio.ico"); } }
    static string RutaDef { get { return Path.Combine(App.Cache, "icono-predeterminado.ico"); } }

    public static bool IconoPropio() { return File.Exists(RutaPropio); }

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);

    // El icono que toca: el tuyo > el que publicó el administrador > el del propio .exe.
    public static string IconoActual()
    {
        if (IconoPropio()) return RutaPropio;
        if (!string.IsNullOrEmpty(Catalogo.IconoUrl) && !string.IsNullOrEmpty(Catalogo.IconoSha))
        {
            try
            {
                if (!File.Exists(RutaDef) || !Red.Sha256(RutaDef).Equals(Catalogo.IconoSha, StringComparison.OrdinalIgnoreCase))
                {
                    if (!Catalogo.IconoUrl.StartsWith("https://github.com/")) throw new Exception("icono fuera de GitHub");
                    Directory.CreateDirectory(App.Cache);
                    Red.Bajar(Catalogo.IconoUrl, RutaDef, Catalogo.IconoSha, null);
                }
                return RutaDef;
            }
            catch (Exception e) { App.Log("Icono predeterminado: " + e.Message); }
        }
        return null;
    }

    public static Icon IconoVentana()
    {
        string i = IconoActual();
        if (i != null) return new Icon(i, 32, 32);
        return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    }

    static Bitmap vista; static string vistaDe;
    public static Bitmap Vista()
    {
        string i = IconoPropio() ? RutaPropio : File.Exists(RutaDef) ? RutaDef : Application.ExecutablePath;
        string k = i + (File.Exists(i) ? File.GetLastWriteTimeUtc(i).Ticks.ToString() : "");
        if (vista != null && vistaDe == k) return vista;
        try
        {
            Bitmap b;
            if (i.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) using (Icon ic = new Icon(i, 64, 64)) b = ic.ToBitmap();
            else using (Icon ic = Icon.ExtractAssociatedIcon(i)) b = ic.ToBitmap();
            if (vista != null) vista.Dispose();
            vista = b; vistaDe = k;
        }
        catch { }
        return vista;
    }

    // Se instala en %LOCALAPPDATA%\Programs\NVIDIA MANAGER (como DLSS 5 MANAGER) y deja el acceso directo en el escritorio.
    public static void Asegurar()
    {
        try
        {
            string exe = Application.ExecutablePath;
            if (!exe.Equals(ExeInstalado, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(Path.Combine(Carpeta, "sin-acceso-escritorio"))) return; // en el instalador dijo que no lo quería
            Crear(exe, IconoActual());
        }
        catch (Exception e) { App.Log("Acceso directo: " + e.Message); }
    }

    // Desinstalar (lo llama Windows desde "Aplicaciones instaladas").
    public static void Desinstalar()
    {
        Application.EnableVisualStyles();
        if (MessageBox.Show("¿Desinstalar NVIDIA MANAGER?", "NVIDIA MANAGER", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try { foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcessesByName("NVIDIA MANAGER")) if (p.Id != System.Diagnostics.Process.GetCurrentProcess().Id) try { p.Kill(); p.WaitForExit(3000); } catch { } } catch { }
        try
        {
            Datos.Cargar();
            List<Juego> con = Datos.D.Juegos.Where(j => j.TieneArchivos).ToList();
            if (con.Count > 0 && MessageBox.Show(con.Count + (con.Count == 1 ? " juego tiene" : " juegos tienen") + " mods puestos por NVIDIA MANAGER.\n\n¿Quitarlos y dejar los archivos originales del juego como estaban? (Recomendado)", "NVIDIA MANAGER", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                foreach (Juego j in con) try { Instalador.QuitarTodo(j); } catch (Exception e) { App.Log("Desinstalar " + j.Nombre + ": " + e.Message); }
        }
        catch { }
        foreach (string l in new[] { Acceso, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "NVIDIA MANAGER.lnk") })
            try { if (File.Exists(l)) File.Delete(l); } catch { }
        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\NVIDIA MANAGER", false); } catch { }
        bool borrarDatos = MessageBox.Show("¿Borrar también tu lista de juegos y tus ajustes?", "NVIDIA MANAGER", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        string cmd = "ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + Carpeta + "\"" + (borrarDatos ? " & rmdir /s /q \"" + App.Dir + "\" & rmdir /s /q \"" + App.Cache + "\"" : "");
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c " + cmd) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() }); } catch { }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        MessageBox.Show("NVIDIA MANAGER se ha desinstalado.", "NVIDIA MANAGER", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    public static void Crear(string exe, string icono)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object sh = Activator.CreateInstance(t);
        try
        {
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { Acceso });
            Type lt = lnk.GetType();
            string actual = Convert.ToString(lt.InvokeMember("IconLocation", BindingFlags.GetProperty, null, lnk, null));
            string quiero = (icono ?? exe) + ",0";
            string destino = Convert.ToString(lt.InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null));
            if (File.Exists(Acceso) && actual.Equals(quiero, StringComparison.OrdinalIgnoreCase) && destino.Equals(exe, StringComparison.OrdinalIgnoreCase)) return;
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { exe });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(exe) });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "NVIDIA MANAGER - Reflex 2, DLSS 5 y Multi Frame Generation" });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { quiero });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            Marshal.ReleaseComObject(lnk);
        }
        finally { Marshal.ReleaseComObject(sh); }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // refresca los iconos
    }

    public static void PonerPropio(string imagen)
    {
        Directory.CreateDirectory(App.Dir);
        if (imagen.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) File.Copy(imagen, RutaPropio, true);
        else using (Image im = Image.FromFile(imagen)) File.WriteAllBytes(RutaPropio, Ico(im));
        Asegurar();
    }

    public static void QuitarPropio()
    {
        try { if (File.Exists(RutaPropio)) File.Delete(RutaPropio); } catch { }
        Asegurar();
    }

    // .ico con tamaños 256/64/48/32/16 en PNG (Windows Vista en adelante lo entiende).
    public static byte[] Ico(Image src)
    {
        int[] tam = { 256, 64, 48, 32, 16 };
        List<byte[]> pngs = new List<byte[]>();
        foreach (int s in tam)
            using (Bitmap b = new Bitmap(s, s, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    float k = Math.Min((float)s / src.Width, (float)s / src.Height);
                    float w = src.Width * k, h = src.Height * k;
                    g.DrawImage(src, (s - w) / 2, (s - h) / 2, w, h);
                }
                using (MemoryStream ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); pngs.Add(ms.ToArray()); }
            }
        using (MemoryStream o = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(o))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)tam.Length);
            int off = 6 + 16 * tam.Length;
            for (int i = 0; i < tam.Length; i++)
            {
                w.Write((byte)(tam[i] >= 256 ? 0 : tam[i])); w.Write((byte)(tam[i] >= 256 ? 0 : tam[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(off); off += pngs[i].Length;
            }
            foreach (byte[] p in pngs) w.Write(p);
            return o.ToArray();
        }
    }

    // ---------- selector de carpetas moderno (copiado del launcher de Proyecto Vice) ----------
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    class FileOpenDialogCo { }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attribs);
        void Compare(IShellItem psi, uint hint, out int order);
    }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint count, IntPtr specs);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint fos);
        void GetOptions(out uint fos);
        void SetDefaultFolder(IShellItem si);
        void SetFolder(IShellItem si);
        void GetFolder(out IShellItem si);
        void GetCurrentSelection(out IShellItem si);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem si);
    }

    public static string ElegirCarpeta(IWin32Window owner, string title)
    {
        try
        {
            IFileDialog d = (IFileDialog)new FileOpenDialogCo();
            uint opts;
            d.GetOptions(out opts);
            d.SetOptions(opts | 0x20 | 0x40);
            d.SetTitle(title);
            d.SetOkButtonLabel("Seleccionar carpeta");
            if (d.Show(owner.Handle) != 0) return null;
            IShellItem item;
            d.GetResult(out item);
            string path;
            item.GetDisplayName(0x80058000, out path);
            return path;
        }
        catch
        {
            using (FolderBrowserDialog f = new FolderBrowserDialog { Description = title, ShowNewFolderButton = false })
                return f.ShowDialog(owner) == DialogResult.OK ? f.SelectedPath : null;
        }
    }

    public static string Pedir(IWin32Window owner, string titulo, string texto)
    {
        using (Form f = new Form { Text = titulo, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(460, 130), MaximizeBox = false, MinimizeBox = false, BackColor = Ui.Panel, ForeColor = Ui.Texto, Font = Ui.F9 })
        {
            Label l = new Label { Text = texto, Left = 16, Top = 14, Width = 428, Height = 20 };
            TextBox t = new TextBox { Left = 16, Top = 40, Width = 428, BackColor = Ui.Panel2, ForeColor = Ui.Texto, BorderStyle = BorderStyle.FixedSingle, UseSystemPasswordChar = true };
            Button ok = new Button { Text = "Aceptar", Left = 264, Top = 84, Width = 86, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = Ui.Ac, ForeColor = Color.Black };
            Button no = new Button { Text = "Cancelar", Left = 358, Top = 84, Width = 86, DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat };
            f.Controls.AddRange(new Control[] { l, t, ok, no });
            f.AcceptButton = ok; f.CancelButton = no;
            return f.ShowDialog(owner) == DialogResult.OK ? t.Text.Trim() : null;
        }
    }
}

// NVIDIA MANAGER - editor de tecnologías: nombre, descripción, archivos que se meten en el juego y ajustes configurables.
// El administrador lo publica en GitHub para todos; los demás lo guardan solo en su PC.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

class EditorTec : Form
{
    public Tec Resultado;
    public bool SoloParaMi;
    readonly Tec t;
    readonly bool admin;
    readonly List<Archivo> archivos;
    TextBox nombre, corto, desc, aviso, soloExe;
    CheckBox reshade, soloMi;
    Button color;
    DataGridView gA, gO;
    string colorHex;

    static readonly string[] Tipos = { "bool", "lista", "numero", "fijo" };

    public EditorTec(Tec original, bool esAdmin)
    {
        admin = esAdmin;
        t = original != null ? original.Copia() : new Tec { Id = null, Nombre = "", Corto = "", Color = Ui.ToHex(Ui.Ac), Autor = "tú" };
        archivos = t.Archivos ?? new List<Archivo>();
        colorHex = t.Color ?? "#2EE59D";
        Text = original == null ? (admin ? "Nueva tecnología (se publica para todos)" : "Nueva tecnología (solo para ti)") : "Editar " + original.Nombre;
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(980, 760);
        MinimumSize = new Size(820, 640);
        BackColor = Color.FromArgb(14, 19, 18); ForeColor = Ui.Texto; Font = Ui.F9;
        try { Icon = Escritorio.IconoVentana(); } catch { }
        Construir();
    }

    TextBox Caja(int x, int y, int w, string valor, bool multi = false, int h = 24)
    {
        TextBox b = new TextBox { Left = x, Top = y, Width = w, Text = valor ?? "", BackColor = Color.FromArgb(28, 36, 34), ForeColor = Ui.Texto, BorderStyle = BorderStyle.FixedSingle, Multiline = multi };
        if (multi) { b.Height = h; b.ScrollBars = ScrollBars.Vertical; }
        Controls.Add(b);
        return b;
    }
    Label Etq(int x, int y, string s, bool gris = false)
    {
        Label l = new Label { Left = x, Top = y, AutoSize = true, Text = s, ForeColor = gris ? Ui.Gris : Ui.Ac, Font = gris ? Ui.F8 : Ui.F8b, BackColor = Color.Transparent };
        Controls.Add(l); return l;
    }
    Button Btn(int x, int y, int w, string s, EventHandler clic, bool lleno = false)
    {
        Button b = new Button { Left = x, Top = y, Width = w, Height = 30, Text = s, FlatStyle = FlatStyle.Flat, BackColor = lleno ? Ui.Ac : Color.FromArgb(28, 36, 34), ForeColor = lleno ? Color.FromArgb(8, 18, 14) : Ui.Texto, Font = Ui.F9b, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = Ui.Al(Ui.Ac, 0.5f);
        b.Click += clic; Controls.Add(b); return b;
    }

    DataGridView Rejilla(int x, int y, int w, int h)
    {
        DataGridView g = new DataGridView
        {
            Left = x, Top = y, Width = w, Height = h, BackgroundColor = Color.FromArgb(20, 26, 25), BorderStyle = BorderStyle.None, GridColor = Color.FromArgb(40, 50, 48),
            EnableHeadersVisualStyles = false, RowHeadersVisible = false, AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = 28,
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
        };
        g.DefaultCellStyle.BackColor = Color.FromArgb(24, 31, 30); g.DefaultCellStyle.ForeColor = Ui.Texto;
        g.DefaultCellStyle.SelectionBackColor = Ui.Al(Ui.Ac, 0.35f); g.DefaultCellStyle.SelectionForeColor = Color.White;
        g.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(30, 40, 38); g.ColumnHeadersDefaultCellStyle.ForeColor = Ui.Ac; g.ColumnHeadersDefaultCellStyle.Font = Ui.F8b;
        g.RowTemplate.Height = 26;
        Controls.Add(g);
        return g;
    }

    void Construir()
    {
        int W = ClientSize.Width - 40;
        Etq(20, 14, "NOMBRE"); nombre = Caja(20, 32, 380, t.Nombre);
        Etq(414, 14, "SIGLAS (EN LA PORTADA)"); corto = Caja(414, 32, 120, t.Corto); corto.MaxLength = 4;
        Etq(548, 14, "COLOR");
        color = Btn(548, 30, 120, colorHex, (s, e) =>
        {
            using (ColorDialog cd = new ColorDialog { FullOpen = true, Color = Ui.Hex(colorHex) })
                if (cd.ShowDialog(this) == DialogResult.OK) { colorHex = Ui.ToHex(cd.Color); color.Text = colorHex; color.BackColor = cd.Color; color.ForeColor = Color.Black; }
        });
        color.BackColor = Ui.Hex(colorHex); color.ForeColor = Color.Black;
        reshade = new CheckBox { Left = 690, Top = 34, AutoSize = true, Text = "Necesita ReShade (dxgi.dll)", Checked = t.ReShade, ForeColor = Ui.Texto };
        Controls.Add(reshade);

        Etq(20, 66, "QUÉ HACE (LO VE TODO EL MUNDO)"); desc = Caja(20, 84, W, t.Desc, true, 58); desc.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        Etq(20, 150, "AVISO (OPCIONAL)"); aviso = Caja(20, 168, W - 300, t.Aviso); aviso.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        Etq(W - 260, 150, "SOLO PARA ESTOS .EXE (SEPARA CON ;)"); soloExe = Caja(W - 260, 168, 280, t.SoloExe); soloExe.Anchor = AnchorStyles.Right | AnchorStyles.Top;

        // Archivos
        Etq(20, 206, "ARCHIVOS QUE SE METEN EN LA CARPETA DEL JUEGO");
        Etq(20, 224, "Destino = subcarpeta respecto al .exe (vacío = junto al .exe). Si ya existe un archivo con ese nombre se guarda una copia y se recupera al quitarlo.", true);
        gA = Rejilla(20, 244, W, 150);
        gA.Columns.Add("n", "Archivo"); gA.Columns.Add("o", "Origen"); gA.Columns.Add("d", "Destino"); gA.Columns.Add("f", "De dónde sale");
        gA.Columns.Add(new DataGridViewCheckBoxColumn { Name = "op", HeaderText = "Opcional", FillWeight = 40 });
        gA.Columns["o"].ReadOnly = true; gA.Columns["f"].ReadOnly = true;
        gA.AllowUserToAddRows = false;
        RellenarArchivos();
        int by = 400;
        Btn(20, by, 170, "Añadir archivo…", (s, e) => AñadirArchivo());
        Btn(198, by, 210, "Añadir de GitHub (release)…", (s, e) => AñadirGitHub());
        Btn(416, by, 250, "Archivo que pone cada jugador…", (s, e) => AñadirLocal());
        Btn(674, by, 110, "Quitar", (s, e) => { foreach (DataGridViewRow r in gA.SelectedRows) archivos.RemoveAt(r.Index); RellenarArchivos(); });
        if (admin) Etq(20, by + 34, "Los archivos de NVIDIA y ReShade nunca se suben: se marcan para que cada jugador use el suyo.", true);

        // Opciones
        Etq(20, 456, "AJUSTES CONFIGURABLES (SE ESCRIBEN EN LOS ARCHIVOS DEL JUEGO)");
        Etq(20, 474, "Destino: reshade:Sección|Clave · ini:ruta\\archivo.ini|Sección|Clave · txt:ruta\\archivo.txt · drs:0xID (driver NVIDIA). Valores (lista): Texto=valor;Texto2=valor2", true);
        gO = Rejilla(20, 494, W, 190);
        gO.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
        gO.Columns.Add("clave", "Clave"); gO.Columns.Add("nombre", "Nombre visible");
        DataGridViewComboBoxColumn tipo = new DataGridViewComboBoxColumn { Name = "tipo", HeaderText = "Tipo", FlatStyle = FlatStyle.Flat, FillWeight = 60 };
        tipo.Items.AddRange(Tipos); gO.Columns.Add(tipo);
        gO.Columns.Add("destino", "Destino"); gO.Columns.Add("valores", "Valores"); gO.Columns.Add("def", "Por defecto");
        gO.Columns.Add("min", "Mín"); gO.Columns.Add("max", "Máx"); gO.Columns.Add("paso", "Paso"); gO.Columns.Add("grupo", "Grupo"); gO.Columns.Add("ayuda", "Ayuda");
        foreach (string c in new[] { "min", "max", "paso" }) gO.Columns[c].FillWeight = 35;
        gO.Columns["destino"].FillWeight = 160; gO.Columns["valores"].FillWeight = 140; gO.Columns["ayuda"].FillWeight = 140;
        gO.DataError += (s, e) => { e.ThrowException = false; };
        foreach (Opcion o in t.Opciones)
            gO.Rows.Add(o.Clave, o.Nombre, Tipos.Contains(o.Tipo) ? o.Tipo : "bool", o.Destino, o.Valores, o.Def, F(o.Min), F(o.Max), F(o.Paso), o.Grupo, o.Ayuda);

        int y2 = ClientSize.Height - 50;
        if (admin)
        {
            soloMi = new CheckBox { Left = 20, Top = y2 + 6, AutoSize = true, Text = "Solo para mí (no publicar en GitHub)", ForeColor = Ui.Amarillo, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
            Controls.Add(soloMi);
        }
        Button ok = Btn(ClientSize.Width - 20 - 200, y2, 200, admin ? "Guardar y publicar" : "Guardar (solo para mí)", (s, e) => Guardar(), true);
        ok.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        Button no = Btn(ClientSize.Width - 20 - 200 - 10 - 110, y2, 110, "Cancelar", (s, e) => { DialogResult = DialogResult.Cancel; });
        no.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        if (admin) soloMi.CheckedChanged += (s, e) => ok.Text = soloMi.Checked ? "Guardar (solo para mí)" : "Guardar y publicar";
        CancelButton = no;
    }

    static string F(double d) { return d.ToString(System.Globalization.CultureInfo.InvariantCulture); }
    static double D(object o, double def)
    {
        double d; return double.TryParse(Convert.ToString(o ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : def;
    }

    void RellenarArchivos()
    {
        gA.Rows.Clear();
        foreach (Archivo a in archivos)
        {
            string o = a.Origen, f;
            switch ((a.Origen ?? "").ToLowerInvariant())
            {
                case "github": f = a.Repo + " · " + a.Asset + (string.IsNullOrEmpty(a.Tag) ? " (última)" : " @" + a.Tag); break;
                case "zip": f = a.Repo + " · " + a.Asset + " → " + a.Entrada; break;
                case "url": f = a.Url; break;
                case "mio": f = a.Ruta; o = admin ? "subir" : "mío"; break;
                default: f = "Cada jugador lo tiene en su PC (" + (a.Buscar ?? a.Nombre) + ")"; o = "local"; break;
            }
            gA.Rows.Add(a.Nombre, o, a.Destino, f, a.Opcional);
        }
    }

    void LeerArchivos()
    {
        for (int i = 0; i < archivos.Count && i < gA.Rows.Count; i++)
        {
            archivos[i].Destino = Convert.ToString(gA.Rows[i].Cells["d"].Value ?? "").Trim().Trim('\\', '/');
            archivos[i].Opcional = gA.Rows[i].Cells["op"].Value is bool && (bool)gA.Rows[i].Cells["op"].Value;
            string n = Convert.ToString(gA.Rows[i].Cells["n"].Value ?? "").Trim();
            if (n.Length > 0) archivos[i].Nombre = n;
        }
    }

    string IdTec()
    {
        if (!string.IsNullOrEmpty(t.Id)) return t.Id;
        string s = Regex.Replace((nombre.Text ?? "").ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (s.Length == 0) s = "tec";
        t.Id = (s.Length > 24 ? s.Substring(0, 24) : s) + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
        return t.Id;
    }

    void AñadirArchivo()
    {
        LeerArchivos();
        using (OpenFileDialog d = new OpenFileDialog { Title = "Archivos que se meterán en la carpeta del juego", Multiselect = true, Filter = "Todos|*.*" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string dir = Path.Combine(App.MisArchivos, IdTec());
            Directory.CreateDirectory(dir);
            foreach (string f in d.FileNames)
            {
                string n = Path.GetFileName(f);
                bool local = admin && GitHub.NoRepartible(f);
                string copia = Path.Combine(dir, n);
                if (!f.Equals(copia, StringComparison.OrdinalIgnoreCase)) File.Copy(f, copia, true);
                archivos.RemoveAll(a => a.Nombre.Equals(n, StringComparison.OrdinalIgnoreCase));
                archivos.Add(local ? new Archivo { Nombre = n, Origen = "local", Buscar = n, Ayuda = "Pon " + n + " en la carpeta de archivos de Ajustes." } : new Archivo { Nombre = n, Origen = "mio", Ruta = copia });
                if (local) MessageBox.Show(this, n + " es de NVIDIA o ReShade y no se puede repartir: cada jugador usará el suyo (se busca en su PC).", "NVIDIA MANAGER", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            RellenarArchivos();
        }
    }

    void AñadirGitHub()
    {
        LeerArchivos();
        string r = Escritorio.Pedir(this, "Archivo de una release de GitHub", "propietario/repositorio  nombre-del-asset  (y opcional: etiqueta)");
        if (string.IsNullOrEmpty(r)) return;
        string[] p = r.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 2) { MessageBox.Show(this, "Escribe el repositorio y el nombre del archivo, por ejemplo:\nchasmlol/reflex2-framewarp-reshade FrameWarp.addon64", "NVIDIA MANAGER"); return; }
        try
        {
            string[] a = GitHubRel.Asset(p[0], p.Length > 2 ? p[2] : null, p[1]);
            if (a[1] == null) { MessageBox.Show(this, "Ese archivo no tiene SHA-256 en GitHub; no se puede usar.", "NVIDIA MANAGER"); return; }
            archivos.Add(new Archivo { Nombre = p[1], Origen = "github", Repo = p[0], Asset = p[1], Tag = p.Length > 2 ? p[2] : null });
            RellenarArchivos();
        }
        catch (Exception e) { MessageBox.Show(this, "No lo encuentro: " + e.Message, "NVIDIA MANAGER"); }
    }

    void AñadirLocal()
    {
        LeerArchivos();
        string n = Escritorio.Pedir(this, "Archivo del PC de cada jugador", "Nombre del archivo (se busca en su carpeta de archivos, Escritorio y Descargas):");
        if (string.IsNullOrEmpty(n)) return;
        archivos.Add(new Archivo { Nombre = n, Origen = "local", Buscar = n, Ayuda = "Pon " + n + " en la carpeta de archivos de Ajustes." });
        RellenarArchivos();
    }

    void Guardar()
    {
        if (nombre.Text.Trim().Length == 0) { MessageBox.Show(this, "Ponle un nombre.", "NVIDIA MANAGER"); return; }
        LeerArchivos();
        Tec n = t.Copia();
        n.Id = IdTec();
        n.Nombre = nombre.Text.Trim();
        n.Corto = corto.Text.Trim().Length > 0 ? corto.Text.Trim().ToUpperInvariant() : n.Nombre.Substring(0, Math.Min(3, n.Nombre.Length)).ToUpperInvariant();
        n.Desc = desc.Text.Trim(); n.Aviso = aviso.Text.Trim().Length > 0 ? aviso.Text.Trim() : null;
        n.SoloExe = soloExe.Text.Trim().Length > 0 ? soloExe.Text.Trim() : null;
        n.Color = colorHex; n.ReShade = reshade.Checked;
        n.Archivos = archivos;
        n.Opciones = new List<Opcion>();
        foreach (DataGridViewRow r in gO.Rows)
        {
            if (r.IsNewRow) continue;
            string clave = Convert.ToString(r.Cells["clave"].Value ?? "").Trim();
            string dest = Convert.ToString(r.Cells["destino"].Value ?? "").Trim();
            if (clave.Length == 0 && dest.Length == 0) continue;
            if (!Regex.IsMatch(dest, @"^(reshade:[^|]+\|.+|ini:[^|]+\|[^|]+\|.+|txt:.+|drs:(0x)?[0-9A-Fa-f]{1,8})$"))
            {
                MessageBox.Show(this, "El destino del ajuste «" + clave + "» no es válido:\n" + dest, "NVIDIA MANAGER"); return;
            }
            if (dest.StartsWith("ini:") || dest.StartsWith("txt:"))
            {
                string ruta = dest.Substring(4).Split('|')[0];
                if (Path.IsPathRooted(ruta) || ruta.Contains("..")) { MessageBox.Show(this, "El archivo del ajuste «" + clave + "» tiene que estar dentro de la carpeta del juego.", "NVIDIA MANAGER"); return; }
            }
            n.Opciones.Add(new Opcion
            {
                Clave = clave.Length > 0 ? clave : "o" + n.Opciones.Count,
                Nombre = Convert.ToString(r.Cells["nombre"].Value ?? clave), Tipo = Convert.ToString(r.Cells["tipo"].Value ?? "bool"),
                Destino = dest, Valores = Vacio(r.Cells["valores"].Value), Def = Convert.ToString(r.Cells["def"].Value ?? ""),
                Min = D(r.Cells["min"].Value, 0), Max = D(r.Cells["max"].Value, 1), Paso = D(r.Cells["paso"].Value, 0.05),
                Grupo = Vacio(r.Cells["grupo"].Value), Ayuda = Vacio(r.Cells["ayuda"].Value)
            });
            Opcion o = n.Opciones[n.Opciones.Count - 1];
            o.Decimales = o.Paso >= 1 ? 0 : o.Paso >= 0.1 ? 1 : 2;
        }
        foreach (Archivo a in n.Archivos)
            if (Path.IsPathRooted(a.Destino ?? "") || (a.Destino ?? "").Contains("..")) { MessageBox.Show(this, a.Nombre + ": el destino tiene que estar dentro de la carpeta del juego.", "NVIDIA MANAGER"); return; }
        if (n.Archivos.Count == 0 && n.Opciones.Count == 0) { MessageBox.Show(this, "Añade al menos un archivo o un ajuste.", "NVIDIA MANAGER"); return; }
        if (n.Archivos.Any(a => a.Nombre.Equals("dxgi.dll", StringComparison.OrdinalIgnoreCase)) && n.ReShade) { MessageBox.Show(this, "Con «Necesita ReShade» el dxgi.dll lo pone NVIDIA MANAGER; quita ese archivo de la lista.", "NVIDIA MANAGER"); return; }
        Resultado = n;
        SoloParaMi = soloMi != null && soloMi.Checked;
        DialogResult = DialogResult.OK;
    }

    static string Vacio(object o) { string s = Convert.ToString(o ?? "").Trim(); return s.Length == 0 ? null : s; }
}

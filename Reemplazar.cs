// Explorador local - pegar sobre archivos que ya existen: preguntar, reemplazar, conservar ambos u omitir.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ExploradorLocal
{
    public enum Que { Omitir, Reemplazar, Ambos }

    // Un archivo que se quiere copiar y ya existe en el destino con otro contenido.
    public class Repetido : INotifyPropertyChanged
    {
        public string Origen, Destino; public long TamOrigen, TamDestino; public DateTime FechaOrigen, FechaDestino; public Que Hacer;
        public string Nombre { get; set; }
        bool marcado = true; public bool Marcado { get { return marcado; } set { marcado = value; if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Marcado")); } }
        public event PropertyChangedEventHandler PropertyChanged;
        public bool DestinoMasNuevo { get { return (FechaDestino - FechaOrigen).TotalSeconds > 2; } }
        static string Dato(DateTime f, long t) { return f.ToString("dd-MM-yyyy HH:mm") + "  ·  " + Ventana.Tam(t); }
        public string Copia { get { return Dato(FechaOrigen, TamOrigen); } }
        public string Esta { get { return Dato(FechaDestino, TamDestino); } }
        public string Nota { get { return DestinoMasNuevo ? "Copias uno más antiguo" : (FechaOrigen - FechaDestino).TotalSeconds > 2 ? "Copias uno más nuevo" : "Misma fecha, otro tamaño"; } }
        public Brush Color { get { return DestinoMasNuevo ? Brushes.Orange : (Brush)Application.Current.Resources["Suave"]; } }
    }

    public static class Reemplazo
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CopyFileExW(string o, string d, IntPtr avance, IntPtr dato, ref int cancelar, uint f);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string o, string d, uint f);
        sealed class Aviso { public int Cancelar; }
        static string Largo(string p) { return p.StartsWith("\\\\?\\") ? p : p.StartsWith("\\\\") ? "\\\\?\\UNC\\" + p.Substring(2) : "\\\\?\\" + p; }

        // Archivos que ya estan en el destino y no son iguales. Los que ya son iguales no se preguntan.
        public static List<Repetido> Buscar(IEnumerable<string> origenes, string destino, CancellationToken ct)
        {
            var r = new List<Repetido>();
            foreach (string o in origenes)
            {
                ct.ThrowIfCancellationRequested(); string n = Path.GetFileName(o), d = Path.Combine(destino, n);
                if (File.Exists(o)) Comparar(new FileInfo(o), new FileInfo(d), n, r); else if (Directory.Exists(o)) Carpeta(new DirectoryInfo(o), new DirectoryInfo(d), n, r, ct);
            }
            return r;
        }
        static void Carpeta(DirectoryInfo o, DirectoryInfo d, string rel, List<Repetido> r, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); if (!d.Exists || Nucleo.EsEnlace(o)) return;
            try
            {
                var hay = new Dictionary<string, FileSystemInfo>(StringComparer.OrdinalIgnoreCase); foreach (var x in d.EnumerateFileSystemInfos()) hay[x.Name] = x;
                foreach (var i in o.EnumerateFileSystemInfos())
                {
                    FileSystemInfo x; if (!hay.TryGetValue(i.Name, out x)) continue; var a = i as FileInfo; string n = rel + "\\" + i.Name;
                    if (a != null) { if (x is FileInfo) Comparar(a, (FileInfo)x, n, r); } else if (x is DirectoryInfo) Carpeta((DirectoryInfo)i, (DirectoryInfo)x, n, r, ct);
                }
            }
            catch (UnauthorizedAccessException) { }   // la copia lo informa
            catch (IOException) { }
        }
        static void Comparar(FileInfo a, FileInfo b, string nombre, List<Repetido> r)
        {
            if (!b.Exists || Nucleo.EsEnlace(a) || Iguales(a, b)) return;
            r.Add(new Repetido { Nombre = nombre, Origen = a.FullName, Destino = b.FullName, TamOrigen = a.Length, TamDestino = b.Length, FechaOrigen = a.LastWriteTime, FechaDestino = b.LastWriteTime });
        }
        static bool Iguales(FileInfo a, FileInfo b) { return a.Length == b.Length && Math.Abs((a.LastWriteTimeUtc - b.LastWriteTimeUtc).TotalSeconds) <= 2; }

        // decidir: pregunta y deja la respuesta en Hacer. Falso = no copiar nada.
        public static ResultadoCopia Copiar(IList<string> origenes, string destino, string registros, CancellationToken ct, Func<List<Repetido>, bool> decidir)
        {
            Nucleo.Validar(origenes, destino); List<Repetido> rep;
            try { rep = Buscar(origenes, destino, ct); } catch (OperationCanceledException) { return new ResultadoCopia { Cancelado = true, Anulado = true }; }
            var espera = Stopwatch.StartNew(); if (rep.Count > 0 && !decidir(rep)) return new ResultadoCopia { Cancelado = true, Anulado = true }; espera.Stop();
            var res = Nucleo.Copiar(origenes, destino, registros, ct); res.Pausa = espera.Elapsed; if (rep.Count == 0) return res;

            var pend = new HashSet<string>(res.Pendientes, StringComparer.OrdinalIgnoreCase); var log = new List<string>(); var aviso = new Aviso();
            using (ct.Register(() => aviso.Cancelar = 1))
                Parallel.ForEach(rep, new ParallelOptions { MaxDegreeOfParallelism = 8 }, x =>
                {
                    string error = null, hecho = null;
                    if (x.Hacer != Que.Omitir)
                    {
                        if (ct.IsCancellationRequested) return;   // queda en la lista de pendientes
                        try { hecho = Poner(x, aviso); } catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is Win32Exception)) throw; error = e.Message; }
                    }
                    lock (log)
                    {
                        pend.Remove(x.Origen);
                        if (error != null) { pend.Add(x.Origen + "  (" + error + ")"); return; }
                        if (x.Hacer == Que.Omitir) { res.Omitidos++; log.Add("omitido: " + x.Origen); return; }
                        res.Correctos++; if (x.Hacer == Que.Reemplazar) { res.Reemplazados++; log.Add("reemplazado: " + hecho + "  (antes: " + x.Esta + ")"); } else log.Add("guardado como: " + hecho);
                    }
                });
            res.Cancelado = ct.IsCancellationRequested; res.Pendientes = pend.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(); log.Sort();
            File.AppendAllText(res.Registro, "\r\nYA EXISTÍAN EN EL DESTINO:\r\n" + string.Join("\r\n", log) + "\r\n" + (res.Pendientes.Count > 0 ? "\r\nQUEDARON SIN COPIAR:\r\n" + string.Join("\r\n", res.Pendientes) + "\r\n" : ""), Encoding.Unicode);
            return res;
        }

        // Copia primero a un archivo provisorio y lo cambia de una vez: si algo falla, el que estaba queda intacto.
        static string Poner(Repetido x, Aviso aviso)
        {
            string tmp = Path.Combine(Path.GetDirectoryName(x.Destino), "~" + Guid.NewGuid().ToString("N") + ".tmp"), final = x.Destino; bool soloLectura = false;
            try
            {
                if (!CopyFileExW(Largo(x.Origen), Largo(tmp), IntPtr.Zero, IntPtr.Zero, ref aviso.Cancelar, 1)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!Iguales(new FileInfo(x.Origen), new FileInfo(tmp))) throw new IOException("El original cambió mientras se copiaba.");
                if (x.Hacer == Que.Ambos)
                {
                    for (int i = 0; ; i++) { final = Comprimido.Libre(x.Destino, false); if (MoveFileExW(Largo(tmp), Largo(final), 0)) return final; int e = Marshal.GetLastWin32Error(); if (i > 50 || (e != 80 && e != 183)) throw new Win32Exception(e); }
                }
                var a = File.GetAttributes(x.Destino); soloLectura = (a & FileAttributes.ReadOnly) != 0; if (soloLectura) File.SetAttributes(x.Destino, a & ~FileAttributes.ReadOnly);
                if (!MoveFileExW(Largo(tmp), Largo(final), 1 | 8)) { int e = Marshal.GetLastWin32Error(); throw e == 5 || e == 32 ? new IOException("El que ya está se encuentra abierto en otro programa, o no tienes permiso para cambiarlo.") : (Exception)new Win32Exception(e); }
                soloLectura = false; return final;
            }
            finally
            {
                if (File.Exists(tmp)) { File.SetAttributes(tmp, FileAttributes.Normal); File.Delete(tmp); }
                if (soloLectura && File.Exists(x.Destino)) File.SetAttributes(x.Destino, File.GetAttributes(x.Destino) | FileAttributes.ReadOnly);
            }
        }
    }

    public class DialogoRepetidos
    {
        public readonly Window W; public bool Seguir; public readonly Button Reemplazar, Ambos, Omitir; readonly List<Repetido> rep; readonly TextBlock pie;
        static Brush B(string n) { return (Brush)Application.Current.Resources[n]; }

        public DialogoRepetidos(Window duena, List<Repetido> rep, string destino)
        {
            this.rep = rep; bool uno = rep.Count == 1; int viejos = rep.Count(x => x.DestinoMasNuevo);
            Func<string, Que?, Button> bot = (t, q) => { var b = new Button { Style = (Style)duena.FindResource(typeof(Button)), Content = t, Background = B("Encima"), MinWidth = 100, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0), Focusable = true }; b.Click += (s, e) => { if (q != null) { foreach (var x in rep) x.Hacer = q != Que.Omitir && x.Marcado ? q.Value : Que.Omitir; Seguir = true; } W.Close(); }; return b; };
            Func<string, string, double, UIElement> txt = (t, c, m) => new TextBlock { Text = t, Foreground = B(c), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, m) };
            Reemplazar = bot("Reemplazar", Que.Reemplazar); Ambos = bot("Conservar ambos", Que.Ambos); Omitir = bot("Omitir", Que.Omitir); var cancelar = bot("Cancelar", null); cancelar.IsCancel = true;
            // Enter reemplaza solo si no se pierde un archivo mas nuevo.
            if (viejos == 0) Reemplazar.IsDefault = true;
            var arriba = new StackPanel(); arriba.Children.Add(new TextBlock { Text = uno ? "Ya existe un archivo con este nombre" : "Ya existen " + rep.Count.ToString("N0") + " archivos con el mismo nombre", FontSize = 17, Margin = new Thickness(0, 0, 0, 4) }); arriba.Children.Add(txt("En " + destino, "Suave", 14));
            pie = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = B("Suave"), Margin = new Thickness(0, 12, 0, 0) };
            var bs = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) }; foreach (var b in new[] { Reemplazar, Ambos, Omitir, cancelar }) bs.Children.Add(b);
            var p = new DockPanel { Margin = new Thickness(24, 20, 24, 18) }; DockPanel.SetDock(arriba, Dock.Top); DockPanel.SetDock(bs, Dock.Bottom); DockPanel.SetDock(pie, Dock.Bottom); p.Children.Add(arriba); p.Children.Add(bs); p.Children.Add(pie);

            if (uno)
            {
                var x = rep[0]; var g = new Grid(); foreach (var a in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = a });
                Action<int, string, string> fila = (i, t, v) => { g.RowDefinitions.Add(new RowDefinition()); var a = new TextBlock { Text = t, Foreground = B("Suave"), Margin = new Thickness(0, 4, 18, 4) }; var b = new TextBlock { Text = v, Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap }; Grid.SetRow(a, i); Grid.SetRow(b, i); Grid.SetColumn(b, 1); g.Children.Add(a); g.Children.Add(b); };
                fila(0, "Archivo", x.Nombre); fila(1, "El que copias", x.Copia); fila(2, "El que ya está", x.Esta); p.Children.Add(g);
            }
            else
            {
                var gv = new GridView(); string[] tit = { "", "Archivo", "El que copias", "El que ya está", "" }, cam = { null, "Nombre", "Copia", "Esta", "Nota" }; double[] an = { 34, 260, 210, 210, 180 };
                for (int i = 0; i < 5; i++)
                {
                    FrameworkElementFactory t;
                    if (i == 0) { t = new FrameworkElementFactory(typeof(CheckBox)); t.SetBinding(CheckBox.IsCheckedProperty, new Binding("Marcado") { Mode = BindingMode.TwoWay }); t.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); t.AddHandler(CheckBox.ClickEvent, new RoutedEventHandler((s, e) => Contar())); }
                    else { t = new FrameworkElementFactory(typeof(TextBlock)); t.SetBinding(TextBlock.TextProperty, new Binding(cam[i])); t.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis); if (i == 1) t.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Nombre")); if (i == 4) t.SetBinding(TextBlock.ForegroundProperty, new Binding("Color")); }
                    gv.Columns.Add(new GridViewColumn { Header = tit[i], Width = an[i], CellTemplate = new DataTemplate { VisualTree = t } });
                }
                var lista = new ListView { View = gv, ItemsSource = rep, Background = B("Hoja"), BorderBrush = B("Linea"), Foreground = B("Texto"), Focusable = false };
                var est = new Style(typeof(ListViewItem)); est.Setters.Add(new Setter(Control.ForegroundProperty, B("Texto"))); est.Setters.Add(new Setter(Control.TemplateProperty, Plantilla())); lista.ItemContainerStyle = est;
                var marcas = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 0, 0, 10) }; DockPanel.SetDock(marcas, Dock.Top);
                Action<string, Func<Repetido, bool>> marca = (t, f) => { var b = bot(t, null); b = new Button { Style = b.Style, Content = t, Background = B("Encima"), Padding = new Thickness(11, 5, 11, 5), Margin = new Thickness(8, 0, 0, 0), Focusable = true }; b.Click += (s, e) => { foreach (var x in rep) x.Marcado = f(x); Contar(); }; marcas.Children.Add(b); };
                marca("Marcar todos", x => true); marca("Ninguno", x => false); marca("Solo donde copias uno más nuevo", x => (x.FechaOrigen - x.FechaDestino).TotalSeconds > 2);
                p.Children.Add(marcas); p.Children.Add(lista);
            }
            W = new Window { Owner = duena.IsVisible ? duena : null, Title = "Reemplazar u omitir archivos", WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = B("Menu"), Foreground = B("Texto"), FontFamily = duena.FontFamily, FontSize = 13, Content = p };
            if (uno) { W.Width = 560; W.SizeToContent = SizeToContent.Height; W.ResizeMode = ResizeMode.NoResize; } else { W.Width = 980; W.Height = 520; W.MinWidth = 700; W.MinHeight = 340; }
            foreach (var k in new[] { typeof(System.Windows.Controls.Primitives.ScrollBar), typeof(GridViewColumnHeader) }) W.Resources[k] = duena.FindResource(k);
            W.SourceInitialized += (s, e) => { int v = B("Texto").ToString() == "#FFFFFFFF" ? 1 : 0; Win.DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(W).Handle, 20, ref v, 4); };
            W.Loaded += (s, e) => { if (viejos == 0) Reemplazar.Focus(); else cancelar.Focus(); };
            if (uno) { pie.Text = rep[0].Nota + (viejos > 0 ? ": si reemplazas, pierdes el más nuevo." : "."); if (viejos > 0) pie.Foreground = Brushes.Orange; } else Contar();
        }
        static ControlTemplate Plantilla()
        {
            var b = new FrameworkElementFactory(typeof(Border)); b.SetValue(Border.PaddingProperty, new Thickness(0, 5, 0, 5)); b.SetValue(Border.BackgroundProperty, Brushes.Transparent); b.AppendChild(new FrameworkElementFactory(typeof(GridViewRowPresenter))); return new ControlTemplate(typeof(ListViewItem)) { VisualTree = b };
        }
        void Contar()
        {
            int n = rep.Count(x => x.Marcado), v = rep.Count(x => x.Marcado && x.DestinoMasNuevo); Reemplazar.Content = "Reemplazar " + n.ToString("N0"); Ambos.Content = "Conservar ambos"; Omitir.Content = "Omitir todos"; Reemplazar.IsEnabled = Ambos.IsEnabled = n > 0;
            pie.Text = "Los que no estén marcados no se tocan. Lo demás se copia normalmente." + (v > 0 ? " Ojo: en " + v.ToString("N0") + " de los marcados, el que ya está es más nuevo." : ""); pie.Foreground = v > 0 ? Brushes.Orange : B("Suave");
        }
    }
}

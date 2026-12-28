// Explorador local - lista de archivos (una por pestana, mas la del segundo panel).
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ExploradorLocal
{
    public class Fila : INotifyPropertyChanged
    {
        public readonly Entrada E; readonly string donde; ImageSource icono, mini; bool pidioIcono, pidioMini, editando;
        public Fila(Entrada e, string donde) { E = e; this.donde = donde; }
        public event PropertyChangedEventHandler PropertyChanged;
        void Aviso(string p) { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(p)); }

        public string Nombre { get { return E.Nombre; } }
        public string Donde { get { return donde; } }
        public string Fecha { get { return E.Fecha.ToString("dd-MM-yyyy HH:mm"); } }
        public string Tipo { get { return Win.Tipo(E); } }
        public string Tamano { get { return E.EsCarpeta ? "" : Math.Ceiling(E.Tamano / 1024.0).ToString("N0") + " KB"; } }
        public double Opacidad { get { return (E.Atributos & FileAttributes.Hidden) != 0 ? 0.55 : 1; } }
        public bool Editando { get { return editando; } set { editando = value; Aviso("Editando"); } }

        // Solo se piden para las filas visibles.
        public ImageSource Icono
        {
            get
            {
                string x = Path.GetExtension(E.Nombre).ToLowerInvariant();
                if (!pidioIcono && !E.EsCarpeta && (x == ".exe" || x == ".lnk" || x == ".ico")) { pidioIcono = true; Win.Pedir(E, 32, () => false, i => { icono = i; Aviso("Icono"); }); }
                return icono ?? Win.Icono(E);
            }
        }
        public ImageSource Miniatura { get { if (!pidioMini) { pidioMini = true; Win.Pedir(E, 144, SeVe, i => { mini = i; Aviso("Miniatura"); }); } return mini ?? Win.Icono(E); } }
        // Si el mosaico ya no esta en pantalla, se deja de insistir y se vuelve a pedir cuando aparezca.
        bool SeVe() { if (PropertyChanged != null) return true; pidioMini = false; return false; }
    }

    // Cuadricula que crea solo los mosaicos visibles.
    public class PanelMosaico : VirtualizingPanel, IScrollInfo
    {
        const double W = 122, H = 158; double y; Size vista, total;
        int PorFila(double ancho) { return Math.Max(1, (int)(ancho / W)); }
        int Cuantos { get { return ItemsControl.GetItemsOwner(this).Items.Count; } }

        protected override Size MeasureOverride(Size s)
        {
            if (double.IsInfinity(s.Width)) s.Width = 800; if (double.IsInfinity(s.Height)) s.Height = 600;
            int n = Cuantos, c = PorFila(s.Width); var hijos = InternalChildren; var g = ItemContainerGenerator;
            vista = s; total = new Size(s.Width, Math.Ceiling(n / (double)c) * H); y = Math.Max(0, Math.Min(y, total.Height - s.Height));
            if (ScrollOwner != null) ScrollOwner.InvalidateScrollInfo();
            int a = Math.Max(0, (int)(y / H) * c), b = Math.Min(n - 1, ((int)((y + s.Height) / H) + 1) * c - 1);
            for (int k = hijos.Count - 1; k >= 0; k--)
            {
                var gp = new GeneratorPosition(k, 0); int i = g.IndexFromGeneratorPosition(gp);
                if ((i < a || i > b) && !((UIElement)hijos[k]).IsKeyboardFocusWithin) { g.Remove(gp, 1); RemoveInternalChildRange(k, 1); }
            }
            if (b >= a)
            {
                var p = g.GeneratorPositionFromIndex(a); int k = p.Offset == 0 ? p.Index : p.Index + 1;
                using (g.StartAt(p, GeneratorDirection.Forward, true))
                    for (int i = a; i <= b; i++, k++)
                    {
                        bool nuevo; var h = (UIElement)g.GenerateNext(out nuevo);
                        if (nuevo) { if (k >= hijos.Count) AddInternalChild(h); else InsertInternalChild(k, h); g.PrepareItemContainer(h); }
                        h.Measure(new Size(W, H));
                    }
            }
            return s;
        }
        protected override Size ArrangeOverride(Size s)
        {
            int c = PorFila(s.Width);
            for (int k = 0; k < InternalChildren.Count; k++) { int i = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(k, 0)); InternalChildren[k].Arrange(new Rect(i % c * W, i / c * H - y, W, H)); }
            return s;
        }
        protected override void OnItemsChanged(object o, ItemsChangedEventArgs e)
        {
            if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add && e.ItemUICount > 0 && e.Position.Index >= 0) RemoveInternalChildRange(e.Position.Index, e.ItemUICount);
        }
        protected override void BringIndexIntoView(int i) { double t = i / PorFila(vista.Width) * H; if (t < y) SetVerticalOffset(t); else if (t + H > y + vista.Height) SetVerticalOffset(t + H - vista.Height); UpdateLayout(); }
        public Rect MakeVisible(Visual v, Rect r) { for (int k = 0; k < InternalChildren.Count; k++) if (InternalChildren[k] == v || InternalChildren[k].IsAncestorOf(v)) { BringIndexIntoView(ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(k, 0))); break; } return r; }
        public void SetVerticalOffset(double v) { y = Math.Max(0, Math.Min(v, Math.Max(0, total.Height - vista.Height))); InvalidateMeasure(); }
        public void SetHorizontalOffset(double v) { }
        public bool CanVerticallyScroll { get; set; } public bool CanHorizontallyScroll { get; set; } public ScrollViewer ScrollOwner { get; set; }
        public double ExtentHeight { get { return total.Height; } } public double ExtentWidth { get { return vista.Width; } }
        public double ViewportHeight { get { return vista.Height; } } public double ViewportWidth { get { return vista.Width; } }
        public double VerticalOffset { get { return y; } } public double HorizontalOffset { get { return 0; } }
        public void LineUp() { SetVerticalOffset(y - 30); } public void LineDown() { SetVerticalOffset(y + 30); }
        public void PageUp() { SetVerticalOffset(y - vista.Height); } public void PageDown() { SetVerticalOffset(y + vista.Height); }
        public void MouseWheelUp() { SetVerticalOffset(y - 90); } public void MouseWheelDown() { SetVerticalOffset(y + 90); }
        public void LineLeft() { } public void LineRight() { } public void PageLeft() { } public void PageRight() { } public void MouseWheelLeft() { } public void MouseWheelRight() { }
    }

    public class Vista : Border
    {
        public readonly ListView Lv = new ListView { BorderThickness = new Thickness(0), Background = Brushes.Transparent, SelectionMode = SelectionMode.Extended, AllowDrop = true };
        public string Carpeta, Mensaje = "", Filtro = ""; public bool Resultados, Mosaicos, Dentro;   // Dentro: se esta viendo un comprimido, solo lectura
        public readonly List<string> Atras = new List<string>(), Adelante = new List<string>();
        public int Columna; public bool Descendente;
        public event Action Cambio, Eleccion, Activada; public event Action<string> AbrirPestana; public event Action<string[], string> Soltar; public event Action<Fila, string> Renombrado; public event Action<Fila> AbrirInterior;
        public bool Escribible { get { return Carpeta != null && !Resultados && !Dentro; } }
        List<Fila> orden = new List<Fila>(), filas = new List<Fila>();
        CancellationTokenSource cts = new CancellationTokenSource(); FileSystemWatcher vigia; readonly DispatcherTimer pausa = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        readonly FrameworkElement rec; readonly GridView gv = new GridView(); Point inicio; Fila presionada, porElegir;
        static readonly string[] Titulos = { "Nombre", "Fecha de modificación", "Tipo", "Tamaño" };
        public static bool Ocultos;

        public Vista(FrameworkElement recursos)
        {
            rec = recursos; Child = Lv; Background = Brushes.Transparent;
            string[] celdas = { "CeldaNombre", "CeldaFecha", "CeldaTipo", "CeldaTamano" }; double[] anchos = { 400, 150, 180, 95 };
            for (int i = 0; i < 4; i++) gv.Columns.Add(new GridViewColumn { Width = anchos[i], CellTemplate = (DataTemplate)rec.FindResource(celdas[i]) });
            VirtualizingPanel.SetIsVirtualizing(Lv, true); VirtualizingPanel.SetVirtualizationMode(Lv, VirtualizationMode.Recycling);
            TextSearch.SetTextPath(Lv, "Nombre"); PonerVista(false); Titular();
            SizeChanged += (s, e) => gv.Columns[0].Width = Math.Max(180, ActualWidth - gv.Columns[1].Width - gv.Columns[2].Width - gv.Columns[3].Width - 34);

            Lv.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { var h = e.OriginalSource as GridViewColumnHeader; if (h != null && h.Column != null) { int c = gv.Columns.IndexOf(h.Column); Ordenar(c, c == Columna && !Descendente); } }));
            Lv.SelectionChanged += (s, e) => { if (Eleccion != null) Eleccion(); };
            Lv.MouseDoubleClick += (s, e) => { var f = FilaEn(e.OriginalSource); if (f != null && e.ChangedButton == MouseButton.Left && !f.Editando) Abrir(f); };
            PreviewMouseDown += (s, e) => { if (Activada != null) Activada(); };
            GotKeyboardFocus += (s, e) => { if (Activada != null) Activada(); };
            Lv.PreviewMouseLeftButtonDown += Presionar; Lv.PreviewMouseMove += Arrastrar;
            Lv.PreviewMouseLeftButtonUp += (s, e) => { if (porElegir != null) { Lv.SelectedItem = porElegir; porElegir = null; } presionada = null; };
            Lv.PreviewMouseDown += (s, e) => { var f = FilaEn(e.OriginalSource); if (e.ChangedButton == MouseButton.Middle && f != null && f.E.EsCarpeta && AbrirPestana != null) AbrirPestana(f.E.Ruta); };
            Lv.PreviewMouseRightButtonDown += (s, e) => { if (FilaEn(e.OriginalSource) == null) Lv.UnselectAll(); };
            Lv.DragOver += (s, e) => { e.Effects = Escribible && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Lv.Drop += (s, e) =>
            {
                string[] a = null; try { a = Win.Archivos(e.Data); } catch (ExternalException) { } if (a == null || a.Length == 0 || !Escribible) return;
                var f = FilaEn(e.OriginalSource); string d = f != null && f.E.EsCarpeta && !a.Contains(f.E.Ruta) ? f.E.Ruta : Carpeta;
                if (!string.Equals(Path.GetDirectoryName(a[0]).TrimEnd('\\'), d.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && Soltar != null) Soltar(a, d);
            };
            Lv.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((s, e) => { var t = e.OriginalSource as TextBox; if (t != null && (e.Key == Key.Enter || e.Key == Key.Escape)) { Terminar(t, e.Key == Key.Enter); e.Handled = true; } }));
            Lv.AddHandler(UIElement.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => { var t = e.OriginalSource as TextBox; if (t != null) Terminar(t, true); }));
            pausa.Tick += (s, e) => { pausa.Stop(); if (!Resultados && !filas.Any(f => f.Editando)) Recargar(); };
        }

        public static T Padre<T>(object o) where T : DependencyObject { var d = o as DependencyObject; while (d != null && !(d is T)) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); return d as T; }
        static T Hijo<T>(DependencyObject d, Func<T, bool> f) where T : DependencyObject { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) { var c = VisualTreeHelper.GetChild(d, i); var t = c as T; if (t != null && f(t)) return t; t = Hijo(c, f); if (t != null) return t; } return null; }
        static Fila FilaEn(object o) { var i = Padre<ListViewItem>(o); return i == null ? null : i.DataContext as Fila; }

        void Presionar(object s, MouseButtonEventArgs e)
        {
            if (Padre<ScrollBar>(e.OriginalSource) != null || Padre<GridViewColumnHeader>(e.OriginalSource) != null || Padre<TextBox>(e.OriginalSource) != null) return;
            presionada = FilaEn(e.OriginalSource); inicio = e.GetPosition(this); porElegir = null;
            if (presionada == null) { Lv.UnselectAll(); Lv.Focus(); }
            else if (e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None && Lv.SelectedItems.Count > 1 && Lv.SelectedItems.Contains(presionada)) { porElegir = presionada; e.Handled = true; }  // para arrastrar varios
        }
        void Arrastrar(object s, MouseEventArgs e)
        {
            if (presionada == null || e.LeftButton != MouseButtonState.Pressed || presionada.Editando || Dentro) return;
            var p = e.GetPosition(this); if (Math.Abs(p.X - inicio.X) < 6 && Math.Abs(p.Y - inicio.Y) < 6) return;
            presionada = null; porElegir = null; var r = Rutas(); if (r.Length > 0) DragDrop.DoDragDrop(Lv, new DataObject(DataFormats.FileDrop, r), DragDropEffects.Copy);
        }

        public List<Fila> Elegidas() { return Lv.SelectedItems.Cast<Fila>().ToList(); }
        public string[] Rutas() { return Elegidas().Select(f => f.E.Ruta).ToArray(); }
        public int Total { get { return filas.Count; } }
        void Decir(string t) { Mensaje = t; if (Cambio != null) Cambio(); }

        public void PonerVista(bool mosaicos)
        {
            Mosaicos = mosaicos; var src = Lv.ItemsSource; Lv.ItemsSource = null;
            Lv.View = mosaicos ? null : gv; Lv.ItemTemplate = mosaicos ? (DataTemplate)rec.FindResource("Mosaico") : null;
            Lv.ItemContainerStyle = (Style)rec.FindResource(mosaicos ? "EstiloMosaico" : "EstiloDetalle"); Lv.ItemsPanel = (ItemsPanelTemplate)rec.FindResource(mosaicos ? "PanelMosaico" : "PanelDetalle");
            ScrollViewer.SetHorizontalScrollBarVisibility(Lv, mosaicos ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto); Lv.ItemsSource = src;
        }
        void Titular() { for (int i = 0; i < 4; i++) gv.Columns[i].Header = Titulos[i] + (i == Columna ? (Descendente ? "  ↓" : "  ↑") : ""); }

        static List<Fila> EnOrden(IEnumerable<Fila> f, int col, bool desc)
        {
            var l = f.ToList(); int s = desc ? -1 : 1;
            l.Sort((x, y) =>
            {
                var a = x.E; var b = y.E; if (a.EsCarpeta != b.EsCarpeta) return a.EsCarpeta ? -1 : 1;
                int r = col == 1 ? a.Fecha.CompareTo(b.Fecha) : col == 2 ? string.Compare(Win.Tipo(a), Win.Tipo(b), StringComparison.CurrentCultureIgnoreCase) : col == 3 ? a.Tamano.CompareTo(b.Tamano) : 0;
                if (r == 0) r = Win.StrCmpLogicalW(a.Nombre, b.Nombre);
                return s * (r != 0 ? r : string.CompareOrdinal(a.Ruta, b.Ruta));
            });
            return l;
        }

        // El disco se lee en otro hilo: la ventana no se congela.
        void Trabajar(string mensaje, Func<CancellationToken, List<Fila>> f, Action<long> fin)
        {
            cts.Cancel(); cts = new CancellationTokenSource(); var ct = cts.Token; if (mensaje != null) Decir(mensaje);
            int c = Columna; bool d = Descendente; var reloj = Stopwatch.StartNew();
            Task.Run(() => EnOrden(f(ct), c, d)).ContinueWith(r =>
            {
                if (ct.IsCancellationRequested) { var nada = r.Exception; return; }
                if (r.IsFaulted) { Decir("Error: " + r.Exception.GetBaseException().Message); return; }
                orden = r.Result; fin(reloj.ElapsedMilliseconds);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        static List<Fila> Leer(string c, CancellationToken ct, out bool dentro) { string i, z = Comprimido.Dentro(c, out i); dentro = z != null; return (dentro ? Comprimido.Listar(z, i, ct) : Nucleo.Listar(c, Ocultos, ct)).Select(e => new Fila(e, "")).ToList(); }

        public void Ir(string c, bool historia = true, string elegir = null)
        {
            if (string.IsNullOrWhiteSpace(c)) return; c = c.Trim().Trim('"'); if (c.Length == 2 && c[1] == ':') c += "\\"; if (c.Length > 3) c = c.TrimEnd('\\');
            bool dentro = false;
            Trabajar("Abriendo...", ct => Leer(c, ct, out dentro), ms =>
            {
                if (historia && Carpeta != null && !string.Equals(c, Carpeta, StringComparison.OrdinalIgnoreCase)) { Atras.Add(Carpeta); Adelante.Clear(); }
                Carpeta = c; Dentro = dentro; Resultados = false; Filtro = ""; Mostrar(); Vigilar(); var v = Hijo<ScrollViewer>(Lv, x => true); if (v != null) v.ScrollToTop();
                if (elegir != null) Elegir(elegir); Decir("");
            });
        }
        public void Volver(List<string> de, List<string> a) { if (de.Count == 0) return; string c = de[de.Count - 1]; de.RemoveAt(de.Count - 1); a.Add(Carpeta); Ir(c, false); }
        public void Subir() { if (Carpeta == null) return; if (Resultados) { Ir(Carpeta); return; } var p = Path.GetDirectoryName(Carpeta); if (p != null) Ir(p, true, Carpeta); }

        // Actualiza sin perder la seleccion ni el lugar de la lista.
        public void Recargar(string renombrar = null)
        {
            if (Carpeta == null || (Resultados && renombrar == null)) return; string c = Carpeta; bool dentro = false;
            Trabajar(null, ct => Leer(c, ct, out dentro), ms =>
            {
                Dentro = dentro;                 Resultados = false; var antes = new HashSet<string>(Lv.SelectedItems.Count > 2000 ? new string[0] : Rutas()); var v = Hijo<ScrollViewer>(Lv, x => true); double y = v == null ? 0 : v.VerticalOffset;
                Mostrar(); foreach (var f in filas) if (antes.Contains(f.E.Ruta)) Lv.SelectedItems.Add(f);
                if (v != null) v.ScrollToVerticalOffset(y); if (renombrar != null) { Elegir(renombrar); Editar(); } Decir("");
            });
        }
        void Elegir(string ruta) { var f = filas.FirstOrDefault(x => string.Equals(x.E.Ruta, ruta, StringComparison.OrdinalIgnoreCase)); if (f == null) return; Lv.SelectedItem = f; Lv.ScrollIntoView(f); Lv.UpdateLayout(); var i = Lv.ItemContainerGenerator.ContainerFromItem(f) as ListViewItem; if (i != null) i.Focus(); }

        void Vigilar()
        {
            if (vigia != null) vigia.Dispose(); vigia = null;
            try
            {
                var w = new FileSystemWatcher(Carpeta); Action a = () => Dispatcher.BeginInvoke(new Action(() => { if (w == vigia && !pausa.IsEnabled) pausa.Start(); }));
                w.Created += (s, e) => a(); w.Deleted += (s, e) => a(); w.Renamed += (s, e) => a(); w.Changed += (s, e) => a(); w.Error += (s, e) => { };
                vigia = w; w.EnableRaisingEvents = true;
            }
            catch (Exception) { vigia = null; }   // algunas unidades de red no avisan cambios: queda F5
        }
        public void Actualizar() { if (Resultados) Buscar(); else Recargar(); }
        public void Soltarse() { cts.Cancel(); pausa.Stop(); if (vigia != null) vigia.Dispose(); vigia = null; }

        static List<Entrada> Hallar(string c, string q, CancellationToken ct, Action otra, out int sin, out string nota)
        {
            string i, z = Comprimido.Dentro(c, out i); if (z == null) return Indice.Buscar(c, q, ct, otra, out sin, out nota); sin = 0; nota = ""; return Comprimido.Buscar(z, i, q, ct);
        }
        public void Buscar(bool callado = false)
        {
            string q = Filtro.Trim(), c = Carpeta; if (q == "" || c == null) return; int sin = 0; string nota = "";
            // Cuando el indice termina de revisar los cambios, se repite la misma busqueda sin molestar.
            Action otra = () => Dispatcher.BeginInvoke(new Action(() => { if (Resultados && Carpeta == c && Filtro.Trim() == q && !filas.Any(f => f.Editando)) Buscar(true); }));
            Trabajar(callado ? null : "Buscando \"" + q + "\" en las subcarpetas...", ct => Hallar(c, q, ct, otra, out sin, out nota).Select(e => { string d = Path.GetDirectoryName(e.Ruta); return new Fila(e, "    " + (d.Length > c.Length ? d.Substring(c.Length).TrimStart('\\') : "")); }).ToList(), ms =>
            {
                Resultados = true; var antes = new HashSet<string>(callado && Lv.SelectedItems.Count <= 2000 ? Rutas() : new string[0]); var v = callado ? Hijo<ScrollViewer>(Lv, x => true) : null; double y = v == null ? 0 : v.VerticalOffset;
                Mostrar(); foreach (var f in filas) if (antes.Contains(f.E.Ruta)) Lv.SelectedItems.Add(f); if (v != null) v.ScrollToVerticalOffset(y);
                Decir(orden.Count.ToString("N0") + " resultados en " + (ms / 1000.0).ToString(ms < 1000 ? "N2" : "N1") + " s" + nota + (orden.Count >= Nucleo.MaxResultados ? " (se alcanzó el máximo)" : "") + (sin > 0 ? "; " + sin + " carpetas sin acceso" : ""));
            });
        }
        public void Filtrar(string q) { if (q == Filtro) return; Filtro = q; if (Resultados && q == "") { Ir(Carpeta, false); return; } Mostrar(); Decir(""); }
        public void Ordenar(int col, bool desc) { Columna = col; Descendente = desc; Titular(); var o = orden; Trabajar(null, ct => o, ms => Mostrar()); }
        void Mostrar() { string q = Filtro.Trim(); filas = q == "" ? orden : orden.Where(f => f.E.Nombre.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList(); Lv.ItemsSource = filas; }

        public void Abrir(Fila f)
        {
            if (f.E.EsCarpeta || (!f.E.Virtual && Comprimido.Es(f.E.Nombre))) { Ir(f.E.Ruta); return; }
            if (f.E.Virtual) { if (AbrirInterior != null) AbrirInterior(f); return; }
            try { Process.Start(new ProcessStartInfo(f.E.Ruta) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(f.E.Ruta) }); }
            catch (Exception ex) { Decir("No se pudo abrir: " + ex.Message); }
        }

        public void Editar()
        {
            var f = Lv.SelectedItem as Fila; if (f == null || Dentro) return; Lv.ScrollIntoView(f); f.Editando = true; Lv.UpdateLayout();
            var c = Lv.ItemContainerGenerator.ContainerFromItem(f); var t = c == null ? null : Hijo<TextBox>(c, x => (string)x.Tag == "editor"); if (t == null) { f.Editando = false; return; }
            t.Text = f.Nombre; t.Focus(); Keyboard.Focus(t); t.Select(0, f.E.EsCarpeta ? f.Nombre.Length : Path.GetFileNameWithoutExtension(f.Nombre).Length);
        }
        void Terminar(TextBox t, bool aceptar)
        {
            var f = t.DataContext as Fila; if (f == null || !f.Editando) return; f.Editando = false; string n = t.Text.Trim(); t.Text = f.Nombre;
            if (aceptar && n != "" && n != f.Nombre && Renombrado != null) Renombrado(f, n);
            var i = Lv.ItemContainerGenerator.ContainerFromItem(f) as ListViewItem; if (i != null) i.Focus();
        }
    }
}

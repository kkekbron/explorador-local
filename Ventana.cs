// Explorador local - ventana principal.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ExploradorLocal
{
    public class Ventana
    {
        public readonly Window W; readonly List<Vista> pestanas = new List<Vista>(); Vista principal, segunda, activa; CancellationTokenSource copia; Previa previa;
        static readonly string Base = AppDomain.CurrentDomain.BaseDirectory.StartsWith(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) : AppDomain.CurrentDomain.BaseDirectory;
        static readonly string Registros = Path.Combine(Base, "Registros"), ArchivoFijados = Path.Combine(Base, "Fijados.txt");
        static readonly FontFamily Glifos = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        T N<T>(string n) { return (T)W.FindName(n); }
        void Clic(string n, Action a) { N<Button>(n).Click += (s, e) => a(); }
        Brush B(string n) { return (Brush)Application.Current.Resources[n]; }

        public static void Tema()
        {
            bool claro = !0.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1));
            string[] n = { "Fondo", "Hoja", "Campo", "Menu", "Linea", "Texto", "Suave", "Encima", "Elegido", "Barra", "Acento" };
            string[] c = claro ? new[] { "#F3F3F3", "#FFFFFF", "#FFFFFF", "#F9F9F9", "#E3E3E3", "#1B1B1B", "#5F5F5F", "#14000000", "#CCE4F7", "#9A9A9A", "#005FB8" }
                               : new[] { "#202020", "#191919", "#2D2D2D", "#2C2C2C", "#333333", "#FFFFFF", "#A6A6A6", "#18FFFFFF", "#38FFFFFF", "#6A6A6A", "#60CDFF" };
            for (int i = 0; i < n.Length; i++) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c[i])); b.Freeze(); Application.Current.Resources[n[i]] = b; }
        }

        public Ventana(string inicio)
        {
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Interfaz.xaml")) W = (Window)XamlReader.Load(s);
            Vista.Ocultos = 1.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 2));
            W.SourceInitialized += (s, e) => { int v = 2; Win.DwmSetWindowAttribute(Mango, 33, ref v, 4); };
            W.StateChanged += (s, e) => { bool m = W.WindowState == WindowState.Maximized; N<Grid>("Raiz").Margin = new Thickness(m ? 7 : 0); N<Button>("Maximizar").Content = m ? "\uE923" : "\uE922"; };
            Clic("Minimizar", () => W.WindowState = WindowState.Minimized); Clic("Cerrar", () => W.Close());
            Clic("Maximizar", () => W.WindowState = W.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
            W.Closing += (s, e) => { if (copia != null) { e.Cancel = true; Dialogo("Hay una copia o extracción en curso. Espera a que termine o cancélala primero.", "Aceptar"); } }; W.Closed += (s, e) => BorrarTemporal();

            Clic("Atras", () => activa.Volver(activa.Atras, activa.Adelante)); Clic("Adelante", () => activa.Volver(activa.Adelante, activa.Atras));
            Clic("Arriba", () => activa.Subir()); Clic("Refrescar", () => activa.Actualizar());
            Clic("Nuevo", NuevaCarpeta); Clic("Cortar", () => AlPortapapeles(true)); Clic("Copiar", () => AlPortapapeles(false)); Clic("Pegar", Pegar); Clic("Renombrar", CambiarNombre); Clic("Eliminar", Eliminar);
            Clic("Orden", MenuOrden); Clic("Ver", MenuVer); Clic("Mas", MenuMas); Clic("VerDetalles", AlternarDetalles); Clic("Cancelar", () => { if (copia != null) copia.Cancel(); });

            var ruta = N<TextBox>("Ruta"); var busq = N<TextBox>("Busqueda");
            N<Border>("Direccion").MouseLeftButtonDown += (s, e) => EditarRuta();
            ruta.LostKeyboardFocus += (s, e) => CerrarRuta();
            ruta.KeyDown += (s, e) => { if (e.Key == Key.Enter) { activa.Ir(ruta.Text); activa.Lv.Focus(); } else if (e.Key == Key.Escape) activa.Lv.Focus(); };
            busq.TextChanged += (s, e) => { N<TextBlock>("BusquedaGuia").Visibility = busq.Text == "" ? Visibility.Visible : Visibility.Collapsed; if (activa != null) activa.Filtrar(busq.Text); };
            busq.KeyDown += (s, e) => { if (e.Key == Key.Enter) activa.Buscar(); else if (e.Key == Key.Escape) { busq.Text = ""; activa.Lv.Focus(); } };
            W.PreviewKeyDown += Teclas;
            W.PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.XButton1) activa.Volver(activa.Atras, activa.Adelante); else if (e.ChangedButton == MouseButton.XButton2) activa.Volver(activa.Adelante, activa.Atras); };
            Indice.Carpeta = Path.Combine(Base, "Indice"); Lateral(); Pestana(inicio ?? Carpetas()[1]);
        }

        IntPtr Mango { get { return new WindowInteropHelper(W).Handle; } }

        // ---------- Pestanas y paneles ----------
        Vista NuevaVista()
        {
            var v = new Vista(W);
            v.Cambio += () => { if (v == activa) Refrescar(); DibujarPestanas(); }; v.Eleccion += () => { if (v == activa) { Botones(); Info(); if (previa != null && v.Lv.SelectedItem != null) VerPrevia(((Fila)v.Lv.SelectedItem).E); } };
            v.Activada += () => { if (activa != v) { activa = v; Refrescar(); } }; v.AbrirPestana += Pestana; v.Soltar += (a, d) => Copiar(a, d); v.Renombrado += Renombrar; v.AbrirInterior += f => Sacar(f.E, x => { if (Comprimido.Es(x)) v.Ir(x); else Porta(() => Process.Start(new ProcessStartInfo(x) { UseShellExecute = true })); });
            v.ContextMenuOpening += (s, e) => { e.Handled = true; if (Vista.Padre<GridViewColumnHeader>(e.OriginalSource) == null && !(e.OriginalSource is TextBox)) MenuContextual(); };
            v.ContextMenu = new ContextMenu(); return v;
        }
        public void Pestana(string c) { var v = NuevaVista(); pestanas.Add(v); Mostrar(v); v.Ir(c); }
        void Mostrar(Vista v)
        {
            var z = N<Grid>("Zona"); if (principal != null) z.Children.Remove(principal); principal = activa = v; z.Children.Insert(0, v); DibujarPestanas(); Refrescar(); v.Lv.Focus();
        }
        void CerrarPestana(Vista v)
        {
            if (pestanas.Count == 1) { W.Close(); return; }
            int i = pestanas.IndexOf(v); pestanas.Remove(v); v.Soltarse(); if (principal == v) Mostrar(pestanas[Math.Min(i, pestanas.Count - 1)]); else DibujarPestanas();
        }
        static string NombreDe(string c) { if (c == null) return "..."; string n = Path.GetFileName(c.TrimEnd('\\')); return n == "" ? "Disco (" + c.TrimEnd('\\') + ")" : n; }
        TextBlock G(string g, double t) { return new TextBlock { Text = g, FontFamily = Glifos, FontSize = t, VerticalAlignment = VerticalAlignment.Center }; }

        void DibujarPestanas()
        {
            var p = N<StackPanel>("Pestanas"); p.Children.Clear();
            double ancho = Math.Max(70, Math.Min(210, ((W.ActualWidth > 0 ? W.ActualWidth : W.Width) - 240) / pestanas.Count));
            foreach (var x in pestanas)
            {
                var v = x; var d = new DockPanel { Width = ancho - 20 }; var cerrar = new Button { Style = (Style)W.FindResource("Glifo"), Content = "\uE8BB", FontSize = 9, Padding = new Thickness(6), ToolTip = "Cerrar pestaña (Ctrl + W)" }; cerrar.Click += (s, e) => { e.Handled = true; CerrarPestana(v); };
                DockPanel.SetDock(cerrar, Dock.Right); d.Children.Add(cerrar); d.Children.Add(new Image { Source = Win.Icono(new Entrada { EsCarpeta = true, Nombre = "x" }), Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) });
                d.Children.Add(new TextBlock { Text = NombreDe(v.Carpeta), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var b = new Button { Content = d, Padding = new Thickness(10, 4, 6, 4), Background = v == principal ? B("Campo") : Brushes.Transparent, ToolTip = v.Carpeta };
                b.Click += (s, e) => { if (v != principal) Mostrar(v); }; b.PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) CerrarPestana(v); }; p.Children.Add(b);
            }
            var mas = new Button { Style = (Style)W.FindResource("Glifo"), Content = "\uE710", FontSize = 12, ToolTip = "Pestaña nueva (Ctrl + T)" }; mas.Click += (s, e) => Pestana(principal.Carpeta); p.Children.Add(mas);
        }
        public void DoblePanel()
        {
            var z = N<Grid>("Zona");
            if (segunda != null) { z.Children.Remove(segunda); segunda.Soltarse(); segunda = null; z.ColumnDefinitions[1].Width = new GridLength(0); activa = principal; Refrescar(); return; }
            segunda = NuevaVista(); segunda.BorderBrush = B("Linea"); segunda.BorderThickness = new Thickness(1, 0, 0, 0); Grid.SetColumn(segunda, 1); z.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star); z.Children.Add(segunda); segunda.Ir(principal.Carpeta);
        }

        // ---------- Barra de direcciones y estado ----------
        void Refrescar()
        {
            var v = activa; if (v == null) return; var m = N<StackPanel>("Migas"); m.Children.Clear();
            if (segunda != null) { principal.Opacity = v == principal ? 1 : 0.6; segunda.Opacity = v == segunda ? 1 : 0.6; } else principal.Opacity = 1;
            if (v.Carpeta != null)
            {
                var partes = new List<string>(); for (string c = v.Carpeta; c != null; c = Path.GetDirectoryName(c)) partes.Insert(0, c);
                foreach (string x in partes) { string c = x; if (m.Children.Count > 0) { var g = G("\uE76C", 8); g.Foreground = B("Suave"); m.Children.Add(g); } var b = new Button { Content = new TextBlock { Text = NombreDe(c) }, Padding = new Thickness(7, 4, 7, 4) }; b.Click += (s, e) => activa.Ir(c); m.Children.Add(b); }
                N<ScrollViewer>("MigasVisor").ScrollToRightEnd();
            }
            N<TextBlock>("BusquedaGuia").Text = "Buscar en " + NombreDe(v.Carpeta); N<TextBox>("Busqueda").Text = v.Filtro; N<TextBox>("Busqueda").ToolTip = "Al escribir filtra esta carpeta; con Enter busca también en las subcarpetas";
            W.Title = NombreDe(v.Carpeta) + " - Explorador local"; Botones(); Info();
        }
        void Botones()
        {
            int n = activa.Lv.SelectedItems.Count; bool c = activa.Carpeta != null;
            N<Button>("Atras").IsEnabled = activa.Atras.Count > 0; N<Button>("Adelante").IsEnabled = activa.Adelante.Count > 0; N<Button>("Arriba").IsEnabled = c && (activa.Resultados || Path.GetDirectoryName(activa.Carpeta) != null);
            foreach (string b in new[] { "Cortar", "Copiar", "Eliminar" }) N<Button>(b).IsEnabled = n > 0 && !activa.Dentro; N<Button>("Renombrar").IsEnabled = (n == 1 && !activa.Dentro) || (n > 1 && activa.Escribible); N<Button>("Nuevo").IsEnabled = N<Button>("Pegar").IsEnabled = activa.Escribible;
            if (copia != null) return;
            string t = activa.Mensaje; if (t == "") { t = activa.Total.ToString("N0") + " elementos"; if (n > 0) { t += "   |   " + n.ToString("N0") + (n == 1 ? " seleccionado" : " seleccionados"); if (n < 5000) { var e = activa.Elegidas(); if (e.All(f => !f.E.EsCarpeta)) t += "  " + Tam(e.Sum(f => f.E.Tamano)); } } }
            N<TextBlock>("Estado").Text = t;
        }
        public static string Tam(long b) { return b < 1024 ? b + " bytes" : b < 1048576 ? (b / 1024.0).ToString("N1") + " KB" : b < 1073741824 ? (b / 1048576.0).ToString("N1") + " MB" : b < 1099511627776 ? (b / 1073741824.0).ToString("N1") + " GB" : (b / 1099511627776.0).ToString("N2") + " TB"; }
        void EditarRuta() { var r = N<TextBox>("Ruta"); r.Text = activa.Carpeta; r.Visibility = Visibility.Visible; N<ScrollViewer>("MigasVisor").Visibility = Visibility.Hidden; r.Focus(); r.SelectAll(); }
        void CerrarRuta() { N<TextBox>("Ruta").Visibility = Visibility.Collapsed; N<ScrollViewer>("MigasVisor").Visibility = Visibility.Visible; }

        // ---------- Panel lateral ----------
        static string[] Carpetas()
        {
            Func<string, string> k = n => Environment.ExpandEnvironmentVariables(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders", n, "") as string ?? "");
            return new[] { k("Desktop"), k("{374DE290-123F-4565-9164-39C4925E467B}"), k("Personal"), k("My Pictures") };
        }
        List<string> Fijados() { return File.Exists(ArchivoFijados) ? File.ReadAllLines(ArchivoFijados, Encoding.UTF8).Where(x => x.Trim() != "").ToList() : new List<string>(); }
        void Fijar(string c) { var f = Fijados(); if (f.RemoveAll(x => string.Equals(x, c, StringComparison.OrdinalIgnoreCase)) == 0) f.Add(c); File.WriteAllLines(ArchivoFijados, f, Encoding.UTF8); Lateral(); }

        Button Enlace(object contenido, string glifo, string c)
        {
            var d = new DockPanel(); var g = G(glifo, 15); g.Width = 27; g.Foreground = B("Acento"); d.Children.Add(g); d.Children.Add(contenido as UIElement ?? new TextBlock { Text = (string)contenido, TextTrimming = TextTrimming.CharacterEllipsis });
            var b = new Button { Content = d, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(9, 7, 9, 7), ToolTip = c };
            if (c != null) { b.Click += (s, e) => activa.Ir(c); b.PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) Pestana(c); }; }
            return b;
        }
        void Titulo(string t) { N<StackPanel>("Lateral").Children.Add(new TextBlock { Text = t, FontSize = 11.5, Foreground = B("Suave"), Margin = new Thickness(10, 12, 0, 4) }); }
        void Lateral()
        {
            var p = N<StackPanel>("Lateral"); p.Children.Clear(); var c = Carpetas(); string[] n = { "Escritorio", "Descargas", "Documentos", "Imágenes" }, g = { "\uE8FC", "\uE896", "\uE8A5", "\uE8B9" };
            Titulo("Acceso rápido"); for (int i = 0; i < 4; i++) if (c[i] != "") p.Children.Add(Enlace(n[i], g[i], c[i]));
            foreach (string f in Fijados()) { string x = f; var b = Enlace(NombreDe(x), "\uE8B7", x); b.ContextMenu = new ContextMenu(); b.ContextMenu.Items.Add(Op("Desanclar de Acceso rápido", "\uE77A", "", () => Fijar(x))); p.Children.Add(b); }
            Titulo("Este equipo"); var discos = new StackPanel(); p.Children.Add(discos);
            var pap = Enlace("Papelera de reciclaje", "\uE74D", null); pap.Margin = new Thickness(1, 10, 1, 0); pap.Click += (s, e) => Process.Start("explorer.exe", "shell:RecycleBinFolder"); p.Children.Add(pap);
            // Una unidad de red apagada puede tardar: cada unidad se consulta aparte.
            foreach (var x in DriveInfo.GetDrives())
            {
                var d = x; string letra = d.Name.TrimEnd('\\'); var t = new TextBlock { Text = "Disco (" + letra + ")", TextTrimming = TextTrimming.CharacterEllipsis }; var barra = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = B("Linea"), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
                var s2 = new StackPanel(); s2.Children.Add(t); s2.Children.Add(barra); var b = Enlace(s2, "\uEDA2", d.Name); discos.Children.Add(b);
                Task.Run(() => { try { return d.IsReady ? Tuple.Create(d.VolumeLabel, d.TotalSize, d.AvailableFreeSpace) : null; } catch (Exception) { return null; } }).ContinueWith(r =>
                {
                    if (r.Result == null) { b.Opacity = 0.5; return; } var i = r.Result; double u = 1 - i.Item3 / (double)Math.Max(1, i.Item2);
                    t.Text = (i.Item1 == "" ? "Disco local" : i.Item1) + " (" + letra + ")"; b.ToolTip = Tam(i.Item3) + " libres de " + Tam(i.Item2); barra.Visibility = Visibility.Visible;
                    barra.Child = new Border { CornerRadius = new CornerRadius(1.5), Background = u > 0.9 ? Brushes.IndianRed : B("Acento"), RenderTransform = new ScaleTransform(Math.Max(0.01, u), 1) };
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
        }

        // ---------- Panel de detalles ----------
        public void AlternarDetalles() { var p = N<Border>("PanelInfo"); p.Visibility = p.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; Info(); }
        void Info()
        {
            if (N<Border>("PanelInfo").Visibility != Visibility.Visible) return; var p = N<StackPanel>("Info"); p.Children.Clear();
            if (activa.Lv.SelectedItems.Count != 1) { p.Children.Add(new TextBlock { Text = activa.Lv.SelectedItems.Count == 0 ? "Selecciona un archivo para ver sus detalles." : activa.Lv.SelectedItems.Count.ToString("N0") + " elementos seleccionados", TextWrapping = TextWrapping.Wrap, Foreground = B("Suave") }); return; }
            var f = (Fila)activa.Lv.SelectedItem; var im = new Image { Height = 170, Source = f.Miniatura, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(0, 0, 0, 14) }; p.Children.Add(im);
            Win.Pedir(f.E, 400, () => p.Children.Contains(im), i => im.Source = i);
            p.Children.Add(new TextBlock { Text = f.Nombre, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            Action<string, string> d = (a, b) => { p.Children.Add(new TextBlock { Text = a, Foreground = B("Suave"), FontSize = 11.5, Margin = new Thickness(0, 7, 0, 1) }); p.Children.Add(new TextBlock { Text = b, TextWrapping = TextWrapping.Wrap }); };
            d("Tipo", f.Tipo); if (!f.E.EsCarpeta) d("Tamaño", Tam(f.E.Tamano)); d("Modificado", f.Fecha); d("Ubicación", Path.GetDirectoryName(f.E.Ruta));
        }

        // ---------- Menus ----------
        MenuItem Op(string t, string g, string tecla, Action a, bool activo = true) { var m = new MenuItem { Header = t, Tag = g, InputGestureText = tecla, IsEnabled = activo }; m.Click += (s, e) => a(); return m; }
        void Abrir(UIElement donde, params Control[] ops) { var m = new ContextMenu { PlacementTarget = donde, Placement = donde == null ? PlacementMode.MousePoint : PlacementMode.Bottom, Style = (Style)W.FindResource(typeof(ContextMenu)) }; foreach (var o in ops) { o.Style = (Style)W.FindResource(o is MenuItem ? (object)typeof(MenuItem) : MenuItem.SeparatorStyleKey); m.Items.Add(o); } m.IsOpen = true; }
        void MenuOrden()
        {
            string[] n = { "Nombre", "Fecha de modificación", "Tipo", "Tamaño" }; var l = new List<Control>();
            for (int i = 0; i < 4; i++) { int c = i; l.Add(Op(n[i], activa.Columna == i ? "\uE73E" : "", "", () => activa.Ordenar(c, activa.Descendente))); }
            l.Add(new Separator()); l.Add(Op("Ascendente", activa.Descendente ? "" : "\uE73E", "", () => activa.Ordenar(activa.Columna, false))); l.Add(Op("Descendente", activa.Descendente ? "\uE73E" : "", "", () => activa.Ordenar(activa.Columna, true))); Abrir(N<Button>("Orden"), l.ToArray());
        }
        void MenuVer()
        {
            Abrir(N<Button>("Ver"), Op("Iconos grandes", activa.Mosaicos ? "\uE73E" : "", "", () => activa.PonerVista(true)), Op("Detalles", activa.Mosaicos ? "" : "\uE73E", "", () => activa.PonerVista(false)), new Separator(),
                Op("Panel doble", segunda != null ? "\uE73E" : "", "", DoblePanel), Op("Panel de detalles", N<Border>("PanelInfo").Visibility == Visibility.Visible ? "\uE73E" : "", "", AlternarDetalles),
                Op("Elementos ocultos", Vista.Ocultos ? "\uE73E" : "", "", () => { Vista.Ocultos = !Vista.Ocultos; foreach (var v in pestanas) v.Recargar(); if (segunda != null) segunda.Recargar(); }));
        }
        void MenuMas()
        {
            bool c = activa.Escribible;
            Abrir(N<Button>("Mas"), Op("Vista previa", "\uE890", "Espacio", VistaPrevia, activa.Lv.SelectedItem != null), Op("Seleccionar todo", "\uE8B3", "Ctrl+E", () => activa.Lv.SelectAll()), Op("Copiar al otro panel", "\uE8C8", "F6", AlOtro, segunda != null && activa.Lv.SelectedItems.Count > 0), new Separator(),
                Op("Ordenar archivos sueltos en carpetas...", "\uE8CB", "", OrdenarCarpeta, c), Op("Deshacer el último orden", "\uE7A7", "", DeshacerOrden), Op("Deshacer el último cambio de nombres", "\uE7A7", "", DeshacerNombres), new Separator(), Op("Abrir en el Explorador de Windows", "\uE8A7", "", EnWindows, c));
        }
        void MenuContextual()
        {
            var s = activa.Elegidas(); bool p = HayPegar(), aqui = activa.Escribible;
            if (activa.Dentro) { MenuComprimido(s); return; }
            if (s.Count == 0) { Abrir(null, Op("Pegar", "\uE77F", "Ctrl+V", Pegar, p && aqui), Op("Nueva carpeta", "\uE8F4", "Ctrl+Mayús+N", NuevaCarpeta, aqui), new Separator(), Op("Actualizar", "\uE72C", "F5", () => activa.Actualizar()), Op("Anclar a Acceso rápido o quitar", "\uE718", "", () => Fijar(activa.Carpeta)), Op("Abrir en el Explorador de Windows", "\uE8A7", "", EnWindows), Op("Propiedades", "\uE946", "", () => Win.SHObjectProperties(Mango, 2, activa.Carpeta, null))); return; }
            var f = s[0]; bool uno = s.Count == 1; var l = new List<Control>(); if (uno) l.Add(Op("Abrir", "\uE8E5", "Entrar", () => activa.Abrir(f)));
            l.Add(Op("Vista previa", "\uE890", "Espacio", VistaPrevia, uno));
            if (uno && !f.E.EsCarpeta && Comprimido.Es(f.Nombre)) { l.Add(Op("Extraer todo en una carpeta aquí", "\uE8B7", "", () => ExtraerTodo(f.E.Ruta))); l.Add(Op("Abrir con su programa", "\uE8A7", "", () => Porta(() => Process.Start(new ProcessStartInfo(f.E.Ruta) { UseShellExecute = true })))); }
            if (uno && f.E.EsCarpeta) { l.Add(Op("Abrir en una pestaña nueva", "\uE8A7", "", () => Pestana(f.E.Ruta))); l.Add(Op("Anclar a Acceso rápido o quitar", "\uE718", "", () => Fijar(f.E.Ruta))); }
            if (uno && !f.E.EsCarpeta) l.Add(Op("Abrir con...", "\uE7AC", "", () => Process.Start("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + f.E.Ruta)));
            if (uno && activa.Resultados) l.Add(Op("Abrir la ubicación", "\uE8B7", "", () => activa.Ir(Path.GetDirectoryName(f.E.Ruta), true, f.E.Ruta)));
            l.Add(new Separator()); l.Add(Op("Cortar", "\uE8C6", "Ctrl+X", () => AlPortapapeles(true))); l.Add(Op("Copiar", "\uE8C8", "Ctrl+C", () => AlPortapapeles(false))); if (segunda != null) l.Add(Op("Copiar al otro panel", "\uE8C8", "F6", AlOtro));
            l.Add(Op("Copiar como ruta de acceso", "\uE71B", "", () => Porta(() => Clipboard.SetText(string.Join("\r\n", s.Select(x => "\"" + x.E.Ruta + "\"")))))); l.Add(new Separator());
            l.Add(Op(uno ? "Cambiar nombre" : "Cambiar " + s.Count + " nombres...", "\uE8AC", "F2", CambiarNombre, uno || activa.Escribible)); l.Add(Op("Eliminar (a la papelera)", "\uE74D", "Supr", Eliminar)); l.Add(new Separator());
            l.Add(Op("Mostrar en el Explorador de Windows", "\uE8A7", "", () => Process.Start("explorer.exe", "/select,\"" + f.E.Ruta + "\""), uno)); l.Add(Op("Propiedades", "\uE946", "Alt+Entrar", Propiedades, uno)); Abrir(null, l.ToArray());
        }
        void MenuComprimido(List<Fila> s)
        {
            string i, z = Comprimido.Dentro(activa.Carpeta, out i); var l = new List<Control>();
            if (s.Count == 1) { l.Add(Op("Abrir", "\uE8E5", "Entrar", () => activa.Abrir(s[0]))); l.Add(Op("Vista previa", "\uE890", "Espacio", VistaPrevia)); l.Add(new Separator()); }
            if (s.Count > 0) { l.Add(Op("Extraer la selección junto al comprimido", "\uE8B7", "", () => ExtraerElegidos(Path.GetDirectoryName(z)))); if (segunda != null) l.Add(Op("Extraer al otro panel", "\uE8C8", "F6", AlOtro)); }
            l.Add(Op("Extraer todo en una carpeta junto al comprimido", "\uE8B7", "", () => ExtraerTodo(z))); Abrir(null, l.ToArray());
        }
        void EnWindows() { if (activa.Dentro) return; Process.Start("explorer.exe", "\"" + activa.Carpeta + "\""); }
        void Propiedades() { if (activa.Dentro) return; var s = activa.Rutas(); if (s.Length == 1) Win.SHObjectProperties(Mango, 2, s[0], null); }

        void Teclas(object o, KeyEventArgs e)
        {
            var k = e.Key == Key.System ? e.SystemKey : e.Key; var m = Keyboard.Modifiers; bool c = m == ModifierKeys.Control, alt = m == ModifierKeys.Alt, n = m == ModifierKeys.None, texto = e.OriginalSource is TextBox; Action a = null;
            if (c && k == Key.T) a = () => Pestana(principal.Carpeta); else if (c && k == Key.W) a = () => CerrarPestana(principal); else if (c && k == Key.Tab) a = () => Mostrar(pestanas[(pestanas.IndexOf(principal) + 1) % pestanas.Count]);
            else if (alt && k == Key.Left) a = () => activa.Volver(activa.Atras, activa.Adelante); else if (alt && k == Key.Right) a = () => activa.Volver(activa.Adelante, activa.Atras); else if (alt && k == Key.Up) a = activa.Subir;
            else if (n && k == Key.F5) a = () => activa.Actualizar(); else if ((c && k == Key.F) || (n && k == Key.F3)) a = () => N<TextBox>("Busqueda").Focus(); else if ((c && k == Key.L) || (alt && k == Key.D)) a = EditarRuta;
            else if (!texto)
            {
                if (c && k == Key.C) a = () => AlPortapapeles(false); else if (c && k == Key.X) a = () => AlPortapapeles(true); else if (c && k == Key.V) a = Pegar; else if (c && k == Key.E) a = activa.Lv.SelectAll;
                else if (n && k == Key.Space && !e.IsRepeat && activa.Lv.SelectedItem != null) a = VistaPrevia; else if (n && k == Key.F2) a = CambiarNombre; else if (n && k == Key.Delete) a = Eliminar; else if (n && k == Key.F6) a = AlOtro; else if (n && k == Key.Back) a = () => activa.Volver(activa.Atras, activa.Adelante);
                else if (alt && k == Key.Enter) a = Propiedades; else if (n && k == Key.Enter && activa.Lv.SelectedItems.Count == 1) a = () => activa.Abrir((Fila)activa.Lv.SelectedItem);
                else if (m == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.N) a = NuevaCarpeta;
            }
            if (a != null) { e.Handled = true; a(); }
        }

        // ---------- Acciones con archivos ----------
        void Porta(Action a) { try { a(); } catch (System.Runtime.InteropServices.ExternalException) { Dialogo("El portapapeles está ocupado por otro programa. Intenta de nuevo.", "Aceptar"); } }
        static DataObject Datos(string[] r, bool cortar) { var l = new StringCollection(); l.AddRange(r); var d = new DataObject(); d.SetFileDropList(l); d.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cortar ? 2 : 5))); return d; }
        void AlPortapapeles(bool cortar)
        {
            var r = activa.Rutas(); if (r.Length == 0) return; if (activa.Dentro) { N<TextBlock>("Estado").Text = "Dentro de un comprimido usa clic derecho › Extraer"; return; } var d = Datos(r, cortar);
            Porta(() => Clipboard.SetDataObject(d, true)); N<TextBlock>("Estado").Text = r.Length + (cortar ? " elemento(s) para mover: pega en la carpeta de destino" : " elemento(s) copiados al portapapeles");
        }
        bool HayPegar() { try { return Clipboard.ContainsFileDropList(); } catch (Exception) { return false; } }
        void Pegar() { IDataObject o = null; Porta(() => { if (Clipboard.ContainsFileDropList()) o = Clipboard.GetDataObject(); }); if (o != null) PegarDe(o, () => Porta(Clipboard.Clear)); }
        void PegarDe(IDataObject o, Action alMover)
        {
            string d = activa.Carpeta; if (!activa.Escribible) return; string[] a = null; bool mover = false;
            Porta(() => { a = o.GetData(DataFormats.FileDrop) as string[]; var s = o.GetData("Preferred DropEffect") as MemoryStream; mover = s != null && s.Length > 0 && (s.ToArray()[0] & 2) != 0; });
            if (a == null || a.Length == 0) return; bool misma = string.Equals((Path.GetDirectoryName(a[0]) ?? "").TrimEnd('\\'), d.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            if (mover) { if (!misma) Windows(Win.MOVER, a, d, alMover); } else if (misma) Windows(Win.COPIAR, a, d, null); else Copiar(a, d);
        }
        void Eliminar() { var r = activa.Rutas(); if (r.Length > 0 && !activa.Dentro) Windows(Win.ELIMINAR, r, null, null); }
        void Windows(uint f, string[] de, string a, Action fin)
        {
            var h = Mango; string error = null; var v = activa;
            var t = new Thread(() => { try { error = Win.Operar(h, f, de, a, false); } catch (Exception ex) { error = ex.Message; } W.Dispatcher.BeginInvoke(new Action(() => { v.Recargar(); if (error != null) Dialogo(error, "Aceptar"); else if (fin != null) fin(); })); });
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        void NuevaCarpeta()
        {
            if (!activa.Escribible) return; string n = Path.Combine(activa.Carpeta, "Nueva carpeta"), d = n; for (int i = 2; Directory.Exists(d) || File.Exists(d); i++) d = n + " (" + i + ")";
            try { Directory.CreateDirectory(d); activa.Recargar(d); } catch (Exception e) { Dialogo(e.Message, "Aceptar"); }
        }
        void Renombrar(Fila f, string n)
        {
            string d = Path.Combine(Path.GetDirectoryName(f.E.Ruta), n);
            if (n.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { Dialogo("El nombre no puede tener ninguno de estos caracteres:  \\ / : * ? \" < > |", "Aceptar"); return; }
            if (!string.Equals(n, f.Nombre, StringComparison.OrdinalIgnoreCase) && (File.Exists(d) || Directory.Exists(d))) { Dialogo("Ya existe un elemento con el nombre \"" + n + "\" en esta carpeta.", "Aceptar"); return; }
            if (!f.E.EsCarpeta && !string.Equals(Path.GetExtension(n), Path.GetExtension(f.Nombre), StringComparison.OrdinalIgnoreCase) && Dialogo("Si cambias la extensión, puede que el archivo no se pueda abrir. ¿Cambiarla igual?", "Cambiar", "Cancelar") != 0) return;
            Windows(Win.RENOMBRAR, new[] { f.E.Ruta }, d, null);
        }
        void AlOtro() { var r = activa.Rutas(); if (segunda == null || r.Length == 0) return; var o = activa == principal ? segunda : principal; string d = o.Carpeta; if (o.Dentro) { Dialogo("No se puede copiar dentro de un comprimido.", "Aceptar"); return; } if (activa.Dentro) { ExtraerElegidos(d); return; } if (Dialogo("¿Copiar " + r.Length + " elemento(s) a esta carpeta?\n\n" + d, "Copiar", "Cancelar") == 0) Copiar(r, d); }

        // ---------- Comprimidos ----------
        void ExtraerTodo(string z) { string n = Path.GetFileNameWithoutExtension(z); if (n.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4); Extraer(z, null, Comprimido.Libre(Path.Combine(Path.GetDirectoryName(z), n), true)); }
        void ExtraerElegidos(string destino) { string i, z = Comprimido.Dentro(activa.Carpeta, out i); if (z != null) Extraer(z, activa.Rutas().Select(x => x.Substring(z.Length + 1)).ToList(), destino); }
        void Extraer(string z, List<string> elegidos, string destino)
        {
            Tarea("Extrayendo " + Path.GetFileName(z) + " en " + destino + " ...", ct =>
            {
                var x = Comprimido.Extraer(z, elegidos, destino, ct);
                if (x.Pendientes.Count > 0) { Directory.CreateDirectory(Registros); x.Registro = Path.Combine(Registros, "extraer " + DateTime.Now.ToString("yyyy-MM-dd HHmmss-fff") + ".log"); File.WriteAllLines(x.Registro, x.Pendientes, Encoding.UTF8); }
                return x;
            }, " archivos extraídos", "Extracción cancelada. ", " NO se extrajeron:", "No se extrajo. ");
        }
        // Saca un archivo a una carpeta temporal para abrirlo o verlo. Se borra al cerrar la ventana.
        readonly string temporal = Path.Combine(Path.GetTempPath(), "Explorador local", Guid.NewGuid().ToString("N")); readonly Dictionary<string, string> sacados = new Dictionary<string, string>();
        void Sacar(Entrada e, Action<string> listo, Action<string> falla = null)
        {
            string ya; string i, z = Comprimido.Dentro(e.Ruta, out i); if (z == null) return; string clave = e.Ruta + "|" + File.GetLastWriteTimeUtc(z).Ticks; if (sacados.TryGetValue(clave, out ya) && File.Exists(ya)) { listo(ya); return; }
            string d = Path.Combine(temporal, sacados.Count.ToString()); sacados[clave] = Path.Combine(d, e.Nombre); if (falla == null) falla = m => Dialogo("No se pudo abrir. " + m, "Aceptar");
            Task.Run(() => { var x = Comprimido.Extraer(z, new[] { i }, d, CancellationToken.None); if (x.Correctos == 0) throw new IOException(x.Pendientes.FirstOrDefault() ?? "No está en el comprimido."); File.SetAttributes(sacados[clave], FileAttributes.ReadOnly); }).ContinueWith(r => { if (r.IsFaulted) { sacados.Remove(clave); falla(r.Exception.GetBaseException().Message); } else listo(sacados[clave]); }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        void BorrarTemporal() { try { if (!Directory.Exists(temporal)) return; foreach (string f in Directory.GetFiles(temporal, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(temporal, true); } catch (Exception) { } }   // si algo sigue abierto, queda en la carpeta temporal de Windows

        // ---------- Vista previa ----------
        void VistaPrevia()
        {
            if (previa != null) { previa.W.Close(); return; } var f = activa.Lv.SelectedItem as Fila; if (f == null) return;
            previa = new Previa(W, d => { var l = activa.Lv; int n = Math.Max(0, Math.Min(l.Items.Count - 1, l.SelectedIndex + d)); if (n != l.SelectedIndex) { l.SelectedIndex = n; l.ScrollIntoView(l.SelectedItem); } }, () => { var s = activa.Lv.SelectedItem as Fila; if (s != null) activa.Abrir(s); });
            previa.W.Closed += (s, e) => { previa = null; W.Activate(); activa.Lv.Focus(); }; previa.W.Show(); VerPrevia(f.E);
        }
        void VerPrevia(Entrada e)
        {
            var p = previa; p.Ver(e); if (!e.Virtual || e.EsCarpeta) return; if (e.Tamano > 209715200) { p.Nota("Es muy grande para verlo sin extraerlo."); return; }
            Sacar(e, x => { if (previa == p && p.Actual == e) p.Ver(Nucleo.De(x)); }, m => { if (previa == p && p.Actual == e) p.Nota("No se pudo mostrar. " + m); });
        }

        void Copiar(string[] de, string d) { Tarea("Copiando " + de.Length + " elemento(s) a " + d + " ...", ct => Reemplazo.Copiar(de, d, Registros, ct, rep => (bool)W.Dispatcher.Invoke(new Func<bool>(() => { var x = new DialogoRepetidos(W, rep, d); x.W.ShowDialog(); return x.Seguir; }))), " archivos copiados y comprobados", "Copia cancelada. ", " NO quedaron iguales al original: faltan, están incompletos o no se pudieron reemplazar:", "No se copió. "); }
        void Tarea(string texto, Func<CancellationToken, ResultadoCopia> hacer, string hecho, string cancelada, string faltan, string nada)
        {
            if (copia != null) { Dialogo("Ya hay una copia o extracción en curso.", "Aceptar"); return; }
            copia = new CancellationTokenSource(); var ct = copia.Token; N<TextBlock>("Estado").Text = texto; N<Button>("Cancelar").Visibility = N<ProgressBar>("Avance").Visibility = Visibility.Visible; var reloj = Stopwatch.StartNew();
            Task.Run(() => hacer(ct)).ContinueWith(r =>
            {
                copia = null; N<Button>("Cancelar").Visibility = N<ProgressBar>("Avance").Visibility = Visibility.Collapsed; principal.Recargar(); if (segunda != null) segunda.Recargar();
                if (r.IsFaulted) { Dialogo(nada + r.Exception.GetBaseException().Message, "Aceptar"); return; }
                var x = r.Result; if (x.Anulado) { N<TextBlock>("Estado").Text = "No se copió nada"; return; } string extra = string.Join(", ", new[] { x.Reemplazados > 0 ? x.Reemplazados.ToString("N0") + (x.Reemplazados == 1 ? " reemplazado" : " reemplazados") : null, x.Omitidos > 0 ? x.Omitidos.ToString("N0") + (x.Omitidos == 1 ? " omitido" : " omitidos") : null }.Where(t => t != null)); string m = x.Correctos.ToString("N0") + hecho + (extra == "" ? "" : " (" + extra + ")") + " en " + (reloj.Elapsed - x.Pausa).TotalSeconds.ToString("N1") + " s"; N<TextBlock>("Estado").Text = m;
                if (!x.Cancelado && x.Pendientes.Count == 0 && !x.ErrorRobocopy) { principal.Mensaje = ""; return; }
                if (Dialogo((x.Cancelado ? cancelada : "") + m + "." + (x.Pendientes.Count > 0 ? "\n\n" + x.Pendientes.Count.ToString("N0") + faltan + "\n\n" + string.Join("\n", x.Pendientes.Take(6).Select(Path.GetFileName)) + (x.Pendientes.Count > 6 ? "\n..." : "") : x.ErrorRobocopy ? "\n\nLa copia informó errores." : ""), x.Registro == null ? new[] { "Aceptar" } : new[] { "Aceptar", "Ver lista completa" }) == 1) Process.Start("notepad.exe", "\"" + x.Registro + "\"");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ---------- Cambiar nombres ----------
        void CambiarNombre()
        {
            int n = activa.Lv.SelectedItems.Count; if (n == 1) { activa.Editar(); return; } if (n == 0 || !activa.Escribible) return;
            var elegidas = new HashSet<Fila>(activa.Elegidas()); var f = activa.Lv.Items.Cast<Fila>().Where(elegidas.Contains).ToList(); string c = activa.Carpeta; var antes = f.Select(x => x.Nombre).ToList();   // se numera en el orden en que se ven
            try { var d = new DialogoNombres(W, antes, f.Select(x => x.E.EsCarpeta).ToList(), Directory.EnumerateFileSystemEntries(c).Select(Path.GetFileName)); d.W.ShowDialog(); if (d.Cambio != null) AplicarNombres(c, antes, d.Cambio); } catch (Exception e) { Dialogo(e.Message, "Aceptar"); }
        }
        void AplicarNombres(string c, List<string> antes, List<string> nuevos)
        {
            var v = activa; N<TextBlock>("Estado").Text = "Cambiando nombres..."; string reg = Path.Combine(Registros, "nombres " + DateTime.Now.ToString("yyyy-MM-dd HHmmss-fff") + ".txt");
            Task.Run(() => Nombres.Aplicar(c, antes, nuevos, reg)).ContinueWith(r => { v.Recargar(); string e = r.IsFaulted ? r.Exception.GetBaseException().Message : r.Result; if (e != null) Dialogo(e, "Aceptar"); }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        void DeshacerNombres()
        {
            try
            {
                string u = Nombres.Ultimo(Registros); if (u == null) { Dialogo("No hay ningún cambio de nombres que deshacer.", "Aceptar"); return; } int n = 0;
                if (Dialogo("¿Devolver los nombres anteriores en esta carpeta?\n\n" + Nombres.CarpetaDe(u) + "\n\nCambio del " + Path.GetFileNameWithoutExtension(u).Substring(8, 10), "Devolver", "Cancelar") != 0) return;
                string e = Nombres.Deshacer(u, out n); activa.Recargar(); Dialogo(e ?? n + " nombres devueltos.", "Aceptar");
            }
            catch (Exception e) { Dialogo(e.Message, "Aceptar"); }
        }

        void OrdenarCarpeta()
        {
            string c = activa.Carpeta;
            try
            {
                var plan = Nucleo.PlanOrdenar(c); if (plan.Count == 0) { Dialogo("No hay archivos sueltos que ordenar aquí.", "Aceptar"); return; }
                string res = string.Join("\n", plan.GroupBy(m => Path.GetFileName(Path.GetDirectoryName(m.Destino))).Select(g => g.Key + ":  " + g.Count() + "   (" + string.Join(", ", g.Take(3).Select(m => Path.GetFileName(m.Origen))) + (g.Count() > 3 ? "..." : "") + ")"));
                if (Dialogo("Se moverán " + plan.Count + " archivos sueltos de\n" + c + "\na estas subcarpetas:\n\n" + res + "\n\nSe puede deshacer. No lo uses en carpetas de proyecto: mover un DWG puede romper sus referencias externas.", "Mover", "Cancelar") != 0) return;
                var fallas = new List<string>(); int n = Nucleo.Mover(plan, Path.Combine(Registros, "orden " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + ".txt"), fallas); activa.Recargar(); Informe(n + " archivos ordenados.", fallas);
            }
            catch (Exception e) { Dialogo(e.Message, "Aceptar"); }
        }
        void DeshacerOrden()
        {
            try
            {
                string u = Directory.Exists(Registros) ? Directory.GetFiles(Registros, "orden *.txt").Where(x => x.EndsWith(".txt")).OrderBy(x => x).LastOrDefault() : null; if (u == null) { Dialogo("No hay ningún orden que deshacer.", "Aceptar"); return; }
                if (Dialogo("¿Devolver los archivos a su lugar original?\n\n" + Path.GetFileNameWithoutExtension(u), "Devolver", "Cancelar") != 0) return; var fallas = new List<string>(); int n = Nucleo.Deshacer(u, fallas); activa.Recargar(); Informe(n + " archivos devueltos.", fallas);
            }
            catch (Exception e) { Dialogo(e.Message, "Aceptar"); }
        }
        void Informe(string t, List<string> f) { Dialogo(t + (f.Count > 0 ? "\n\nNo se pudieron mover " + f.Count + ":\n" + string.Join("\n", f.Take(8)) : ""), "Aceptar"); }

        // Aviso con el mismo aspecto de la ventana. Devuelve el numero del boton; cerrar o Escape equivale al ultimo.
        int Dialogo(string texto, params string[] botones)
        {
            int r = botones.Length - 1; var p = new StackPanel { Margin = new Thickness(24, 22, 24, 18) }; p.Children.Add(new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap }); var b = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) }; p.Children.Add(b);
            var d = new Window { Owner = W.IsVisible ? W : null, Title = "Explorador local", WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Background = B("Menu"), Foreground = B("Texto"), FontFamily = W.FontFamily, FontSize = 13, Content = p };
            for (int i = 0; i < botones.Length; i++) { int k = i; var x = new Button { Style = (Style)W.FindResource(typeof(Button)), Content = botones[i], Background = B("Encima"), MinWidth = 100, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 7, 14, 7), Focusable = true, IsDefault = i == 0, IsCancel = i == botones.Length - 1 }; x.Click += (s, e) => { r = k; d.Close(); }; b.Children.Add(x); }
            d.SourceInitialized += (s, e) => { int v = B("Texto").ToString() == "#FFFFFFFF" ? 1 : 0; Win.DwmSetWindowAttribute(new WindowInteropHelper(d).Handle, 20, ref v, 4); }; d.ShowDialog(); return r;
        }

        [STAThread]
        static void Main(string[] a)
        {
            var app = new Application(); Tema(); app.DispatcherUnhandledException += (s, e) => { MessageBox.Show(e.Exception.Message, "Explorador local: error"); e.Handled = true; };
            app.Run(new Ventana(a.Length > 0 && Directory.Exists(a[0]) ? a[0] : null).W); Salir();
        }
        // Algunos controladores de video (AMD) se caen al apagarse despues de que Windows dibuja un PDF. Aqui ya esta todo cerrado: se termina sin pasar por ellos.
        public static volatile bool UsoPdf;
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr p, uint codigo);
        public static void Salir() { if (UsoPdf) TerminateProcess(GetCurrentProcess(), 0); }
    }
}

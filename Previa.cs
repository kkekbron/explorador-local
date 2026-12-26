// Explorador local - vista previa con la barra espaciadora: imagenes, PDF, texto, video y miniaturas. No descarga archivos de la nube.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace ExploradorLocal
{
    public class Previa
    {
        public readonly Window W; public Entrada Actual; public string Muestra = "";   // Muestra: que se esta viendo (para las pruebas)
        readonly TextBlock titulo, datos; readonly Border zona; MediaElement medio; CancellationTokenSource cts = new CancellationTokenSource();
        readonly Action<int> mover;
        static readonly HashSet<string> Imagenes = Juego("jpg jpeg jpe png bmp gif tif tiff ico webp heic jxr wdp"), Videos = Juego("mp4 mov m4v avi wmv mkv mp3 wav m4a wma"),
            Textos = Juego("txt csv log md json xml xaml ini cfg conf config yml yaml toml bat cmd ps1 psm1 py cs js ts html htm css sql lsp scr dcl pgn xyz pts prj cpg asc kml gpx geojson srt reg inf tex rtf vb cpp c h java go rs sh");
        static HashSet<string> Juego(string s) { return new HashSet<string>(s.Split(' ').Select(x => "." + x), StringComparer.OrdinalIgnoreCase); }
        static Brush B(string n) { return (Brush)Application.Current.Resources[n]; }

        public Previa(Window duena, Action<int> mover, Action abrir)
        {
            this.mover = mover;
            titulo = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            datos = new TextBlock { Foreground = B("Suave"), Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            zona = new Border { Background = B("Hoja") }; var p = new DockPanel();
            var barra = new DockPanel { Margin = new Thickness(16, 10, 16, 10), Background = Brushes.Transparent }; DockPanel.SetDock(datos, Dock.Right); barra.Children.Add(datos); barra.Children.Add(titulo); DockPanel.SetDock(barra, Dock.Top); p.Children.Add(barra);
            var pie = new TextBlock { Text = "Espacio o Esc: cerrar     Flechas: anterior y siguiente     Entrar: abrir", Foreground = B("Suave"), FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 8) }; DockPanel.SetDock(pie, Dock.Bottom); p.Children.Add(pie); p.Children.Add(zona);
            W = new Window { Owner = duena.IsVisible ? duena : null, Title = "Vista previa", WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = B("Fondo"), Foreground = B("Texto"), FontFamily = duena.FontFamily, FontSize = 13, Width = Math.Max(560, duena.ActualWidth * 0.82), Height = Math.Max(400, duena.ActualHeight * 0.88), Content = new Border { BorderBrush = B("Linea"), BorderThickness = new Thickness(1), Child = p } };
            foreach (var k in new[] { typeof(System.Windows.Controls.Primitives.ScrollBar) }) W.Resources[k] = duena.FindResource(k);
            barra.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) abrir(); else if (e.ButtonState == MouseButtonState.Pressed) W.DragMove(); };
            W.SourceInitialized += (s, e) => { int v = 2; Win.DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(W).Handle, 33, ref v, 4); };
            W.Closed += (s, e) => Limpiar();
            W.PreviewKeyDown += (s, e) =>
            {
                var k = e.Key; if (Keyboard.Modifiers != ModifierKeys.None) return; e.Handled = true;
                if ((k == Key.Space && !e.IsRepeat) || k == Key.Escape) W.Close(); else if (k == Key.Left || k == Key.Up) mover(-1); else if (k == Key.Right || k == Key.Down) mover(1); else if (k == Key.Enter) { W.Close(); abrir(); } else if (k != Key.Space) e.Handled = false;
            };
        }

        void Limpiar() { cts.Cancel(); if (medio != null) { medio.Stop(); medio.Close(); medio = null; } zona.Child = null; }

        // "de" es lo que se ve en la lista; "e", el archivo que se lee (distinto si viene de un comprimido).
        public void Ver(Entrada e)
        {
            Limpiar(); cts = new CancellationTokenSource(); var ct = cts.Token; Actual = e; Muestra = ""; string x = Path.GetExtension(e.Nombre);
            titulo.Text = e.Nombre; datos.Text = e.EsCarpeta ? "Carpeta" : Win.Tipo(e) + "   " + Ventana.Tam(e.Tamano) + "   " + e.Fecha.ToString("dd-MM-yyyy HH:mm");
            if (e.EsCarpeta) { Miniatura(e, ct, null); if (!e.Virtual) Cargar(() => Nucleo.Listar(e.Ruta, Vista.Ocultos, ct), ct, l => datos.Text = "Carpeta   " + l.Count(y => y.EsCarpeta).ToString("N0") + " carpetas y " + l.Count(y => !y.EsCarpeta).ToString("N0") + " archivos", null); return; }
            if (e.Virtual) { Nota("Preparando..."); return; }
            if (Win.EnNube(e)) { Miniatura(e, ct, "Está en la nube: se ve la miniatura. Entrar lo descarga y lo abre."); return; }
            Action<string> falla = m => Miniatura(e, ct, m);
            if (Imagenes.Contains(x)) Cargar(() => Imagen(e.Ruta), ct, i => { if (i == null) { Miniatura(e, ct, "Es muy grande: se ve la miniatura."); return; } Muestra = "imagen " + i.PixelWidth + "x" + i.PixelHeight; zona.Child = new Image { Source = i, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(8) }; }, falla);
            else if (x.Equals(".pdf", StringComparison.OrdinalIgnoreCase)) Pdf(e, ct, falla);
            else if (Videos.Contains(x)) Video(e, ct);
            else if (Comprimido.Es(e.Nombre)) Cargar(() => string.Join("\n", Comprimido.Buscar(e.Ruta, "", "", ct).Select(y => (y.EsCarpeta ? "[carpeta]  " : Ventana.Tam(y.Tamano).PadLeft(9) + "  ") + y.Ruta.Substring(e.Ruta.Length + 1)).OrderBy(y => y.Length > 11 ? y.Substring(11) : y).Take(1000)), ct, t => Texto(t, "comprimido"), falla);
            else if (Textos.Contains(x)) Cargar(() => LeerTexto(e.Ruta), ct, t => Texto(t, "texto"), falla);
            else Miniatura(e, ct, null);
        }
        public void Nota(string t) { zona.Child = new TextBlock { Text = t, Foreground = B("Suave"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(30) }; Muestra = "nota " + t; }

        // Lee en otro hilo y muestra solo si todavia se esta viendo el mismo archivo.
        void Cargar<T>(Func<T> f, CancellationToken ct, Action<T> listo, Action<string> falla)
        {
            Task.Run(f).ContinueWith(r => { if (ct.IsCancellationRequested) { var nada = r.Exception; return; } if (r.IsFaulted || r.IsCanceled) { string m = r.Exception == null ? "" : r.Exception.GetBaseException().Message; if (falla != null) falla("No se pudo mostrar: " + m); return; } listo(r.Result); }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void Miniatura(Entrada e, CancellationToken ct, string nota)
        {
            var p = new DockPanel(); if (nota != null) { var t = new TextBlock { Text = nota, Foreground = B("Suave"), TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(20, 10, 20, 14) }; DockPanel.SetDock(t, Dock.Bottom); p.Children.Add(t); }
            var im = new Image { Source = Win.Icono(e), StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(16) }; p.Children.Add(im); zona.Child = p; Muestra = "miniatura"; if (!e.Virtual) Win.Pedir(e, 1024, () => !ct.IsCancellationRequested, i => { if (!ct.IsCancellationRequested) { im.Source = i; Muestra = "miniatura " + ((BitmapSource)i).PixelWidth + "x" + ((BitmapSource)i).PixelHeight; } });
        }

        static FileStream Leer(string r) { return new FileStream(r, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }

        // Reducida a lo que cabe en pantalla y girada segun la camara. null = demasiado grande (ortofotos).
        static BitmapSource Imagen(string ruta)
        {
            using (var s = Leer(ruta))
            {
                var c = BitmapFrame.Create(s, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None); int w = c.PixelWidth, h = c.PixelHeight; if ((long)w * h > 200000000L) return null;
                int giro = 1; try { var m = c.Metadata as BitmapMetadata; if (m != null) giro = Convert.ToInt32(m.GetQuery("System.Photo.Orientation") ?? 1); } catch (Exception) { }
                s.Position = 0; var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; b.StreamSource = s; if (w >= h && w > 2400) b.DecodePixelWidth = 2400; else if (h > w && h > 2400) b.DecodePixelHeight = 2400; b.EndInit(); b.Freeze();
                double g = giro == 3 ? 180 : giro == 6 ? 90 : giro == 8 ? 270 : 0; if (g == 0) return b;
                var r = new TransformedBitmap(b, new RotateTransform(g)); r.Freeze(); return r;
            }
        }

        static string LeerTexto(string ruta)
        {
            using (var s = Leer(ruta))
            {
                var b = new byte[Math.Min(s.Length, 300000)]; int n = 0, k; while (n < b.Length && (k = s.Read(b, n, b.Length - n)) > 0) n += k; string t;
                if (n >= 2 && b[0] == 0xFF && b[1] == 0xFE) t = Encoding.Unicode.GetString(b, 2, (n - 2) & ~1); else if (n >= 2 && b[0] == 0xFE && b[1] == 0xFF) t = Encoding.BigEndianUnicode.GetString(b, 2, (n - 2) & ~1);
                else { int i = n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0, f = n; if (s.Length > n) while (f > n - 4 && f > i && (b[f - 1] & 0x80) != 0) f--; try { t = new UTF8Encoding(false, true).GetString(b, i, f - i); } catch (DecoderFallbackException) { t = Encoding.Default.GetString(b, i, n - i); } }
                return t.Replace('\0', ' ') + (s.Length > n ? "\n\n[... se muestra solo el comienzo del archivo]" : "");
            }
        }
        void Texto(string t, string tipo) { zona.Child = new TextBox { Text = t, IsReadOnly = true, IsReadOnlyCaretVisible = false, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, Background = Brushes.Transparent, Foreground = B("Texto"), SelectionBrush = B("Acento"), BorderThickness = new Thickness(0), Padding = new Thickness(14), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto }; Muestra = tipo + " " + t.Length; }

        void Video(Entrada e, CancellationToken ct)
        {
            var m = new MediaElement { Source = new Uri(e.Ruta), LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform }; bool anda = true; medio = m; var g = new Grid { Background = Brushes.Transparent }; g.Children.Add(m); zona.Child = g; Muestra = "video";
            m.MediaOpened += (s, a) => { if (ct.IsCancellationRequested) return; Muestra = "video abierto"; if (m.NaturalDuration.HasTimeSpan) datos.Text += "   " + m.NaturalDuration.TimeSpan.ToString(@"hh\:mm\:ss") + "   (clic: pausa)"; if (!m.HasVideo) g.Children.Add(new TextBlock { Text = "\uE8D6", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 90, Foreground = B("Suave"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }); };
            m.MediaFailed += (s, a) => { if (ct.IsCancellationRequested) return; medio = null; Miniatura(e, ct, "Windows no puede reproducir este video aquí: se ve la miniatura."); };
            m.MediaEnded += (s, a) => { m.Position = TimeSpan.Zero; m.Pause(); anda = false; };
            g.MouseLeftButtonDown += (s, a) => { if (anda) m.Pause(); else m.Play(); anda = !anda; }; m.Play();
        }

        // ---------- PDF, con el lector de Windows ----------
        const int MaxPaginas = 15;
        void Pdf(Entrada e, CancellationToken ct, Action<string> falla)
        {
            var hojas = new StackPanel(); var sv = new ScrollViewer { Content = hojas, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true }; sv.PreviewKeyDown += (s, a) => { }; var d = W.Dispatcher;
            Task.Run(() => Paginas(e.Ruta, ct, (i, total, b) => d.BeginInvoke(new Action(() =>
            {
                if (ct.IsCancellationRequested) return; if (i == 0) { zona.Child = sv; sv.Focus(); datos.Text += "   " + total + (total == 1 ? " página" : " páginas"); }
                hojas.Children.Add(new Border { Background = Brushes.White, Margin = new Thickness(16, 8, 16, 8), HorizontalAlignment = HorizontalAlignment.Center, Child = new Image { Source = b, StretchDirection = StretchDirection.DownOnly, MaxHeight = total == 1 ? Math.Max(200, zona.ActualHeight - 24) : double.PositiveInfinity } }); Muestra = "pdf " + (i + 1) + "/" + total + " " + b.PixelWidth + "x" + b.PixelHeight;
                if (i + 1 == MaxPaginas && total > MaxPaginas) hojas.Children.Add(new TextBlock { Text = "Se muestran " + MaxPaginas + " de " + total + " páginas. Entrar abre el documento completo.", Foreground = B("Suave"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 16) });
            })))).ContinueWith(r => { var x = r.Exception; if (x != null && !ct.IsCancellationRequested) falla("No se pudo mostrar el PDF: " + (x.GetBaseException().HResult == unchecked((int)0x8007052B) ? "tiene contraseña." : x.GetBaseException().Message)); }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        static void Esperar(global::Windows.Foundation.IAsyncInfo a) { while (a.Status == global::Windows.Foundation.AsyncStatus.Started) Thread.Sleep(2); if (a.Status == global::Windows.Foundation.AsyncStatus.Error) throw a.ErrorCode; }
        static void Paginas(string ruta, CancellationToken ct, Action<int, int, BitmapSource> lista)
        {
            Ventana.UsoPdf = true; byte[] todo; using (var s = Leer(ruta)) { if (s.Length > 209715200) throw new IOException("es muy grande."); todo = new byte[s.Length]; int j = 0, k; while (j < todo.Length && (k = s.Read(todo, j, todo.Length - j)) > 0) j += k; }
            using (var s = new InMemoryRandomAccessStream()) using (var w = new DataWriter(s))
            {
                w.WriteBytes(todo); todo = null; Esperar(w.StoreAsync()); s.Seek(0); var carga = PdfDocument.LoadFromStreamAsync(s); Esperar(carga); var doc = carga.GetResults(); int n = (int)doc.PageCount;
                try
                {
                for (int i = 0; i < Math.Min(n, MaxPaginas) && !ct.IsCancellationRequested; i++)
                    using (var p = doc.GetPage((uint)i)) using (var m = new InMemoryRandomAccessStream())
                    {
                        Esperar(p.RenderToStreamAsync(m, new PdfPageRenderOptions { DestinationWidth = p.Size.Width > p.Size.Height ? 2000u : 1100u }));
                        var png = new byte[m.Size]; using (var l = new DataReader(m.GetInputStreamAt(0))) { Esperar(l.LoadAsync((uint)m.Size)); l.ReadBytes(png); }
                        var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(png); b.EndInit(); b.Freeze(); lista(i, n, b);
                    }
                }
                finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(doc); System.Runtime.InteropServices.Marshal.ReleaseComObject(carga); }
            }
        }
    }
}

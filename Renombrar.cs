// Explorador local - cambiar el nombre de muchos archivos a la vez, viendo antes el resultado. Se puede deshacer.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ExploradorLocal
{
    public static class Nombres
    {
        // patron: {nombre} es el nombre actual sin extension y {n} el numero. La extension no cambia.
        public static List<string> Nuevos(IList<string> nombres, IList<bool> esCarpeta, string patron, int inicio, int digitos, string buscar, string reemplazar)
        {
            var r = new List<string>(); if (string.IsNullOrEmpty(patron)) patron = "{nombre}";
            for (int i = 0; i < nombres.Count; i++)
            {
                string n = nombres[i], ext = esCarpeta[i] ? "" : Path.GetExtension(n), b = n.Substring(0, n.Length - ext.Length);
                if (!string.IsNullOrEmpty(buscar)) b = Cambiar(b, buscar, reemplazar ?? "");
                string num = ((long)inicio + i).ToString().PadLeft(digitos, '0'); var s = new StringBuilder();
                for (int k = 0; k < patron.Length;)   // una sola pasada: lo que traiga el nombre no se interpreta
                {
                    if (string.CompareOrdinal(patron, k, "{nombre}", 0, 8) == 0) { s.Append(b); k += 8; }
                    else if (string.CompareOrdinal(patron, k, "{n}", 0, 3) == 0) { s.Append(num); k += 3; }
                    else s.Append(patron[k++]);
                }
                r.Add(s.ToString().Trim() + ext);
            }
            return r;
        }
        static string Cambiar(string t, string buscar, string por)
        {
            var s = new StringBuilder(); int d = 0, i;
            while ((i = t.IndexOf(buscar, d, StringComparison.OrdinalIgnoreCase)) >= 0) { s.Append(t, d, i - d).Append(por); d = i + buscar.Length; }
            return s.Append(t, d, t.Length - d).ToString();
        }

        static readonly HashSet<string> Reservados = new HashSet<string>("CON PRN AUX NUL COM1 COM2 COM3 COM4 COM5 COM6 COM7 COM8 COM9 LPT1 LPT2 LPT3 LPT4 LPT5 LPT6 LPT7 LPT8 LPT9".Split(' '), StringComparer.OrdinalIgnoreCase);
        // "" = se puede usar. otros = nombres de la carpeta que no se van a cambiar.
        public static List<string> Errores(IList<string> actuales, IList<string> nuevos, IEnumerable<string> otros)
        {
            var veces = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); foreach (string n in nuevos) { int v; veces.TryGetValue(n, out v); veces[n] = v + 1; }
            var hay = new HashSet<string>(otros, StringComparer.OrdinalIgnoreCase); var malos = Path.GetInvalidFileNameChars();
            return nuevos.Select((n, i) =>
                n == "" || (n[0] == '.' && actuales[i][0] != '.' && n.IndexOf('.', 1) < 0) ? "Queda sin nombre" : n.IndexOfAny(malos) >= 0 ? "Tiene un carácter no permitido" : n.EndsWith(".") || n.EndsWith(" ") ? "No puede terminar en punto ni espacio" :
                Reservados.Contains(n.Split('.')[0].TrimEnd()) ? "Windows reserva ese nombre" : n.Length > 255 ? "Es demasiado largo" : veces[n] > 1 ? "Se repite" : hay.Contains(n) ? "Ya existe en la carpeta" : "").ToList();
        }

        // Pasa primero todo a nombres provisorios: asi se pueden intercambiar (A por B y B por A). Si algo falla, vuelve todo atras.
        // El registro se escribe antes de tocar nada. Devuelve null si resulto, o el error.
        public static string Aplicar(string carpeta, IList<string> actuales, IList<string> nuevos, string registro)
        {
            var p = Enumerable.Range(0, actuales.Count).Where(i => actuales[i] != nuevos[i]).ToList(); if (p.Count == 0) return null;
            string marca = "~cambio-" + Guid.NewGuid().ToString("N").Substring(0, 8) + "-"; Func<int, string> prov = i => marca + i;
            Directory.CreateDirectory(Path.GetDirectoryName(registro)); File.WriteAllLines(registro, new[] { carpeta }.Concat(p.Select(i => actuales[i] + "|" + prov(i) + "|" + nuevos[i])), Encoding.UTF8);
            var hechos = new List<KeyValuePair<string, string>>();
            try
            {
                foreach (int i in p) Mover(carpeta, actuales[i], prov(i), hechos);
                foreach (int i in p) Mover(carpeta, prov(i), nuevos[i], hechos);
                return null;
            }
            catch (Exception e)
            {
                var mal = new List<string>();
                for (int k = hechos.Count - 1; k >= 0; k--) try { Mover(carpeta, hechos[k].Value, hechos[k].Key, null); } catch (Exception) { mal.Add(hechos[k].Value + " (era " + hechos[k].Key + ")"); }
                if (mal.Count == 0) { try { File.Delete(registro); } catch (Exception) { } return e.Message + "\n\nNo se cambió ningún nombre."; }
                return e.Message + "\n\nNo se pudieron devolver " + mal.Count + " nombres. La lista completa está en:\n" + registro + "\n\n" + string.Join("\n", mal.Take(6));
            }
        }
        static void Mover(string c, string de, string a, List<KeyValuePair<string, string>> hechos)
        {
            string x = Path.Combine(c, de), y = Path.Combine(c, a); if (Directory.Exists(x)) Directory.Move(x, y); else File.Move(x, y);   // ninguno de los dos sobrescribe
            if (hechos != null) hechos.Add(new KeyValuePair<string, string>(de, a));
        }

        public static string Ultimo(string registros) { return Directory.Exists(registros) ? Directory.GetFiles(registros, "nombres *.txt").Where(x => x.EndsWith(".txt")).OrderBy(x => x).LastOrDefault() : null; }
        public static string CarpetaDe(string registro) { return File.ReadLines(registro, Encoding.UTF8).First(); }
        // Devuelve null si resulto, o el error. Al terminar, el registro queda marcado como usado.
        public static string Deshacer(string registro, out int cuantos)
        {
            var l = File.ReadAllLines(registro, Encoding.UTF8); cuantos = l.Length - 1; string c = l[0]; var p = l.Skip(1).Select(x => x.Split('|')).ToList();
            var faltan = p.Where(x => !File.Exists(Path.Combine(c, x[2])) && !Directory.Exists(Path.Combine(c, x[2]))).ToList(); if (faltan.Count > 0) return "Ya no están " + faltan.Count + " de los archivos, por ejemplo " + faltan[0][2] + ". No se cambió nada.";
            string t = registro + ".deshacer", e = Aplicar(c, p.Select(x => x[2]).ToList(), p.Select(x => x[0]).ToList(), t); if (e != null) return e;
            File.Delete(t); File.Move(registro, registro + ".deshecho"); return null;
        }
    }

    // Ventana para elegir los nombres. Cambio = lista de nombres nuevos, o null si se cancelo.
    public class DialogoNombres
    {
        public sealed class Linea { public string Antes { get; set; } public string Despues { get; set; } public string Problema { get; set; } }
        public readonly Window W; public List<string> Cambio; public readonly TextBox Patron, Inicio, Digitos, Buscar, Poner; public readonly Button Aceptar; public readonly TextBlock Resumen; readonly ListView lista = new ListView();
        readonly List<string> actuales; readonly List<bool> carpetas; readonly HashSet<string> otros; readonly bool planos; List<string> nuevos;
        static Brush B(string n) { return (Brush)Application.Current.Resources[n]; }

        public DialogoNombres(Window duena, List<string> actuales, List<bool> carpetas, IEnumerable<string> todos)
        {
            this.actuales = actuales; this.carpetas = carpetas; otros = new HashSet<string>(todos, StringComparer.OrdinalIgnoreCase); otros.ExceptWith(actuales); planos = actuales.Any(x => { string e = Path.GetExtension(x).ToLowerInvariant(); return e == ".dwg" || e == ".rvt" || e == ".dgn"; });
            Func<string, double, TextBox> caja = (t, w) => new TextBox { Text = t, Width = w, Padding = new Thickness(6, 5, 6, 5), Background = B("Campo"), Foreground = B("Texto"), CaretBrush = B("Texto"), BorderBrush = B("Linea"), VerticalAlignment = VerticalAlignment.Center };
            Patron = caja("{nombre}", 250); Inicio = caja("1", 56); Digitos = caja(Math.Max(3, actuales.Count.ToString().Length).ToString(), 40); Buscar = caja("", 190); Poner = caja("", 190);
            Func<string, UIElement> rot = t => new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 7, 0), Foreground = B("Suave") }; Func<StackPanel> fila = () => new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-12, 0, 0, 10) };
            Func<string, Action, Button> bot = (t, a) => { var b = new Button { Style = (Style)duena.FindResource(typeof(Button)), Content = t, Background = B("Encima"), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0), Focusable = true }; b.Click += (s, e) => a(); return b; };
            var f1 = fila(); f1.Children.Add(rot("Nombre nuevo")); f1.Children.Add(Patron); f1.Children.Add(bot("+ Nombre actual", () => Insertar("{nombre}"))); f1.Children.Add(bot("+ Número", () => Insertar("{n}")));
            var f2 = fila(); f2.Children.Add(rot("Empezar en")); f2.Children.Add(Inicio); f2.Children.Add(rot("Cifras")); f2.Children.Add(Digitos); f2.Children.Add(rot("Cambiar")); f2.Children.Add(Buscar); f2.Children.Add(rot("por")); f2.Children.Add(Poner);
            Resumen = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = B("Suave") }; Aceptar = bot("Cambiar nombres", () => { Cambio = nuevos; W.Close(); }); Aceptar.IsDefault = true; var cancelar = bot("Cancelar", () => W.Close()); cancelar.IsCancel = true;
            var pie = new DockPanel { Margin = new Thickness(0, 14, 0, 0) }; var bs = new StackPanel { Orientation = Orientation.Horizontal }; bs.Children.Add(Aceptar); bs.Children.Add(cancelar); DockPanel.SetDock(bs, Dock.Right); pie.Children.Add(bs); pie.Children.Add(Resumen);

            var gv = new GridView(); string[] tit = { "Nombre actual", "Nombre nuevo", "Problema" }, cam = { "Antes", "Despues", "Problema" }; double[] an = { 290, 290, 190 };
            for (int i = 0; i < 3; i++) { var t = new FrameworkElementFactory(typeof(TextBlock)); t.SetBinding(TextBlock.TextProperty, new Binding(cam[i])); t.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis); t.SetValue(TextBlock.ForegroundProperty, i == 0 ? B("Suave") : i == 1 ? B("Texto") : Brushes.IndianRed); gv.Columns.Add(new GridViewColumn { Header = tit[i], Width = an[i], CellTemplate = new DataTemplate { VisualTree = t } }); }
            lista.View = gv; lista.Background = B("Hoja"); lista.BorderBrush = B("Linea"); lista.ItemContainerStyle = (Style)duena.FindResource("EstiloDetalle"); lista.Focusable = false;
            var p = new DockPanel { Margin = new Thickness(22) }; DockPanel.SetDock(f1, Dock.Top); DockPanel.SetDock(f2, Dock.Top); DockPanel.SetDock(pie, Dock.Bottom); p.Children.Add(f1); p.Children.Add(f2); p.Children.Add(pie); p.Children.Add(lista);
            W = new Window { Owner = duena.IsVisible ? duena : null, Title = "Cambiar " + actuales.Count + " nombres", Width = 860, Height = 560, MinWidth = 700, MinHeight = 380, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = B("Menu"), Foreground = B("Texto"), FontFamily = duena.FontFamily, FontSize = 13, Content = p };
            foreach (var k in new[] { typeof(System.Windows.Controls.Primitives.ScrollBar), typeof(GridViewColumnHeader) }) W.Resources[k] = duena.FindResource(k);
            W.SourceInitialized += (s, e) => { int v = B("Texto").ToString() == "#FFFFFFFF" ? 1 : 0; Win.DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(W).Handle, 20, ref v, 4); };
            foreach (var t in new[] { Patron, Inicio, Digitos, Buscar, Poner }) t.TextChanged += (s, e) => Calcular();
            W.Loaded += (s, e) => { Patron.Focus(); Patron.SelectAll(); }; Calcular();
        }
        void Insertar(string t) { int i = Patron.SelectionStart; Patron.SelectedText = t; Patron.Select(i + t.Length, 0); Patron.Focus(); }

        void Calcular()
        {
            int ini, dig; bool num = int.TryParse(Inicio.Text.Trim(), out ini) & int.TryParse(Digitos.Text.Trim(), out dig) && ini >= 0 && dig >= 1 && dig <= 9;
            if (!num) { Resumen.Text = "\"Empezar en\" debe ser un número, y \"Cifras\", de 1 a 9."; Aceptar.IsEnabled = false; return; }
            nuevos = Nombres.Nuevos(actuales, carpetas, Patron.Text, ini, dig, Buscar.Text, Poner.Text); var er = Nombres.Errores(actuales, nuevos, otros);
            for (int i = 0; i < er.Count; i++) if (nuevos[i] == actuales[i]) er[i] = er[i] == "Se repite" ? er[i] : "";   // lo que no cambia no tiene problema
            lista.ItemsSource = actuales.Select((a, i) => new Linea { Antes = a, Despues = nuevos[i], Problema = er[i] }).ToList(); int mal = er.Count(x => x != ""), cambian = actuales.Where((a, i) => a != nuevos[i]).Count();
            Resumen.Text = mal > 0 ? mal + (mal == 1 ? " nombre tiene un problema" : " nombres tienen un problema") : cambian == 0 ? "Ningún nombre cambia todavía" : "Cambian " + cambian + " de " + actuales.Count + ". Se puede deshacer." + (planos ? " Ojo: cambiar el nombre de un plano puede romper sus referencias externas." : ""); Resumen.Foreground = mal > 0 ? Brushes.IndianRed : B("Suave"); Aceptar.IsEnabled = mal == 0 && cambian > 0;
        }
    }
}

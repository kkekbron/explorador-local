// Explorador local - ver y extraer ZIP, RAR, 7z y TAR con el lector que trae Windows 11 (archiveint.dll). No los modifica.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ExploradorLocal
{
    public static class Comprimido
    {
        const string DLL = "archiveint.dll"; const CallingConvention C = CallingConvention.Cdecl; const DllImportSearchPath S32 = DllImportSearchPath.System32;   // solo el de Windows
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern IntPtr archive_read_new();
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern int archive_read_support_filter_all(IntPtr a);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern int archive_read_support_format_all(IntPtr a);
        [DllImport(DLL, CallingConvention = C, CharSet = CharSet.Ansi), DefaultDllImportSearchPaths(S32)] static extern int archive_read_set_options(IntPtr a, string o);
        [DllImport(DLL, CallingConvention = C, CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(S32)] static extern int archive_read_open_filename_w(IntPtr a, string f, IntPtr bloque);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern int archive_read_next_header(IntPtr a, out IntPtr e);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern IntPtr archive_read_data(IntPtr a, byte[] b, IntPtr n);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern int archive_read_free(IntPtr a);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern IntPtr archive_error_string(IntPtr a);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern IntPtr archive_entry_pathname_w(IntPtr e);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern IntPtr archive_entry_pathname(IntPtr e);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern IntPtr archive_entry_hardlink_w(IntPtr e);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern long archive_entry_size(IntPtr e);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern long archive_entry_mtime(IntPtr e);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern int archive_entry_size_is_set(IntPtr e);
        [DllImport(DLL, CallingConvention = C), DefaultDllImportSearchPaths(S32)] static extern int archive_entry_filetype(IntPtr e);

        // ---------- Rutas ----------
        static readonly string[] Tipos = { ".zip", ".rar", ".7z", ".tar", ".tgz", ".tar.gz", ".tar.xz", ".tar.bz2" };
        // Los RAR partidos (parte1, parte2...) se dejan para su propio programa.
        static readonly System.Text.RegularExpressions.Regex Parte = new System.Text.RegularExpressions.Regex(@"\.part\d+\.rar$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        public static bool Es(string nombre) { return !Parte.IsMatch(nombre) && Tipos.Any(t => nombre.EndsWith(t, StringComparison.OrdinalIgnoreCase)); }

        // Si la ruta esta dentro de un comprimido devuelve el comprimido; "interior" es lo que sigue ("" en la raiz).
        public static string Dentro(string ruta, out string interior)
        {
            interior = ""; if (!Tipos.Any(t => ruta.IndexOf(t, StringComparison.OrdinalIgnoreCase) > 0)) return null;
            string[] p = ruta.Split('\\'); string x = p[0];
            for (int i = 1; i < p.Length; i++) { x += "\\" + p[i]; if (Es(p[i]) && File.Exists(x)) { interior = string.Join("\\", p.Skip(i + 1)); return x; } }
            return null;
        }

        // Nombre seguro: nada puede salir de la carpeta de destino. null = no se acepta.
        static readonly char[] Malos = Path.GetInvalidFileNameChars();
        public static string Limpiar(string n)
        {
            var r = new List<string>();
            foreach (string x in n.Split('/', '\\'))
            {
                if (x == "" || x == ".") continue; if (x == "..") return null;
                string y = new string(x.Select(c => Malos.Contains(c) ? '_' : c).ToArray()); if (y.EndsWith(".") || y.EndsWith(" ")) y = y.Substring(0, y.Length - 1) + "_";
                string b = y.Split('.')[0].TrimEnd().ToUpperInvariant(); if (b == "CON" || b == "PRN" || b == "AUX" || b == "NUL" || (b.Length == 4 && (b.StartsWith("COM") || b.StartsWith("LPT")) && char.IsDigit(b[3]))) y = "_" + y;
                r.Add(y);
            }
            return r.Count == 0 ? null : string.Join("\\", r);
        }

        // ---------- Leer ----------
        static string Error(IntPtr a) { IntPtr p = archive_error_string(a); return p == IntPtr.Zero ? "error desconocido" : Marshal.PtrToStringAnsi(p); }
        static string Aviso(string t)
        {
            string m = t.ToLowerInvariant();
            return m.Contains("encrypt") || m.Contains("passphrase") || m.Contains("password") ? "tiene contraseña" : m.Contains("multi") || m.Contains("volume") ? "está partido en varios archivos" : "está dañado o usa un formato no compatible (" + t + ")";
        }
        // Recorre el comprimido. "ver" recibe el numero, el nombre original y la entrada; devuelve false para terminar.
        static void Recorrer(string archivo, CancellationToken ct, Func<int, string, IntPtr, IntPtr, bool> ver)
        {
            if (Parte.IsMatch(archivo)) throw new IOException("El archivo está partido en varias partes: ábrelo con su programa."); IntPtr a;
            try { a = archive_read_new(); } catch (DllNotFoundException) { throw new IOException("Este Windows no trae el lector de comprimidos (se necesita Windows 11 actualizado)."); }
            try
            {
                archive_read_support_filter_all(a); archive_read_support_format_all(a); archive_read_set_options(a, "hdrcharset=CP850");   // nombres antiguos sin Unicode
                if (archive_read_open_filename_w(a, archivo, new IntPtr(1 << 18)) < -20) throw new IOException("No se pudo abrir: el archivo " + Aviso(Error(a)) + ".");
                for (int i = 0; ; i++)
                {
                    ct.ThrowIfCancellationRequested(); IntPtr e; int r = archive_read_next_header(a, out e); if (r == 1) return;
                    if (r < -20) throw new IOException("No se pudo leer completo: el archivo " + Aviso(Error(a)) + ".");
                    IntPtr n = archive_entry_pathname_w(e); string nombre = n != IntPtr.Zero ? Marshal.PtrToStringUni(n) : Marshal.PtrToStringAnsi(archive_entry_pathname(e));
                    if (!ver(i, nombre ?? "", a, e)) return;
                }
            }
            finally { archive_read_free(a); }
        }

        sealed class Item { public string Interior; public long Tamano; public DateTime Fecha; public bool EsCarpeta; }
        sealed class Contenido { public string Clave; public Dictionary<string, List<Item>> Hijos = new Dictionary<string, List<Item>>(StringComparer.OrdinalIgnoreCase); }
        static readonly List<Contenido> recientes = new List<Contenido>();

        static Contenido Leer(string archivo, CancellationToken ct)
        {
            var f = new FileInfo(archivo); string clave = f.FullName.ToUpperInvariant() + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks;
            lock (recientes) { var v = recientes.Find(x => x.Clave == clave); if (v != null) return v; }
            var c = new Contenido { Clave = clave }; var vistos = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase); c.Hijos[""] = new List<Item>();
            Func<string, DateTime, Item> carpeta = null;
            carpeta = (r, d) =>
            {
                Item x; if (vistos.TryGetValue(r, out x)) return x; string p = Path.GetDirectoryName(r) ?? ""; if (p != "") carpeta(p, d);
                x = new Item { Interior = r, EsCarpeta = true, Fecha = d }; vistos[r] = x; if (!c.Hijos.ContainsKey(p)) c.Hijos[p] = new List<Item>(); c.Hijos[p].Add(x); if (!c.Hijos.ContainsKey(r)) c.Hijos[r] = new List<Item>(); return x;
            };
            Recorrer(archivo, ct, (i, n, a, e) =>
            {
                string r = Limpiar(n); if (r == null) return true; int t = archive_entry_filetype(e); long s = archive_entry_mtime(e); var d = s <= 0 || s > 32503680000L ? f.LastWriteTime : new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(s).ToLocalTime();
                if (t == 0x4000) { var k = carpeta(r, d); if (k.EsCarpeta) k.Fecha = d; return true; }
                if (t != 0x8000 || vistos.ContainsKey(r)) return true;   // enlaces y repetidos no se muestran
                string p = Path.GetDirectoryName(r) ?? ""; if (p != "") carpeta(p, d); if (!c.Hijos.ContainsKey(p)) return true; var x = new Item { Interior = r, Tamano = archive_entry_size(e), Fecha = d }; vistos[r] = x; c.Hijos[p].Add(x); return true;
            });
            lock (recientes) { recientes.Add(c); if (recientes.Count > 4) recientes.RemoveAt(0); }
            return c;
        }
        static Entrada Crear(string archivo, Item x) { return new Entrada { Ruta = archivo + "\\" + x.Interior, Nombre = Path.GetFileName(x.Interior), EsCarpeta = x.EsCarpeta, Tamano = x.Tamano, Fecha = x.Fecha, Virtual = true }; }

        public static List<Entrada> Listar(string archivo, string interior, CancellationToken ct)
        {
            List<Item> l; if (!Leer(archivo, ct).Hijos.TryGetValue(interior, out l)) throw new DirectoryNotFoundException("No existe esa carpeta dentro del comprimido.");
            return l.Select(x => Crear(archivo, x)).ToList();
        }
        public static List<Entrada> Buscar(string archivo, string interior, string texto, CancellationToken ct)
        {
            string p = interior == "" ? "" : interior + "\\";
            return Leer(archivo, ct).Hijos.Values.SelectMany(x => x).Where(x => x.Interior.StartsWith(p, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(x.Interior).IndexOf(texto, StringComparison.CurrentCultureIgnoreCase) >= 0).Take(Nucleo.MaxResultados).Select(x => Crear(archivo, x)).ToList();
        }

        // ---------- Extraer ----------
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string n, uint acceso, uint compartir, IntPtr s, uint crear, uint op, IntPtr t);
        static byte[] Origen(string archivo)
        {
            using (var h = CreateFileW(archivo + ":Zone.Identifier", 0x80000000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero)) { if (h.IsInvalid) return null; using (var f = new FileStream(h, FileAccess.Read)) { var b = new byte[Math.Min(f.Length, 65536)]; return f.Read(b, 0, b.Length) == b.Length ? b : null; } }
        }
        static void Marcar(string f, byte[] zona) { using (var h = CreateFileW(f + ":Zone.Identifier", 0x40000000, 0, IntPtr.Zero, 2, 0, IntPtr.Zero)) if (!h.IsInvalid) using (var s = new FileStream(h, FileAccess.Write)) s.Write(zona, 0, zona.Length); }
        public static string Libre(string ruta, bool carpeta)
        {
            string d = Path.GetDirectoryName(ruta), e = carpeta ? "" : Path.GetExtension(ruta), n = carpeta ? Path.GetFileName(ruta) : Path.GetFileNameWithoutExtension(ruta), x = ruta;
            for (int i = 2; File.Exists(x) || Directory.Exists(x); i++) x = Path.Combine(d, n + " (" + i + ")" + e); return x;
        }
        static string Largo(string p) { return p.StartsWith("\\\\") ? p : "\\\\?\\" + p; }

        // elegidos = rutas interiores (archivos o carpetas); null = todo. No sobrescribe: lo que ya existe recibe otro nombre.
        public static ResultadoCopia Extraer(string archivo, IList<string> elegidos, string destino, CancellationToken ct)
        {
            var res = new ResultadoCopia(); var zona = Origen(archivo); destino = Path.GetFullPath(destino).TrimEnd('\\'); string raiz = destino + "\\"; Directory.CreateDirectory(Largo(raiz));
            var tops = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var hechos = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var b = new byte[1 << 20]; string actual = null;
            // Devuelve la ruta relativa en el destino, o null si no se pidio.
            Func<string, bool, string> donde = (r, dir) =>
            {
                string baseInt = "", rel = r;
                if (elegidos != null) { string x = elegidos.FirstOrDefault(s => string.Equals(s, r, StringComparison.OrdinalIgnoreCase) || r.StartsWith(s + "\\", StringComparison.OrdinalIgnoreCase)); if (x == null) return null; baseInt = Path.GetDirectoryName(x) ?? ""; rel = baseInt == "" ? r : r.Substring(baseInt.Length + 1); }
                string[] p = rel.Split(new[] { '\\' }, 2); string clave = baseInt + "\\" + p[0], t;
                if (!tops.TryGetValue(clave, out t)) { t = Path.GetFileName(Libre(raiz + p[0], p.Length > 1 || dir)); tops[clave] = t; }
                return p.Length > 1 ? t + "\\" + p[1] : t;
            };
            try
            {
                Recorrer(archivo, ct, (i, n, a, e) =>
                {
                    string r = Limpiar(n); int t = archive_entry_filetype(e); if (r == null) { if (elegidos == null && t == 0x8000) res.Pendientes.Add(n + "  (ruta no segura)"); return true; }
                    string rel = donde(r, t == 0x4000); if (rel == null) return true; string d = raiz + rel;
                    if (t == 0x4000) { Directory.CreateDirectory(Largo(d)); return true; }
                    if (t != 0x8000 || archive_entry_hardlink_w(e) != IntPtr.Zero) { res.Pendientes.Add(r + "  (es un enlace, no se extrae)"); return true; }
                    if (!hechos.Add(r)) { res.Pendientes.Add(r + "  (repetido en el comprimido)"); return true; }
                    long s = archive_entry_mtime(e), total = 0; string mal = null;
                    try
                    {
                        Directory.CreateDirectory(Largo(Path.GetDirectoryName(d)));
                        using (var f = new FileStream(Largo(d), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                        {
                            actual = d;
                            while (true) { ct.ThrowIfCancellationRequested(); long k = archive_read_data(a, b, new IntPtr(b.Length)).ToInt64(); if (k == 0) break; if (k < 0) { mal = Aviso(Error(a)); break; } f.Write(b, 0, (int)k); total += k; }
                        }
                        if (mal == null && archive_entry_size_is_set(e) != 0 && archive_entry_size(e) != total) mal = "quedó incompleto";
                        if (mal != null) { File.Delete(Largo(d)); actual = null; res.Pendientes.Add(r + "  (" + mal + ")"); return true; }
                        if (s > 0 && s < 32503680000L) File.SetLastWriteTimeUtc(Largo(d), new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(s));
                        if (zona != null) Marcar(Largo(d), zona); actual = null; res.Correctos++;   // conserva el aviso de "descargado de internet"
                    }
                    catch (UnauthorizedAccessException x) { res.Pendientes.Add(r + "  (" + x.Message + ")"); actual = null; }
                    catch (IOException x) { if (actual != null) File.Delete(Largo(actual)); actual = null; if ((x.HResult & 0xFFFF) == 112) throw new IOException("No hay espacio en el disco de destino. Se extrajeron " + res.Correctos + " archivos."); res.Pendientes.Add(r + "  (" + x.Message + ")"); }
                    return true;
                });
            }
            catch (OperationCanceledException) { if (actual != null) File.Delete(Largo(actual)); res.Cancelado = true; }
            return res;
        }
    }
}

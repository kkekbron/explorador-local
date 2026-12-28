// Explorador local - listar, buscar, copiar y ordenar. Sin red, sin borrar y sin sobrescribir (reemplazar, solo si se pide, esta en Reemplazar.cs).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ExploradorLocal
{
    public class Entrada
    {
        public string Ruta, Nombre; public bool EsCarpeta; public long Tamano; public DateTime Fecha; public FileAttributes Atributos; public bool Virtual;   // Virtual: esta dentro de un comprimido
        public string Tipo { get { return EsCarpeta ? "Carpeta" : Path.GetExtension(Nombre).TrimStart('.').ToUpperInvariant(); } }
    }

    public class ResultadoCopia
    {
        public int Correctos, Reemplazados, Omitidos; public TimeSpan Pausa; public bool Cancelado, Anulado, ErrorRobocopy; public string Registro;
        public List<string> Pendientes = new List<string>();   // faltan en el destino o son distintos del original
    }

    public class Movimiento { public string Origen, Destino; }

    public static class Nucleo
    {
        // ---------- Listar y buscar ----------
        static Entrada Crear(FileSystemInfo i)
        {
            FileInfo f = i as FileInfo;
            return new Entrada { Ruta = i.FullName, Nombre = i.Name, EsCarpeta = f == null, Tamano = f == null ? 0 : f.Length, Fecha = i.LastWriteTime, Atributos = i.Attributes };
        }

        public static Entrada De(string ruta) { return Directory.Exists(ruta) ? Crear(new DirectoryInfo(ruta)) : Crear(new FileInfo(ruta)); }

        public static List<Entrada> Listar(string carpeta, bool ocultos, CancellationToken ct)
        {
            var r = new List<Entrada>();
            foreach (var i in new DirectoryInfo(carpeta).EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                bool oculto = (i.Attributes & FileAttributes.Hidden) != 0;
                if (oculto && (!ocultos || (i.Attributes & FileAttributes.System) != 0)) continue;
                r.Add(Crear(i));
            }
            return r;
        }

        public const int MaxResultados = 50000;

        public static List<Entrada> Buscar(string carpeta, string texto, CancellationToken ct, out int sinAcceso)
        {
            var r = new List<Entrada>(); var cola = new Stack<string>(); cola.Push(carpeta); sinAcceso = 0;
            while (cola.Count > 0 && r.Count < MaxResultados)
            {
                try
                {
                    foreach (var i in new DirectoryInfo(cola.Pop()).EnumerateFileSystemInfos())
                    {
                        ct.ThrowIfCancellationRequested();
                        if (i.Name.IndexOf(texto, StringComparison.CurrentCultureIgnoreCase) >= 0) r.Add(Crear(i));
                        if (i is DirectoryInfo && !EsEnlace(i)) cola.Push(i.FullName);
                    }
                }
                catch (UnauthorizedAccessException) { sinAcceso++; }
                catch (IOException) { sinAcceso++; }
            }
            return r;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Atributos; public long A, B, C; public uint TamAlto, TamBajo, Etiqueta, Reservado;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Nombre;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Corto;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileW(string n, out FindData d);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);

        // Enlaces simbolicos y uniones. Las carpetas de OneDrive tambien son "reparse point", pero no son enlaces.
        public static bool EsEnlace(FileSystemInfo i)
        {
            if ((i.Attributes & FileAttributes.ReparsePoint) == 0) return false;
            FindData d; IntPtr h = FindFirstFileW(i.FullName, out d);
            if (h == new IntPtr(-1)) return true;
            FindClose(h);
            return d.Etiqueta == 0xA0000003 || d.Etiqueta == 0xA000000C;
        }

        // ---------- Copiar (motor-copia.exe; si falta o falla, robocopy de Windows) ----------
        static string Q(string p) { return "\"" + (p.EndsWith("\\") ? p + "\\" : p) + "\""; }
        static string Norm(string p) { return Path.GetFullPath(p).TrimEnd('\\') + "\\"; }

        // Verdadero si el motor termino el trabajo. Si es falso, robocopy completa lo que falte: ninguno de los dos sobrescribe.
        static bool ConMotor(IList<string> origenes, string destino, ResultadoCopia res, CancellationToken ct)
        {
            string exe = Path.Combine(Path.GetDirectoryName(typeof(Nucleo).Assembly.Location), "motor-copia.exe"), por;
            if (!File.Exists(exe)) return false;
            try
            {
                var psi = new ProcessStartInfo(exe, "16 " + Q(destino)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
                using (var p = Process.Start(psi))
                {
                    var salida = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync();
                    var entrada = p.StandardInput.BaseStream;
                    byte[] lista = new UTF8Encoding(false).GetBytes(string.Join("\n", origenes) + "\n\n");
                    try { entrada.Write(lista, 0, lista.Length); entrada.Flush(); } catch (IOException) { }   // si ya termino, lo dice su codigo
                    using (ct.Register(() => { try { entrada.Close(); } catch (IOException) { } }))            // cerrar la entrada lo cancela
                        p.WaitForExit();
                    string[] lineas = salida.Result.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries); int iguales;
                    if ((p.ExitCode == 0 || p.ExitCode == 1 || p.ExitCode == 4) && lineas.Length > 0 && lineas[0].StartsWith("I ") && int.TryParse(lineas[0].Substring(2), out iguales))
                    {
                        res.Correctos = iguales; res.Cancelado = p.ExitCode == 4;
                        res.Pendientes.AddRange(lineas.Skip(1).Select(l => l.Substring(2)));
                        File.AppendAllText(res.Registro, "Copiado con motor-copia. Iguales al original: " + iguales + (res.Cancelado ? ". Cancelado." : "") + "\r\n", Encoding.Unicode);
                        return true;
                    }
                    por = "codigo " + p.ExitCode + " " + error.Result.Trim() + "\r\n" + string.Join("\r\n", lineas.Skip(1).Take(50));
                }
            }
            catch (System.ComponentModel.Win32Exception e) { por = e.Message; }   // por ejemplo, bloqueado por el antivirus
            File.AppendAllText(res.Registro, "motor-copia no pudo con todo; sigue robocopy: " + por + "\r\n", Encoding.Unicode);
            return false;
        }

        public static void Validar(IList<string> origenes, string destino)
        {
            if (!Directory.Exists(destino)) throw new DirectoryNotFoundException("No existe el destino: " + destino);
            foreach (string o in origenes)
            {
                if (string.Equals(Norm(Path.GetDirectoryName(o)), Norm(destino), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("El origen y el destino son la misma carpeta.");
                if (Directory.Exists(o) && Norm(destino).StartsWith(Norm(o), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("No se puede copiar una carpeta dentro de sí misma: " + o);
            }
        }

        public static ResultadoCopia Copiar(IList<string> origenes, string destino, string carpetaRegistros, CancellationToken ct)
        {
            Validar(origenes, destino);
            Directory.CreateDirectory(carpetaRegistros);
            var res = new ResultadoCopia { Registro = Path.Combine(carpetaRegistros, "copia " + DateTime.Now.ToString("yyyy-MM-dd HHmmss-fff") + ".log") };

            if (ConMotor(origenes, destino, res, ct)) { AnotarPendientes(res); return res; }

            // /XC /XN /XO: si el archivo ya existe en el destino, no se toca. /XJ: no seguir enlaces.
            string op = " /MT:16 /R:1 /W:1 /XC /XN /XO /XJ /NP /NFL /NDL /NJH /UNILOG+:" + Q(res.Registro);
            var tareas = new List<string>();
            foreach (string o in origenes.Where(Directory.Exists))
                tareas.Add(Q(o) + " " + Q(Path.Combine(destino, Path.GetFileName(o))) + " /E" + op);
            foreach (var g in origenes.Where(File.Exists).GroupBy(o => Path.GetDirectoryName(o), StringComparer.OrdinalIgnoreCase))
            {
                var sb = new StringBuilder();
                foreach (string o in g)
                {
                    if (sb.Length > 20000) { tareas.Add(Q(g.Key) + " " + Q(destino) + sb + op); sb.Clear(); }
                    sb.Append(' ').Append(Q(Path.GetFileName(o)));
                }
                tareas.Add(Q(g.Key) + " " + Q(destino) + sb + op);
            }
            foreach (string t in tareas)
            {
                if (ct.IsCancellationRequested) break;
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "robocopy.exe"), t) { UseShellExecute = false, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    while (!p.WaitForExit(100))
                        if (ct.IsCancellationRequested) { try { p.Kill(); } catch (InvalidOperationException) { } p.WaitForExit(); }
                    if (!ct.IsCancellationRequested && p.ExitCode >= 8) res.ErrorRobocopy = true;
                }
            }
            res.Cancelado = ct.IsCancellationRequested;
            foreach (string o in origenes) Comprobar(o, Path.Combine(destino, Path.GetFileName(o)), res);
            AnotarPendientes(res);
            return res;
        }

        static void AnotarPendientes(ResultadoCopia res)
        {
            if (res.Pendientes.Count > 0)
                File.AppendAllText(res.Registro, "\r\nNO QUEDARON IGUALES AL ORIGINAL (faltan, o ya existía otro distinto):\r\n" + string.Join("\r\n", res.Pendientes) + "\r\n", Encoding.Unicode);
        }

        // Compara tamano y fecha de cada archivo con su copia.
        static void Comprobar(string o, string d, ResultadoCopia res)
        {
            try
            {
                if (Directory.Exists(o))
                {
                    var di = new DirectoryInfo(o);
                    if (EsEnlace(di)) { res.Pendientes.Add(o + "  (es un enlace, no se copia)"); return; }
                    if (!Directory.Exists(d)) { res.Pendientes.Add(o); return; }
                    foreach (var i in di.EnumerateFileSystemInfos()) Comprobar(i.FullName, Path.Combine(d, i.Name), res);
                    return;
                }
                var a = new FileInfo(o); var b = new FileInfo(d);
                if (b.Exists && a.Length == b.Length && Math.Abs((a.LastWriteTimeUtc - b.LastWriteTimeUtc).TotalSeconds) <= 2) res.Correctos++;
                else res.Pendientes.Add(o);
            }
            catch (UnauthorizedAccessException) { res.Pendientes.Add(o + "  (sin acceso)"); }
            catch (IOException e) { res.Pendientes.Add(o + "  (" + e.Message + ")"); }
        }

        // ---------- Ordenar por tipo ----------
        static readonly string[][] Reglas = {
            new[]{"Planos CAD","dwg","dxf","dwt","dgn","rvt","ifc","skp","ctb","stb"},
            new[]{"Topografia y nubes","las","laz","e57","rcp","rcs","xyz","pts","ply","tif","tiff","ecw","shp","shx","dbf","prj","kml","kmz","gpx","jxl","job","csv"},
            new[]{"PDF","pdf"},
            new[]{"Documentos","doc","docx","xls","xlsx","xlsm","ppt","pptx","txt","rtf","md"},
            new[]{"Imagenes","jpg","jpeg","png","gif","bmp","webp","heic","svg"},
            new[]{"Video y audio","mp4","mov","avi","mkv","mp3","wav","m4a","ogg"},
            new[]{"Comprimidos","zip","rar","7z","tar","gz"},
            new[]{"Instaladores","exe","msi","msix","iso"} };

        public static List<Movimiento> PlanOrdenar(string carpeta)
        {
            var r = new List<Movimiento>();
            foreach (var f in new DirectoryInfo(carpeta).GetFiles())
            {
                if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                if (f.LastWriteTime > DateTime.Now.AddMinutes(-2)) continue;   // puede estar descargandose
                string ext = f.Extension.TrimStart('.').ToLowerInvariant();
                string[] regla = Reglas.FirstOrDefault(x => x.Skip(1).Contains(ext));
                if (regla == null) continue;                                   // tipo desconocido: se queda donde esta
                string d = Path.Combine(carpeta, regla[0], f.Name);
                if (!File.Exists(d) && !Directory.Exists(d)) r.Add(new Movimiento { Origen = f.FullName, Destino = d });
            }
            return r;
        }

        // Mueve y anota cada movimiento para poder deshacer. File.Move nunca sobrescribe.
        public static int Mover(IEnumerable<Movimiento> plan, string registro, List<string> fallas)
        {
            int n = 0;
            Directory.CreateDirectory(Path.GetDirectoryName(registro));
            using (var w = new StreamWriter(registro, true, Encoding.UTF8) { AutoFlush = true })
                foreach (var m in plan)
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(m.Destino));
                        w.WriteLine(m.Origen + "\t" + m.Destino);
                        File.Move(m.Origen, m.Destino); n++;
                    }
                    catch (Exception e)
                    {
                        if (!(e is IOException || e is UnauthorizedAccessException)) throw;
                        fallas.Add(m.Origen + "  (" + e.Message + ")");
                    }
            return n;
        }

        public static int Deshacer(string registro, List<string> fallas)
        {
            int n = 0;
            foreach (string l in File.ReadAllLines(registro, Encoding.UTF8).Reverse())
            {
                string[] p = l.Split('\t'); if (p.Length != 2 || !File.Exists(p[1])) continue;
                if (File.Exists(p[0])) { fallas.Add(p[1] + "  (ya hay otro con ese nombre en el lugar original)"); continue; }
                try { File.Move(p[1], p[0]); n++; }
                catch (IOException e) { fallas.Add(p[1] + "  (" + e.Message + ")"); }
                catch (UnauthorizedAccessException e) { fallas.Add(p[1] + "  (" + e.Message + ")"); }
            }
            if (fallas.Count == 0) File.Move(registro, registro + ".deshecho");
            return n;
        }
    }
}

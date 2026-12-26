// Explorador local - indice de nombres para buscar casi al instante. Solo lee el disco; guarda su copia junto al programa.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ExploradorLocal
{
    // Una carpeta indexada. Los arreglos se reemplazan enteros: se puede buscar mientras se actualiza.
    public sealed class Nodo
    {
        public string Nombre; public Nodo Padre; public long Fecha; public int Atributos; public volatile bool Falla;
        public volatile Hoja[] Hojas = Vacias; public volatile Nodo[] Subs = SinSubs;
        static readonly Hoja[] Vacias = new Hoja[0]; static readonly Nodo[] SinSubs = new Nodo[0];
    }
    public struct Hoja { public string Nombre; public long Tamano, Fecha; public int Atributos; }

    // Un arbol completo: la carpeta de OneDrive, o una carpeta donde se busco.
    public sealed class Arbol
    {
        public readonly string Raiz; public Nodo Nodo; public volatile bool Listo, AlDia, Descartado; public int Total;
        readonly HashSet<string> sucias = new HashSet<string>(StringComparer.OrdinalIgnoreCase), llegadas = new HashSet<string>(StringComparer.OrdinalIgnoreCase); readonly object turno = new object();
        FileSystemWatcher vigia; Timer reloj; int recorriendo; volatile bool repetir; public event Action Cambio;
        public Arbol(string raiz) { Raiz = raiz; }

        // Primero se vigila y despues se lee: lo que cambie durante la lectura queda anotado y se relee al final.
        public void Actualizar()
        {
            if (Interlocked.Exchange(ref recorriendo, 1) == 1) return;
            var t = new Thread(() =>
            {
                try
                {
                    do
                    {
                        repetir = false; Vigilar(); var n = Nodo ?? new Nodo { Nombre = Raiz };
                        lock (turno) if (!Indice.Recorrer(n, Raiz, this)) { Descartar(); return; }
                        Nodo = n; Listo = true;
                    } while (repetir && !Descartado);
                    if (Descartado) return;
                    Indice.Absorber(this); AlDia = vigia != null; Interlocked.Exchange(ref recorriendo, 0); Ponerse(); Indice.Guardar(this); var c = Cambio; if (c != null) c(); if (repetir) Actualizar();
                }
                catch (Exception) { Descartar(); }   // sin indice se busca recorriendo el disco, como siempre
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start();
        }
        public void Descartar() { Soltar(); Indice.Quitar(this); }
        public void Soltar() { Descartado = true; Listo = false; if (vigia != null) vigia.Dispose(); vigia = null; if (reloj != null) reloj.Dispose(); }

        void Vigilar()
        {
            if (vigia != null) return;
            var w = new FileSystemWatcher(Raiz) { IncludeSubdirectories = true, InternalBufferSize = 65536, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            reloj = new Timer(x => { try { Ponerse(); } catch (Exception) { Descartar(); } });
            FileSystemEventHandler a = (s, e) => Ensuciar(e.FullPath, false);
            w.Created += (s, e) => Ensuciar(e.FullPath, true); w.Deleted += a; w.Changed += a; w.Renamed += (s, e) => { Ensuciar(e.OldFullPath, false); Ensuciar(e.FullPath, true); };
            w.Error += (s, e) => { AlDia = false; if (!Directory.Exists(Raiz)) Descartar(); else { repetir = true; Actualizar(); } };   // demasiados cambios juntos: se relee todo
            w.EnableRaisingEvents = true; vigia = w;
        }
        void Ensuciar(string ruta, bool llega) { string d = Path.GetDirectoryName(ruta); if (d == null) return; lock (sucias) { sucias.Add(d); if (llega) llegadas.Add(ruta); } try { reloj.Change(400, Timeout.Infinite); } catch (ObjectDisposedException) { } }

        // Relee solo las carpetas que cambiaron.
        public void Ponerse()
        {
            if (recorriendo == 1 || Nodo == null) return;
            lock (turno)
            {
                string[] l, m; lock (sucias) { if (sucias.Count == 0) return; l = sucias.ToArray(); m = llegadas.ToArray(); sucias.Clear(); llegadas.Clear(); }
                // Lo que llego con un nombre ya conocido puede ser otra carpeta: se olvida para leerla completa.
                foreach (string x in m) { var n = Buscar(x); if (n != null && n.Padre != null) n.Padre.Subs = Array.FindAll(n.Padre.Subs, y => y != n); }
                foreach (string d in l) { var n = Buscar(d); if (n != null) Indice.Releer(n, d, this); }
            }
        }
        public Nodo Buscar(string carpeta)
        {
            var n = Nodo; if (n == null || carpeta.Length < Raiz.Length) return null;
            foreach (string p in carpeta.Substring(Raiz.Length).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries)) { n = Array.Find(n.Subs, x => string.Equals(x.Nombre, p, StringComparison.OrdinalIgnoreCase)); if (n == null) return null; }
            return n;
        }
    }

    public static class Indice
    {
        public static string Carpeta;                 // donde se guardan los indices; null = solo en memoria
        const int Maximo = 3000000, Version = 1, Lectores = 4;
        static readonly Dictionary<string, Arbol> arboles = new Dictionary<string, Arbol>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> sinIndice = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // ---------- Buscar ----------
        // La primera vez recorre el disco y despues arma el indice aparte. "alActualizar" avisa cuando el indice termina de ponerse al dia.
        public static List<Entrada> Buscar(string carpeta, string texto, CancellationToken ct, Action alActualizar, out int sinAcceso, out string nota)
        {
            nota = ""; Arbol a = Para(carpeta); bool nuevo = false;
            if (a != null && !a.Listo) lock (a) if (!a.Listo && a.Nodo == null) { var n = Leer(a); if (n != null) { a.Nodo = n; a.Listo = true; nuevo = true; } }
            if (a != null && a.Listo)
            {
                if (!nuevo) a.Ponerse(); var n = a.Buscar(carpeta);
                if (n != null)
                {
                    if (!a.AlDia) { nota = "; revisando cambios recientes..."; Avisar(a, alActualizar); }
                    if (nuevo) a.Actualizar();
                    return EnMemoria(n, carpeta, texto, ct, out sinAcceso);
                }
            }
            var r = Nucleo.Buscar(carpeta, texto, ct, out sinAcceso);
            if (a != null && !a.Listo) { nota = "; preparando el índice para las próximas búsquedas"; Avisar(a, alActualizar); a.Actualizar(); }
            return r;
        }
        static void Avisar(Arbol a, Action f) { Action una = null; una = () => { a.Cambio -= una; f(); }; a.Cambio += una; }

        static List<Entrada> EnMemoria(Nodo n, string ruta, string texto, CancellationToken ct, out int sinAcceso)
        {
            var todas = new List<KeyValuePair<Nodo, string>>(); var pila = new Stack<KeyValuePair<Nodo, string>>(); pila.Push(new KeyValuePair<Nodo, string>(n, ruta.TrimEnd('\\'))); int sin = 0;
            while (pila.Count > 0) { var x = pila.Pop(); todas.Add(x); if (x.Key.Falla) sin++; foreach (var s in x.Key.Subs) pila.Push(new KeyValuePair<Nodo, string>(s, x.Value + "\\" + s.Nombre)); }
            ct.ThrowIfCancellationRequested(); sinAcceso = sin; var cultura = Thread.CurrentThread.CurrentCulture;
            // La misma comparacion que al recorrer el disco, repartida entre los nucleos.
            return todas.AsParallel().AsOrdered().WithCancellation(ct).SelectMany(x =>
            {
                var ci = cultura.CompareInfo; var r = new List<Entrada>();
                foreach (var s in x.Key.Subs) if (ci.IndexOf(s.Nombre, texto, System.Globalization.CompareOptions.IgnoreCase) >= 0) r.Add(new Entrada { Ruta = x.Value + "\\" + s.Nombre, Nombre = s.Nombre, EsCarpeta = true, Fecha = DateTime.FromFileTime(s.Fecha), Atributos = (FileAttributes)(s.Atributos & ~Enlace) });
                foreach (var h in x.Key.Hojas) if (ci.IndexOf(h.Nombre, texto, System.Globalization.CompareOptions.IgnoreCase) >= 0) r.Add(new Entrada { Ruta = x.Value + "\\" + h.Nombre, Nombre = h.Nombre, Tamano = h.Tamano, Fecha = DateTime.FromFileTime(h.Fecha), Atributos = (FileAttributes)h.Atributos });
                return r;
            }).Take(Nucleo.MaxResultados).ToList();
        }

        // ---------- Que arbol le toca a una carpeta ----------
        static bool Contiene(string raiz, string c) { return (c.TrimEnd('\\') + "\\").StartsWith(raiz.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
        static Arbol Para(string c)
        {
            try { if (c.StartsWith("\\\\") || new DriveInfo(Path.GetPathRoot(c)).DriveType != DriveType.Fixed) return null; } catch (Exception) { return null; }   // en red no hay avisos de cambio confiables
            string raiz = OneDrive().FirstOrDefault(o => Contiene(o, c)) ?? c; if (raiz.Length > 3) raiz = raiz.TrimEnd('\\');
            lock (arboles)
            {
                var a = arboles.Values.FirstOrDefault(x => Contiene(x.Raiz, c)); if (a != null) return a;
                if (sinIndice.Contains(raiz)) return null;
                string guardada = Guardadas().FirstOrDefault(g => Contiene(g, c)); if (guardada != null) raiz = guardada;
                a = new Arbol(raiz); arboles[raiz] = a; return a;
            }
        }
        public static void Quitar(Arbol a) { lock (arboles) { Arbol x; if (arboles.TryGetValue(a.Raiz, out x) && x == a) arboles.Remove(a.Raiz); sinIndice.Add(a.Raiz); } }
        // Al terminar un indice mas grande, los que quedaron dentro de el sobran.
        public static void Absorber(Arbol a)
        {
            var sobran = new List<Arbol>(); lock (arboles) { foreach (var x in arboles.Values) if (x != a && Contiene(a.Raiz, x.Raiz)) sobran.Add(x); foreach (var x in sobran) arboles.Remove(x.Raiz); }
            foreach (var x in sobran) x.Soltar();
            foreach (string g in Guardadas()) if (Contiene(a.Raiz, g) && !string.Equals(a.Raiz, g, StringComparison.OrdinalIgnoreCase)) try { File.Delete(Archivo(g)); } catch (Exception) { }
        }
        static IEnumerable<string> OneDrive()
        {
            var l = new List<string>();
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive\Accounts")) if (k != null) foreach (string n in k.GetSubKeyNames()) using (var c = k.OpenSubKey(n)) { var u = c.GetValue("UserFolder") as string; if (!string.IsNullOrEmpty(u)) l.Add(u); } } catch (Exception) { }
            return l;
        }

        // ---------- Leer el disco ----------
        [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)]
        struct Dato
        {
            public int Atributos; public long Creado, Usado, Escrito; public uint TamAlto, TamBajo, Etiqueta, Reservado;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Nombre; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Corto;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileExW(string n, int nivel, out Dato d, int op, IntPtr f, int extra);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool FindNextFileW(IntPtr h, out Dato d);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);

        // Lee una carpeta y reutiliza las subcarpetas ya conocidas. Devuelve las subcarpetas, sin seguir enlaces.
        static void LeerCarpeta(Nodo n, string ruta, Arbol a)
        {
            Dato d; IntPtr h = FindFirstFileExW((ruta.StartsWith("\\\\?\\") ? "" : "\\\\?\\") + ruta.TrimEnd('\\') + "\\*", 1, out d, 0, IntPtr.Zero, 2);
            if (h == new IntPtr(-1)) { int e = Marshal.GetLastWin32Error(); n.Falla = e != 2 && e != 3; n.Hojas = new Hoja[0]; n.Subs = new Nodo[0]; return; }
            var hojas = new List<Hoja>(); var subs = new List<Nodo>(); Dictionary<string, Nodo> antes = null; bool fin;
            var viejas = n.Subs; if (viejas.Length > 0) { antes = new Dictionary<string, Nodo>(viejas.Length); foreach (var v in viejas) antes[v.Nombre] = v; }
            try
            {
                do
                {
                    if (d.Nombre == "." || d.Nombre == "..") continue;
                    if ((d.Atributos & 0x10) == 0) hojas.Add(new Hoja { Nombre = d.Nombre, Tamano = ((long)d.TamAlto << 32) | d.TamBajo, Fecha = d.Escrito, Atributos = d.Atributos });
                    else
                    {
                        bool enlace = (d.Atributos & 0x400) != 0 && (d.Etiqueta == 0xA0000003 || d.Etiqueta == 0xA000000C); Nodo s;
                        if (antes == null || !antes.TryGetValue(d.Nombre, out s)) s = new Nodo { Nombre = d.Nombre, Padre = n };
                        s.Fecha = d.Escrito; s.Atributos = enlace ? d.Atributos | Enlace : d.Atributos & ~Enlace; subs.Add(s);
                    }
                } while (FindNextFileW(h, out d));
                fin = Marshal.GetLastWin32Error() == 18;
            }
            finally { FindClose(h); }
            n.Falla = !fin; n.Hojas = hojas.ToArray(); n.Subs = subs.ToArray(); if (a != null) Interlocked.Add(ref a.Total, hojas.Count + subs.Count);
        }
        const int Enlace = 0x40000000;   // marca propia, no se muestra

        public static bool Recorrer(Nodo raiz, string ruta, Arbol a)
        {
            if (!Directory.Exists(ruta)) return false;
            a.Total = 0; var cola = new BlockingCollection<KeyValuePair<Nodo, string>>(new ConcurrentStack<KeyValuePair<Nodo, string>>()); int faltan = 1; cola.Add(new KeyValuePair<Nodo, string>(raiz, ruta)); Exception error = null;
            var hilos = Enumerable.Range(0, Lectores).Select(i => new Thread(() =>
            {
                foreach (var x in cola.GetConsumingEnumerable())
                {
                    try { if (a.Total <= Maximo && error == null) { LeerCarpeta(x.Key, x.Value, a); foreach (var s in x.Key.Subs) if ((s.Atributos & Enlace) == 0) { Interlocked.Increment(ref faltan); cola.Add(new KeyValuePair<Nodo, string>(s, x.Value.TrimEnd('\\') + "\\" + s.Nombre)); } } }
                    catch (Exception e) { error = e; }
                    if (Interlocked.Decrement(ref faltan) == 0) cola.CompleteAdding();
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }).ToList();
            foreach (var t in hilos) t.Start(); foreach (var t in hilos) t.Join();
            return error == null && a.Total <= Maximo;
        }
        // Relee una carpeta que cambio; las subcarpetas nuevas se leen completas.
        public static void Releer(Nodo n, string ruta, Arbol a)
        {
            var antes = new HashSet<Nodo>(n.Subs); LeerCarpeta(n, ruta, null);
            foreach (var s in n.Subs) if (!antes.Contains(s) && (s.Atributos & Enlace) == 0) Releer(s, ruta.TrimEnd('\\') + "\\" + s.Nombre, a);
        }

        // ---------- Guardar y leer el indice ----------
        static string Archivo(string raiz) { using (var m = SHA256.Create()) return Path.Combine(Carpeta, BitConverter.ToString(m.ComputeHash(Encoding.UTF8.GetBytes(raiz.ToUpperInvariant())), 0, 8).Replace("-", "") + ".idx"); }
        static IEnumerable<string> Guardadas()
        {
            var l = new List<string>(); if (Carpeta == null || !Directory.Exists(Carpeta)) return l;
            foreach (string f in Directory.GetFiles(Carpeta, "*.idx")) try { using (var r = new BinaryReader(File.OpenRead(f), Encoding.UTF8)) if (r.ReadInt32() == Version) l.Add(r.ReadString()); } catch (Exception) { }
            return l;
        }
        public static void Guardar(Arbol a)
        {
            if (Carpeta == null || a.Nodo == null) return; string f = Archivo(a.Raiz), t = f + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Carpeta);
                using (var w = new BinaryWriter(new BufferedStream(File.Create(t), 1 << 20), Encoding.UTF8)) { w.Write(Version); w.Write(a.Raiz); Escribir(w, a.Nodo); w.Write(Version); }
                if (File.Exists(f)) File.Replace(t, f, null); else File.Move(t, f);
            }
            catch (Exception) { try { File.Delete(t); } catch (Exception) { } }   // queda solo en memoria
        }
        static void Escribir(BinaryWriter w, Nodo n)
        {
            var h = n.Hojas; var s = n.Subs; w.Write(n.Nombre); w.Write(n.Fecha); w.Write(n.Atributos); w.Write(n.Falla); w.Write(h.Length);
            foreach (var x in h) { w.Write(x.Nombre); w.Write(x.Tamano); w.Write(x.Fecha); w.Write(x.Atributos); }
            w.Write(s.Length); foreach (var x in s) Escribir(w, x);
        }
        static Nodo Leer(Arbol a)
        {
            if (Carpeta == null) return null; string f = Archivo(a.Raiz); if (!File.Exists(f)) return null;
            try { using (var r = new BinaryReader(new BufferedStream(File.OpenRead(f), 1 << 20), Encoding.UTF8)) { if (r.ReadInt32() != Version || !string.Equals(r.ReadString(), a.Raiz, StringComparison.OrdinalIgnoreCase)) return null; var n = LeerNodo(r, null); return r.ReadInt32() == Version ? n : null; } }
            catch (Exception) { return null; }   // danado o de otra version: se arma de nuevo
        }
        static Nodo LeerNodo(BinaryReader r, Nodo padre)
        {
            var n = new Nodo { Nombre = r.ReadString(), Padre = padre, Fecha = r.ReadInt64(), Atributos = r.ReadInt32(), Falla = r.ReadBoolean() }; int c = r.ReadInt32(); if (c < 0 || c > Maximo) throw new InvalidDataException();
            var h = new Hoja[c]; for (int i = 0; i < c; i++) h[i] = new Hoja { Nombre = r.ReadString(), Tamano = r.ReadInt64(), Fecha = r.ReadInt64(), Atributos = r.ReadInt32() }; n.Hojas = h;
            c = r.ReadInt32(); if (c < 0 || c > Maximo) throw new InvalidDataException(); var s = new Nodo[c]; for (int i = 0; i < c; i++) s[i] = LeerNodo(r, n); n.Subs = s; return n;
        }
    }
}

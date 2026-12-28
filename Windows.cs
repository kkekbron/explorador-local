// Explorador local - funciones de Windows: iconos, miniaturas, papelera, mover y propiedades.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ComTypes = System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ExploradorLocal
{
    public static class Win
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO { public IntPtr hIcon; public int iIcon; public uint attr; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string nombre; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string tipo; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfoW(string p, uint attr, ref SHFILEINFO i, int cb, uint f);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] public static extern int StrCmpLogicalW(string a, string b);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int cb);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern bool SHObjectProperties(IntPtr h, uint tipo, string objeto, string pagina);

        // ---- Nombre de tipo e icono segun la extension (no toca el disco) ----
        static readonly ConcurrentDictionary<string, string> tipos = new ConcurrentDictionary<string, string>();
        static readonly Dictionary<string, ImageSource> iconos = new Dictionary<string, ImageSource>();
        static string Clave(Entrada e) { return e.EsCarpeta ? "<dir>" : Path.GetExtension(e.Nombre).ToLowerInvariant(); }

        public static string Tipo(Entrada e)
        {
            return tipos.GetOrAdd(Clave(e), k => { var i = new SHFILEINFO(); SHGetFileInfoW(k == "<dir>" ? "x" : "x" + k, k == "<dir>" ? 0x10u : 0x80u, ref i, Marshal.SizeOf(i), 0x410); return i.tipo; });
        }
        public static ImageSource Icono(Entrada e)
        {
            string k = Clave(e); ImageSource r;
            if (iconos.TryGetValue(k, out r)) return r;
            var i = new SHFILEINFO(); SHGetFileInfoW(k == "<dir>" ? "x" : "x" + k, k == "<dir>" ? 0x10u : 0x80u, ref i, Marshal.SizeOf(i), 0x111);
            if (i.hIcon != IntPtr.Zero) { r = Imaging.CreateBitmapSourceFromHIcon(i.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); r.Freeze(); DestroyIcon(i.hIcon); }
            return iconos[k] = r;
        }

        // ---- Miniaturas, en un hilo aparte ----
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(TAM t, int f, out IntPtr h); }
        [StructLayout(LayoutKind.Sequential)] struct TAM { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct BMP { public int t, ancho, alto, paso; public short planos, bpp; public IntPtr bits; }
        [StructLayout(LayoutKind.Sequential)] struct CAB { public int t, ancho, alto; public short planos, bpp; public int comp, tam, xp, yp, cu, ci, x1, x2, x3; }
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr h, uint ini, uint n, byte[] b, ref CAB c, uint uso);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string p, IntPtr b, ref Guid g, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory o);
        [DllImport("gdi32.dll")] static extern int GetObjectW(IntPtr h, int cb, out BMP d);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        // Archivos de OneDrive que no estan en el disco.
        const int EnLaNube = 0x1000 | 0x40000 | 0x400000;

        public static bool EnNube(Entrada e) { return !e.Virtual && ((int)e.Atributos & EnLaNube) != 0; }

        // Primero el icono o la miniatura local. Si el archivo esta en la nube, despues se pide a OneDrive solo la miniatura (el archivo no se descarga).
        // "vigente" dice si todavia hace falta; se consulta antes de cada reintento.
        public static void Pedir(Entrada e, int px, Func<bool> vigente, Action<ImageSource> listo)
        {
            if (e.Virtual) return; var d = Dispatcher.CurrentDispatcher; bool nube = ((int)e.Atributos & EnLaNube) != 0;
            Encolar(() =>
            {
                bool p; var i = Imagen(e, px, nube ? SoloIcono : 0, out p); if (i != null) d.BeginInvoke(new Action(() => listo(i)));
                if (nube && !e.EsCarpeta) DeLaNube(e, px, 1, d, vigente, listo);
            });
        }
        static void DeLaNube(Entrada e, int px, int intento, Dispatcher d, Func<bool> vigente, Action<ImageSource> listo)
        {
            bool enCamino; var i = Imagen(e, px, SoloMiniatura, out enCamino);
            if (i != null) d.BeginInvoke(new Action(() => listo(i)));
            else if (enCamino && intento < 12) d.BeginInvoke(new Action(() =>
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250 + 100 * intento) };
                t.Tick += (s, a) => { t.Stop(); if (vigente()) Encolar(() => DeLaNube(e, px, intento + 1, d, vigente, listo)); }; t.Start();
            }));
        }

        const int SoloIcono = 4, SoloMiniatura = 8, EnPreparacion = unchecked((int)0x8004B205);
        static BitmapSource Imagen(Entrada e, int px, int modo, out bool enCamino)
        {
            enCamino = false;
            var g = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"); IShellItemImageFactory f; IntPtr h;
            if (SHCreateItemFromParsingName(e.Ruta, IntPtr.Zero, ref g, out f) != 0) return null;
            try
            {
                int r0 = f.GetImage(new TAM { x = px, y = px }, modo, out h); if (r0 != 0) { enCamino = r0 == EnPreparacion; return null; }
                try
                {
                    // GetDIBits con alto negativo: Windows entrega siempre la imagen derecha (iconos y miniaturas vienen con distinta orientacion).
                    BMP d; if (GetObjectW(h, Marshal.SizeOf(typeof(BMP)), out d) == 0) return null;
                    int paso = d.ancho * 4; var b = new byte[paso * d.alto]; bool alfa = false; var c = new CAB { t = 40, ancho = d.ancho, alto = -d.alto, planos = 1, bpp = 32 };
                    IntPtr dc = GetDC(IntPtr.Zero); int n = GetDIBits(dc, h, 0, (uint)d.alto, b, ref c, 0); ReleaseDC(IntPtr.Zero, dc); if (n == 0) return null;
                    for (int i = 3; i < b.Length && !alfa; i += 4) alfa = b[i] != 0;
                    var r = BitmapSource.Create(d.ancho, d.alto, 96, 96, alfa ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, b, paso); r.Freeze(); return r;
                }
                finally { DeleteObject(h); }
            }
            finally { Marshal.ReleaseComObject(f); }
        }

        static readonly BlockingCollection<Action> cola = new BlockingCollection<Action>(new ConcurrentStack<Action>());  // lo ultimo pedido, primero
        static Win()
        {
            var t = new Thread(() => { foreach (var a in cola.GetConsumingEnumerable()) try { a(); } catch (Exception) { /* sin miniatura: queda el icono */ } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        static void Encolar(Action a) { cola.Add(a); }

        // ---- Archivos del portapapeles o arrastrados. La lectura de WPF corta las rutas en 259 letras; esta pide el largo de cada una. ----
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(IntPtr h, uint i, StringBuilder b, uint n);
        [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref ComTypes.STGMEDIUM m);

        public static string[] Archivos(IDataObject o)
        {
            var c = o as ComTypes.IDataObject; if (c == null || !o.GetDataPresent(DataFormats.FileDrop)) return null;
            var f = new ComTypes.FORMATETC { cfFormat = 15, dwAspect = ComTypes.DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = ComTypes.TYMED.TYMED_HGLOBAL }; ComTypes.STGMEDIUM m;   // 15: CF_HDROP
            c.GetData(ref f, out m);
            try
            {
                var r = new string[DragQueryFileW(m.unionmember, uint.MaxValue, null, 0)];
                for (uint i = 0; i < r.Length; i++) { uint n = DragQueryFileW(m.unionmember, i, null, 0); var b = new StringBuilder((int)n + 1); DragQueryFileW(m.unionmember, i, b, n + 1); r[i] = b.ToString(); }
                return r;
            }
            finally { ReleaseStgMedium(ref m); }
        }

        // ---- Mover, duplicar, renombrar y enviar a la papelera: lo hace Windows, con sus propios avisos ----
        [StructLayout(LayoutKind.Sequential)] struct OP { public IntPtr h; public uint f; public IntPtr de, a; public ushort op; public int abortado; public IntPtr m, t; }
        [DllImport("shell32.dll")] static extern int SHFileOperationW(ref OP o);
        public const uint MOVER = 1, COPIAR = 2, ELIMINAR = 3, RENOMBRAR = 4;

        public static string Operar(IntPtr ventana, uint funcion, IEnumerable<string> de, string a, bool silencioso)
        {
            // 0x40 papelera/deshacer, 0x4000 avisar si no cabe en la papelera, 0x200 crear carpetas, 0x8 nombre nuevo si ya existe (solo al duplicar)
            int op = 0x40 | 0x4000 | 0x200 | (funcion == COPIAR ? 0x8 : 0) | (silencioso ? 0x414 : 0);
            var o = new OP { h = ventana, f = funcion, op = (ushort)op, de = Marshal.StringToHGlobalUni(string.Join("\0", de) + "\0\0"), a = a == null ? IntPtr.Zero : Marshal.StringToHGlobalUni(a + "\0\0") };
            try { int r = SHFileOperationW(ref o); return r == 0 || r == 1223 || r == 0x75 || o.abortado != 0 ? null : "Windows no pudo completar la operación (código " + r + ")."; }
            finally { Marshal.FreeHGlobal(o.de); if (o.a != IntPtr.Zero) Marshal.FreeHGlobal(o.a); }
        }
    }
}

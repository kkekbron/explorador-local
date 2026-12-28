// Motor de copia de Explorador local. Uso: motor-copia <hilos> <carpeta destino>
// Entrada: un origen por linea en UTF-8 y una linea vacia al final. Si despues se cierra la entrada, se cancela.
// Salida: "I <iguales>" y una linea "P <ruta>" por cada pendiente.
// Codigos: 0 todo igual, 1 solo enlaces o archivos que ya existian, 2 no partio, 3 hubo fallas, 4 cancelado.
// No sobrescribe, no sigue enlaces y al final compara tamano y fecha de cada archivo.
use std::collections::HashMap;
use std::ffi::{c_void, OsString};
use std::fs::{self, File, FileTimes, Metadata, OpenOptions};
use std::io::{self, BufRead, Read, Write};
use std::os::windows::ffi::OsStrExt;
use std::os::windows::fs::{FileTimesExt, MetadataExt, OpenOptionsExt};
use std::os::windows::io::AsRawHandle;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU64, Ordering::Relaxed};
use std::sync::{Condvar, Mutex};

#[link(name = "kernel32")]
extern "system" {
    fn CopyFileExW(o: *const u16, d: *const u16, p: *const c_void, dato: *const c_void, cancelar: *const i32, f: u32) -> i32;
    fn GetFileInformationByHandleEx(h: *mut c_void, clase: u32, b: *mut c_void, n: u32) -> i32;
    fn SetFileAttributesW(p: *const u16, a: u32) -> i32;
}
static CANCELAR: AtomicI32 = AtomicI32::new(0);
fn cancelado() -> bool { CANCELAR.load(Relaxed) != 0 }
const CHICO: u64 = 1 << 20;
const LOTE: usize = 32;
const ESPECIALES: u32 = 0x200 | 0x400 | 0x1000 | 0x4000 | 0x40000 | 0x400000; // disperso, reparse, sin conexion, cifrado, nube
const BASICOS: u32 = 0x1 | 0x2 | 0x4 | 0x20 | 0x2000; // lectura, oculto, sistema, archivo, sin indexar

enum Tarea { Carpeta(PathBuf, PathBuf), Archivos(PathBuf, PathBuf, Vec<(OsString, Metadata)>), Revisar(PathBuf, PathBuf), RevisarArchivo(PathBuf, PathBuf) }
struct Cola { lista: Vec<Tarea>, vivas: usize }
struct Motor { cola: Mutex<Cola>, aviso: Condvar, iguales: AtomicU64, errores: Mutex<HashMap<PathBuf, String>>, pendientes: Mutex<Vec<String>>, hubo_fallas: AtomicBool }

fn ancho(p: &Path) -> Vec<u16> { p.as_os_str().encode_wide().chain([0]).collect() }

// Forma \\?\ para aceptar rutas de mas de 260 letras, tambien en red.
fn larga(p: &Path) -> io::Result<PathBuf> {
    let a = std::path::absolute(p)?;
    let s = a.to_string_lossy();
    if s.starts_with(r"\\?\") { return Ok(a); }
    let mut r = OsString::new();
    if s.starts_with(r"\\") {
        r.push(r"\\?\UNC\");
        let w: Vec<u16> = a.as_os_str().encode_wide().skip(2).collect();
        r.push(<OsString as std::os::windows::ffi::OsStringExt>::from_wide(&w));
    } else { r.push(r"\\?\"); r.push(a.as_os_str()); }
    Ok(r.into())
}

fn corta(p: &Path) -> String {
    let s = p.to_string_lossy();
    if let Some(r) = s.strip_prefix(r"\\?\UNC\") { format!(r"\\{r}") } else { s.strip_prefix(r"\\?\").unwrap_or(&s).to_string() }
}

fn iguales(a: &Metadata, b: &Metadata) -> bool {
    !b.is_dir() && a.file_size() == b.file_size() && a.last_write_time().abs_diff(b.last_write_time()) <= 20_000_000
}

fn con_api(o: &Path, d: &Path, m: &Metadata) -> io::Result<()> {
    let (a, b) = (ancho(o), ancho(d));
    let nulo = std::ptr::null();
    // 1 = fallar si ya existe
    if unsafe { CopyFileExW(a.as_ptr(), b.as_ptr(), nulo, nulo, CANCELAR.as_ptr(), 1) } == 0 { return Err(io::Error::last_os_error()); }
    // La fecha de modificacion ya la copia Windows; la de creacion es un extra.
    if let (Ok(f), Ok(t)) = (OpenOptions::new().access_mode(0x100).open(d), m.created()) { let _ = f.set_times(FileTimes::new().set_created(t)); }
    Ok(())
}

// Verdadero si el archivo tiene algo mas que su contenido normal (por ejemplo Zone.Identifier).
fn tiene_mas_flujos(f: &File) -> bool {
    let mut b = [0u64; 64];
    let ok = unsafe { GetFileInformationByHandleEx(f.as_raw_handle() as _, 7, b.as_mut_ptr() as _, 512) };
    if ok == 0 { return io::Error::last_os_error().raw_os_error() != Some(38); } // 38: vacio, sin flujos
    (b[0] as u32) != 0
}

fn con_lectura(o: &Path, d: &Path, m: &Metadata, buf: &mut Vec<u8>) -> io::Result<()> {
    let mut f = match OpenOptions::new().read(true).share_mode(1).open(o) { // nadie lo cambia mientras se lee
        Ok(f) => f,
        Err(e) if e.raw_os_error() == Some(32) => return con_api(o, d, m), // abierto para escribir en otro programa
        Err(e) => return Err(e),
    };
    if tiene_mas_flujos(&f) { drop(f); return con_api(o, d, m); }
    buf.clear();
    f.read_to_end(buf)?;
    let real = f.metadata()?;
    let mut s = OpenOptions::new().write(true).create_new(true).attributes(real.file_attributes() & BASICOS).open(d)?;
    let r = s.write_all(buf).and_then(|_| s.set_times(FileTimes::new().set_modified(real.modified()?).set_created(real.created()?)));
    drop(s);
    if r.is_err() { unsafe { SetFileAttributesW(ancho(d).as_ptr(), 0x80); } let _ = fs::remove_file(d); }
    r
}

impl Motor {
    fn poner(&self, t: Vec<Tarea>) {
        if t.is_empty() { return; }
        let mut c = self.cola.lock().unwrap();
        c.vivas += t.len(); c.lista.extend(t);
        self.aviso.notify_all();
    }
    fn error(&self, p: &Path, e: io::Error) { self.errores.lock().unwrap().insert(p.into(), e.to_string()); }
    // Pendiente que no es falla: un enlace, o ya habia otro archivo con ese nombre.
    fn aviso(&self, p: &Path, por: &str) { self.pendientes.lock().unwrap().push(format!("{}{}", corta(p), por)); }
    fn falla(&self, p: &Path, e: Option<io::Error>) {
        self.hubo_fallas.store(true, Relaxed);
        let por = self.errores.lock().unwrap().remove(p).or(e.map(|e| e.to_string())).map(|t| format!("  ({t})")).unwrap_or_default();
        self.aviso(p, &por);
    }

    fn trabajar(&self) {
        let mut buf = Vec::with_capacity(CHICO as usize + 1);
        loop {
            let t = {
                let mut c = self.cola.lock().unwrap();
                loop {
                    if let Some(t) = c.lista.pop() { break t; }
                    if c.vivas == 0 { return; }
                    c = self.aviso.wait(c).unwrap();
                }
            };
            match t {
                Tarea::Carpeta(o, d) => if !cancelado() { if let Err(e) = self.carpeta(&o, &d) { self.error(&o, e) } },
                Tarea::Archivos(o, d, v) => for (n, m) in v { if cancelado() { break; } self.archivo(&o.join(&n), &d.join(&n), &m, &mut buf) },
                Tarea::Revisar(o, d) => if let Err(e) = self.revisar(&o, &d) { self.falla(&o, Some(e)) },
                Tarea::RevisarArchivo(o, d) => match fs::symlink_metadata(&o) {
                    Ok(m) if m.is_symlink() => self.aviso(&o, "  (es un enlace, no se copia)"),
                    Ok(m) => self.comparar(&o, &m, fs::symlink_metadata(&d).ok()),
                    Err(e) => self.falla(&o, Some(e)),
                },
            }
            let mut c = self.cola.lock().unwrap();
            c.vivas -= 1;
            if c.vivas == 0 { self.aviso.notify_all(); }
        }
    }

    fn carpeta(&self, o: &Path, d: &Path) -> io::Result<()> {
        if let Err(e) = fs::create_dir(d) { if !d.is_dir() { return Err(e); } }
        else {
            let a = fs::symlink_metadata(o)?.file_attributes() & (BASICOS & !0x20);
            if a != 0 { unsafe { SetFileAttributesW(ancho(d).as_ptr(), a | 0x10); } }
        }
        let (mut tareas, mut lote) = (vec![], vec![]);
        for e in fs::read_dir(o)? {
            let e = e?; let m = e.metadata()?;
            if m.is_symlink() { continue; } // se informa al revisar
            if m.is_dir() { tareas.push(Tarea::Carpeta(e.path(), d.join(e.file_name()))); }
            else {
                lote.push((e.file_name(), m));
                if lote.len() == LOTE { tareas.push(Tarea::Archivos(o.into(), d.into(), std::mem::take(&mut lote))); }
            }
        }
        if !lote.is_empty() { tareas.push(Tarea::Archivos(o.into(), d.into(), lote)); }
        self.poner(tareas);
        Ok(())
    }

    fn archivo(&self, o: &Path, d: &Path, m: &Metadata, buf: &mut Vec<u8>) {
        let r = if m.file_size() <= CHICO && m.file_attributes() & ESPECIALES == 0 { con_lectura(o, d, m, buf) } else { con_api(o, d, m) };
        if let Err(e) = r {
            // Ya existia: no se toca, y la revision dira si es igual.
            if !matches!(e.raw_os_error(), Some(80) | Some(183)) && !cancelado() { self.error(o, e); }
        }
    }

    fn comparar(&self, o: &Path, m: &Metadata, copia: Option<Metadata>) {
        match copia {
            Some(x) if iguales(m, &x) => { self.iguales.fetch_add(1, Relaxed); }
            Some(_) if !self.errores.lock().unwrap().contains_key(o) => self.aviso(o, ""),
            _ => self.falla(o, None),
        }
    }

    fn revisar(&self, o: &Path, d: &Path) -> io::Result<()> {
        if !d.is_dir() { self.falla(o, None); return Ok(()); }
        let mut hay = HashMap::new();
        for e in fs::read_dir(d)? { let e = e?; hay.insert(e.file_name(), e.metadata()?); }
        let mut tareas = vec![];
        for e in fs::read_dir(o)? {
            let e = e?; let m = e.metadata()?; let n = e.file_name();
            if m.is_symlink() { self.aviso(&e.path(), "  (es un enlace, no se copia)"); continue; }
            if m.is_dir() { tareas.push(Tarea::Revisar(e.path(), d.join(n))); continue; }
            // Si no esta con las mismas mayusculas, se pregunta a Windows.
            let copia = hay.remove(&n).or_else(|| fs::symlink_metadata(d.join(&n)).ok());
            self.comparar(&e.path(), &m, copia);
        }
        self.poner(tareas);
        Ok(())
    }

    fn fase(&self, hilos: usize, t: Vec<Tarea>) {
        self.poner(t);
        std::thread::scope(|s| for _ in 0..hilos { s.spawn(|| self.trabajar()); });
    }
}

fn correr() -> io::Result<i32> {
    let a: Vec<OsString> = std::env::args_os().collect();
    if a.len() != 3 { return Err(io::Error::other("uso: motor-copia <hilos> <carpeta destino>")); }
    let hilos = a[1].to_string_lossy().parse::<usize>().map_err(io::Error::other)?.clamp(1, 64);
    let destino = larga(Path::new(&a[2]))?;
    if !destino.is_dir() { return Err(io::Error::other("no existe el destino")); }
    let real = fs::canonicalize(&destino)?.to_string_lossy().to_lowercase();

    let (mut copiar, mut revisar, mut sueltos) = (vec![], vec![], HashMap::<PathBuf, Vec<(OsString, Metadata)>>::new());
    let mut completa = false;
    for l in io::stdin().lock().lines() {
        let l = l?;
        if l.is_empty() { completa = true; break; }
        let o = larga(Path::new(&l))?;
        let m = fs::symlink_metadata(&o)?;
        let (Some(n), Some(padre)) = (o.file_name(), o.parent()) else { return Err(io::Error::other("origen sin nombre")) };
        let d = destino.join(n);
        if fs::canonicalize(padre)?.to_string_lossy().to_lowercase() == real { return Err(io::Error::other("el origen y el destino son la misma carpeta")); }
        if m.is_dir() {
            if Path::new(&real).starts_with(fs::canonicalize(&o)?.to_string_lossy().to_lowercase()) { return Err(io::Error::other("el destino esta dentro del origen")); }
            copiar.push(Tarea::Carpeta(o.clone(), d.clone()));
            revisar.push(Tarea::Revisar(o, d));
        } else {
            if !m.is_symlink() { sueltos.entry(padre.into()).or_default().push((n.into(), m)); }
            revisar.push(Tarea::RevisarArchivo(o, d));
        }
    }
    if !completa || revisar.is_empty() { return Err(io::Error::other("lista de origenes incompleta")); }
    for (padre, mut v) in sueltos {
        while !v.is_empty() { let resto = v.split_off(v.len().min(LOTE)); copiar.push(Tarea::Archivos(padre.clone(), destino.clone(), v)); v = resto; }
    }
    // Cerrar la entrada cancela. Tambien se detiene si el programa que lo llamo se cae.
    std::thread::spawn(|| { let _ = io::stdin().lock().read(&mut [0u8; 1]); CANCELAR.store(1, Relaxed); });

    let m = Motor { cola: Mutex::new(Cola { lista: vec![], vivas: 0 }), aviso: Condvar::new(), iguales: AtomicU64::new(0), errores: Mutex::default(), pendientes: Mutex::default(), hubo_fallas: AtomicBool::new(false) };
    m.fase(hilos, copiar);
    let corto = cancelado();
    m.fase(hilos, revisar);
    let mut s = format!("I {}\n", m.iguales.load(Relaxed));
    let mut p = std::mem::take(&mut *m.pendientes.lock().unwrap());
    p.sort();
    for x in &p { s.push_str(&format!("P {x}\n")); }
    io::stdout().write_all(s.as_bytes())?;
    Ok(if corto { 4 } else if m.hubo_fallas.load(Relaxed) { 3 } else if p.is_empty() { 0 } else { 1 })
}

fn main() {
    std::process::exit(correr().unwrap_or_else(|e| { eprintln!("ERROR: {e}"); 2 }));
}

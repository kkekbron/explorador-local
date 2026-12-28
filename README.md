**Español** | [English](README.en.md)

# Explorador local

Explorador de archivos para Windows 11, con aspecto parecido al de Windows. Funciona en tu equipo: el código no hace conexiones a internet propias ni envía datos. No necesita instalación.

![Lista con detalles](capturas/lista.png)

## Qué hace

- **Pestañas y doble panel.**
- **Copia rápida de muchos archivos chicos.** Usa un motor propio en Rust con 16 hilos y al final compara tamaño y fecha. Si el motor falta o falla, termina la copia con `robocopy`.
- **Pregunta antes de reemplazar.** Si un archivo ya existe, muestra la fecha y el tamaño de los dos y permite reemplazar, conservar ambos u omitir, uno por uno o todos.
- **Búsqueda con índice** en la carpeta y sus subcarpetas.
- **Vista previa con Espacio** de imágenes, PDF, texto, video y comprimidos.
- **Comprimidos como carpetas:** ver y extraer zip, rar, 7z y tar.
- **Renombrar varios archivos a la vez**, con opción de deshacer.
- **Ordenar archivos sueltos** en subcarpetas, con opción de deshacer.

![Doble panel](capturas/doble-panel.png)

![Búsqueda](capturas/busqueda.png)

## Descargar

Baja el ZIP desde [la última versión](https://github.com/kkekbron/explorador-local/releases/latest), extrae toda la carpeta y abre `Explorador local.exe`. Necesita Windows 11 de 64 bits.

**El programa no está firmado:** Windows puede mostrar un aviso de "editor desconocido". Si prefieres, compílalo tú desde el código.

## Compilar

Necesita Windows 11 de 64 bits. Usa el compilador que trae Windows, así que no hay que instalar nada. Desde la carpeta del proyecto:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Compilar.ps1
```

Crea `Explorador local.exe`. Mantén a su lado `Explorador local.exe.config`, que habilita las rutas largas.

El motor de copia es opcional: sin él, el programa usa `robocopy`. Para compilarlo necesitas [Rust](https://www.rust-lang.org/tools/install):

```powershell
cargo build --release --manifest-path motor/Cargo.toml
Copy-Item motor/target/release/motor-copia.exe .
```

## Atajos

| Tecla | Acción |
|---|---|
| Espacio | Vista previa |
| F2 | Cambiar nombre (con varios seleccionados, los renombra juntos) |
| F3 o Ctrl+F | Buscar |
| F5 | Actualizar |
| Ctrl+T / Ctrl+W | Abrir / cerrar pestaña |
| Alt+← / Alt+→ | Atrás / adelante |
| Alt+Enter | Propiedades |
| Ctrl+Shift+N | Nueva carpeta |

## Velocidad de copia

10.000 archivos de 4 KB en 100 carpetas, dentro del mismo disco, en un solo equipo y con antivirus activo:

| Disco | Motor propio | `robocopy` (respaldo) | Función de copia de Windows |
|---|---|---|---|
| SSD NVMe | 1,9 s | 7,3 s | 60 a 72 s |
| Disco mecánico | 2,2 s | 4,9 s | 33 a 35 s |

Las dos primeras columnas son la mediana de tres rondas e incluyen la comprobación final. La de Windows viene de otra sesión, con dos rondas, y usa `SHFileOperation` sin ventana, no el Explorador. La primera copia suele demorar más. Con archivos grandes la diferencia es mucho menor.

## Límites

- La comprobación de la copia mira tamaño y fecha, no el contenido.
- No abre RAR divididos en partes (`.part1.rar`) ni comprimidos con contraseña.
- La vista previa de PDF muestra hasta 15 páginas.
- Los archivos que están solo en la nube muestran miniatura y no se descargan para la vista previa.
- Windows no puede mandar a la papelera archivos con rutas de 260 letras o más: pregunta antes de borrarlos de forma permanente.
- Reemplazar un archivo no se puede deshacer: el anterior no va a la papelera. El cambio se hace recién cuando la copia nueva está completa.
- Al cortar y pegar, mueve los archivos la función de Windows, con sus propios avisos.
- Mover o renombrar archivos DWG, RVT o DGN puede romper sus referencias externas.
- Se ha probado principalmente en un solo equipo. Haz un respaldo antes de usarlo con archivos importantes.

## Archivos que guarda

Junto al programa crea `Registros`, `Indice` y `Fijados.txt`. Contienen nombres y rutas de tus archivos: **no los compartas**. El `.gitignore` ya los excluye.

## Licencia

[MIT](LICENSE).

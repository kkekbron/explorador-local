**Español** | [English](README.en.md)

# Explorador local

Explorador de archivos para Windows 11, con aspecto parecido al de Windows. Funciona en tu equipo: el código no hace conexiones a internet propias ni envía datos. No necesita instalación.

![Lista con detalles](capturas/lista.png)

## Qué hace

- **Pestañas y doble panel.**
- **Copia rápida de muchos archivos chicos.** Usa `robocopy` con 16 hilos y al final compara tamaño y fecha.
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

10.000 archivos de 4 KB en 100 carpetas, dentro del mismo disco. Dos rondas en un solo equipo, con antivirus activo:

| Disco | Explorador local | Función de copia de Windows |
|---|---|---|
| SSD NVMe | 5,7 y 6,1 s | 59,9 y 71,7 s |
| Disco mecánico | 5,0 y 4,6 s | 33,4 y 34,7 s |

Se comparó con `SHFileOperation` sin ventana, no con la ventana del Explorador. En otra prueba por red, con un archivo de 500 MB, no hubo diferencia.

## Límites

- La comprobación de la copia mira tamaño y fecha, no el contenido.
- No abre RAR divididos en partes (`.part1.rar`) ni comprimidos con contraseña.
- La vista previa de PDF muestra hasta 15 páginas.
- Los archivos que están solo en la nube muestran miniatura y no se descargan para la vista previa.
- Mover o renombrar archivos DWG, RVT o DGN puede romper sus referencias externas.
- Se ha probado principalmente en un solo equipo. Haz un respaldo antes de usarlo con archivos importantes.

## Archivos que guarda

Junto al programa crea `Registros`, `Indice` y `Fijados.txt`. Contienen nombres y rutas de tus archivos: **no los compartas**. El `.gitignore` ya los excluye.

## Licencia

[MIT](LICENSE).

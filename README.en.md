[Español](README.md) | **English**

# Explorador local

A file explorer for Windows 11 that looks similar to the one built into Windows. It runs on your computer: the code makes no internet connections of its own and sends no data. No installation needed.

The program's interface is in Spanish only.

![Details view](capturas/lista.png)

## Features

- **Tabs and dual pane.**
- **Fast copying of many small files.** Uses `robocopy` with 16 threads, then compares size and date.
- **Indexed search** in the current folder and its subfolders.
- **Preview with the Space key** for images, PDF, text, video and archives.
- **Archives as folders:** browse and extract zip, rar, 7z and tar.
- **Batch rename**, with undo.
- **Sort loose files** into subfolders, with undo.

![Dual pane](capturas/doble-panel.png)

![Search](capturas/busqueda.png)

## Download

Get the ZIP from [the latest release](https://github.com/kkekbron/explorador-local/releases/latest), extract the whole folder and open `Explorador local.exe`. Requires 64-bit Windows 11.

**The program is not signed:** Windows may show an "unknown publisher" warning. If you prefer, build it yourself from source.

## Build

Requires 64-bit Windows 11. It uses the compiler included with Windows, so there is nothing to install. From the project folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Compilar.ps1
```

This creates `Explorador local.exe`. Keep `Explorador local.exe.config` next to it; that file enables long paths.

## Shortcuts

| Key | Action |
|---|---|
| Space | Preview |
| F2 | Rename (with several items selected, renames them together) |
| F3 or Ctrl+F | Search |
| F5 | Refresh |
| Ctrl+T / Ctrl+W | Open / close tab |
| Alt+← / Alt+→ | Back / forward |
| Alt+Enter | Properties |
| Ctrl+Shift+N | New folder |

## Copy speed

10,000 files of 4 KB in 100 folders, copied within the same disk. Two rounds on a single computer, with antivirus running:

| Disk | Explorador local | Windows copy function |
|---|---|---|
| NVMe SSD | 5.7 and 6.1 s | 59.9 and 71.7 s |
| Hard disk | 5.0 and 4.6 s | 33.4 and 34.7 s |

The comparison is against `SHFileOperation` with no window, not the File Explorer window. In a separate network test with a single 500 MB file, there was no difference.

## Limitations

- The copy check compares size and date, not content.
- It does not open multi-part RAR files (`.part1.rar`) or password-protected archives.
- PDF preview shows up to 15 pages.
- Files stored only in the cloud show a thumbnail and are not downloaded for the preview.
- Moving or renaming DWG, RVT or DGN files can break their external references.
- It has been tested mainly on one computer. Make a backup before using it with important files.

## Files it stores

The program creates `Registros` (logs), `Indice` (search index) and `Fijados.txt` (pinned folders) next to itself. They contain names and paths of your files: **do not share them**. The `.gitignore` already excludes them.

## License

[MIT](LICENSE).

[Español](README.md) | **English**

# Explorador local

A file explorer for Windows 11 that looks similar to the one built into Windows. It runs on your computer: the code makes no internet connections of its own and sends no data. No installation needed.

The program's interface is in Spanish only.

![Details view](capturas/lista.png)

## Features

- **Tabs and dual pane.**
- **Fast copying of many small files.** Uses its own Rust engine with 16 threads, then compares size and date. If the engine is missing or fails, `robocopy` finishes the copy.
- **Asks before replacing.** If a file already exists, it shows the date and size of both and lets you replace, keep both or skip, one by one or all at once.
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

The copy engine is optional: without it, the program uses `robocopy`. To build it you need [Rust](https://www.rust-lang.org/tools/install):

```powershell
cargo build --release --manifest-path motor/Cargo.toml
Copy-Item motor/target/release/motor-copia.exe .
```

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

10,000 files of 4 KB in 100 folders, copied within the same disk, on a single computer with antivirus running:

| Disk | Own engine | `robocopy` (fallback) | Windows copy function |
|---|---|---|---|
| NVMe SSD | 1.9 s | 7.3 s | 60 to 72 s |
| Hard disk | 2.2 s | 4.9 s | 33 to 35 s |

The first two columns are the median of three rounds and include the final check. The Windows column comes from another session with two rounds, and uses `SHFileOperation` with no window, not File Explorer. The first copy usually takes longer. With large files the difference is much smaller.

## Limitations

- The copy check compares size and date, not content.
- It does not open multi-part RAR files (`.part1.rar`) or password-protected archives.
- PDF preview shows up to 15 pages.
- Files stored only in the cloud show a thumbnail and are not downloaded for the preview.
- Windows cannot send files with paths of 260 characters or more to the Recycle Bin: it asks before deleting them permanently.
- Replacing a file cannot be undone: the old one does not go to the Recycle Bin. The swap happens only once the new copy is complete.
- Cut and paste is done by the Windows move function, with its own prompts.
- Moving or renaming DWG, RVT or DGN files can break their external references.
- It has been tested mainly on one computer. Make a backup before using it with important files.

## Files it stores

The program creates `Registros` (logs), `Indice` (search index) and `Fijados.txt` (pinned folders) next to itself. They contain names and paths of your files: **do not share them**. The `.gitignore` already excludes them.

## License

[MIT](LICENSE).

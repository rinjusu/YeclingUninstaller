# Yecling Uninstaller

A fast, native Windows desktop uninstaller built in C# / WPF — inspired by **Bulk Crap Uninstaller (BCU)** and **Uninstall Tool**. Compiles into a single, zero-dependency standalone `.exe`.

![Yecling Uninstaller screenshot](Assets/screenshot.png)

## Features

- **Unified App Discovery**: Scans 64-bit & 32-bit `HKLM` and `HKCU` Windows Uninstall registries as well as **Microsoft Store (AppX)** packages, extracting real app icons asynchronously.
- **Batch Uninstaller (BCU-style)**: Check multiple apps to uninstall sequentially with progress tracking, optional **Quiet / Silent mode** (auto-detecting MSI, Inno Setup, NSIS, Squirrel, WiX, and AppX), and combined leftover cleanup afterward.
- **Deep Leftover Scanner & Safe Cleaner**: Automatically scans remaining install folders, `AppData` (`Local`/`Roaming`/`LocalLow`), `ProgramData`, Start Menu/Desktop shortcuts, and `SOFTWARE` registry keys.
  - Built-in **PathSafetyGuard** blocks protected OS directories and broad vendor roots.
  - Defaults to moving files/folders to the **Recycle Bin**.
  - Automatically exports `.reg` backups to `%LOCALAPPDATA%\YeclingUninstaller\Backups\` before deleting any registry key.
- **Force Remove**: Cleanly removes broken or orphaned uninstall registry entries and scans for remnants.
- **Startup Programs Manager**: View, enable/disable (using Windows' native `StartupApproved` state synced with Task Manager), or delete startup entries across Registry `Run` keys and Startup folders.
- **Inspector & Power Tools**: Instant search (`Ctrl+F`), category filters (Win32, Store, >100 MB, Last 30 Days, Orphaned), System Component / Windows Update toggles, RegEdit jump, Install Folder shortcut, System Restore shortcut, CSV/JSON export, Light/Dark theme toggle, and one-click **Run as Admin**.

## Building & Testing

Requires Windows with **.NET Framework 4.8** and MSBuild (included with Visual Studio Build Tools or .NET Framework).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This compiles the standalone executable to:

```
bin\Release\YeclingUninstaller.exe
```

## Safety Note

Always review items carefully before deleting them—especially when running **Scan Leftovers** on an app that is still installed. By default, deleted files are sent to the **Recycle Bin** and removed registry keys are backed up as `.reg` files in `%LOCALAPPDATA%\YeclingUninstaller\Backups\`.

## License

Licensed under the [MIT License](LICENSE).

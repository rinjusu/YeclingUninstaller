# Yecling Uninstaller

[![Downloads](https://img.shields.io/github/downloads/rinjusu/YeclingUninstaller/total?style=for-the-badge&label=DOWNLOADS&labelColor=555&color=4c1)](https://github.com/rinjusu/YeclingUninstaller/releases)
[![Latest Version](https://img.shields.io/github/v/release/rinjusu/YeclingUninstaller?style=for-the-badge&label=Version&color=555555)](https://github.com/rinjusu/YeclingUninstaller/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue?style=for-the-badge)](LICENSE)

A fast, native Windows desktop uninstaller built in C# / WPF.

![Yecling Uninstaller screenshot](Assets/screenshot.png)

## Features

- **Unified App Discovery**: Scans 64-bit & 32-bit well as **Microsoft Store (AppX)** packages.
- **Deep Leftover Scanner & Safe Cleaner**: Automatically scans remaining install folders.
  - Built-in **PathSafetyGuard** blocks protected OS directories and broad vendor roots.
  - Defaults to moving files/folders to the **Recycle Bin**.
  - Automatically exports .reg backups to `%LOCALAPPDATA%\YeclingUninstaller\Backups\` before deleting any registry key.
- **Force Remove**: Cleanly removes broken or orphaned uninstall registry entries and scans for remnants.
- **Startup Programs Manager**: View, enable/disable using Windows native `StartupApproved` state with Task Manager, or delete startup entries across Registry `Run` keys and Startup folders.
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

Always review items carefully before deleting them—especially when running **Scan Leftovers** on an app that is still installed. By default, deleted files are sent to the **Recycle Bin** and removed registry keys are backed up as **.reg** files in `%LOCALAPPDATA%\YeclingUninstaller\Backups\`.

## License

Licensed under the [MIT License](LICENSE).

<p align="center">
  <img src="assets/icon-1024.png" width="112" alt="MyUninstaller icon">
</p>

<h1 align="center">MyUninstaller</h1>

<p align="center">
  A free uninstaller for Windows that also removes what programs leave behind.<br>
  No ads, no tracking, no background service.
</p>

<p align="center">
  <img src="docs/screenshots/programs-dark.png" alt="All programs list in the dark theme" width="880">
</p>

## Why

Most uninstallers built into programs leave folders in AppData, keys in the registry and dead shortcuts in the Start menu. MyUninstaller runs the program's own uninstaller first, then scans for those leftovers and lets you choose what to remove. Files go to the Recycle Bin and every registry key is backed up before it is deleted, so nothing is lost by accident.

## Features

**Programs**
- Every installed program from the registry (64-bit, 32-bit and per-user), with icon, publisher, size, install date and version
- Instant search, sort by name, size or date, and pages for recently installed and large programs
- Uninstall several programs in one go, quietly where the uninstaller supports it
- Windows Store apps and built-in bloatware, with the apps Windows depends on kept out of the list
- Broken entries whose uninstaller is missing, removed with force uninstall

**Deep clean**
- Leftover scan after every uninstall: folders in Program Files, ProgramData and AppData, registry keys, dead shortcuts and stale uninstall entries
- Strict matching rules, so files of other programs, shared vendor folders and system folders are never offered
- You review a checkbox list before anything is removed
- Files go to the Recycle Bin, registry keys are exported to a `.reg` backup first
- Optional System Restore point before uninstalling

**Tools**
- **Startup:** turn programs that start with Windows on or off, the same way Task Manager does, so they can always be turned back on
- **Browser extensions:** Chrome, Edge, Brave and Firefox extensions per profile, with a button that opens the right management page
- **Install monitor:** records what an installer adds, so a later uninstall removes all of it
- **History:** every uninstall with the space it freed

<p align="center">
  <img src="docs/screenshots/startup.png" alt="Startup page with on and off switches" width="49%">
  <img src="docs/screenshots/history.png" alt="History page with total space freed" width="49%">
</p>
<p align="center">
  <img src="docs/screenshots/monitor.png" alt="Install monitor page" width="49%">
  <img src="docs/screenshots/settings.png" alt="Settings page" width="49%">
</p>

**Light theme too.** The app follows the Windows theme, or you can pick dark or light in Settings.

<p align="center">
  <img src="docs/screenshots/programs-light.png" alt="All programs list in the light theme" width="880">
</p>

## Install

1. Download `MyUninstaller-Setup-<version>.exe` from the [latest release](https://github.com/DilshanRanabahu/myuninstallerltw1/releases/latest) and run it. The installer is not code-signed, so if SmartScreen appears, click **More info**, then **Run anyway**
2. Accept the administrator prompt and follow the wizard
3. Leave "Open MyUninstaller" ticked on the last page

The app installs to `Program Files\MyUninstaller` with a Start menu shortcut (desktop shortcut optional). It always runs as administrator, because removing programs installed for all users and their leftovers needs it.

**Requirements:** Windows 10 version 2004 or newer, or Windows 11, 64-bit. Nothing else: the .NET runtime is included.

## Your data

Everything the app keeps stays in `%LOCALAPPDATA%\MyUninstaller` on your PC:

| What | Where |
|---|---|
| Registry backups (`.reg`), your way back | `Backups` |
| Uninstall history | `history.jsonl` |
| Install monitor records | `Monitor` |
| Settings | `settings.json` |

Nothing is sent anywhere. Uninstalling MyUninstaller keeps this folder, so the registry backups are never lost.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for the installer, [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`).

```powershell
# Run the app (Debug builds run without the administrator prompt)
dotnet run --project src/MyUninstaller

# Build the installer: dist\MyUninstaller-Setup-<version>.exe
powershell -ExecutionPolicy Bypass -File installer\build.ps1

# Dry run of the leftover scanner over every installed program (deletes nothing)
dotnet run --project tests/ScanCheck
```

| Path | What |
|---|---|
| `src/MyUninstaller` | The WPF app (C#, .NET 10, MVVM) |
| `tests/ScanCheck` | Dry run tool for the leftover matching rules |
| `installer` | Inno Setup script and build script |
| `assets` | App icon master and the script that draws it |
| [FEATURES.md](FEATURES.md) | Full feature list and the safety rules |
| [DESIGN.md](DESIGN.md) | UI design: layout, colours, type and components |

## Safety

Removing the wrong registry key or folder can break other programs, so the scanner is careful by design:

- Names must match the program exactly, after versions and punctuation are dropped
- Shared names (Microsoft, Common Files, Steam, Python and similar) never match
- Folders used by a program that is still installed are never offered
- System folders are never offered
- Nothing is removed until you tick it

See [FEATURES.md](FEATURES.md) for the complete list.

## License

[MIT](LICENSE). Free to use, change and share, including in commercial projects, as long as the license notice stays with the code.

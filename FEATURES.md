# Uninstaller: Features List

**Tech stack:** C# + .NET 10 (LTS) + WPF (MVVM, `CommunityToolkit.Mvvm`). Target `net10.0-windows10.0.19041.0`, so Windows 10 2004 or newer (needed for the Store app API).

**Goal:** An uninstaller like IObit Uninstaller, but free, ad-free and fast.

---

## Phase 1: Core features (MVP) · done

Built in `src/MyUninstaller`. Not yet tested against a real uninstall (only the confirm / cancel path).

1. **Installed programs list:** Read programs from all three registry locations: `HKLM` (64-bit and 32-bit) and `HKCU`. Hide system components and Windows updates.
2. **Program details:** Name, icon, publisher, version, size, install date and install location.
3. **Search and sort:** Instant search by name. Sort by name, size or date.
4. **Uninstall:** Run the program's own uninstaller (`UninstallString`). Use `msiexec` for MSI programs.
5. **Refresh:** Refresh the list automatically after an uninstall finishes.

## Phase 2: Deep clean (IObit's main feature) · done

Tested end to end on a fake current-user program. Restore point and HKLM / Program Files leftovers need the app to run as administrator and are not tested yet.

6. **Leftover scan:** After an uninstall, find what was left behind:
   - Folders: `Program Files`, `ProgramData`, `AppData\Local`, `AppData\Local\Programs`, `AppData\LocalLow`, `AppData\Roaming`
   - Registry keys: `HKCU\Software`, `HKLM\Software` (64-bit and 32-bit)
   - Shortcuts: Start Menu and Desktop shortcuts whose target is gone
   - The program's own Uninstall entry, if the uninstaller left it
7. **Safe delete:** Show the leftovers in a checkbox list. Delete only the items the user selects. Files and folders go to the Recycle Bin.
8. **Registry backup:** Export a `.reg` backup before deleting any registry keys (`%LOCALAPPDATA%\MyUninstaller\Backups`). A key whose backup fails is not deleted.
9. **Restore point:** Optionally create a Windows System Restore point before uninstalling.

**Matching rules (safety):**
- Folder and key names must match the program's base name exactly, after dropping versions, architecture and punctuation ("WinRAR 7.23 (64-bit)" → `winrar`)
- `Vendor\Product` matches only inside a folder or key named after the program's publisher
- Generic and shared names (Microsoft, Common Files, Cache, Steam, Python…) never match
- Nothing inside, or containing, a folder that a still-installed program uses
- Nothing that is, or contains, a system folder (Program Files, AppData, Start Menu…)
- If another installed program has the same base name, only path-based matches are used
- Microsoft programs only get path-based matches: their names ("Copilot", "Teams") are reused by other vendors
- After deleting `Vendor\Product`, an empty `Vendor` folder or key is removed too

**Dry run:** `dotnet run --project tests/ScanCheck` lists what the scanner would offer for every installed program, as if each one had just been removed. It deletes nothing. Run it after changing any matching rule and read the list for anything that belongs to another program.

## Phase 3: Advanced features · done

Force uninstall, quiet option and broken entries tested on a fake program. Removing a Store app is not tested yet (it would remove a real app).

10. **Batch uninstall:** Select several programs and remove them in one go.
11. **Force uninstall:** Remove broken programs that have no working uninstaller by deleting their files and registry entries directly. Right-click → Force uninstall. Runs the leftover scan as if the program were already removed (its own Uninstall entry included), and the user reviews every item before anything is deleted.
12. **Quiet uninstall:** For programs that support it, uninstall without popups using `QuietUninstallString`; MSI uses `/x {code} /passive /norestart`. Offered in the confirm dialog only when a selected program supports it; on by default for batches.
13. **Windows Store apps:** Remove UWP / Store apps and built-in bloatware (current user, through `PackageManager`; no admin needed). Own sidebar page. System-signed apps and apps Windows depends on (Microsoft Store, App Installer / winget, Windows Security, media codecs) are never listed. No leftover scan, Windows cleans up Store app folders itself.
14. **Broken entries cleanup:** A program whose registered uninstaller file no longer exists is marked "Uninstaller missing" and listed on the Broken entries page. Uninstalling a broken entry goes straight to force uninstall.

## Phase 4: Extras · done

Install monitor, history and the startup switch tested end to end on a fake program and a fake Run value. All-users startup items need admin and are not tested. The extension list was checked against real profiles; the Manage button was not clicked during testing.

15. **Startup manager:** Turn programs that start with Windows on or off. Lists the `Run` keys (current user, all users 64- and 32-bit) and both Startup folders. Turning an item off works like Task Manager: it writes the `StartupApproved` value (`02…` on, `03` + time off) and never deletes the entry, so it can always be turned back on. All-users items need admin.
16. **Browser extensions:** List Chrome, Edge, Brave and Firefox extensions per profile, with name (localized `__MSG_` names resolved), version, icon and on/off state. Browser components are hidden. Removal is done in the browser: **Manage** opens `chrome://extensions/?id=…` (or the Edge / Brave / Firefox equivalent) in the right profile. Deleting extension folders directly is avoided because browsers then report the profile as corrupted or reinstall the extension.
17. **Install monitor:** Snapshot before an install and after it: folders two levels deep in Program Files, ProgramData and AppData, Start Menu and Desktop shortcuts, `Software` registry keys two levels deep (current user, all users 64- and 32-bit), and Uninstall entries. The difference is shown for review, named after the new Uninstall entry, and saved to `%LOCALAPPDATA%\MyUninstaller\Monitor`. When that program is uninstalled later, every recorded item that still exists is added to the leftover list, under the same safety rules as everything else.
18. **History log:** Every uninstall is appended to `%LOCALAPPDATA%\MyUninstaller\history.jsonl` (name, publisher, result, space freed, leftovers removed). The History page shows the total freed and a list, with a two-click Clear.

**Install monitor safety rules:**
- Windows' own and constantly changing locations are never recorded (`Microsoft`, `Temp`, `Packages`, `Classes`, `Policies`, …)
- Only the top-most new folder or key is kept, and items inside an already offered folder or key are merged into it
- Recorded Uninstall entries are never offered: an installer can also register a bundled runtime that other programs need
- A recorded top-level vendor folder or key is skipped while another installed program uses that name or comes from that publisher

---

## UI / UX

- Dark / Light theme: follows the Windows theme, or pick one in Settings
- **Settings page:** theme, starting choices for the uninstall dialog (leftover scan, quiet batches, restore point), the Recently installed window (7 / 14 / 30 days) and the Large programs threshold (100 MB / 500 MB / 1 GB), and the app's own data (registry backups with open and two-click delete, history and record counts, the data folder). Saved to `%LOCALAPPDATA%\MyUninstaller\settings.json`; every change applies right away
- Right-click menu on a program: Uninstall, Open folder, Open in Registry, Search on Google
- Filters for large programs, recently installed programs and programs unused for a long time
- Launches with admin rights automatically (UAC manifest)

## Build and install

- `powershell -ExecutionPolicy Bypass -File installer\build.ps1` publishes the Release build (self-contained, single file, ReadyToRun) to `dist\publish` and builds the install wizard `dist\MyUninstaller-Setup-<version>.exe` with Inno Setup 6 (`installer\MyUninstaller.iss`)
- The wizard installs to `Program Files\MyUninstaller`, adds a Start menu shortcut (desktop shortcut optional), registers its own uninstall entry and offers "Open MyUninstaller" on the last page
- The Release exe carries a `requireAdministrator` manifest, so the app always opens as administrator; opening it from the wizard needs no second prompt
- Uninstalling the app keeps `%LOCALAPPDATA%\MyUninstaller` (history, registry backups, install records, settings)
- Keep the `AppId` in the `.iss` file unchanged: Windows uses it to recognize updates
- App icon: a graphite tile with a 3 × 3 grid whose top-right tile lifts out in teal. `assets\make-icon.ps1 <folder>` draws it from code (16 to 256 px `app.ico`, a 64 px PNG for the sidebar, a 1024 px master in `assets\icon-1024.png`). 16 to 24 px are snapped to whole pixels without the dashed slot. Copy `app.ico` and `icon-64.png` to `src\MyUninstaller\Assets` after changing it. The `.exe`, window, taskbar, sidebar and install wizard all use it

## Performance goals

- App opens in under 1 second
- A list of 300+ programs loads within 1 second
- Leftover scan runs in the background without freezing the UI
- RAM usage under 100 MB
- No ads, no tracking, no background service

## Optimization techniques

- Registry scan and leftover scan run `async` / in parallel
- `VirtualizingStackPanel` for the list (UI virtualization)
- Icons are lazy loaded and cached
- ReadyToRun + single-file `.exe` build
- No unnecessary libraries

## Cautions

- Deleting the wrong registry key can break other programs. Always back up first and ask the user to confirm before deleting.
- Some programs cannot be uninstalled without admin rights.

using System.IO;
using Microsoft.Win32;
using MyUninstaller.Models;
using MyUninstaller.Native;

namespace MyUninstaller.Services;

/// <summary>
/// Finds folders, shortcuts and registry keys a removed program left behind.
///
/// Safety rules, in order of importance:
/// 1. Nothing inside, or containing, a folder that a still-installed program uses.
/// 2. Nothing that is a system or shared location (Program Files itself, AppData itself...).
/// 3. Name matches are exact (after dropping versions, architecture and punctuation),
///    never partial, and never for generic or shared names (see <see cref="Naming.Denied"/>).
/// 4. If another installed program has the same base name, only path-based matches are used.
/// </summary>
public sealed class LeftoverScanner
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string RoamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Folders whose direct children (and grandchildren) are searched by name.</summary>
    internal static readonly string[] SearchRoots =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        LocalAppData,
        Path.Combine(LocalAppData, "Programs"),
        RoamingAppData,
        Path.Combine(UserProfile, "AppData", "LocalLow"),
    ];

    /// <summary>Never offered for deletion, and never a parent of something offered.</summary>
    internal static readonly string[] SystemPaths =
    [
        .. SearchRoots,
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        UserProfile,
        Path.Combine(UserProfile, "AppData"),
        Path.Combine(UserProfile, "Downloads"),
    ];

    private static readonly (RegistryHive Hive, RegistryView View, string Display)[] RegistryRoots =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64, @"HKEY_CURRENT_USER\Software\"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"HKEY_LOCAL_MACHINE\SOFTWARE\"),
        (RegistryHive.LocalMachine, RegistryView.Registry32, @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\"),
    ];

    private readonly List<string> _protected;
    private readonly HashSet<string> _remainingKeys;
    private readonly HashSet<string> _remainingPublishers;

    /// <param name="remaining">Programs that are still installed after the uninstall.</param>
    public LeftoverScanner(IEnumerable<InstalledProgram> remaining)
    {
        var list = remaining.ToList();
        _protected = list.Select(p => Normalize(p.InstallLocation)).Where(p => p.Length > 3).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _remainingKeys = list.Select(p => Naming.Key(Naming.BaseName(p.Name))).ToHashSet(StringComparer.Ordinal);
        _remainingPublishers = list.Select(p => Naming.Key(p.Publisher)).Where(k => k.Length >= 3).ToHashSet(StringComparer.Ordinal);
    }

    public List<Leftover> Scan(InstalledProgram program, CancellationToken token)
    {
        var found = new List<Leftover>();
        // Windows removes a Store app's own folders (Packages\..., WindowsApps\...) itself.
        if (program.IsStoreApp) return found;

        var baseName = Naming.BaseName(program.Name);
        var key = Naming.Key(baseName);
        var publisherKey = Naming.Key(program.Publisher);
        var installDir = Normalize(program.InstallLocation);

        // Name matches only when the name is specific enough and not shared with a program still installed.
        // Microsoft product names ("Copilot", "Teams", "Edge") are reused by other vendors and Microsoft
        // shares folders between products, so Microsoft programs only get path-based matches.
        var byName = key.Length >= 3 && !Naming.Denied.Contains(key) && !_remainingKeys.Contains(key) &&
                     !publisherKey.StartsWith("microsoft", StringComparison.Ordinal);

        // ---- Folders ----
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (installDir.Length > 3 && Directory.Exists(installDir) && IsSafe(installDir))
            folders.Add(installDir);

        if (byName)
        {
            foreach (var root in SearchRoots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                foreach (var dir in SafeDirectories(root))
                {
                    var name = Path.GetFileName(dir);
                    var dirKey = Naming.Key(name);
                    if (dirKey == key)
                    {
                        if (IsSafe(dir)) folders.Add(dir);
                        continue;
                    }
                    // Publisher\Product, e.g. "Ollama Inc." → AppData\Local\Ollama\Ollama.
                    // Only inside a folder named after this program's publisher, so
                    // "JetBrains\Git" is never taken for "Git".
                    if (!IsPublisherFolder(dirKey, publisherKey) || Naming.Denied.Contains(dirKey)) continue;
                    // An empty publisher folder, e.g. "R.G. Mechanics" after its last game was removed.
                    if (IsEmptyFolder(dir) && IsSafe(dir))
                    {
                        folders.Add(dir);
                        continue;
                    }
                    foreach (var sub in SafeDirectories(dir))
                        if (Naming.Key(Path.GetFileName(sub)) == key && IsSafe(sub))
                            folders.Add(sub);
                }
            }
        }

        // ---- Shortcuts (Start Menu and Desktop) whose target is gone ----
        var shortcuts = new List<string>();
        foreach (var programsDir in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }
                     .Select(Environment.GetFolderPath).Where(Directory.Exists))
        {
            token.ThrowIfCancellationRequested();

            // A Start Menu folder named after the program, holding only dead shortcuts.
            if (byName)
            {
                foreach (var dir in SafeDirectories(programsDir))
                {
                    if (Naming.Key(Path.GetFileName(dir)) != key) continue;
                    var links = SafeFiles(dir, recursive: true).ToList();
                    if (links.All(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && IsDeadShortcut(f, installDir, folders, key, byName, requireMatch: false)))
                        folders.Add(dir);
                }
            }

            foreach (var lnk in SafeFiles(programsDir, recursive: true))
                if (lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && IsDeadShortcut(lnk, installDir, folders, key, byName, requireMatch: true))
                    shortcuts.Add(lnk);
        }
        foreach (var desktop in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }
                     .Select(Environment.GetFolderPath).Where(Directory.Exists))
        {
            foreach (var lnk in SafeFiles(desktop, recursive: false))
                if (lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && IsDeadShortcut(lnk, installDir, folders, key, byName, requireMatch: true))
                    shortcuts.Add(lnk);
        }

        // Drop anything already covered by a folder that will be removed as a whole.
        var folderList = folders.ToList();
        foreach (var dir in folderList.Where(d => !folderList.Any(other => IsInside(d, other))))
            found.Add(new Leftover
            {
                Kind = LeftoverKind.Folder,
                Path = dir,
                ProgramName = program.Name,
                SizeBytes = ProgramScanner.MeasureFolder(dir, token),
            });
        foreach (var lnk in shortcuts.Distinct(StringComparer.OrdinalIgnoreCase).Where(f => !folderList.Any(d => IsInside(f, d))))
            found.Add(new Leftover
            {
                Kind = LeftoverKind.Shortcut,
                Path = lnk,
                ProgramName = program.Name,
                SizeBytes = SafeLength(lnk),
            });

        // ---- Registry: Software\<Name> and Software\<Publisher>\<Name> ----
        if (byName)
        {
            foreach (var (hive, view, display) in RegistryRoots)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var software = baseKey.OpenSubKey("SOFTWARE");
                    if (software is null) continue;

                    foreach (var name in software.GetSubKeyNames())
                    {
                        var nameKey = Naming.Key(name);
                        if (nameKey == key)
                        {
                            found.Add(RegistryLeftover(program, hive, view, "SOFTWARE\\" + name, display + name));
                            continue;
                        }
                        if (!IsPublisherFolder(nameKey, publisherKey) || Naming.Denied.Contains(nameKey)) continue;

                        using var vendor = software.OpenSubKey(name);
                        if (vendor is null) continue;
                        foreach (var sub in vendor.GetSubKeyNames())
                            if (Naming.Key(sub) == key)
                                found.Add(RegistryLeftover(program, hive, view, $"SOFTWARE\\{name}\\{sub}", $"{display}{name}\\{sub}"));
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
            }
        }

        // The program's own Uninstall entry, when the uninstaller left it behind.
        if (!ProgramScanner.IsGone(program))
            found.Add(RegistryLeftover(program, program.Hive, program.View,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + program.KeyName, program.RegistryPath));

        AddRecorded(program, found, token);

        // The same key can show up twice on 32-bit Windows, where both HKLM views are one.
        return RemoveNested(found.DistinctBy(l => l.Path, StringComparer.OrdinalIgnoreCase).ToList());
    }

    /// <summary>
    /// Items the install monitor saw this program's installer create. Each one must still exist and
    /// pass the same safety checks as everything else. A top-level vendor folder or key is skipped
    /// while another installed program uses that name or comes from that publisher.
    /// </summary>
    private void AddRecorded(InstalledProgram program, List<Leftover> found, CancellationToken token)
    {
        List<InstallRecord> records;
        try { records = InstallMonitor.For(program); }
        catch { return; }

        var folders = found.Where(l => l.Kind == LeftoverKind.Folder).Select(l => l.Path).ToList();
        foreach (var item in records.SelectMany(r => r.Items))
        {
            token.ThrowIfCancellationRequested();
            switch (item.Kind)
            {
                case LeftoverKind.Folder:
                case LeftoverKind.Shortcut:
                    var path = Normalize(item.Path);
                    var isFolder = Directory.Exists(path);
                    if (!isFolder && !File.Exists(path)) continue;
                    if (!IsSafe(path) || IsSharedVendor(path)) continue;
                    if (folders.Any(f => f.Equals(path, StringComparison.OrdinalIgnoreCase) || IsInside(path, f))) continue;
                    found.Add(new Leftover
                    {
                        Kind = isFolder ? LeftoverKind.Folder : LeftoverKind.Shortcut,
                        Path = path,
                        ProgramName = program.Name,
                        SizeBytes = isFolder ? ProgramScanner.MeasureFolder(path, token) : SafeLength(path),
                    });
                    if (isFolder) folders.Add(path);
                    break;

                case LeftoverKind.RegistryKey:
                    var parts = item.SubKey.Split('\\');
                    if (parts.Length < 2 || !parts[0].Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase)) continue;
                    var top = Naming.Key(parts[1]);
                    // Uninstall entries are left to the code above: an install can also register a
                    // bundled runtime that other programs still need.
                    if (item.SubKey.StartsWith(UninstallKeyPath, StringComparison.OrdinalIgnoreCase)) continue;
                    if (Naming.Denied.Contains(top)) continue;
                    if (parts.Length == 2 && IsSharedName(top)) continue;
                    if (!KeyExists(item.Hive, item.View, item.SubKey)) continue;
                    found.Add(new Leftover
                    {
                        Kind = LeftoverKind.RegistryKey,
                        Path = item.Path,
                        ProgramName = program.Name,
                        Hive = item.Hive,
                        View = item.View,
                        SubKey = item.SubKey,
                    });
                    break;
            }
        }
    }

    /// <summary>
    /// A recorded "Vendor" folder or key covers the "Vendor\Product" the name scan found: keep only
    /// the outer one, so the inner one isn't reported as failed once the outer one is gone.
    /// </summary>
    private static List<Leftover> RemoveNested(List<Leftover> items) =>
        items.Where(l => !items.Any(o => !ReferenceEquals(o, l) && o.IsRegistry == l.IsRegistry && (l.IsRegistry
            ? o.Hive == l.Hive && o.View == l.View && l.SubKey.StartsWith(o.SubKey + "\\", StringComparison.OrdinalIgnoreCase)
            : o.Kind == LeftoverKind.Folder && IsInside(l.Path, o.Path)))).ToList();

    private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

    /// <summary>A folder directly under a search root whose name another installed program still uses.</summary>
    private bool IsSharedVendor(string path)
    {
        var parent = Path.GetDirectoryName(path) ?? "";
        return SearchRoots.Any(r => Normalize(r).Equals(parent, StringComparison.OrdinalIgnoreCase)) &&
               IsSharedName(Naming.Key(Path.GetFileName(path)));
    }

    private bool IsSharedName(string key) =>
        key.Length < 3 || _remainingKeys.Contains(key) ||
        _remainingPublishers.Any(p => p == key || (key.Length >= 4 && p.StartsWith(key, StringComparison.Ordinal)));

    private static bool KeyExists(RegistryHive hive, RegistryView view, string subKey)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey);
            return key is not null;
        }
        catch { return false; }
    }

    /// <summary>"Ollama" matches publisher "Ollama Inc.", "Kakao" matches "Kakao Corp".</summary>
    private static bool IsPublisherFolder(string folderKey, string publisherKey) =>
        publisherKey.Length >= 3 && folderKey.Length >= 3 &&
        (folderKey == publisherKey || (folderKey.Length >= 4 && publisherKey.StartsWith(folderKey, StringComparison.Ordinal)));

    private static Leftover RegistryLeftover(InstalledProgram program, RegistryHive hive, RegistryView view, string subKey, string display) => new()
    {
        Kind = LeftoverKind.RegistryKey,
        Path = display,
        ProgramName = program.Name,
        Hive = hive,
        View = view,
        SubKey = subKey,
    };

    /// <summary>
    /// A shortcut that clearly belongs to the program and whose target is gone, or will be once the
    /// folders found for this program are removed ("Uninstall X.lnk" pointing into AppData\X).
    /// </summary>
    private static bool IsDeadShortcut(string lnk, string installDir, ICollection<string> removing, string key, bool byName, bool requireMatch)
    {
        var target = ShellLink.GetTarget(lnk);
        if (target.Length == 0) return false;               // advertised MSI shortcut or unreadable
        var normalized = Normalize(target);
        var intoRemoved = removing.Any(f => IsInside(normalized, Normalize(f)));
        if (!intoRemoved && (File.Exists(target) || Directory.Exists(target))) return false;
        if (!requireMatch || intoRemoved) return true;

        if (installDir.Length > 3 && IsInside(normalized, installDir)) return true;
        if (!byName) return false;
        // "Uninstall Call of Juarez - Gunslinger.lnk" belongs to "Call of Juarez - Gunslinger" too.
        var name = Path.GetFileNameWithoutExtension(lnk);
        if (name.StartsWith("Uninstall ", StringComparison.OrdinalIgnoreCase)) name = name["Uninstall ".Length..];
        return Naming.Key(Naming.BaseName(name)) == key;
    }

    /// <summary>True for a drive root, a system / shared folder, or anything that contains one.</summary>
    internal static bool IsSystemPath(string path)
    {
        path = Normalize(path);
        if (path.Length <= 3) return true;
        foreach (var system in SystemPaths)
        {
            var s = Normalize(system);
            if (s.Length > 0 && (path.Equals(s, StringComparison.OrdinalIgnoreCase) || IsInside(s, path)))
                return true;
        }
        return false;
    }

    private bool IsSafe(string path)
    {
        path = Normalize(path);
        if (path.Length <= 3) return false;                 // drive root
        foreach (var system in SystemPaths)
        {
            var s = Normalize(system);
            if (s.Length > 0 && (path.Equals(s, StringComparison.OrdinalIgnoreCase) || IsInside(s, path)))
                return false;                               // is, or contains, a system folder
        }
        foreach (var p in _protected)
            if (path.Equals(p, StringComparison.OrdinalIgnoreCase) || IsInside(path, p) || IsInside(p, path))
                return false;                               // belongs to, or holds, an installed program
        return true;
    }

    internal static bool IsInside(string path, string folder) =>
        path.Length > folder.Length + 1 &&
        path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) &&
        path[folder.Length] == '\\';

    internal static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'))).TrimEnd('\\'); }
        catch { return ""; }
    }

    private static IEnumerable<string> SafeDirectories(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).ToList()
                : [];
        }
        catch { return []; }
    }

    private static IEnumerable<string> SafeFiles(string dir, bool recursive)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = recursive,
                AttributesToSkip = FileAttributes.ReparsePoint,
            }).ToList();
        }
        catch { return []; }
    }

    private static bool IsEmptyFolder(string dir)
    {
        try { return !Directory.EnumerateFileSystemEntries(dir).Any(); }
        catch { return false; }
    }

    private static long SafeLength(string file)
    {
        try { return new FileInfo(file).Length; } catch { return 0; }
    }
}

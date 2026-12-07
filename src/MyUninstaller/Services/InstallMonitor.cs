using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using MyUninstaller.Models;

namespace MyUninstaller.Services;

/// <summary>One thing an install created, saved so it can be removed later.</summary>
public sealed record RecordItem
{
    public LeftoverKind Kind { get; init; }
    /// <summary>File system path, or the full registry path as regedit shows it.</summary>
    public string Path { get; init; } = "";
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
    public string SubKey { get; init; } = "";
}

/// <summary>What one monitored install added to the system.</summary>
public sealed record InstallRecord
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = "";
    public string Publisher { get; init; } = "";
    /// <summary>The Uninstall key name the install created, when it created one.</summary>
    public string UninstallKey { get; init; } = "";
    public DateTime Date { get; init; }
    public List<RecordItem> Items { get; init; } = [];
}

/// <summary>Everything the monitor compares: folders, shortcuts, registry keys, Uninstall entries, Run values.</summary>
public sealed class SystemSnapshot
{
    public HashSet<string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Shortcuts { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>"hive|view|subkey"</summary>
    public HashSet<string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> UninstallKeys { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Takes a snapshot before an install and one after, and keeps the difference. When that program
/// is uninstalled later, the leftover scan offers every recorded item that still exists.
/// </summary>
public static class InstallMonitor
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Registry subtrees that change all the time or belong to Windows.</summary>
    private static readonly HashSet<string> SkippedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Classes", "Microsoft", "Policies", "WOW6432Node", "Wow6432Node", "RegisteredApplications", "Clients",
    };

    /// <summary>Folders that change all the time or belong to Windows.</summary>
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Temp", "Microsoft", "Packages", "CrashDumps", "D3DSCache", "Windows", "WindowsApps",
        "Package Cache", "Microsoft_Corporation", "History", "Comms", "ConnectedDevicesPlatform",
        "PeerDistRepub", "IsolatedStorage", "Publishers", "fontconfig", "pip", "npm-cache", "NuGet",
    };

    private static readonly (RegistryHive Hive, RegistryView View, string Display)[] SoftwareRoots =
    [
        (RegistryHive.CurrentUser, RegistryView.Registry64, @"HKEY_CURRENT_USER\Software\"),
        (RegistryHive.LocalMachine, RegistryView.Registry64, @"HKEY_LOCAL_MACHINE\SOFTWARE\"),
        (RegistryHive.LocalMachine, RegistryView.Registry32, @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\"),
    ];

    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static SystemSnapshot Take(CancellationToken token)
    {
        var s = new SystemSnapshot();

        foreach (var root in LeftoverScanner.SearchRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            foreach (var dir in Dirs(root))
            {
                if (SkippedFolders.Contains(System.IO.Path.GetFileName(dir)) || IsOwnFolder(dir)) continue;
                s.Folders.Add(dir);
                foreach (var sub in Dirs(dir)) s.Folders.Add(sub);
            }
        }

        foreach (var dir in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }.Select(Environment.GetFolderPath))
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var sub in Dirs(dir)) s.Shortcuts.Add(sub);
            foreach (var f in Files(dir, recursive: true)) s.Shortcuts.Add(f);
        }
        foreach (var dir in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory }.Select(Environment.GetFolderPath))
            if (Directory.Exists(dir))
                foreach (var f in Files(dir, recursive: false).Where(f => f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
                    s.Shortcuts.Add(f);

        foreach (var (hive, view, _) in SoftwareRoots)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var software = baseKey.OpenSubKey("SOFTWARE");
                if (software is null) continue;
                foreach (var name in software.GetSubKeyNames())
                {
                    if (SkippedKeys.Contains(name)) continue;
                    s.Keys.Add(KeyId(hive, view, name));
                    try
                    {
                        using var vendor = software.OpenSubKey(name);
                        if (vendor is null) continue;
                        foreach (var sub in vendor.GetSubKeyNames())
                            s.Keys.Add(KeyId(hive, view, name + "\\" + sub));
                    }
                    catch (Exception ex) when (IsAccess(ex)) { }
                }
            }
            catch (Exception ex) when (IsAccess(ex)) { }

            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(UninstallPath);
                if (uninstall is not null)
                    foreach (var name in uninstall.GetSubKeyNames())
                        s.UninstallKeys.Add(KeyId(hive, view, name));
            }
            catch (Exception ex) when (IsAccess(ex)) { }
        }

        return s;
    }

    /// <summary>What appeared between the two snapshots, with the program the install registered (if any).</summary>
    public static InstallRecord Diff(SystemSnapshot before, SystemSnapshot after)
    {
        var items = new List<RecordItem>();

        // Folders: keep only the top-most new folder.
        var newFolders = after.Folders.Except(before.Folders, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var dir in newFolders.Where(d => !newFolders.Any(o => LeftoverScanner.IsInside(d, o))).Order(StringComparer.OrdinalIgnoreCase))
            items.Add(new RecordItem { Kind = LeftoverKind.Folder, Path = dir });

        var newShortcuts = after.Shortcuts.Except(before.Shortcuts, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var path in newShortcuts.Where(p => !newShortcuts.Any(o => LeftoverScanner.IsInside(p, o))).Order(StringComparer.OrdinalIgnoreCase))
            items.Add(new RecordItem
            {
                Kind = Directory.Exists(path) ? LeftoverKind.Folder : LeftoverKind.Shortcut,
                Path = path,
            });

        var newKeys = after.Keys.Except(before.Keys, StringComparer.OrdinalIgnoreCase).Select(ParseKeyId).ToList();
        foreach (var k in newKeys.Where(k => !newKeys.Any(o => o.Hive == k.Hive && o.View == k.View && k.Sub.StartsWith(o.Sub + "\\", StringComparison.OrdinalIgnoreCase))))
            items.Add(RegistryItem(k.Hive, k.View, "SOFTWARE\\" + k.Sub));

        // A new Uninstall entry names the program.
        string name = "", publisher = "", uninstallKey = "";
        foreach (var id in after.UninstallKeys.Except(before.UninstallKeys, StringComparer.OrdinalIgnoreCase))
        {
            var (hive, view, sub) = ParseKeyId(id);
            var subKey = UninstallPath + "\\" + sub;
            if (name.Length > 0) continue;
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(subKey);
                if (key?.GetValue("DisplayName") is string n && n.Trim().Length > 0)
                {
                    name = n.Trim();
                    publisher = (key.GetValue("Publisher") as string ?? "").Trim();
                    uninstallKey = sub;
                }
            }
            catch (Exception ex) when (IsAccess(ex)) { }
        }

        return new InstallRecord { Name = name, Publisher = publisher, UninstallKey = uninstallKey, Date = DateTime.Now, Items = items };
    }

    private static RecordItem RegistryItem(RegistryHive hive, RegistryView view, string subKey)
    {
        var display = hive == RegistryHive.CurrentUser ? "HKEY_CURRENT_USER\\" : "HKEY_LOCAL_MACHINE\\";
        var shown = view == RegistryView.Registry32 && hive == RegistryHive.LocalMachine
            ? "SOFTWARE\\WOW6432Node" + subKey["SOFTWARE".Length..]
            : hive == RegistryHive.CurrentUser ? "Software" + subKey["SOFTWARE".Length..] : subKey;
        return new RecordItem { Kind = LeftoverKind.RegistryKey, Path = display + shown, Hive = hive, View = view, SubKey = subKey };
    }

    // ---- Saved records ----

    private static string Folder => AppData.Ensure("Monitor");

    public static void Save(InstallRecord record) =>
        File.WriteAllText(System.IO.Path.Combine(Folder, record.Id + ".json"), JsonSerializer.Serialize(record, Json));

    public static void Delete(InstallRecord record)
    {
        try { File.Delete(System.IO.Path.Combine(Folder, record.Id + ".json")); } catch (IOException) { }
    }

    public static List<InstallRecord> Load()
    {
        var list = new List<InstallRecord>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
            {
                try
                {
                    if (JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(file), Json) is { } r) list.Add(r);
                }
                catch (Exception ex) when (ex is IOException or JsonException) { }
            }
        }
        catch (IOException) { }
        return list.OrderByDescending(r => r.Date).ToList();
    }

    /// <summary>Records that belong to this program: same Uninstall key, or the same name.</summary>
    public static List<InstallRecord> For(InstalledProgram program)
    {
        var key = Naming.Key(Naming.BaseName(program.Name));
        return Load().Where(r =>
            (r.UninstallKey.Length > 0 && r.UninstallKey.Equals(program.KeyName, StringComparison.OrdinalIgnoreCase)) ||
            (key.Length >= 3 && Naming.Key(Naming.BaseName(r.Name)) == key)).ToList();
    }

    // ---- Helpers ----

    private static bool IsOwnFolder(string dir) =>
        dir.Equals(AppData.Root, StringComparison.OrdinalIgnoreCase) || LeftoverScanner.IsInside(dir, AppData.Root);

    private static string KeyId(RegistryHive hive, RegistryView view, string sub) => $"{(int)hive}|{(int)view}|{sub}";

    private static (RegistryHive Hive, RegistryView View, string Sub) ParseKeyId(string id)
    {
        var parts = id.Split('|', 3);
        return ((RegistryHive)int.Parse(parts[0]), (RegistryView)int.Parse(parts[1]), parts[2]);
    }

    private static bool IsAccess(Exception ex) =>
        ex is UnauthorizedAccessException or System.Security.SecurityException or IOException;

    private static List<string> Dirs(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                ? Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).ToList()
                : [];
        }
        catch { return []; }
    }

    private static List<string> Files(string dir, bool recursive)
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
}

using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using Microsoft.Win32;
using MyUninstaller.Models;
using MyUninstaller.Native;

namespace MyUninstaller.Services;

/// <summary>Reads installed programs from the three registry Uninstall locations.</summary>
public static class ProgramScanner
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly (RegistryHive Hive, RegistryView View)[] Sources =
    [
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
        (RegistryHive.CurrentUser, RegistryView.Registry64),
    ];

    public static List<InstalledProgram> Scan()
    {
        var results = new List<InstalledProgram>[Sources.Length];

        // The three hives are independent, read them in parallel.
        Parallel.For(0, Sources.Length, i =>
        {
            var (hive, view) = Sources[i];
            var list = new List<InstalledProgram>();
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = root.OpenSubKey(UninstallKey);
                if (uninstall is not null)
                {
                    foreach (var keyName in uninstall.GetSubKeyNames())
                    {
                        using var key = uninstall.OpenSubKey(keyName);
                        if (key is not null && TryRead(key, keyName, hive, view) is { } program)
                            list.Add(program);
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                // A hive we can't read is skipped, the others still load.
            }
            results[i] = list;
        });

        // On 32-bit Windows both HKLM views are the same key; also some programs
        // register twice. Keep one entry per name + version.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new List<InstalledProgram>();
        foreach (var list in results)
            foreach (var p in list)
                if (seen.Add(p.Name + "\u0001" + p.Version))
                    all.Add(p);

        return all;
    }

    /// <summary>True when the program's registry entry no longer exists.</summary>
    public static bool IsGone(InstalledProgram program)
    {
        if (program.IsStoreApp) return StoreApps.IsGone(program);
        try
        {
            using var root = RegistryKey.OpenBaseKey(program.Hive, program.View);
            using var key = root.OpenSubKey(UninstallKey + "\\" + program.KeyName);
            return key is null;
        }
        catch
        {
            return false;
        }
    }

    private static InstalledProgram? TryRead(RegistryKey key, string keyName, RegistryHive hive, RegistryView view)
    {
        var name = (key.GetValue("DisplayName") as string)?.Trim();
        if (string.IsNullOrEmpty(name)) return null;

        // Hidden on purpose by the installer, or a patch / update of another product.
        if (key.GetValue("SystemComponent") is int sc && sc == 1) return null;
        if (key.GetValue("ParentKeyName") is string parent && parent.Length > 0) return null;
        if (key.GetValue("ReleaseType") is string rt &&
            (rt.Contains("Update", StringComparison.OrdinalIgnoreCase) || rt.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)))
            return null;

        var uninstall = (key.GetValue("UninstallString") as string)?.Trim() ?? "";
        var isMsi = key.GetValue("WindowsInstaller") is int wi && wi == 1;
        if (uninstall.Length == 0 && !isMsi) return null;

        var sizeKb = key.GetValue("EstimatedSize") is int kb && kb > 0 ? kb : 0;

        // Broken: the registered uninstaller file is gone (MSI entries always have msiexec).
        var exe = isMsi ? null : UninstallCommand.ExtractExecutable(uninstall);
        var isBroken = exe is not null && Path.IsPathRooted(exe) && !File.Exists(exe);

        return new InstalledProgram
        {
            Name = name,
            Publisher = (key.GetValue("Publisher") as string)?.Trim() ?? "",
            Version = (key.GetValue("DisplayVersion") as string)?.Trim() ?? "",
            InstallDate = ParseInstallDate(key.GetValue("InstallDate") as string) ?? GetLastWriteTime(key),
            InstallLocation = CleanPath(key.GetValue("InstallLocation") as string),
            DisplayIcon = (key.GetValue("DisplayIcon") as string)?.Trim() ?? "",
            UninstallString = uninstall,
            QuietUninstallString = (key.GetValue("QuietUninstallString") as string)?.Trim() ?? "",
            IsMsi = isMsi,
            IsBroken = isBroken,
            KeyName = keyName,
            Hive = hive,
            View = view,
            SizeBytes = sizeKb * 1024L,
        };
    }

    private static DateTime? ParseInstallDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        string[] formats = ["yyyyMMdd", "yyyy-MM-dd", "M/d/yyyy", "d/M/yyyy", "yyyy/MM/dd"];
        if (DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) &&
            d.Year > 1990 && d <= DateTime.Now.AddDays(1))
            return d;
        return null;
    }

    private static DateTime? GetLastWriteTime(RegistryKey key)
    {
        try
        {
            var rc = NativeMethods.RegQueryInfoKey(key.Handle, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, out var ft);
            return rc == 0 ? DateTime.FromFileTime(ft) : null;
        }
        catch
        {
            return null;
        }
    }

    private static string CleanPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        return path.TrimEnd('\\');
    }

    // ---- Folder size for programs that don't report EstimatedSize ----

    private static readonly string[] UnsafeRoots =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    ];

    /// <summary>
    /// Total size of an install folder, or 0 when the folder is missing or is a shared
    /// location (a drive root, Program Files itself, the Windows folder...).
    /// </summary>
    public static long MeasureFolder(string path, CancellationToken token)
    {
        if (path.Length == 0 || !Directory.Exists(path)) return 0;
        if (Path.GetPathRoot(path)?.TrimEnd('\\').Equals(path, StringComparison.OrdinalIgnoreCase) == true) return 0;
        foreach (var root in UnsafeRoots)
            if (root.Length > 0 && root.TrimEnd('\\').Equals(path, StringComparison.OrdinalIgnoreCase))
                return 0;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        var files = new FileSystemEnumerable<long>(path, (ref FileSystemEntry e) => e.Length, options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory,
        };

        long total = 0;
        try
        {
            foreach (var len in files)
            {
                total += len;
                if ((total & 0xFFF) == 0) token.ThrowIfCancellationRequested();
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return total;
    }
}

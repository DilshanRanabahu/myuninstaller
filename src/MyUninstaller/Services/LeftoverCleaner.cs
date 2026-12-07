using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using MyUninstaller.Models;
using MyUninstaller.Native;

namespace MyUninstaller.Services;

public sealed record CleanFailure(Leftover Item, string Reason);

public sealed record CleanResult(IReadOnlyList<Leftover> Removed, IReadOnlyList<CleanFailure> Failures, string? BackupFolder);

/// <summary>
/// Removes leftovers. Files and folders go to the Recycle Bin. Each registry key is exported
/// to a .reg file first, and is only deleted when that backup succeeded.
/// </summary>
public static class LeftoverCleaner
{
    public static string BackupRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyUninstaller", "Backups");

    public static Task<CleanResult> CleanAsync(IReadOnlyList<Leftover> items) => Task.Run(() =>
    {
        var failures = new List<CleanFailure>();
        var removed = new List<Leftover>();
        string? backupFolder = null;

        // Registry keys: back up each one, delete it only when its backup worked.
        var keys = items.Where(i => i.Kind == LeftoverKind.RegistryKey).ToList();
        if (keys.Count > 0)
        {
            backupFolder = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyy-MM-dd HHmmss"));
            Directory.CreateDirectory(backupFolder);

            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];

                // Already gone, e.g. removed together with a parent key earlier in this list.
                if (!KeyExists(key))
                {
                    removed.Add(key);
                    continue;
                }

                var file = Path.Combine(backupFolder, $"{i + 1:00} {SafeFileName(key.ProgramName)}.reg");
                if (!Export(key.Path, file, out var error))
                {
                    failures.Add(new(key, "Backup failed, key kept: " + error));
                    continue;
                }
                try
                {
                    using var root = RegistryKey.OpenBaseKey(key.Hive, key.View);
                    root.DeleteSubKeyTree(key.SubKey, throwOnMissingSubKey: false);
                    removed.Add(key);
                    DeleteEmptyParentKey(root, key.SubKey);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ArgumentException)
                {
                    failures.Add(new(key, ex is UnauthorizedAccessException or System.Security.SecurityException
                        ? "Needs administrator rights"
                        : ex.Message));
                }
            }

            // No key was backed up: drop the empty backup folder.
            if (!Directory.EnumerateFileSystemEntries(backupFolder).Any())
            {
                Directory.Delete(backupFolder);
                backupFolder = null;
            }
        }

        foreach (var item in items.Where(i => i.Kind != LeftoverKind.RegistryKey))
        {
            if (!File.Exists(item.Path) && !Directory.Exists(item.Path))
            {
                removed.Add(item);
                continue;
            }
            if (Recycle(item.Path) && !File.Exists(item.Path) && !Directory.Exists(item.Path))
            {
                removed.Add(item);
                DeleteEmptyParentFolder(item.Path);
            }
            else
            {
                failures.Add(new(item, SystemInfo.IsAdmin ? "In use or access denied" : "Needs administrator rights, or in use"));
            }
        }

        return new CleanResult(removed, failures, backupFolder);
    });

    private static bool KeyExists(Leftover key)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(key.Hive, key.View);
            using var k = root.OpenSubKey(key.SubKey);
            return k is not null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return true;    // exists but unreadable: let the normal path report it
        }
    }

    /// <summary>
    /// "AppData\Roaming\Zentrix Labs" once "Zentrix Labs\Zentrix Notes" is gone and nothing else is in it.
    /// Never a system or shared folder.
    /// </summary>
    private static void DeleteEmptyParentFolder(string path)
    {
        var parent = Path.GetDirectoryName(path);
        if (parent is null || LeftoverScanner.IsSystemPath(parent) || !Directory.Exists(parent)) return;
        try
        {
            if (!Directory.EnumerateFileSystemEntries(parent).Any())
                Directory.Delete(parent);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// "SOFTWARE\Zentrix Labs" once its only subkey is gone and it holds no values.
    /// Only a direct child of SOFTWARE, never a shared name like Microsoft or Classes.
    /// An empty key holds nothing, so it needs no backup.
    /// </summary>
    private static void DeleteEmptyParentKey(RegistryKey root, string subKey)
    {
        var parts = subKey.Split('\\');
        if (parts.Length != 3 || Naming.Denied.Contains(Naming.Key(parts[1]))) return;
        var parent = parts[0] + "\\" + parts[1];
        try
        {
            using (var key = root.OpenSubKey(parent))
            {
                if (key is null || key.SubKeyCount > 0 || key.ValueCount > 0) return;
            }
            root.DeleteSubKey(parent, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or InvalidOperationException) { }
    }

    private static bool Export(string registryPath, string file, out string error)
    {
        error = "";
        try
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "reg.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            info.ArgumentList.Add("export");
            info.ArgumentList.Add(registryPath);
            info.ArgumentList.Add(file);
            info.ArgumentList.Add("/y");

            using var process = Process.Start(info)!;
            var stderr = process.StandardError.ReadToEnd();
            process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(30_000))
            {
                process.Kill();
                error = "timed out";
                return false;
            }
            if (process.ExitCode == 0 && File.Exists(file)) return true;
            error = stderr.Trim().Replace("ERROR: ", "");
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Sends a file or folder to the Recycle Bin. The shell sometimes refuses a large folder in one
    /// go (Electron apps with 40,000+ files fail with "not supported") while each part goes fine,
    /// so a folder that fails is recycled piece by piece, then the emptied folder itself.
    /// </summary>
    private static bool Recycle(string path, int depth = 0)
    {
        if (RecycleOnce(path)) return true;
        if (depth >= 3 || !Directory.Exists(path)) return false;

        try
        {
            foreach (var child in Directory.EnumerateFileSystemEntries(path).ToList())
            {
                // Never follow a link out of the folder: recycle the link itself.
                var isLink = File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint);
                if (!(isLink ? RecycleOnce(child) : Recycle(child, depth + 1))) return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        return RecycleOnce(path);
    }

    private static bool RecycleOnce(string path)
    {
        var op = new NativeMethods.SHFILEOPSTRUCT
        {
            wFunc = NativeMethods.FO_DELETE,
            pFrom = path + "\0",   // the marshaller adds the second terminating null
            fFlags = (ushort)(NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMATION |
                              NativeMethods.FOF_NOERRORUI | NativeMethods.FOF_SILENT),
        };
        return NativeMethods.SHFileOperation(ref op) == 0 && !op.fAnyOperationsAborted;
    }

    private static string SafeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length > 60 ? name[..60] : name;
    }
}

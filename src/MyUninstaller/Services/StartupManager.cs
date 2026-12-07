using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using MyUninstaller.Models;
using MyUninstaller.Native;

namespace MyUninstaller.Services;

/// <summary>
/// Lists programs that start with Windows and turns them on or off the same way Task Manager does:
/// through the StartupApproved keys. The Run value or shortcut itself is never deleted, so turning
/// an item back on always works.
/// </summary>
public static class StartupManager
{
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static List<StartupItem> Scan()
    {
        var items = new List<StartupItem>();
        ReadRun(items, RegistryHive.CurrentUser, RegistryView.Registry64, "Run");
        ReadRun(items, RegistryHive.LocalMachine, RegistryView.Registry64, "Run");
        if (Environment.Is64BitOperatingSystem)
            ReadRun(items, RegistryHive.LocalMachine, RegistryView.Registry32, "Run32");
        ReadFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.Startup), allUsers: false);
        ReadFolder(items, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), allUsers: true);
        return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static void ReadRun(List<StartupItem> items, RegistryHive hive, RegistryView view, string approvedKey)
    {
        var allUsers = hive == RegistryHive.LocalMachine;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var run = baseKey.OpenSubKey(RunPath);
            if (run is null) return;
            foreach (var name in run.GetValueNames())
            {
                if (name.Length == 0) continue;                 // the key's (Default) value
                if (run.GetValue(name) is not string command || command.Trim().Length == 0) continue;
                var exe = ResolveExe(command);
                items.Add(new StartupItem
                {
                    Name = CleanName(name),
                    Command = command,
                    ExePath = exe,
                    Publisher = PublisherOf(exe),
                    TargetMissing = exe.Length > 0 && Path.IsPathRooted(exe) && !File.Exists(exe),
                    Source = StartupSource.RegistryRun,
                    AllUsers = allUsers,
                    View = view,
                    ApprovedKey = approvedKey,
                    ApprovedName = name,
                    CanChange = !allUsers || SystemInfo.IsAdmin,
                    IsEnabled = IsApproved(hive, approvedKey, name),
                });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
    }

    private static void ReadFolder(List<StartupItem> items, string folder, bool allUsers)
    {
        if (folder.Length == 0 || !Directory.Exists(folder)) return;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(folder).ToList(); }
        catch { return; }

        var hive = allUsers ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;

            var target = file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShellLink.GetTarget(file) : file;
            var exe = target.Length > 0 ? Environment.ExpandEnvironmentVariables(target) : "";
            items.Add(new StartupItem
            {
                Name = Path.GetFileNameWithoutExtension(file),
                Command = target.Length > 0 ? target : file,
                ExePath = exe,
                Publisher = PublisherOf(exe),
                TargetMissing = exe.Length > 0 && !File.Exists(exe) && !Directory.Exists(exe),
                Source = StartupSource.StartupFolder,
                AllUsers = allUsers,
                FilePath = file,
                ApprovedKey = "StartupFolder",
                ApprovedName = fileName,
                CanChange = !allUsers || SystemInfo.IsAdmin,
                IsEnabled = IsApproved(hive, "StartupFolder", fileName),
            });
        }
    }

    /// <summary>
    /// StartupApproved values are 12 bytes. The first byte is even when the item is on (02),
    /// odd when it is off (03, followed by the time it was turned off). No value means on.
    /// </summary>
    private static bool IsApproved(RegistryHive hive, string approvedKey, string name)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(ApprovedPath + approvedKey);
            return key?.GetValue(name) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
        }
        catch { return true; }
    }

    /// <returns>An error message, or null when it worked.</returns>
    public static string? SetEnabled(StartupItem item, bool enabled)
    {
        if (!item.CanChange) return "Needs the app to run as administrator";
        var data = new byte[12];
        if (enabled)
            data[0] = 0x02;
        else
        {
            data[0] = 0x03;
            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
        }

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(item.AllUsers ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);
            using var key = baseKey.CreateSubKey(ApprovedPath + item.ApprovedKey, writable: true);
            key.SetValue(item.ApprovedName, data, RegistryValueKind.Binary);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return item.AllUsers ? "Needs the app to run as administrator" : ex.Message;
        }
    }

    /// <summary>"MicrosoftEdgeAutoLaunch_89D6E0F2A6C3..." → "MicrosoftEdgeAutoLaunch". Display only.</summary>
    private static string CleanName(string name)
    {
        var cleaned = System.Text.RegularExpressions.Regex.Replace(name, @"[_\-][0-9A-Fa-f]{16,}$", "");
        return cleaned.Length > 0 ? cleaned : name;
    }

    private static string ResolveExe(string command)
    {
        var exe = UninstallCommand.ExtractExecutable(command) ?? "";
        if (exe.Length == 0 || Path.IsPathRooted(exe)) return exe;
        // A bare name like "OneDrive.exe": look on PATH.
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return exe;
    }

    private static string PublisherOf(string exe)
    {
        try
        {
            return exe.Length > 0 && File.Exists(exe) ? (FileVersionInfo.GetVersionInfo(exe).CompanyName ?? "").Trim() : "";
        }
        catch { return ""; }
    }

    public static void OpenLocation(StartupItem item)
    {
        try
        {
            if (item.Source == StartupSource.StartupFolder && File.Exists(item.FilePath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FilePath}\"") { UseShellExecute = true });
            else if (item.ExePath.Length > 0 && File.Exists(item.ExePath))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.ExePath}\"") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception) { }
    }
}

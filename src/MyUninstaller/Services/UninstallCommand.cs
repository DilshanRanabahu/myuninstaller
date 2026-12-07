using System.IO;
using System.Text.RegularExpressions;
using MyUninstaller.Models;

namespace MyUninstaller.Services;

/// <summary>Turns a registry UninstallString into an executable + arguments.</summary>
public sealed partial record UninstallCommand(string FileName, string Arguments)
{
    [GeneratedRegex(@"\{[0-9A-Fa-f\-]{36}\}")]
    private static partial Regex ProductCodeRegex();

    /// <param name="quiet">Use the program's silent uninstall when it has one.</param>
    public static UninstallCommand? For(InstalledProgram p, bool quiet = false)
    {
        // MSI: always use /x with the product code. Many MSI entries store "/I{GUID}"
        // (repair / modify) as their UninstallString, which would open the wrong dialog.
        if (p.IsMsi || p.UninstallString.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var code = ProductCodeRegex().Match(p.KeyName) is { Success: true } m1 ? m1.Value
                     : ProductCodeRegex().Match(p.UninstallString) is { Success: true } m2 ? m2.Value
                     : null;
            if (code is not null)
                // /passive: progress bar only, no questions.
                return new UninstallCommand(MsiExec, quiet ? $"/x {code} /passive /norestart" : "/x " + code);
        }

        if (quiet && p.QuietUninstallString.Length > 0 && Parse(p.QuietUninstallString) is { } silent)
            return silent;

        return Parse(p.UninstallString);
    }

    private static string MsiExec => Path.Combine(Environment.SystemDirectory, "msiexec.exe");

    public static string? ExtractExecutable(string commandLine) => Parse(commandLine)?.FileName;

    private static UninstallCommand? Parse(string commandLine)
    {
        var cmd = Environment.ExpandEnvironmentVariables(commandLine.Trim());
        if (cmd.Length == 0) return null;

        string file, args;
        if (cmd[0] == '"')
        {
            var end = cmd.IndexOf('"', 1);
            if (end < 0) return null;
            file = cmd[1..end];
            args = cmd[(end + 1)..].Trim();
        }
        else
        {
            // Unquoted paths may contain spaces: "C:\Program Files\Foo\uninst.exe /S".
            // Split right after the executable's extension.
            var exe = FindExtensionEnd(cmd);
            if (exe < 0)
            {
                var space = cmd.IndexOf(' ');
                file = space < 0 ? cmd : cmd[..space];
                args = space < 0 ? "" : cmd[(space + 1)..].Trim();
            }
            else
            {
                file = cmd[..exe];
                args = cmd[exe..].Trim();
            }
        }

        // Bare names like "rundll32.exe" or "MsiExec.exe" live in System32.
        if (!Path.IsPathRooted(file))
        {
            var system = Path.Combine(Environment.SystemDirectory, file);
            if (File.Exists(system)) file = system;
        }

        return new UninstallCommand(file, args);
    }

    private static int FindExtensionEnd(string cmd)
    {
        // The earliest extension wins: "C:\x\run.bat foo.exe" splits after ".bat".
        var best = -1;
        foreach (var ext in (ReadOnlySpan<string>)[".exe", ".cmd", ".bat"])
        {
            var i = cmd.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
            if (i >= 0 && (best < 0 || i + ext.Length < best)) best = i + ext.Length;
        }
        return best;
    }
}

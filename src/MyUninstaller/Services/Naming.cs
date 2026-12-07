using System.Text;
using System.Text.RegularExpressions;

namespace MyUninstaller.Services;

/// <summary>Turns display names like "WinRAR 7.23 (64-bit)" into a comparable base name.</summary>
public static partial class Naming
{
    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"\b(version\s+)?v?\d+(\.\d+)+[a-z]?(\+\d+)?\b|\bversion\s+\d+\b", RegexOptions.IgnoreCase)]
    private static partial Regex Versions();

    [GeneratedRegex(@"\b(x64|x86|amd64|arm64|64[\s-]?bit|32[\s-]?bit)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Architectures();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Whitespace();

    /// <summary>"Batman Arkham Knight version 1.0" → "Batman Arkham Knight".</summary>
    public static string BaseName(string displayName)
    {
        var s = Brackets().Replace(displayName, " ");
        s = Architectures().Replace(s, " ");
        s = Versions().Replace(s, " ");
        s = Whitespace().Replace(s, " ");
        return s.Trim(' ', '-', '–', ':', '_', '.', ',');
    }

    /// <summary>Lowercase letters and digits only, for loose but exact comparison.</summary>
    public static string Key(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    /// <summary>
    /// Names that belong to Windows, to many vendors, or to generic data folders.
    /// A program with one of these names never gets name-based leftover matches.
    /// </summary>
    public static readonly HashSet<string> Denied = new(StringComparer.Ordinal)
    {
        "microsoft", "windows", "windowsapps", "windowsnt", "windowsdefender", "windowsmail", "windowsmediaplayer",
        "windowsphotoviewer", "windowspowershell", "windowssidebar", "windowsportabledevices", "internetexplorer",
        "microsoftnet", "commonfiles", "packages", "packagecache", "programs", "programdata", "programfiles",
        "temp", "tmp", "cache", "caches", "crashdumps", "crashreports", "crashpad", "logs", "log", "data", "user",
        "users", "public", "default", "config", "settings", "local", "locallow", "roaming", "shared", "common",
        "bin", "lib", "plugins", "update", "updates", "updater", "downloads", "profiles", "backup", "backups",
        "installer", "installers", "setup", "uninstall", "classes", "policies", "clients", "wow6432node",
        "registeredapplications", "system", "system32", "drivers", "fonts", "intel", "amd", "nvidia",
        "nvidiacorporation", "google", "mozilla", "apple", "adobe", "oracle", "java", "python", "node", "nodejs",
        "npm", "app", "apps", "application", "applications", "tools", "games", "steam", "steamapps", "epicgames",
        "vendor", "software", "help", "docs", "documents", "desktop", "startmenu", "startup", "media",
        "copilot", "assistant", "agent", "client", "launcher", "service", "runtime", "sdk", "driver",
    };
}

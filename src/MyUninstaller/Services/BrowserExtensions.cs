using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using MyUninstaller.Models;

namespace MyUninstaller.Services;

/// <summary>
/// Reads installed browser extensions from the browsers' profile folders. Read-only: removing an
/// extension is left to the browser itself (deleting the folder makes Chrome report it as corrupted
/// and Firefox reinstall it), so "Manage" opens the browser's own extensions page.
/// </summary>
public static class BrowserExtensions
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    private static readonly JsonDocumentOptions Lenient = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly (BrowserKind Kind, string UserData)[] Chromium =
    [
        (BrowserKind.Chrome, Path.Combine(Local, "Google", "Chrome", "User Data")),
        (BrowserKind.Edge, Path.Combine(Local, "Microsoft", "Edge", "User Data")),
        (BrowserKind.Brave, Path.Combine(Local, "BraveSoftware", "Brave-Browser", "User Data")),
    ];

    public static List<BrowserExtension> Scan()
    {
        var list = new List<BrowserExtension>();
        foreach (var (kind, userData) in Chromium)
        {
            try { ScanChromium(list, kind, userData); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        try { ScanFirefox(list); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }

        return list.OrderBy(e => e.Browser).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ---- Chrome, Edge, Brave ----

    private static void ScanChromium(List<BrowserExtension> list, BrowserKind kind, string userData)
    {
        if (!Directory.Exists(userData)) return;
        var profileNames = ReadProfileNames(userData);

        foreach (var profileDir in Directory.EnumerateDirectories(userData))
        {
            var extensionsDir = Path.Combine(profileDir, "Extensions");
            if (!Directory.Exists(extensionsDir)) continue;

            var dirName = Path.GetFileName(profileDir);
            var settings = ReadExtensionSettings(profileDir);

            foreach (var idDir in Directory.EnumerateDirectories(extensionsDir))
            {
                var id = Path.GetFileName(idDir);
                if (id.Length != 32) continue;                  // "Temp" and similar

                // Component extensions are part of the browser and not shown on its extensions page.
                var s = settings.GetValueOrDefault(id, new ExtensionState(true, 0));
                if (s.Location is 5 or 10) continue;

                var versionDir = Directory.EnumerateDirectories(idDir)
                    .Where(d => File.Exists(Path.Combine(d, "manifest.json")))
                    .OrderByDescending(Directory.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (versionDir is null) continue;

                if (ReadManifest(versionDir) is not { } m) continue;
                list.Add(new BrowserExtension
                {
                    Browser = kind,
                    Id = id,
                    Name = m.Name,
                    Version = m.Version,
                    Description = m.Description,
                    IsTheme = m.IsTheme,
                    IsEnabled = s.Enabled,
                    Profile = profileNames.GetValueOrDefault(dirName, dirName),
                    ProfileDirectory = dirName,
                    Folder = versionDir,
                    IconPath = m.Icon,
                });
            }
        }
    }

    /// <summary>"Default" → "Person 1", from Local State.</summary>
    private static Dictionary<string, string> ReadProfileNames(string userData)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var file = Path.Combine(userData, "Local State");
        if (!File.Exists(file)) return names;
        try
        {
            using var doc = JsonDocument.Parse(ReadShared(file), Lenient);
            if (doc.RootElement.TryGetProperty("profile", out var profile) &&
                profile.TryGetProperty("info_cache", out var cache))
                foreach (var p in cache.EnumerateObject())
                    if (p.Value.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                        names[p.Name] = name;
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
        return names;
    }

    private readonly record struct ExtensionState(bool Enabled, int Location);

    /// <summary>Enabled state and install location per extension id. Newer versions keep them in Secure Preferences.</summary>
    private static Dictionary<string, ExtensionState> ReadExtensionSettings(string profileDir)
    {
        var result = new Dictionary<string, ExtensionState>(StringComparer.Ordinal);
        foreach (var fileName in new[] { "Preferences", "Secure Preferences" })
        {
            var file = Path.Combine(profileDir, fileName);
            if (!File.Exists(file)) continue;
            try
            {
                using var doc = JsonDocument.Parse(ReadShared(file), Lenient);
                if (!doc.RootElement.TryGetProperty("extensions", out var ext) ||
                    !ext.TryGetProperty("settings", out var settings) ||
                    settings.ValueKind != JsonValueKind.Object) continue;

                foreach (var e in settings.EnumerateObject())
                {
                    var location = e.Value.TryGetProperty("location", out var loc) && loc.ValueKind == JsonValueKind.Number ? loc.GetInt32() : 0;
                    var enabled = true;
                    if (e.Value.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.Number)
                        enabled = state.GetInt32() == 1;
                    if (e.Value.TryGetProperty("disable_reasons", out var reasons) &&
                        ((reasons.ValueKind == JsonValueKind.Number && reasons.GetInt32() != 0) ||
                         (reasons.ValueKind == JsonValueKind.Array && reasons.GetArrayLength() > 0)))
                        enabled = false;

                    // Merge the two files: off in either means off, a known location wins.
                    result[e.Name] = result.TryGetValue(e.Name, out var known)
                        ? new ExtensionState(enabled && known.Enabled, location != 0 ? location : known.Location)
                        : new ExtensionState(enabled, location);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException) { }
        }
        return result;
    }

    private sealed record Manifest(string Name, string Version, string Description, bool IsTheme, string Icon);

    private static Manifest? ReadManifest(string dir)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "manifest.json")), Lenient);
            var root = doc.RootElement;
            var locale = Str(root, "default_locale");
            var name = Localize(dir, locale, Str(root, "name"));
            if (name.Length == 0) return null;

            var icon = "";
            if (root.TryGetProperty("icons", out var icons) && icons.ValueKind == JsonValueKind.Object)
            {
                // The smallest icon that is still at least 32 px, else the largest.
                var sizes = icons.EnumerateObject()
                    .Select(p => (Size: int.TryParse(p.Name, out var n) ? n : 0, File: p.Value.GetString() ?? ""))
                    .Where(p => p.File.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(p => p.Size).ToList();
                var pick = sizes.FirstOrDefault(p => p.Size >= 32);
                if (pick.File is null or "") pick = sizes.LastOrDefault();
                if (pick.File is { Length: > 0 })
                {
                    var full = Path.GetFullPath(Path.Combine(dir, pick.File.TrimStart('/', '\\')));
                    if (full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && File.Exists(full)) icon = full;
                }
            }

            return new Manifest(name, Str(root, "version"), Localize(dir, locale, Str(root, "description")),
                root.TryGetProperty("theme", out _), icon);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Resolves "__MSG_appName__" from _locales\&lt;locale&gt;\messages.json (keys are case-insensitive).</summary>
    private static string Localize(string dir, string defaultLocale, string value)
    {
        if (!value.StartsWith("__MSG_", StringComparison.Ordinal) || !value.EndsWith("__", StringComparison.Ordinal))
            return value.Trim();
        var key = value[6..^2];

        var ui = System.Globalization.CultureInfo.CurrentUICulture;
        foreach (var locale in new[] { ui.Name.Replace('-', '_'), ui.TwoLetterISOLanguageName, defaultLocale, "en", "en_US" }.Where(l => l.Length > 0).Distinct())
        {
            var file = Path.Combine(dir, "_locales", locale, "messages.json");
            if (!File.Exists(file)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file), Lenient);
                foreach (var p in doc.RootElement.EnumerateObject())
                    if (p.Name.Equals(key, StringComparison.OrdinalIgnoreCase) && Str(p.Value, "message") is { Length: > 0 } msg)
                        return msg.Trim();
            }
            catch (Exception ex) when (ex is IOException or JsonException) { }
        }
        return "";
    }

    // ---- Firefox ----

    private static void ScanFirefox(List<BrowserExtension> list)
    {
        var profilesDir = Path.Combine(Roaming, "Mozilla", "Firefox", "Profiles");
        if (!Directory.Exists(profilesDir)) return;

        foreach (var profileDir in Directory.EnumerateDirectories(profilesDir))
        {
            var file = Path.Combine(profileDir, "extensions.json");
            if (!File.Exists(file)) continue;

            // "x8k2m1.default-release" → "default-release"
            var folder = Path.GetFileName(profileDir);
            var dot = folder.IndexOf('.');
            var profile = dot >= 0 ? folder[(dot + 1)..] : folder;

            using var doc = JsonDocument.Parse(ReadShared(file), Lenient);
            if (!doc.RootElement.TryGetProperty("addons", out var addons)) continue;
            foreach (var a in addons.EnumerateArray())
            {
                // Only add-ons the user installed; built-in ones live in the app folder.
                if (Str(a, "location") != "app-profile") continue;
                var type = Str(a, "type");
                if (type is not ("extension" or "theme")) continue;

                var name = a.TryGetProperty("defaultLocale", out var loc) ? Str(loc, "name") : "";
                if (name.Length == 0) continue;
                var active = !a.TryGetProperty("active", out var act) || act.ValueKind != JsonValueKind.False;

                list.Add(new BrowserExtension
                {
                    Browser = BrowserKind.Firefox,
                    Id = Str(a, "id"),
                    Name = name,
                    Version = Str(a, "version"),
                    Description = Str(loc, "description"),
                    IsTheme = type == "theme",
                    IsEnabled = active,
                    Profile = profile,
                    Folder = profileDir,
                });
            }
        }
    }

    // ---- Manage ----

    /// <summary>Opens the browser at this extension's own page, where it can be removed or turned off.</summary>
    /// <returns>An error message, or null.</returns>
    public static string? OpenManagePage(BrowserExtension e)
    {
        var (exeName, url) = e.Browser switch
        {
            BrowserKind.Chrome => ("chrome.exe", "chrome://extensions/?id=" + e.Id),
            BrowserKind.Edge => ("msedge.exe", "edge://extensions/?id=" + e.Id),
            BrowserKind.Brave => ("brave.exe", "brave://extensions/?id=" + e.Id),
            _ => ("firefox.exe", "about:addons"),
        };
        var exe = FindBrowser(exeName);
        if (exe is null) return $"{e.BrowserName} was not found";

        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        if (e.ProfileDirectory.Length > 0) psi.ArgumentList.Add("--profile-directory=" + e.ProfileDirectory);
        psi.ArgumentList.Add(url);
        try
        {
            Process.Start(psi);
            return null;
        }
        catch (Win32Exception ex)
        {
            return ex.Message;
        }
    }

    private static string? FindBrowser(string exeName)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exeName);
                if (key?.GetValue(null) is string path)
                {
                    path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                    if (File.Exists(path)) return path;
                }
            }
            catch (System.Security.SecurityException) { }
        }
        return null;
    }

    // ---- Helpers ----

    public static ImageSource? LoadIcon(string path)
    {
        if (path.Length == 0) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 32;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    /// <summary>The browser may hold these files open while running.</summary>
    private static string ReadShared(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyUninstaller.Services;

public enum ThemeChoice { System, Dark, Light }

/// <summary>User preferences, saved as settings.json next to the history and backups.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    // Defaults for the uninstall confirm dialog.
    public bool RestorePointByDefault { get; set; }
    public bool ScanLeftoversByDefault { get; set; } = true;
    public bool QuietForBatches { get; set; } = true;

    // Sidebar filters.
    public int RecentDays { get; set; } = 7;
    public int LargeThresholdMb { get; set; } = 100;

    public static AppSettings Current { get; private set; } = Load();

    /// <summary>Raised after Save, so lists and the theme can follow.</summary>
    public static event Action? Changed;

    private static string FilePath => Path.Combine(AppData.Root, "settings.json");

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) is { } s)
                return s.Clamped();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return new AppSettings();
    }

    public static void Save()
    {
        try
        {
            AppData.Ensure("");
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* settings are best effort */ }
        Changed?.Invoke();
    }

    /// <summary>A hand-edited file can't break the filters.</summary>
    private AppSettings Clamped()
    {
        RecentDays = Math.Clamp(RecentDays, 1, 365);
        LargeThresholdMb = Math.Clamp(LargeThresholdMb, 1, 100_000);
        return this;
    }
}

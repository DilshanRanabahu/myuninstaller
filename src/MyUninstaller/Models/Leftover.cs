using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;

namespace MyUninstaller.Models;

public enum LeftoverKind { Folder, Shortcut, RegistryKey }

/// <summary>Something a removed program left behind.</summary>
public sealed partial class Leftover : ObservableObject
{
    public required LeftoverKind Kind { get; init; }

    /// <summary>File system path, or the full registry path as regedit shows it.</summary>
    public required string Path { get; init; }

    /// <summary>The program it belonged to.</summary>
    public required string ProgramName { get; init; }

    public long SizeBytes { get; set; }

    // Registry keys only: where to delete it.
    public RegistryHive Hive { get; init; }
    public RegistryView View { get; init; }
    public string SubKey { get; init; } = "";

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = true;

    public bool IsRegistry => Kind == LeftoverKind.RegistryKey;

    private static readonly (string Folder, string Label)[] ShortNames =
    [
        (Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Start Menu"),
        (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Start Menu (all users)"),
        (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Desktop"),
        (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Public Desktop"),
        ("HKEY_CURRENT_USER", "HKCU"),
        ("HKEY_LOCAL_MACHINE", "HKLM"),
    ];

    /// <summary>Path for the list, with long well-known prefixes shortened. The tooltip shows the full path.</summary>
    public string DisplayPath
    {
        get
        {
            foreach (var (folder, label) in ShortNames)
                if (folder.Length > 0 && Path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))
                    return label + Path[folder.Length..];
            return Path;
        }
    }

    public string Glyph => Kind switch
    {
        LeftoverKind.Folder => "",
        LeftoverKind.Shortcut => "",
        _ => "",
    };
}

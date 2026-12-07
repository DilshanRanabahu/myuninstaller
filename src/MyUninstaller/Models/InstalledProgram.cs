using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;

namespace MyUninstaller.Models;

public enum ProgramKind { Desktop, StoreApp }

/// <summary>A desktop program (a registry Uninstall key) or a Windows Store app package.</summary>
public sealed partial class InstalledProgram : ObservableObject
{
    public ProgramKind Kind { get; init; } = ProgramKind.Desktop;
    public bool IsStoreApp => Kind == ProgramKind.StoreApp;
    public bool IsDesktop => Kind == ProgramKind.Desktop;

    /// <summary>Store apps only: the package full name used to remove it.</summary>
    public string PackageFullName { get; init; } = "";

    /// <summary>Store apps only: the logo image file.</summary>
    public string LogoPath { get; init; } = "";

    /// <summary>The registered uninstaller no longer exists, so a normal uninstall can't run.</summary>
    public bool IsBroken { get; init; }

    /// <summary>Has a silent uninstall command (QuietUninstallString or MSI).</summary>
    public bool SupportsQuiet => IsDesktop && (QuietUninstallString.Length > 0 || IsMsi);

    /// <summary>Second line in the list: the publisher, or why the entry is broken.</summary>
    public string Subtitle => IsBroken ? "Uninstaller missing" : Publisher;
    public bool HasSubtitle => Subtitle.Length > 0;

    public required string Name { get; init; }
    public string Publisher { get; init; } = "";
    public string Version { get; init; } = "";
    public DateTime? InstallDate { get; init; }
    public string InstallLocation { get; init; } = "";
    public string DisplayIcon { get; init; } = "";
    public string UninstallString { get; init; } = "";
    public string QuietUninstallString { get; init; } = "";
    public bool IsMsi { get; init; }

    /// <summary>Name of the subkey, e.g. "{GUID}" for MSI products.</summary>
    public required string KeyName { get; init; }
    public required RegistryHive Hive { get; init; }
    public required RegistryView View { get; init; }

    /// <summary>Full path as regedit shows it.</summary>
    public string RegistryPath =>
        (Hive == RegistryHive.LocalMachine ? @"HKEY_LOCAL_MACHINE\" : @"HKEY_CURRENT_USER\") +
        (View == RegistryView.Registry32 && Environment.Is64BitOperatingSystem
            ? @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\"
            : @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\") + KeyName;

    /// <summary>Size in bytes, 0 when unknown. May be filled in later by a folder scan.</summary>
    [ObservableProperty]
    public partial long SizeBytes { get; set; }

    /// <summary>Size relative to the largest program in the list, 0..1.</summary>
    [ObservableProperty]
    public partial double SizeRatio { get; set; }

    [ObservableProperty]
    public partial ImageSource? Icon { get; set; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

}

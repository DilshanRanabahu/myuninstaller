using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;

namespace MyUninstaller.Models;

public enum StartupSource { RegistryRun, StartupFolder }

/// <summary>A program that starts with Windows, from a Run key or a Startup folder.</summary>
public sealed partial class StartupItem : ObservableObject
{
    public required string Name { get; init; }

    /// <summary>The Run value's command line, or the shortcut's target.</summary>
    public required string Command { get; init; }

    /// <summary>The executable, when it could be worked out from the command.</summary>
    public string ExePath { get; init; } = "";

    public string Publisher { get; init; } = "";

    public required StartupSource Source { get; init; }

    /// <summary>Current user or all users. All users needs admin to change.</summary>
    public bool AllUsers { get; init; }

    // Registry items: where the Run value lives.
    public RegistryView View { get; init; } = RegistryView.Registry64;

    /// <summary>Startup folder items: the file in the folder.</summary>
    public string FilePath { get; init; } = "";

    /// <summary>The value name under StartupApproved\Run, Run32 or StartupFolder.</summary>
    public required string ApprovedKey { get; init; }
    public required string ApprovedName { get; init; }

    public bool CanChange { get; init; }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial ImageSource? Icon { get; set; }

    public bool TargetMissing { get; init; }

    public string LocationText => (Source, AllUsers) switch
    {
        (StartupSource.RegistryRun, false) => "Registry · this user",
        (StartupSource.RegistryRun, true) => View == RegistryView.Registry32 ? "Registry · all users (32-bit)" : "Registry · all users",
        (StartupSource.StartupFolder, false) => "Startup folder · this user",
        _ => "Startup folder · all users",
    };

    public string Subtitle => TargetMissing ? "File not found" : Publisher.Length > 0 ? Publisher : LocationText;
}

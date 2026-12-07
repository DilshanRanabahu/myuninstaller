using MyUninstaller.Native;

namespace MyUninstaller.Services;

/// <summary>
/// A Windows System Restore point around the uninstall. Begin before the first uninstaller
/// runs, End after the last one. Needs administrator rights and System Restore turned on.
/// </summary>
public sealed class RestorePoint
{
    private readonly long _sequence;

    private RestorePoint(long sequence) => _sequence = sequence;

    /// <summary>Returns null and an error message when the restore point could not be created.</summary>
    public static Task<(RestorePoint? Point, string? Error)> BeginAsync(string description) => Task.Run(() =>
    {
        try
        {
            var info = new NativeMethods.RESTOREPOINTINFOW
            {
                dwEventType = NativeMethods.BEGIN_SYSTEM_CHANGE,
                dwRestorePtType = NativeMethods.APPLICATION_UNINSTALL,
                szDescription = description.Length > 255 ? description[..255] : description,
            };
            if (NativeMethods.SRSetRestorePointW(ref info, out var status))
                return ((RestorePoint?)new RestorePoint(status.llSequenceNumber), (string?)null);

            return (null, status.nStatus switch
            {
                1058 => "System Restore is turned off on this PC",
                5 => "Creating a restore point needs administrator rights",
                _ => $"Windows could not create a restore point (error {status.nStatus})",
            });
        }
        catch (DllNotFoundException)
        {
            return (null, "System Restore is not available on this PC");
        }
        catch (EntryPointNotFoundException)
        {
            return (null, "System Restore is not available on this PC");
        }
    });

    public Task EndAsync() => Task.Run(() =>
    {
        var info = new NativeMethods.RESTOREPOINTINFOW
        {
            dwEventType = NativeMethods.END_SYSTEM_CHANGE,
            llSequenceNumber = _sequence,
            szDescription = "",
        };
        try { NativeMethods.SRSetRestorePointW(ref info, out _); } catch { /* best effort */ }
    });
}

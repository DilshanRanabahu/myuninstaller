using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using MyUninstaller.Models;
using MyUninstaller.Native;

namespace MyUninstaller.Services;

public enum UninstallOutcome { Removed, StillInstalled, Failed, Skipped }

public sealed record UninstallResult(InstalledProgram Program, UninstallOutcome Outcome, string? Message = null);

/// <summary>
/// Runs a program's own uninstaller and waits for it to finish.
/// Many uninstallers (NSIS, Inno Setup) copy themselves to %TEMP%, start the copy and exit
/// right away, so waiting on the first process is not enough. Every process is put in a
/// job object and we wait until the job has no running processes left.
/// </summary>
public static class UninstallRunner
{
    private const int ErrorElevationRequired = 740;
    private const int ErrorCancelled = 1223;

    public static async Task<UninstallResult> RunAsync(InstalledProgram program, bool quiet, CancellationToken skip)
    {
        if (program.IsStoreApp)
            return await StoreApps.RemoveAsync(program);

        var command = UninstallCommand.For(program, quiet);
        if (command is null)
            return new(program, UninstallOutcome.Failed, "No uninstaller is registered");
        if (Path.IsPathRooted(command.FileName) && !File.Exists(command.FileName))
            return new(program, UninstallOutcome.Failed, "Uninstaller not found. Try Force uninstall");

        using var job = NativeMethods.CreateJobObject(IntPtr.Zero, null);
        Process? process;
        try
        {
            process = Start(command, elevate: false);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorElevationRequired)
        {
            try
            {
                process = Start(command, elevate: true);
            }
            catch (Win32Exception ex2) when (ex2.NativeErrorCode == ErrorCancelled)
            {
                return new(program, UninstallOutcome.Skipped, "Administrator permission was declined");
            }
        }
        catch (Win32Exception ex)
        {
            return new(program, UninstallOutcome.Failed, ex.Message);
        }

        if (process is null)
            return new(program, UninstallOutcome.Failed, "The uninstaller did not start");

        using (process)
        {
            var inJob = !job.IsInvalid && NativeMethods.AssignProcessToJobObject(job, process.Handle);
            try
            {
                await process.WaitForExitAsync(skip);
                if (inJob)
                    await WaitForJobAsync(job, skip);
            }
            catch (OperationCanceledException)
            {
                return new(program, ProgramScanner.IsGone(program) ? UninstallOutcome.Removed : UninstallOutcome.Skipped);
            }
        }

        // Some uninstallers remove their registry entry a moment after the last window closes.
        for (var i = 0; i < 6 && !ProgramScanner.IsGone(program); i++)
            await Task.Delay(500, CancellationToken.None);

        return ProgramScanner.IsGone(program)
            ? new(program, UninstallOutcome.Removed)
            : new(program, UninstallOutcome.StillInstalled);
    }

    private static Process? Start(UninstallCommand command, bool elevate)
    {
        var info = new ProcessStartInfo(command.FileName, command.Arguments)
        {
            UseShellExecute = elevate,
            WorkingDirectory = Path.GetDirectoryName(command.FileName) is { Length: > 0 } dir && Directory.Exists(dir)
                ? dir
                : Environment.SystemDirectory,
        };
        if (elevate) info.Verb = "runas";
        return Process.Start(info);
    }

    private static async Task WaitForJobAsync(Microsoft.Win32.SafeHandles.SafeFileHandle job, CancellationToken token)
    {
        var size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>();
        while (true)
        {
            if (!NativeMethods.QueryInformationJobObject(job, NativeMethods.JobObjectBasicAccountingInformation, out var info, size, IntPtr.Zero))
                return;
            if (info.ActiveProcesses == 0)
                return;
            await Task.Delay(400, token);
        }
    }
}

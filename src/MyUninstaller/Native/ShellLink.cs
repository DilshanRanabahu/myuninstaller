using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace MyUninstaller.Native;

/// <summary>Reads the target path of a .lnk shortcut.</summary>
internal static class ShellLink
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class CShellLink;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        // Only the first method of the vtable is needed.
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
    }

    /// <summary>The shortcut's target, or "" for advertised (MSI) shortcuts and unreadable files.</summary>
    public static string GetTarget(string lnkPath)
    {
        object? link = null;
        try
        {
            link = new CShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);
            var sb = new StringBuilder(1024);
            ((IShellLinkW)link).GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            return Environment.ExpandEnvironmentVariables(sb.ToString());
        }
        catch
        {
            return "";
        }
        finally
        {
            if (link is not null) Marshal.ReleaseComObject(link);
        }
    }
}

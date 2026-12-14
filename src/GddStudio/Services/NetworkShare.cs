using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GddStudio.Services;

/// <summary>
/// Shared folders the library can live in: a NAS, a file server, a mapped network drive. Signs in to them the way
/// File Explorer does, and tells cloud-synced folders apart, which only look shared.
/// </summary>
public static class NetworkShare
{
    /// <summary>A mapped drive (Z:\GDD) as its network address (\\server\share\GDD), the same on every computer; other paths as they are.</summary>
    public static string ToUnc(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.Length < 2 || full[1] != ':' || new DriveInfo(full[..1]).DriveType != DriveType.Network) return full;
        var remote = new StringBuilder(512);
        var length = remote.Capacity;
        return WNetGetConnection(full[..2], remote, ref length) == 0 ? remote + full[2..] : full;
    }

    /// <summary>
    /// The sync service of a cloud folder (OneDrive, Dropbox, Google Drive, iCloud), or null. Such a folder is not shared live:
    /// each computer writes its own copy and the service syncs it later, so two people writing at once lose changes.
    /// </summary>
    public static string? SyncedBy(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\') + @"\";
        foreach (var variable in new[] { "OneDrive", "OneDriveCommercial", "OneDriveConsumer" })
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } root
                && full.StartsWith(root.TrimEnd('\\') + @"\", StringComparison.OrdinalIgnoreCase)) return "OneDrive";
        if (full.Contains(@"\Dropbox\", StringComparison.OrdinalIgnoreCase)) return "Dropbox";
        if (full.Contains(@"\My Drive\", StringComparison.OrdinalIgnoreCase) || full.Contains(@"\Shared drives\", StringComparison.OrdinalIgnoreCase))
            return "Google Drive";
        if (full.Contains(@"\iCloudDrive\", StringComparison.OrdinalIgnoreCase)) return "iCloud";
        return null;
    }

    private const int ResourceTypeDisk = 1;
    private const int ConnectInteractive = 0x8;     // Windows asks for a user name and password when it needs them
    private const int ConnectSaveCredential = 0x1000; // and keeps them, so the next start needs nothing

    /// <summary>Null when the path can be used (not a \\server\share path, or signed in), else why not, for people.</summary>
    /// <param name="owner">Window the password prompt belongs to, or zero.</param>
    public static string? Connect(string path, IntPtr owner)
    {
        if (!path.StartsWith(@"\\", StringComparison.Ordinal)) return null; // a local or mapped drive needs nothing
        var parts = path.TrimStart('\\').Split('\\');
        if (parts.Length < 2 || parts[1].Length == 0) return @"Give the shared folder too, not only the computer: \\NAS\GDD.";
        var share = $@"\\{parts[0]}\{parts[1]}";
        var resource = new NetResource { Type = ResourceTypeDisk, RemoteName = share };
        var result = WNetAddConnection3(owner, ref resource, null, null, ConnectInteractive | ConnectSaveCredential);
        return result switch
        {
            0 or 1219 => null, // signed in, or already with other credentials
            1223 => "Cancelled.",
            53 or 67 or 1203 => $"{share} cannot be found. Check the address, and that the NAS is on and on this network.",
            5 or 86 or 1326 => $"{share} refused the user name or password.",
            _ => $"{share}: {new Win32Exception(result).Message}",
        };
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public int Scope, Type, DisplayType, Usage;
        public string? LocalName, RemoteName, Comment, Provider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection3(IntPtr owner, ref NetResource resource, string? password, string? userName, int flags);
}

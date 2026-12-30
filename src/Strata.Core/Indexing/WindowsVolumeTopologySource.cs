using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CORE.Indexing;

/// <summary>Enumerates Windows volume names and mount paths without opening file contents.</summary>
public sealed class WindowsVolumeTopologySource : IVolumeTopologySource
{
    private const int NoMoreFiles = 18;
    private const int MoreData = 234;

    private sealed class VolumeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private VolumeHandle() : base(true) { }
        protected override bool ReleaseHandle() => FindVolumeClose(handle);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern VolumeHandle FindFirstVolumeW(StringBuilder name, int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool FindNextVolumeW(VolumeHandle handle, StringBuilder name, int length);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FindVolumeClose(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool GetVolumePathNamesForVolumeNameW(string volume, [Out] char[] paths, int length, out int required);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WNetGetConnectionW(string local, StringBuilder remote, ref int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string mount, StringBuilder name, int length);

    internal static bool Matches(string mount, string identity)
    {
        if (identity.StartsWith("network:", StringComparison.OrdinalIgnoreCase))
        {
            if (mount.Length != 3 || mount[1] != ':') return false;
            var remote = new StringBuilder(32768);
            var length = remote.Capacity;
            return WNetGetConnectionW(mount[..2], remote, ref length) == 0 &&
                StringComparer.OrdinalIgnoreCase.Equals("network:" + remote, identity);
        }
        var name = new StringBuilder(1024);
        var root = Path.EndsInDirectorySeparator(mount) ? mount : mount + Path.DirectorySeparatorChar;
        return GetVolumeNameForVolumeMountPointW(root, name, name.Capacity) &&
            StringComparer.OrdinalIgnoreCase.Equals(name.ToString(), identity);
    }
    public VolumeEnumeration Enumerate(DateTimeOffset observedUtc)
    {
        var volumes = new List<VolumeObservation>();
        var failures = new List<string>();
        var name = new StringBuilder(1024);
        using var handle = FindFirstVolumeW(name, name.Capacity);
        if (handle.IsInvalid) failures.Add("VolumeEnumerationFailed:" + Marshal.GetLastWin32Error());
        else
        {
            while (true)
            {
                var id = name.ToString();
                var buffer = new char[1024];
                if (!GetVolumePathNamesForVolumeNameW(id, buffer, buffer.Length, out var required))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == MoreData && required > 0 && required <= 1_048_576)
                    {
                        buffer = new char[required];
                        if (!GetVolumePathNamesForVolumeNameW(id, buffer, buffer.Length, out _))
                            error = Marshal.GetLastWin32Error();
                        else error = 0;
                    }
                    if (error != 0)
                    {
                        failures.Add("MountEnumerationFailed:" + id + ":" + error);
                        volumes.Add(new(id, [], false, "MountEnumerationFailed"));
                    }
                    else AddVolume(id, buffer, volumes, failures);
                }
                else AddVolume(id, buffer, volumes, failures);
                name.Clear();
                if (FindNextVolumeW(handle, name, name.Capacity)) continue;
                var nextError = Marshal.GetLastWin32Error();
                if (nextError != NoMoreFiles) failures.Add("VolumeEnumerationFailed:" + nextError);
                break;
            }
        }

        // Network mappings are not returned by FindFirstVolume.
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Network))
            {
                var local = drive.Name.TrimEnd('\\');
                var remote = new StringBuilder(1024);
                var length = remote.Capacity;
                var error = WNetGetConnectionW(local, remote, ref length);
                if (error == MoreData && length > 0 && length <= 32768)
                {
                    remote = new StringBuilder(length);
                    error = WNetGetConnectionW(local, remote, ref length);
                }
                if (error != 0)
                {
                    failures.Add("NetworkIdentityUnavailable:" + local + ":" + error);
                    continue;
                }
                var id = "network:" + remote;
                var mount = Path.TrimEndingDirectorySeparator(Path.GetFullPath(drive.Name));
                var existing = volumes.FindIndex(v => StringComparer.OrdinalIgnoreCase.Equals(v.Identity, id));
                if (existing < 0) volumes.Add(new(id, [mount]));
                else volumes[existing] = volumes[existing] with { Mounts = [.. volumes[existing].Mounts, mount] };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failures.Add("NetworkEnumerationFailed");
        }
        return new(volumes.ToArray(), failures.ToArray());
    }

    private static void AddVolume(string id, char[] buffer, List<VolumeObservation> volumes, List<string> failures)
    {
        var mounts = new List<string>();
        foreach (var path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            try { mounts.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            { failures.Add("InvalidMount:" + id); }
        }
        volumes.Add(new(id, mounts.ToArray(), mounts.Count > 0, mounts.Count == 0 ? "NoMount" : null));
    }
}

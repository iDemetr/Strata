using System.ComponentModel;
using System.Diagnostics;

namespace CORE.Plugins.Installations;

// Name matches only suggest candidates. The operator confirms each launch.
public sealed class WindowsInstallerLaunchSource : IInstallerLaunchSource
{
    public IReadOnlyList<InstallerLaunch> FindCandidates()
    {
        var candidates = new List<InstallerLaunch>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var name = process.ProcessName;
                    if (!name.Contains("setup", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("install", StringComparison.OrdinalIgnoreCase) &&
                        !name.Equals("msiexec", StringComparison.OrdinalIgnoreCase)) continue;
                    candidates.Add(new(process.Id, new DateTimeOffset(process.StartTime.ToUniversalTime()), name));
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { }
            }
        }
        return candidates;
    }

    public bool IsRunning(InstallerLaunch launch)
    {
        try
        {
            using var process = Process.GetProcessById(launch.ProcessId);
            return !process.HasExited && new DateTimeOffset(process.StartTime.ToUniversalTime()) == launch.StartedUtc;
        }
        catch (Exception ex) when (ex is ArgumentException or Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }
}

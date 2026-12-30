using System.ComponentModel;
using System.Diagnostics;
using CORE.Plugins.Configuration;

namespace CORE.Plugins.Installations;

// Name matches only suggest candidates. The operator confirms each launch.
public sealed class WindowsInstallerLaunchSource : IInstallerLaunchSource
{
    public IReadOnlyList<InstallerLaunch> FindCandidates()
    {
        var settings = PluginSettings.Current.InstallerCandidates;
        var candidates = new List<InstallerLaunch>();
        if (settings.NameSubstrings.IsEmpty && settings.ExactNames.Count == 0) return candidates;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var name = process.ProcessName;
                    if (!settings.Matches(name)) continue;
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

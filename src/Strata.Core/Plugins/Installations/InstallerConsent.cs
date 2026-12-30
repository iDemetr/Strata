namespace CORE.Plugins.Installations;

// A PID alone can be reused. The start time is part of every consent request.
public sealed record InstallerLaunch(int ProcessId, DateTimeOffset StartedUtc, string Name);
public sealed record InstallerPrompt(Guid Id, InstallerLaunch Launch);

public interface IInstallerLaunchSource
{
    IReadOnlyList<InstallerLaunch> FindCandidates();
    bool IsRunning(InstallerLaunch launch);
}

public interface IInstallerTrackingBackend
{
    // Called only after consent and a fresh identity check. Observe nothing before consentUtc.
    IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc);
}

public interface IInstallerTrackingLifetime
{
    bool HasFailed => false;
    bool CanStop(DateTimeOffset now);
    void Complete() { }
}

public sealed class InstallerConsent : IDisposable
{
    private readonly IInstallerLaunchSource source;
    private readonly IInstallerTrackingBackend backend;
    private readonly DateTimeOffset sessionStart;
    private readonly Func<DateTimeOffset> clock;
    private readonly HashSet<(int, DateTimeOffset)> seen = new();
    private readonly Dictionary<Guid, InstallerLaunch> pending = new();
    private readonly Dictionary<(int, DateTimeOffset), IDisposable> active = new();
    private readonly Dictionary<(int, DateTimeOffset), DateTimeOffset> exited = new();
    private bool disposed;

    public InstallerConsent(IInstallerLaunchSource source, IInstallerTrackingBackend backend, DateTimeOffset sessionStart,
        Func<DateTimeOffset>? clock = null)
    {
        this.source = source;
        this.backend = backend;
        this.sessionStart = sessionStart;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    // Polling and responses are serialized by the caller. An unanswered prompt never starts tracking.
    public IReadOnlyList<InstallerPrompt> Poll()
    {
        if (disposed) return Array.Empty<InstallerPrompt>();
        foreach (var key in active.Keys.ToArray())
        {
            // A terminal evidence gap cannot recover, even while the root runs.
            if (active[key] is IInstallerTrackingLifetime { HasFailed: true })
            {
                active[key].Dispose();
                active.Remove(key);
                exited.Remove(key);
                continue;
            }
            var launch = new InstallerLaunch(key.Item1, key.Item2, "");
            if (source.IsRunning(launch)) continue;
            if (active[key] is IInstallerTrackingLifetime lifetime)
            {
                var now = clock();
                if (!exited.TryGetValue(key, out var exitTime)) exited[key] = exitTime = now;
                if (now - exitTime < TimeSpan.FromSeconds(2) ||
                    (now - exitTime < TimeSpan.FromMinutes(30) && !lifetime.CanStop(now))) continue;
                if (lifetime.CanStop(now)) lifetime.Complete();
            }
            active[key].Dispose();
            active.Remove(key);
            exited.Remove(key);
        }
        foreach (var id in pending.Keys.ToArray())
            if (!source.IsRunning(pending[id])) pending.Remove(id);

        var prompts = new List<InstallerPrompt>();
        foreach (var launch in source.FindCandidates())
        {
            if (launch.StartedUtc <= sessionStart || !seen.Add((launch.ProcessId, launch.StartedUtc))) continue;
            if (!source.IsRunning(launch)) continue;
            var prompt = new InstallerPrompt(Guid.NewGuid(), launch);
            pending.Add(prompt.Id, launch);
            prompts.Add(prompt);
        }
        return prompts;
    }

    public bool Respond(Guid promptId, bool consent, DateTimeOffset now)
    {
        if (disposed || !pending.Remove(promptId, out var launch)) return false;
        if (!consent || now < launch.StartedUtc || !source.IsRunning(launch)) return false;
        var tracking = backend.Start(launch, now);
        active.Add((launch.ProcessId, launch.StartedUtc), tracking);
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pending.Clear();
        foreach (var tracking in active.Values) tracking.Dispose();
        active.Clear();
        exited.Clear();
    }
}

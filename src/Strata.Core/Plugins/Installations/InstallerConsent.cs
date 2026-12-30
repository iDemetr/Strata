using System.Runtime.ExceptionServices;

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
        try { return PollCore(); }
        catch
        {
            // A failed poll ends this session. Preserve the original failure.
            try { Dispose(); } catch { }
            throw;
        }
    }

    private IReadOnlyList<InstallerPrompt> PollCore()
    {
        foreach (var key in active.Keys.ToArray())
        {
            // A terminal evidence gap cannot recover, even while the root runs.
            if (active[key] is IInstallerTrackingLifetime { HasFailed: true })
            {
                Retire(key, complete: false);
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
                Retire(key, complete: lifetime.CanStop(now));
                continue;
            }
            Retire(key, complete: false);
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

    private void Retire((int, DateTimeOffset) key, bool complete)
    {
        var tracking = active[key];
        active.Remove(key);
        exited.Remove(key);
        if (complete && tracking is IInstallerTrackingLifetime lifetime)
        {
            try { lifetime.Complete(); }
            catch
            {
                try { tracking.Dispose(); } catch { }
                throw;
            }
        }
        tracking.Dispose();
    }

    public bool Respond(Guid promptId, bool consent, DateTimeOffset now)
        => Respond(promptId, consent, now, CancellationToken.None);

    public bool Respond(Guid promptId, bool consent, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (disposed || !pending.Remove(promptId, out var launch)) return false;
        if (cancellationToken.IsCancellationRequested || !consent || now < launch.StartedUtc ||
            !source.IsRunning(launch) || cancellationToken.IsCancellationRequested) return false;
        var key = (launch.ProcessId, launch.StartedUtc);
        active.Add(key, backend.Start(launch, now));
        if (!cancellationToken.IsCancellationRequested) return true;
        Retire(key, complete: false);
        return false;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pending.Clear();
        var remaining = active.Values.ToArray();
        active.Clear();
        exited.Clear();
        ExceptionDispatchInfo? failure = null;
        foreach (var tracking in remaining)
        {
            try { tracking.Dispose(); }
            catch (Exception ex) { failure ??= ExceptionDispatchInfo.Capture(ex); }
        }
        failure?.Throw();
    }
}

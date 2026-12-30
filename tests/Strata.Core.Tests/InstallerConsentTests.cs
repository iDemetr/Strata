using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerConsentTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    private sealed class Source : IInstallerLaunchSource
    {
        public readonly List<InstallerLaunch> Running = new();
        public IReadOnlyList<InstallerLaunch> FindCandidates() => Running.ToArray();
        public bool IsRunning(InstallerLaunch launch) => Running.Any(p =>
            p.ProcessId == launch.ProcessId && p.StartedUtc == launch.StartedUtc);
    }

    private sealed class Tracking : IDisposable
    {
        public bool Stopped;
        public void Dispose() => Stopped = true;
    }

    private sealed class Backend : IInstallerTrackingBackend
    {
        public readonly List<(InstallerLaunch Launch, DateTimeOffset Time, Tracking Tracking)> Sessions = new();
        public IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc)
        {
            var tracking = new Tracking();
            Sessions.Add((launch, consentUtc, tracking));
            return tracking;
        }
    }

    private sealed class Lifetime : IDisposable, IInstallerTrackingLifetime
    {
        public bool Finished;
        public bool Disposed;
        public bool CanStop(DateTimeOffset now) => Finished;
        public void Dispose() => Disposed = true;
    }

    private sealed class LifetimeBackend : IInstallerTrackingBackend
    {
        public readonly Lifetime Session = new();
        public IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc) => Session;
    }

    [Fact]
    public void RootExitWaitsForFlushAndChildrenButCancellationIsImmediate()
    {
        var source = new Source();
        var backend = new LifetimeBackend();
        var now = Start.AddSeconds(5);
        using var consent = new InstallerConsent(source, backend, Start, () => now);
        source.Running.Add(new(10, Start.AddSeconds(1), "setup"));
        var prompt = Assert.Single(consent.Poll());
        Assert.True(consent.Respond(prompt.Id, true, now));
        source.Running.Clear();
        consent.Poll();
        now = now.AddSeconds(3);
        consent.Poll();
        Assert.False(backend.Session.Disposed);
        consent.Dispose();
        Assert.True(backend.Session.Disposed);
    }

    [Fact]
    public void FinishedTreeStillWaitsForBufferedEvents()
    {
        var source = new Source();
        var backend = new LifetimeBackend();
        var now = Start.AddSeconds(5);
        using var consent = new InstallerConsent(source, backend, Start, () => now);
        source.Running.Add(new(10, Start.AddSeconds(1), "setup"));
        Assert.True(consent.Respond(Assert.Single(consent.Poll()).Id, true, now));
        source.Running.Clear();
        backend.Session.Finished = true;
        consent.Poll();
        Assert.False(backend.Session.Disposed);
        now = now.AddSeconds(3);
        consent.Poll();
        Assert.True(backend.Session.Disposed);
    }

    [Fact]
    public void ConsentIsPerLaunchAndStartsOnlyAtAcceptance()
    {
        var source = new Source();
        var backend = new Backend();
        using var consent = new InstallerConsent(source, backend, Start);
        var first = new InstallerLaunch(10, Start.AddSeconds(1), "setup");
        var second = new InstallerLaunch(11, Start.AddSeconds(2), "setup");
        source.Running.AddRange(new[] { first, second });
        var prompts = consent.Poll();
        Assert.Equal(2, prompts.Count);
        Assert.Empty(backend.Sessions);
        Assert.False(consent.Respond(prompts[0].Id, false, Start.AddSeconds(3)));
        Assert.Empty(consent.Poll());
        Assert.Empty(backend.Sessions);
        Assert.True(consent.Respond(prompts[1].Id, true, Start.AddSeconds(8)));
        var session = Assert.Single(backend.Sessions);
        Assert.Equal(second, session.Launch);
        Assert.Equal(Start.AddSeconds(8), session.Time);
        Assert.False(consent.Respond(prompts[0].Id, true, Start.AddSeconds(9)));
        consent.Dispose();
        Assert.True(session.Tracking.Stopped);
        Assert.False(consent.Respond(prompts[1].Id, true, Start.AddSeconds(10)));
    }

    [Fact]
    public void SilenceExitAndPidReuseNeverAuthorizeTracking()
    {
        var source = new Source();
        var backend = new Backend();
        using var consent = new InstallerConsent(source, backend, Start);
        source.Running.Add(new(12, Start, "setup"));
        source.Running.Add(new(13, Start.AddSeconds(1), "setup"));
        var prompt = Assert.Single(consent.Poll());
        Assert.Empty(consent.Poll());
        Assert.Empty(backend.Sessions);
        source.Running.RemoveAt(1);
        source.Running.Add(new(13, Start.AddSeconds(4), "setup"));
        var replacement = Assert.Single(consent.Poll());
        Assert.False(consent.Respond(prompt.Id, true, Start.AddSeconds(5)));
        Assert.Empty(backend.Sessions);
        Assert.True(consent.Respond(replacement.Id, true, Start.AddSeconds(6)));
        var tracking = Assert.Single(backend.Sessions).Tracking;
        source.Running.RemoveAt(1);
        consent.Poll();
        Assert.True(tracking.Stopped);
    }

    [Fact]
    public void LateResponseAfterSessionEndsCannotStartTracking()
    {
        var source = new Source();
        source.Running.Add(new(20, Start.AddSeconds(1), "setup"));
        var backend = new Backend();
        var consent = new InstallerConsent(source, backend, Start);
        var prompt = Assert.Single(consent.Poll());
        consent.Dispose();
        Assert.False(consent.Respond(prompt.Id, true, Start.AddSeconds(2)));
        Assert.Empty(backend.Sessions);
    }
}

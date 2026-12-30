using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerAbortTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    private sealed class Source : IInstallerLaunchSource
    {
        public readonly InstallerLaunch Launch = new(10, Start.AddSeconds(1), "setup");
        public bool Running = true;
        public IReadOnlyList<InstallerLaunch> FindCandidates() => Running ? new[] { Launch } : Array.Empty<InstallerLaunch>();
        public bool IsRunning(InstallerLaunch launch) => Running &&
            launch.ProcessId == Launch.ProcessId && launch.StartedUtc == Launch.StartedUtc;
    }

    private sealed class Session : IDisposable, IInstallerTrackingLifetime
    {
        public bool HasFailed { get; set; }
        public bool Finished;
        public bool Disposed;
        public bool Completed;
        public bool CanStop(DateTimeOffset now) => Finished;
        public void Complete() => Completed = true;
        public void Dispose() => Disposed = true;
    }

    private sealed class Backend : IInstallerTrackingBackend
    {
        public readonly Session Session = new();
        public IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc) => Session;
    }

    [Fact]
    public void FatalFailureStopsOnNextPollWhileRootStillRuns()
    {
        var source = new Source();
        var backend = new Backend();
        using var consent = new InstallerConsent(source, backend, Start, () => Start.AddSeconds(5));
        Assert.True(consent.Respond(Assert.Single(consent.Poll()).Id, true, Start.AddSeconds(5)));
        backend.Session.HasFailed = true;
        Assert.Empty(consent.Poll());
        Assert.True(backend.Session.Disposed);
        Assert.False(backend.Session.Completed);
    }

    [Fact]
    public void NaturalCompletionStillWaitsForDrainAndChildren()
    {
        var source = new Source();
        var backend = new Backend();
        var now = Start.AddSeconds(5);
        using var consent = new InstallerConsent(source, backend, Start, () => now);
        Assert.True(consent.Respond(Assert.Single(consent.Poll()).Id, true, now));
        source.Running = false;
        consent.Poll();
        now = now.AddSeconds(3);
        consent.Poll();
        Assert.False(backend.Session.Disposed);
        backend.Session.Finished = true;
        consent.Poll();
        Assert.True(backend.Session.Disposed);
        Assert.True(backend.Session.Completed);
    }

    [Fact]
    public void FatalGapIsDistinctFromNaturalTreeCompletion()
    {
        var evidence = new InstallerTraceEvidence(new(10, Start.AddSeconds(1), "setup"), Start.AddSeconds(5));
        var state = new InstallerTraceSessionState(evidence, Start.AddSeconds(5));
        Assert.False(state.HasFailed);
        Assert.False(state.CanStop);
        state.Gap("ETW events lost", Start.AddSeconds(6));
        Assert.True(state.HasFailed);
        Assert.True(state.Stop(Start.AddSeconds(7)));
        Assert.Equal("Partial", state.Report().Status);
        Assert.Contains("ETW events lost", state.Report().Gaps);
        Assert.DoesNotContain("Tracking canceled before completion", state.Report().Gaps);

        var normalEvidence = new InstallerTraceEvidence(new(10, Start.AddSeconds(1), "setup"), Start.AddSeconds(5));
        var normal = new InstallerTraceSessionState(normalEvidence, Start.AddSeconds(5));
        normalEvidence.ProcessStop(10, Start.AddSeconds(6));
        Assert.True(normal.CanStop);
        Assert.False(normal.HasFailed);
    }
}

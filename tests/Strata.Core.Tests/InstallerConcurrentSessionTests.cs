using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerConcurrentSessionTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;

    private sealed class Source : IInstallerLaunchSource
    {
        public readonly List<InstallerLaunch> Running = new();
        public IReadOnlyList<InstallerLaunch> FindCandidates() => Running.ToArray();
        public bool IsRunning(InstallerLaunch launch) => Running.Any(p =>
            p.ProcessId == launch.ProcessId && p.StartedUtc == launch.StartedUtc);
    }

    private sealed class Lifetime : IDisposable, IInstallerTrackingLifetime
    {
        public bool HasFailed { get; set; }
        public bool Finished;
        public IOException? CompleteError;
        public IOException? DisposeError;
        public int CompleteCalls;
        public int DisposeCalls;
        public bool CanStop(DateTimeOffset now) => Finished;
        public void Complete()
        {
            CompleteCalls++;
            if (CompleteError is not null) throw CompleteError;
        }
        public void Dispose()
        {
            DisposeCalls++;
            if (DisposeError is not null) throw DisposeError;
        }
    }

    private sealed class Backend : IInstallerTrackingBackend
    {
        public readonly Dictionary<int, Lifetime> Sessions = new();
        public IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc)
        {
            var session = new Lifetime();
            Sessions.Add(launch.ProcessId, session);
            return session;
        }
    }

    private sealed class Fixture
    {
        public readonly Source Source = new();
        public readonly Backend Backend = new();
        public DateTimeOffset Now = Start.AddSeconds(5);
        public readonly InstallerConsent Consent;

        public Fixture(int count)
        {
            Consent = new InstallerConsent(Source, Backend, Start, () => Now);
            for (var i = 0; i < count; i++)
                Source.Running.Add(new(10 + i, Start.AddSeconds(i + 1), "setup"));
            var prompts = Consent.Poll();
            Assert.Equal(count, prompts.Count);
            foreach (var prompt in prompts) Assert.True(Consent.Respond(prompt.Id, true, Now));
        }
    }

    [Fact]
    public void DisposeStopsEverySessionEvenWhenFirstReportThrows()
    {
        var fixture = new Fixture(3);
        var error = new IOException("report failed");
        fixture.Backend.Sessions[10].DisposeError = error;
        fixture.Backend.Sessions[11].DisposeError = new IOException("second report failed");
        Assert.Same(error, Assert.Throws<IOException>(() => fixture.Consent.Dispose()));
        foreach (var session in fixture.Backend.Sessions.Values) Assert.Equal(1, session.DisposeCalls);
        fixture.Consent.Dispose();
        foreach (var session in fixture.Backend.Sessions.Values) Assert.Equal(1, session.DisposeCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompletionFailureStopsAllSessionsAndPreservesOriginalError(bool disposeAlsoFails)
    {
        var fixture = new Fixture(3);
        var first = fixture.Backend.Sessions[10];
        var second = fixture.Backend.Sessions[11];
        var error = new IOException("completion failed");
        first.Finished = true;
        first.CompleteError = error;
        if (disposeAlsoFails)
        {
            first.DisposeError = new IOException("current report failed");
            second.DisposeError = new IOException("other report failed");
        }
        fixture.Source.Running.RemoveAt(0);
        fixture.Consent.Poll();
        fixture.Now = fixture.Now.AddSeconds(3);
        Assert.Same(error, Assert.Throws<IOException>(() => fixture.Consent.Poll()));
        Assert.Equal(1, first.CompleteCalls);
        Assert.Equal(1, first.DisposeCalls);
        Assert.Equal(1, second.DisposeCalls);
        Assert.Equal(1, fixture.Backend.Sessions[12].DisposeCalls);
        Assert.Empty(fixture.Consent.Poll());
        fixture.Consent.Dispose();
        foreach (var session in fixture.Backend.Sessions.Values) Assert.Equal(1, session.DisposeCalls);
    }

    [Fact]
    public void FailedSessionIsDetachedEvenWhenDisposalThrows()
    {
        var fixture = new Fixture(3);
        var first = fixture.Backend.Sessions[10];
        var error = new IOException("report failed");
        first.HasFailed = true;
        first.DisposeError = error;
        fixture.Backend.Sessions[11].DisposeError = new IOException("other report failed");
        Assert.Same(error, Assert.Throws<IOException>(() => fixture.Consent.Poll()));
        Assert.Equal(0, first.CompleteCalls);
        Assert.Equal(1, first.DisposeCalls);
        foreach (var session in fixture.Backend.Sessions.Values) Assert.Equal(1, session.DisposeCalls);
        Assert.Empty(fixture.Consent.Poll());
        fixture.Consent.Dispose();
        fixture.Consent.Dispose();
        foreach (var session in fixture.Backend.Sessions.Values) Assert.Equal(1, session.DisposeCalls);
    }

    [Fact]
    public void NaturalCompletionLeavesOtherSessionsActiveUntilExit()
    {
        var fixture = new Fixture(3);
        var first = fixture.Backend.Sessions[10];
        first.Finished = true;
        fixture.Source.Running.RemoveAt(0);
        fixture.Consent.Poll();
        fixture.Now = fixture.Now.AddSeconds(3);
        fixture.Consent.Poll();
        Assert.Equal(1, first.CompleteCalls);
        Assert.Equal(1, first.DisposeCalls);
        Assert.Equal(0, fixture.Backend.Sessions[11].DisposeCalls);
        Assert.Equal(0, fixture.Backend.Sessions[12].DisposeCalls);
        fixture.Consent.Dispose();
        foreach (var session in fixture.Backend.Sessions.Values) Assert.Equal(1, session.DisposeCalls);
    }
}

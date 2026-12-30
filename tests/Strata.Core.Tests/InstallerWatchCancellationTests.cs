using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerWatchCancellationTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private sealed class Source : IInstallerLaunchSource
    {
        private int polls;
        public int Polls => Volatile.Read(ref polls);
        public volatile bool ExtraLaunch;
        public Action? OnPoll;
        public readonly InstallerLaunch Launch = new(10, Start.AddSeconds(1), "fictional setup");
        public IReadOnlyList<InstallerLaunch> FindCandidates()
        {
            Interlocked.Increment(ref polls);
            OnPoll?.Invoke();
            return ExtraLaunch
                ? new[] { Launch, new InstallerLaunch(11, Start.AddSeconds(2), "fictional second setup") }
                : new[] { Launch };
        }
        public bool IsRunning(InstallerLaunch launch) => true;
    }

    private sealed class Session : IDisposable
    {
        private int disposals;
        public int Disposals => Volatile.Read(ref disposals);
        public readonly ManualResetEventSlim Stopped = new();
        public void Dispose()
        {
            Interlocked.Increment(ref disposals);
            Stopped.Set();
        }
    }

    private sealed class Backend : IInstallerTrackingBackend
    {
        private int starts;
        public int Starts => Volatile.Read(ref starts);
        public readonly Session Session = new();
        public IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc)
        {
            Interlocked.Increment(ref starts);
            return Session;
        }
    }

    private sealed class PromptInput : TextWriter
    {
        private readonly ConcurrentQueue<ConsoleKeyInfo> keys = new();
        private int prompts;
        public int Prompts => Volatile.Read(ref prompts);
        public readonly ManualResetEventSlim Confirmed = new();
        public override Encoding Encoding => Encoding.UTF8;
        public override void WriteLine(string? value)
        {
            if (value == "Consent recorded for this launch.") Confirmed.Set();
            var match = Regex.Match(value ?? "", @"Type yes ([0-9a-fA-F-]{36})");
            if (!match.Success) return;
            Interlocked.Increment(ref prompts);
            foreach (char c in $"yes {match.Groups[1].Value}")
                keys.Enqueue(new ConsoleKeyInfo(c, (ConsoleKey)0, false, false, false));
            keys.Enqueue(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
        }
        public ConsoleKeyInfo? Read() => keys.TryDequeue(out var key) ? key : null;
    }

    [Fact]
    public void CancellationStopsTrackingBeforeOuterScopeIsDisposed()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new Source();
        var backend = new Backend();
        using var input = new PromptInput();
        using (var watch = InstallerCommands.StartWatch(cancellation.Token, source, backend, input.Read, input, Start))
        {
            Assert.True(input.Confirmed.Wait(Timeout), "Consent was not accepted in time.");
            cancellation.Cancel();
            source.ExtraLaunch = true;
            Assert.True(backend.Session.Stopped.Wait(Timeout), "Tracking did not stop while the watch scope remained alive.");
            Assert.Equal(1, backend.Session.Disposals);
        }
        Assert.Equal(1, backend.Starts);
        Assert.Equal(1, backend.Session.Disposals);
        Assert.Equal(1, input.Prompts);
    }

    [Fact]
    public void CancellationDuringEnterReadDoesNotStartTracking()
    {
        using var cancellation = new CancellationTokenSource();
        using var enterRead = new ManualResetEventSlim();
        var source = new Source();
        var backend = new Backend();
        using var input = new PromptInput();
        ConsoleKeyInfo? Read()
        {
            var key = input.Read();
            if (key?.Key == ConsoleKey.Enter)
            {
                cancellation.Cancel();
                enterRead.Set();
            }
            return key;
        }
        using (var watch = InstallerCommands.StartWatch(cancellation.Token, source, backend, Read, input, Start))
            Assert.True(enterRead.Wait(Timeout), "The fictional response was not read in time.");
        Assert.Equal(0, backend.Starts);
        Assert.Equal(1, input.Prompts);
    }

    [Fact]
    public void CancellationDuringPollSuppressesPendingPrompt()
    {
        using var cancellation = new CancellationTokenSource();
        using var polled = new ManualResetEventSlim();
        var source = new Source { OnPoll = () => { cancellation.Cancel(); polled.Set(); } };
        var backend = new Backend();
        using var input = new PromptInput();
        using (var watch = InstallerCommands.StartWatch(cancellation.Token, source, backend, input.Read, input, Start))
            Assert.True(polled.Wait(Timeout));
        Assert.Equal(0, input.Prompts);
        Assert.Equal(0, backend.Starts);
    }

    [Fact]
    public void AlreadyCancelledWatchNeverPolls()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var source = new Source();
        var backend = new Backend();
        using var input = new PromptInput();
        using (var watch = InstallerCommands.StartWatch(cancellation.Token, source, backend, input.Read, input, Start)) { }
        Assert.Equal(0, source.Polls);
        Assert.Equal(0, backend.Starts);
        Assert.Equal(0, input.Prompts);
    }
}

using System.ComponentModel;
using System.Runtime.InteropServices;
using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerBackendFailureTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);
    private static readonly InstallerLaunch Launch = new(42, Now.AddSeconds(-1), "fictional");

    private sealed class Source : IInstallerLaunchSource
    {
        public bool Running = true;
        public IReadOnlyList<InstallerLaunch> FindCandidates() => new[] { Launch };
        public bool IsRunning(InstallerLaunch launch) => Running && launch == Launch;
    }

    private sealed class Trace : IInstallerTraceApi, IDisposable
    {
        public bool DenyStart, FailEnable, FailOpen, LoseOnStop, FailStop, FailPump, ThrowPump, FailClose;
        public Action? OnEnable;
        public int Starts, Enables, Opens, Stops, Closes;
        public ulong PumpHandle;
        public readonly ManualResetEventSlim PumpEntered = new(false);
        private readonly ManualResetEventSlim Closed = new(false);

        public uint StartTrace(out ulong handle, string name, IntPtr properties)
        {
            Starts++;
            handle = 123;
            return DenyStart ? 5u : 0u;
        }

        public void Enable(ulong handle, Guid provider, ulong keywords)
        {
            Assert.Equal(123ul, handle);
            Enables++;
            OnEnable?.Invoke();
            if (FailEnable) throw new Win32Exception(5);
        }

        public ulong OpenTrace(IntPtr logfile)
        {
            Opens++;
            if (FailOpen) throw new Win32Exception(5);
            return 456;
        }

        public uint ProcessTrace(ulong handle)
        {
            PumpHandle = handle;
            PumpEntered.Set();
            if (ThrowPump) throw new InvalidOperationException("Mock pump failed.");
            if (FailPump) return 87;
            if (!Closed.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Mock trace was not closed.");
            return 0;
        }

        public uint ControlTrace(ulong handle, string name, IntPtr properties, uint control)
        {
            Assert.Equal(123ul, handle);
            if (control == 1)
            {
                Stops++;
                if (LoseOnStop)
                {
                    var p = Marshal.PtrToStructure<Native.Properties>(properties);
                    p.EventsLost = 1;
                    Marshal.StructureToPtr(p, properties, false);
                }
                if (FailStop) return 5;
            }
            return 0;
        }

        public uint CloseTrace(ulong handle)
        {
            Assert.Equal(456ul, handle);
            Closes++;
            Closed.Set();
            return FailClose ? 6u : 0u;
        }

        public void Dispose()
        {
            PumpEntered.Dispose();
            Closed.Dispose();
        }

        public ulong Number(IntPtr record, string name) => throw new InvalidOperationException();
        public string String(IntPtr record, string name) => throw new InvalidOperationException();
    }

    private static IDisposable Start(Trace trace, Source source, List<InstallerTraceReport> reports) =>
        new WindowsInstallerTrackingBackend(reports.Add, source, trace, () => Now).Start(Launch, Now);

    [Theory]
    [InlineData("start", 0, 0)]
    [InlineData("enable", 1, 0)]
    [InlineData("identity", 1, 0)]
    [InlineData("open", 1, 0)]
    public void SetupFailureRollsBackOnlyOwnedHandles(string failure, int stops, int closes)
    {
        using var trace = new Trace
        {
            DenyStart = failure == "start",
            FailEnable = failure == "enable",
            FailOpen = failure == "open"
        };
        var source = new Source();
        if (failure == "identity") trace.OnEnable = () => source.Running = false;
        var reports = new List<InstallerTraceReport>();
        using var session = Start(trace, source, reports);
        session.Dispose();
        session.Dispose();

        Assert.Equal(1, trace.Starts);
        Assert.Equal(stops, trace.Stops);
        Assert.Equal(closes, trace.Closes);
        Assert.Equal(failure == "open" ? 1 : 0, trace.Opens);
        var report = Assert.Single(reports);
        Assert.Equal("Unavailable", report.Status);
        Assert.Null(report.TraceStartedUtc);
        Assert.Empty(report.Files);
        Assert.Empty(report.Processes!);
        Assert.NotEmpty(report.Gaps);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void StopReportsLateLossOrControlFailureAndClosesOnce(bool loss, bool controlFailure, bool closeFailure)
    {
        using var trace = new Trace { LoseOnStop = loss, FailStop = controlFailure, FailClose = closeFailure };
        var reports = new List<InstallerTraceReport>();
        using var session = Start(trace, new Source(), reports);
        Assert.True(trace.PumpEntered.Wait(TimeSpan.FromSeconds(5)));
        session.Dispose();
        session.Dispose();

        Assert.Equal(1, trace.Stops);
        Assert.Equal(1, trace.Closes);
        Assert.Equal(456ul, trace.PumpHandle);
        var report = Assert.Single(reports);
        Assert.Empty(report.Files);
        if (loss || controlFailure || closeFailure)
        {
            Assert.Equal("Partial", report.Status);
            Assert.Contains(loss ? "ETW events lost" : controlFailure ? "ETW session stop failed" : "ETW consumer close failed", report.Gaps);
            Assert.Empty(report.Processes!);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrematurePumpExitFailsAndDiscardsEvidence(bool throws)
    {
        using var trace = new Trace { FailPump = !throws, ThrowPump = throws };
        var reports = new List<InstallerTraceReport>();
        using var session = Start(trace, new Source(), reports);
        Assert.True(trace.PumpEntered.Wait(TimeSpan.FromSeconds(5)));
        var lifetime = Assert.IsAssignableFrom<IInstallerTrackingLifetime>(session);
        Assert.True(SpinWait.SpinUntil(() => lifetime.HasFailed, TimeSpan.FromSeconds(5)));
        session.Dispose();
        session.Dispose();

        Assert.Equal(1, trace.Stops);
        Assert.Equal(1, trace.Closes);
        Assert.Equal(456ul, trace.PumpHandle);
        var report = Assert.Single(reports);
        Assert.Equal("Partial", report.Status);
        Assert.Contains("Trace processing stopped", report.Gaps);
        Assert.Empty(report.Files);
        Assert.Empty(report.Processes!);
    }
}

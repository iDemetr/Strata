namespace CORE.Plugins.Installations;

// Serialized by the caller, including events drained after Stop. No native handles.
internal sealed class InstallerTraceSessionState
{
    private readonly InstallerTraceEvidence evidence;
    private readonly DateTimeOffset started;
    private readonly InstallerEventDecoder decoder;
    private bool stopped, completedNormally, discard;
    private DateTimeOffset? cutoff;
    private uint lost;
    private ulong lostBuffers;

    internal InstallerTraceSessionState(InstallerTraceEvidence evidence, DateTimeOffset started)
    {
        this.evidence = evidence;
        this.started = started;
        decoder = new(evidence, reason => Gap(reason, DateTimeOffset.UtcNow));
    }

    internal bool Stopped => stopped;
    internal bool HasFailed => evidence.IsClosed;
    internal bool CanStop => !evidence.HasTrackedProcesses;

    internal void Decode(Native.Header header, Func<string, ulong> number, Func<string, string> stringValue) =>
        decoder.Decode(header, started, cutoff, number, stringValue);

    internal void Gap(string reason, DateTimeOffset now)
    {
        // A loss notification can arrive after the affected events.
        discard = true;
        decoder.Clear();
        evidence.Gap(reason, now);
    }

    internal void CheckLoss(uint eventsLost, uint realtimeBuffersLost, uint logBuffersLost, DateTimeOffset now)
    {
        ulong buffers = (ulong)realtimeBuffersLost + logBuffersLost;
        if (eventsLost > lost || buffers > lostBuffers)
        {
            lost = eventsLost;
            lostBuffers = buffers;
            Gap("ETW events lost", now);
        }
    }

    internal void Complete() => completedNormally = CanStop;

    internal bool Stop(DateTimeOffset now)
    {
        if (stopped) return false;
        cutoff = now;
        stopped = true;
        if (!HasFailed)
        {
            if (!CanStop) evidence.Gap("Tracking ended with outstanding processes", now);
            else if (!completedNormally) evidence.Gap("Tracking canceled before completion", now);
        }
        return true;
    }

    internal InstallerTraceReport Report()
    {
        var report = evidence.Snapshot("Stopped");
        if (discard || report.Gaps.Contains("Events out of order") || report.Gaps.Contains("Duplicate file request"))
            report = report with { Files = Array.Empty<InstallerTraceFile>(), Processes = Array.Empty<InstallerTraceProcess>() };
        if (discard)
        {
            report = report with { Gaps = report.Gaps.Append("Trace coverage incomplete")
                .Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray() };
        }
        return report with
        {
            TraceStartedUtc = started,
            Status = !stopped ? "Running" : report.Gaps.Count > 0 ? "Partial" : "Stopped"
        };
    }
}

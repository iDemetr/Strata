using System.Text.Json;

namespace CORE.Plugins.Installations;

public sealed record InstallerTraceFile(string Path, int ProcessId, DateTimeOffset Time, string Operation);
public sealed record InstallerTraceProcess(int ProcessId, int? ParentProcessId, DateTimeOffset StartedUtc, DateTimeOffset? StoppedUtc);
public sealed record InstallerTraceReport(string Status, IReadOnlyList<InstallerTraceFile> Files,
    IReadOnlyList<string> Gaps, InstallerLaunch Launch, DateTimeOffset ConsentUtc,
    DateTimeOffset? TraceStartedUtc = null, IReadOnlyList<InstallerTraceProcess>? Processes = null)
{
    public const int MaxJsonCharacters = 64 * 1024 * 1024;
    public Guid? SessionId { get; init; }
}

// Serialized event consumer. Only process-start evidence can extend the consented tree.
public sealed class InstallerTraceEvidence
{
    private const int MaxProcesses = 4096;
    private const int MaxPending = 16384;
    private const int MaxFiles = 100000;
    // Reserve room for 100,000 operation records, 4,096 processes and the report envelope.
    private const int MaxEncodedPathBytes = InstallerTraceReport.MaxJsonCharacters - 16 * 1024 * 1024;
    private int encodedPathBytes;
    private readonly DateTimeOffset consent;
    private readonly InstallerLaunch launch;
    private readonly Guid sessionId = Guid.NewGuid();
    private readonly Dictionary<int, DateTimeOffset> tracked = new();
    private readonly Dictionary<ulong, Pending> pending = new();
    private readonly List<InstallerTraceFile> files = new();
    private readonly List<InstallerTraceProcess> processes = new();
    private readonly Dictionary<int, int> processIndexes = new();
    private readonly HashSet<string> gaps = new(StringComparer.Ordinal);
    private DateTimeOffset latest;
    private bool closed;
    private sealed record Pending(int Pid, DateTimeOffset Time, string Path, bool Create, bool Directory);

    public InstallerTraceEvidence(InstallerLaunch launch, DateTimeOffset consentUtc)
    {
        this.launch = launch;
        consent = latest = consentUtc;
        if (launch.ProcessId <= 0 || launch.StartedUtc > consentUtc)
        {
            Gap("Invalid launch identity", consentUtc);
            return;
        }
        tracked.Add(launch.ProcessId, launch.StartedUtc);
        processIndexes.Add(launch.ProcessId, processes.Count);
        processes.Add(new(launch.ProcessId, null, launch.StartedUtc, null));
    }

    // Events must be delivered in timestamp order. A gap permanently ends attribution.
    private bool Accept(DateTimeOffset time)
    {
        if (closed || time < consent) return false;
        if (time < latest)
        {
            Gap("Events out of order", time);
            return false;
        }
        latest = time;
        return true;
    }

    public bool IsTracked(int pid, DateTimeOffset time) =>
        !closed && time >= consent && time >= latest &&
        tracked.TryGetValue(pid, out var start) && time >= start;

    public bool HasTrackedProcesses => tracked.Count != 0;
    internal bool IsClosed => closed;

    public void ProcessStart(int pid, int parentPid, DateTimeOffset time)
    {
        if (!Accept(time)) return;
        if (pid <= 0 || parentPid <= 0 || pid == parentPid)
        {
            Gap("Malformed process start", time);
            return;
        }
        // Never accept a reused PID, even if its new parent is tracked.
        if (processIndexes.ContainsKey(pid))
        {
            tracked.Remove(pid);
            RemovePending(pid);
            gaps.Add("Process ID reused");
            return;
        }
        // Unrelated processes never enter the retained identity set.
        if (!IsTracked(parentPid, time)) return;
        if (processIndexes.Count >= MaxProcesses)
        {
            Gap("Process evidence limit reached", time);
            return;
        }
        tracked.Add(pid, time);
        processIndexes.Add(pid, processes.Count);
        processes.Add(new(pid, parentPid, time, null));
    }

    public void ProcessStop(int pid, DateTimeOffset time)
    {
        if (!tracked.ContainsKey(pid)) return;
        if (!Accept(time)) return;
        if (pending.Values.Any(request => request.Pid == pid))
        {
            Gap("Process exited with incomplete file requests", time);
            return;
        }
        tracked.Remove(pid);
        var index = processIndexes[pid];
        processes[index] = processes[index] with { StoppedUtc = time };
    }

    private void RemovePending(int pid)
    {
        foreach (var key in pending.Where(p => p.Value.Pid == pid).Select(p => p.Key).ToArray())
            pending.Remove(key);
    }

    // create=false denotes an actual write request. Opens and reads are not writes.
    public void FileBegin(ulong irp, int pid, DateTimeOffset time, string path, bool create,
        bool directory = false)
    {
        if (!Accept(time)) return;
        if (pending.ContainsKey(irp))
        {
            Gap("Duplicate file request", time);
            return;
        }
        if (!IsTracked(pid, time) || (directory && !create)) return;
        if (irp == 0 || string.IsNullOrWhiteSpace(path) || path.Length > 32767)
        {
            gaps.Add("Malformed file request");
            return;
        }
        if (pending.Count >= MaxPending)
        {
            Gap("Pending file evidence limit reached", time);
            return;
        }
        pending.Add(irp, new(pid, time, path, create, directory));
    }

    public void FileEnd(ulong irp, DateTimeOffset time, int status, ulong information)
    {
        if (!Accept(time) || !pending.Remove(irp, out var request)) return;
        if (status != 0)
        {
            // A completed lookup for a missing object is common before creation.
            // A failed write, access denial or conflicting result still leaves a gap.
            const uint ObjectNameNotFound = 0xC0000034;
            const uint ObjectPathNotFound = 0xC000003A;
            const ulong FileDoesNotExist = 5;
            if (request.Create && unchecked((uint)status) is ObjectNameNotFound or ObjectPathNotFound &&
                information is 0 or FileDoesNotExist) return;
            gaps.Add("File request failed");
            return;
        }
        // Information is a create result for opens and a byte count for writes.
        var operation = (request.Create, request.Directory, information) switch
        {
            (true, false, 0) => "Supersede",
            (true, false, 2) => "Create",
            (true, true, 2) => "DirectoryCreated",
            (true, false, 3) => "Overwrite",
            (false, false, > 0) => "Write",
            _ => null
        };
        if (operation == null) return;
        if (files.Count >= MaxFiles)
        {
            Gap("File evidence limit reached", time);
            return;
        }
        // The default JSON encoder escapes Unicode and backslashes. Count the wire size
        // so a completed trace always fits through the passport import boundary.
        var pathBytes = JsonEncodedText.Encode(request.Path).EncodedUtf8Bytes.Length;
        if (pathBytes > MaxEncodedPathBytes - encodedPathBytes)
        {
            Gap("File evidence size limit reached", time);
            return;
        }
        encodedPathBytes += pathBytes;
        files.Add(new(request.Path, request.Pid, time, operation));
    }

    public void Gap(string reason, DateTimeOffset time)
    {
        gaps.Add(string.IsNullOrWhiteSpace(reason) ? "Unknown evidence gap" : reason);
        closed = true;
        tracked.Clear();
        pending.Clear();
    }

    public InstallerTraceReport Snapshot(string status)
    {
        var missing = gaps.ToList();
        if (pending.Count > 0) missing.Add("Incomplete file requests");
        return new(status, files.ToArray(), missing.OrderBy(x => x, StringComparer.Ordinal).ToArray(), launch, consent, consent, processes.ToArray())
        {
            SessionId = sessionId
        };
    }
}

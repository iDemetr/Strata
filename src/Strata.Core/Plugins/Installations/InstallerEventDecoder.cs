namespace CORE.Plugins.Installations;

// Shared ETW dispatch. Property access is lazy for unrelated events.
internal sealed class InstallerEventDecoder(InstallerTraceEvidence evidence, Action<string> onGap)
{
    private readonly Dictionary<ulong, string> paths = new();
    private readonly Dictionary<ulong, (ulong Object, string Path)> opens = new();
    private readonly HashSet<ulong> requests = new();
    private DateTimeOffset lastEventUtc;
    private bool closed;

    internal void Clear()
    {
        closed = true;
        paths.Clear();
        opens.Clear();
        requests.Clear();
    }

    private void Gap(string reason)
    {
        Clear();
        onGap(reason);
    }

    internal void Decode(Native.Header h, DateTimeOffset traceStartedUtc, DateTimeOffset? cutoff,
        Func<string, ulong> number, Func<string, string> stringValue)
    {
        if (closed || (h.Provider != Native.ProcessProvider && h.Provider != Native.FileProvider)) return;
        if (h.Timestamp <= 0) return;
        var time = new DateTimeOffset(DateTime.FromFileTimeUtc(h.Timestamp));
        if (cutoff is { } end && time >= end) return;
        if (time < traceStartedUtc) return;
        if (time < lastEventUtc) { Gap("Events out of order"); return; }
        lastEventUtc = time;
        if (h.Provider == Native.ProcessProvider)
        {
            if (h.Id == 1 || h.Id == 2)
            {
                int pid = checked((int)number("ProcessID"));
                if (h.Id == 1) evidence.ProcessStart(pid, checked((int)number("ParentProcessID")), time);
                else evidence.ProcessStop(pid, time);
            }
            return;
        }
        if (h.Id == 24)
        {
            ulong irp = number("Irp");
            requests.Remove(irp);
            int status = unchecked((int)number("Status"));
            ulong info = number("ExtraInformation");
            if (opens.Remove(irp, out var open) && status >= 0 && info is 0 or 1 or 2 or 3 or 4 or 5)
            {
                if (paths.Count >= 100000) { Gap("File object limit reached"); return; }
                paths[open.Object] = open.Path;
            }
            evidence.FileEnd(irp, time, status, info);
            return;
        }
        if (h.Id == 14)
        {
            paths.Remove(number("FileObject"));
            return;
        }
        // A reused IRP must not complete an earlier scoped request.
        if (h.Id is >= 12 and <= 23 or >= 25 and <= 34)
        {
            ulong irp = number("Irp");
            if (requests.Contains(irp)) { Gap("Ambiguous file request"); return; }
        }
        int processId = unchecked((int)h.ProcessId);
        if (!evidence.IsTracked(processId, time)) return;
        if (h.Id is 12 or 16)
        {
            ulong tid = number(h.Event.Version == 0 ? "ThreadId" : "IssuingThreadId");
            if (tid != h.ThreadId) { Gap("Issuing thread cannot be confirmed"); return; }
        }
        if (h.Id == 12)
        {
            ulong irp = number("Irp");
            ulong obj = number("FileObject");
            string path = stringValue("FileName");
            if (irp == 0 || obj == 0 || string.IsNullOrWhiteSpace(path) || path.Length > 32767)
            {
                Gap("Malformed file request");
                return;
            }
            if (opens.Count >= 100000) { Gap("Pending operation limit reached"); return; }
            opens[irp] = (obj, path);
            requests.Add(irp);
            bool directory = (number("CreateOptions") & 1) != 0;
            evidence.FileBegin(irp, processId, time, path, true, directory);
        }
        else if (h.Id == 16)
        {
            ulong obj = number("FileObject");
            ulong irp = number("Irp");
            if (irp == 0 || obj == 0) { Gap("Malformed file request"); return; }
            if (!paths.TryGetValue(obj, out var path)) { Gap("Write path unavailable"); return; }
            requests.Add(irp);
            evidence.FileBegin(irp, processId, time, path, false);
        }
    }
}

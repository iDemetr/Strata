namespace CORE.Plugins.Installations;

// Shared ETW dispatch. Property access is lazy for unrelated events.
internal sealed class InstallerEventDecoder(InstallerTraceEvidence evidence, Action<string> onGap)
{
    private static readonly long LastFileTime = DateTimeOffset.MaxValue.ToFileTime();
    // Concurrent writes share the identity of this open, even after close or object reuse.
    private sealed record OpenPath(string Path, ulong Sequence)
    {
        internal ulong Key { get; set; }
    }

    private readonly Dictionary<ulong, OpenPath> paths = new();
    private readonly Dictionary<ulong, (ulong Object, string Path, ulong Sequence)> opens = new();
    private readonly Dictionary<ulong, OpenPath> writes = new();
    private readonly Dictionary<ulong, ulong> renames = new();
    private ulong renameSequence;
    private readonly Dictionary<ulong, ulong> pendingObjects = new();
    private readonly HashSet<ulong> requests = new();
    private readonly Dictionary<int, ulong> processSequences = new();
    private readonly Dictionary<ulong, int> sequenceOwners = new();
    private readonly Dictionary<int, ulong> creationTimes = new();
    private DateTimeOffset lastEventUtc;
    private bool closed;

    internal void Clear()
    {
        closed = true;
        paths.Clear();
        opens.Clear();
        pendingObjects.Clear();
        requests.Clear();
        writes.Clear();
        renames.Clear();
        processSequences.Clear();
        sequenceOwners.Clear();
        creationTimes.Clear();
    }

    private void Gap(string reason)
    {
        Clear();
        onGap(reason);
    }

    private void InvalidateObject(ulong obj)
    {
        paths.Remove(obj);
        if (pendingObjects.Remove(obj, out var irp))
            opens.Remove(irp);
    }

    private void ReleaseRenameHistoryIfIdle()
    {
        if (paths.Count == 0 && opens.Count == 0 && writes.Count == 0)
            renames.Clear();
    }

    private bool PathChanged(ulong key, ulong sequence) =>
        key != 0 && renames.TryGetValue(key, out var renamed) && renamed > sequence;

    private bool RememberSequence(int pid, ulong sequence)
    {
        if (sequence == 0) return true;
        if ((processSequences.TryGetValue(pid, out var known) && known != sequence)
            || (sequenceOwners.TryGetValue(sequence, out var owner) && owner != pid))
        {
            Gap("Process sequence contradiction");
            return false;
        }
        processSequences[pid] = sequence;
        sequenceOwners[sequence] = pid;
        return true;
    }

    internal void Decode(Native.Header h, DateTimeOffset traceStartedUtc, DateTimeOffset? cutoff,
        Func<string, ulong> number, Func<string, string> stringValue)
    {
        if (closed || (h.Provider != Native.ProcessProvider && h.Provider != Native.FileProvider)) return;
        // A stop or close with no position in the stream may invalidate a cached identity.
        if (h.Timestamp <= 0 || h.Timestamp > LastFileTime)
        {
            Gap("Invalid event timestamp");
            return;
        }
        var time = new DateTimeOffset(DateTime.FromFileTimeUtc(h.Timestamp));
        if (cutoff is { } end && time >= end) return;
        if (time < traceStartedUtc) return;
        if (time < lastEventUtc) { Gap("Events out of order"); return; }
        // The controller can still be draining after the final tracked exit.
        // Later activity cannot belong to this tree, even if IDs are reused.
        // Keep checking for events preceding that exit and for ETW loss.
        if (!evidence.HasTrackedProcesses) return;
        lastEventUtc = time;
        if (h.Provider == Native.ProcessProvider)
        {
            if (h.Id == 1 || h.Id == 2)
            {
                int pid = checked((int)number("ProcessID"));
                if (h.Id == 1)
                {
                    int parent = checked((int)number("ParentProcessID"));
                    bool trackedParent = evidence.IsTracked(parent, time);
                    bool alreadyTracked = evidence.IsTracked(pid, time);
                    ulong childSequence = 0;
                    // Delivery can lag behind creation, even across the consent boundary.
                    ulong created = trackedParent ? number("CreateTime") : 0;
                    if (trackedParent && created < (ulong)traceStartedUtc.UtcDateTime.ToFileTimeUtc())
                    {
                        Gap("Process creation predates trace");
                        return;
                    }
                    if (trackedParent && (created > (ulong)h.Timestamp
                        || (creationTimes.TryGetValue(parent, out var parentCreated) && created < parentCreated)))
                    {
                        Gap("Process creation time contradiction");
                        return;
                    }
                    if (h.Event.Version >= 3 && trackedParent)
                    {
                        if (!RememberSequence(parent, number("ParentProcessSequenceNumber"))) return;
                        childSequence = number("ProcessSequenceNumber");
                        if (alreadyTracked && !RememberSequence(pid, childSequence)) return;
                    }
                    evidence.ProcessStart(pid, parent, time);
                    // Retain identities after exit so a sequence cannot be assigned to another PID.
                    if (!alreadyTracked && trackedParent && evidence.IsTracked(pid, time))
                    {
                        creationTimes[pid] = created;
                        if (!RememberSequence(pid, childSequence)) return;
                    }
                }
                else
                {
                    if (h.Event.Version >= 2 && evidence.IsTracked(pid, time) &&
                        !RememberSequence(pid, number("ProcessSequenceNumber"))) return;
                    evidence.ProcessStop(pid, time);
                }
            }
            return;
        }
        if (h.Id == 24)
        {
            ulong irp = number("Irp");
            if (!requests.Remove(irp)) return;
            if (writes.Remove(irp, out var write) && PathChanged(write.Key, write.Sequence))
            {
                Gap("File path changed during tracking");
                return;
            }
            var rawStatus = number("Status");
            if (rawStatus > uint.MaxValue) { Gap("Invalid file completion status"); return; }
            int status = unchecked((int)rawStatus);
            ulong info = number("ExtraInformation");
            if (opens.Remove(irp, out var open))
            {
                pendingObjects.Remove(open.Object);
                // FILE_EXISTS and FILE_DOES_NOT_EXIST do not establish an open handle.
                if (status == 0 && info is 0 or 1 or 2 or 3)
                {
                    if (paths.Count >= 100000) { Gap("File object limit reached"); return; }
                    paths[open.Object] = new(open.Path, open.Sequence);
                }
            }
            evidence.FileEnd(irp, time, status, info);
            ReleaseRenameHistoryIfIdle();
            return;
        }
        if (h.Id == 14)
        {
            InvalidateObject(number("FileObject"));
            ReleaseRenameHistoryIfIdle();
            return;
        }
        // A create starts a new lifetime even when its process is unrelated.
        // Discard the old association before any later completion can restore it.
        ulong createObject = 0;
        if (h.Id == 12)
        {
            createObject = number("FileObject");
            InvalidateObject(createObject);
            ReleaseRenameHistoryIfIdle();
        }
        // A reused IRP must not complete an earlier scoped request.
        if (h.Id is >= 12 and <= 23 or >= 25 and <= 34)
        {
            ulong irp = number("Irp");
            if (requests.Contains(irp)) { Gap("Ambiguous file request"); return; }
        }
        // A rename can invalidate a scoped path even when another process issued it.
        // Stop tracking before a pending open or later write can use the old path.
        if (h.Id is 19 or 27 or 29)
        {
            ulong obj = number("FileObject");
            if (paths.ContainsKey(obj) || pendingObjects.ContainsKey(obj))
            {
                Gap("File path changed during tracking");
                return;
            }
            if (paths.Count != 0 || opens.Count != 0 || writes.Count != 0)
            {
                ulong key = number("FileKey");
                if (key != 0)
                {
                    if (!renames.ContainsKey(key) && renames.Count >= 100000)
                    {
                        Gap("File rename limit reached");
                        return;
                    }
                    if (renameSequence == ulong.MaxValue) { Gap("File rename sequence exhausted"); return; }
                    renames[key] = ++renameSequence;
                }
            }
            return;
        }
        int processId = unchecked((int)h.ProcessId);
        if (!evidence.IsTracked(processId, time)) return;
        if (h.Id is 12 or 16)
        {
            ulong tid = number(h.Event.Version == 0 ? "ThreadId" : "IssuingThreadId");
            if (tid is 0 or uint.MaxValue || tid != h.ThreadId)
            {
                Gap("Issuing thread cannot be confirmed");
                return;
            }
        }
        if (h.Id == 12)
        {
            ulong irp = number("Irp");
            ulong obj = createObject;
            string path = stringValue("FileName");
            if (irp == 0 || obj == 0 || string.IsNullOrWhiteSpace(path) || path.Length > 32767)
            {
                Gap("Malformed file request");
                return;
            }
            if (opens.Count >= 100000) { Gap("Pending operation limit reached"); return; }
            opens[irp] = (obj, path, renameSequence);
            pendingObjects[obj] = irp;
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
            ulong key = number("FileKey");
            if (key != 0 && path.Key != 0 && path.Key != key)
            {
                Gap("File identity changed during tracking");
                return;
            }
            if (key != 0) path.Key = key;
            if (PathChanged(path.Key, path.Sequence)) { Gap("File path changed during tracking"); return; }
            requests.Add(irp);
            writes[irp] = path;
            evidence.FileBegin(irp, processId, time, path.Path, false);
        }
    }
}

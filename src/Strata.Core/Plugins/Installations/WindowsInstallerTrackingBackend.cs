using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CORE.Plugins.Installations;

// Each accepted launch owns a uniquely named real-time session. No ETL files are written.
public sealed class WindowsInstallerTrackingBackend(Action<InstallerTraceReport> completed) : IInstallerTrackingBackend
{
    public IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc)
    {
        var evidence = new InstallerTraceEvidence(launch, consentUtc);
        try
        {
            if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
                throw new NotSupportedException("ETW tracking requires 64-bit Windows.");
            var source = new WindowsInstallerLaunchSource();
            if (!source.IsRunning(launch)) throw new InvalidOperationException("Installer has exited.");
            return new Session(evidence, completed, launch, source);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            evidence.Gap(ex is Win32Exception { NativeErrorCode: 5 } ? "Access denied" : "ETW unavailable", DateTimeOffset.UtcNow);
            completed(evidence.Snapshot("Unavailable") with { TraceStartedUtc = null });
            return new Empty();
        }
    }

    private sealed class Empty : IDisposable { public void Dispose() { } }

    private sealed class Session : IDisposable, IInstallerTrackingLifetime
    {
        private readonly InstallerTraceEvidence evidence;
        private readonly Action<InstallerTraceReport> completed;
        private readonly string name = "Strata-Installer-" + Guid.NewGuid().ToString("N");
        private readonly Dictionary<ulong, string> paths = new();
        private readonly Dictionary<ulong, (ulong Object, string Path)> opens = new();
        private readonly HashSet<ulong> requests = new();
        private readonly Native.RecordCallback callback;
        private readonly Native.BufferCallback bufferCallback;
        private ulong controller, consumer = ulong.MaxValue;
        private Task? pump;
        private IntPtr logfile;
        private bool owned, stopped, partial, discard, completedNormally;
        private readonly DateTimeOffset traceStartedUtc;
        private DateTimeOffset lastEventUtc;
        private DateTimeOffset? cutoff;
        private uint lost, lostBuffers;
        private DateTimeOffset lastQuery;
        private readonly object gate = new();

        internal Session(InstallerTraceEvidence evidence, Action<InstallerTraceReport> completed,
            InstallerLaunch launch, WindowsInstallerLaunchSource source)
        {
            this.evidence = evidence;
            this.completed = completed;
            callback = OnEvent;
            bufferCallback = OnBuffer;
            try
            {
                using var props = new Native.PropertiesBuffer(name);
                Native.Check(Native.StartTrace(out controller, name, props.Pointer));
                owned = true;
                Native.Enable(controller, Native.ProcessProvider, 0x10);
                Native.Enable(controller, Native.FileProvider, 0x20 | 0x40 | 0x80 | 0x200);
                // Process events are enabled before this boundary. Recheck the
                // root afterwards so any later exit or PID reuse is observable.
                traceStartedUtc = DateTimeOffset.UtcNow;
                // Recheck identity after enabling. A recycled PID must never seed the session.
                if (!source.IsRunning(launch)) throw new InvalidOperationException("Installer has exited.");
                var data = new Native.LogFile
                {
                    LoggerName = Marshal.StringToHGlobalUni(name),
                    ProcessMode = 0x100 | 0x10000000,
                    Record = Marshal.GetFunctionPointerForDelegate(callback),
                    Buffer = Marshal.GetFunctionPointerForDelegate(bufferCallback)
                };
                logfile = Marshal.AllocHGlobal(Marshal.SizeOf<Native.LogFile>());
                try
                {
                    Marshal.StructureToPtr(data, logfile, false);
                    consumer = Native.OpenTrace(logfile);
                }
                finally { Marshal.FreeHGlobal(data.LoggerName); }
                if (consumer == ulong.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                ulong traceHandle = consumer;
                pump = Task.Run(() =>
                {
                    uint result = Native.ProcessTrace(new[] { traceHandle }, 1, IntPtr.Zero, IntPtr.Zero);
                    lock (gate)
                    {
                        if (!stopped || (result != 0 && result != 1223)) Gap("Trace processing stopped");
                    }
                });
            }
            catch
            {
                StopNative();
                if (logfile != IntPtr.Zero) Marshal.FreeHGlobal(logfile);
                throw;
            }
        }

        private void Gap(string reason)
        {
            partial = true;
            // Loss can be reported after affected events have been consumed.
            // No earlier attribution from this session can then be guaranteed.
            discard = true;
            paths.Clear();
            opens.Clear();
            requests.Clear();
            evidence.Gap(reason, DateTimeOffset.UtcNow);
        }

        private uint OnBuffer(IntPtr pointer)
        {
            lock (gate)
            {
                // EVENT_TRACE_LOGFILE.EventsLost is reserved. Query our own
                // controller for loss counters instead.
                var now = DateTimeOffset.UtcNow;
                if (!stopped && owned && now - lastQuery >= TimeSpan.FromSeconds(1))
                {
                    lastQuery = now;
                    using var props = new Native.PropertiesBuffer(name);
                    if (Native.ControlTrace(controller, name, props.Pointer, 0) != 0)
                        Gap("ETW loss counters unavailable");
                    else CheckLoss(props.Pointer);
                }
            }
            return 1;
        }

        private void CheckLoss(IntPtr pointer)
        {
            var p = Marshal.PtrToStructure<Native.Properties>(pointer);
            uint buffers = p.RealtimeBuffersLost + p.LogBuffersLost;
            if (p.EventsLost > lost || buffers > lostBuffers)
            {
                lost = p.EventsLost;
                lostBuffers = buffers;
                Gap("ETW events lost");
            }
        }

        private void OnEvent(IntPtr pointer)
        {
            lock (gate)
            {
                try
                {
                    var record = Marshal.PtrToStructure<Native.EventRecord>(pointer);
                    var h = record.Header;
                    if (discard || (h.Provider != Native.ProcessProvider && h.Provider != Native.FileProvider)) return;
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
                            int pid = checked((int)Native.Number(pointer, "ProcessID"));
                            if (h.Id == 1)
                                evidence.ProcessStart(pid, checked((int)Native.Number(pointer, "ParentProcessID")), time);
                            else evidence.ProcessStop(pid, time);
                        }
                        return;
                    }
                    if (h.Provider != Native.FileProvider) return;
                    if (h.Id == 24)
                    {
                        ulong irp = Native.Number(pointer, "Irp");
                        requests.Remove(irp);
                        int status = unchecked((int)Native.Number(pointer, "Status"));
                        ulong info = Native.Number(pointer, "ExtraInformation");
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
                        paths.Remove(Native.Number(pointer, "FileObject"));
                        return;
                    }
                    // A reused IRP must not complete an earlier scoped request.
                    if (h.Id is >= 12 and <= 23 or >= 25 and <= 34)
                    {
                        ulong irp = Native.Number(pointer, "Irp");
                        if (requests.Contains(irp)) { Gap("Ambiguous file request"); return; }
                    }
                    int processId = unchecked((int)h.ProcessId);
                    if (!evidence.IsTracked(processId, time)) return;
                    if (h.Id is 12 or 16)
                    {
                        ulong tid = Native.Number(pointer, h.Event.Version == 0 ? "ThreadId" : "IssuingThreadId");
                        if (tid != h.ThreadId) { Gap("Issuing thread cannot be confirmed"); return; }
                    }
                    if (h.Id == 12)
                    {
                        ulong irp = Native.Number(pointer, "Irp");
                        ulong obj = Native.Number(pointer, "FileObject");
                        string path = Native.String(pointer, "FileName");
                        if (irp == 0 || obj == 0 || string.IsNullOrWhiteSpace(path)) return;
                        if (opens.Count >= 100000) { Gap("Pending operation limit reached"); return; }
                        opens[irp] = (obj, path);
                        requests.Add(irp);
                        bool directory = (Native.Number(pointer, "CreateOptions") & 1) != 0;
                        evidence.FileBegin(irp, processId, time, path, true, directory);
                    }
                    else if (h.Id == 16)
                    {
                        ulong obj = Native.Number(pointer, "FileObject");
                        if (!paths.TryGetValue(obj, out var path))
                        {
                            if (!partial) { partial = true; evidence.Gap("Write path unavailable", time); }
                            return;
                        }
                        ulong irp = Native.Number(pointer, "Irp");
                        requests.Add(irp);
                        evidence.FileBegin(irp, processId, time, path, false);
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or ArgumentException or OverflowException or InvalidOperationException)
                {
                    Gap("Unsupported or incomplete ETW event");
                }
            }
        }

        private void StopNative()
        {
            if (owned)
            {
                using var props = new Native.PropertiesBuffer(name);
                uint result = Native.ControlTrace(controller, name, props.Pointer, 1);
                lock (gate)
                {
                    if (result != 0) Gap("ETW session stop failed");
                    else CheckLoss(props.Pointer);
                }
                owned = false;
            }
            if (consumer != ulong.MaxValue) { Native.CloseTrace(consumer); consumer = ulong.MaxValue; }
        }

        public bool CanStop(DateTimeOffset now)
        {
            lock (gate) return !evidence.HasTrackedProcesses;
        }

        public void Complete()
        {
            lock (gate) completedNormally = !evidence.HasTrackedProcesses;
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (stopped) return;
                cutoff = DateTimeOffset.UtcNow;
                stopped = true;
                if (evidence.HasTrackedProcesses) evidence.Gap("Tracking ended with outstanding processes", cutoff.Value);
                else if (!completedNormally) evidence.Gap("Tracking canceled before completion", cutoff.Value);
            }
            StopNative();
            pump?.GetAwaiter().GetResult();
            if (logfile != IntPtr.Zero) { Marshal.FreeHGlobal(logfile); logfile = IntPtr.Zero; }
            lock (gate)
            {
                if (partial) evidence.Gap("Trace coverage incomplete", DateTimeOffset.UtcNow);
                var report = evidence.Snapshot("Stopped");
                if (discard || report.Gaps.Contains("Events out of order") ||
                    report.Gaps.Contains("Duplicate file request"))
                    report = report with { Files = Array.Empty<InstallerTraceFile>() };
                report = report with { TraceStartedUtc = traceStartedUtc };
                completed(report with { Status = partial || report.Gaps.Count > 0 ? "Partial" : "Stopped" });
            }
        }
    }
}

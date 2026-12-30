using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CORE.Plugins.Installations;

// Each accepted launch owns a uniquely named real-time session. No ETL files are written.
public sealed class WindowsInstallerTrackingBackend : IInstallerTrackingBackend
{
    private readonly Action<InstallerTraceReport> completed;
    private readonly IInstallerLaunchSource source;
    private readonly IInstallerTraceApi api;
    private readonly Func<DateTimeOffset> clock;

    public WindowsInstallerTrackingBackend(Action<InstallerTraceReport> completed)
        : this(completed, new WindowsInstallerLaunchSource(), new WindowsInstallerTraceApi(), () => DateTimeOffset.UtcNow) { }

    internal WindowsInstallerTrackingBackend(Action<InstallerTraceReport> completed, IInstallerLaunchSource source,
        IInstallerTraceApi api, Func<DateTimeOffset> clock)
    {
        this.completed = completed;
        this.source = source;
        this.api = api;
        this.clock = clock;
    }

    public IDisposable Start(InstallerLaunch launch, DateTimeOffset consentUtc)
    {
        var evidence = new InstallerTraceEvidence(launch, consentUtc);
        try
        {
            api.EnsureSupported();
            if (!source.IsRunning(launch)) throw new InvalidOperationException("Installer has exited.");
            return new Session(evidence, completed, launch, source, api, clock);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            evidence.Gap(ex is Win32Exception { NativeErrorCode: 5 } ? "Access denied" : "ETW unavailable", clock());
            completed(evidence.Snapshot("Unavailable") with
            {
                TraceStartedUtc = null,
                Processes = Array.Empty<InstallerTraceProcess>(),
                Files = Array.Empty<InstallerTraceFile>()
            });
            return new Empty();
        }
    }

    private sealed class Empty : IDisposable { public void Dispose() { } }

    private sealed class Session : IDisposable, IInstallerTrackingLifetime
    {
        private const uint ErrorCtxClosePending = 7007;
        private readonly Action<InstallerTraceReport> completed;
        private readonly IInstallerTraceApi api;
        private readonly Func<DateTimeOffset> clock;
        private readonly string name = "Strata-Installer-" + Guid.NewGuid().ToString("N");
        private InstallerTraceSessionState? state;
        private readonly Native.RecordCallback callback;
        private readonly Native.BufferCallback bufferCallback;
        private ulong controller, consumer = ulong.MaxValue;
        private Task? pump;
        private IntPtr logfile, loggerName;
        private bool owned;
        private DateTimeOffset lastQuery;
        private readonly object gate = new();

        internal Session(InstallerTraceEvidence evidence, Action<InstallerTraceReport> completed,
            InstallerLaunch launch, IInstallerLaunchSource source, IInstallerTraceApi api, Func<DateTimeOffset> clock)
        {
            this.completed = completed;
            this.api = api;
            this.clock = clock;
            callback = OnEvent;
            bufferCallback = OnBuffer;
            try
            {
                using var props = new Native.PropertiesBuffer(name);
                Native.Check(api.StartTrace(out controller, name, props.Pointer));
                owned = true;
                api.Enable(controller, Native.ProcessProvider, 0x10);
                api.Enable(controller, Native.FileProvider, 0x20 | 0x40 | 0x80 | 0x200);
                // Process events are enabled before this boundary. Recheck the root
                // afterwards so a recycled PID cannot seed the session.
                state = new InstallerTraceSessionState(evidence, clock());
                if (!source.IsRunning(launch)) throw new InvalidOperationException("Installer has exited.");
                loggerName = Marshal.StringToHGlobalUni(name);
                var data = new Native.LogFile
                {
                    LoggerName = loggerName,
                    ProcessMode = 0x100 | 0x10000000,
                    Record = Marshal.GetFunctionPointerForDelegate(callback),
                    Buffer = Marshal.GetFunctionPointerForDelegate(bufferCallback)
                };
                logfile = Marshal.AllocHGlobal(Marshal.SizeOf<Native.LogFile>());
                Marshal.StructureToPtr(data, logfile, false);
                consumer = api.OpenTrace(logfile);
                ulong traceHandle = consumer;
                pump = Task.Run(() =>
                {
                    try
                    {
                        uint result = api.ProcessTrace(traceHandle);
                        lock (gate)
                        {
                            if (!state.Stopped || (result != 0 && result != 1223)) Gap("Trace processing stopped");
                        }
                    }
                    catch (Exception)
                    {
                        lock (gate) Gap("Trace processing stopped");
                    }
                });
            }
            catch
            {
                try { StopNative(); }
                finally { FreeBuffers(); }
                throw;
            }
        }

        private void Gap(string reason) => state?.Gap(reason, clock());

        private uint OnBuffer(IntPtr pointer)
        {
            lock (gate)
            {
                try
                {
                    // EVENT_TRACE_LOGFILE.EventsLost is reserved. Query our own
                    // controller for loss counters instead.
                    var now = clock();
                    if (state is { Stopped: false } && owned && now - lastQuery >= TimeSpan.FromSeconds(1))
                    {
                        lastQuery = now;
                        using var props = new Native.PropertiesBuffer(name);
                        if (api.ControlTrace(controller, name, props.Pointer, 0) != 0)
                            Gap("ETW loss counters unavailable");
                        else CheckLoss(props.Pointer);
                    }
                }
                catch (Exception) { Gap("ETW loss counters unavailable"); }
            }
            return 1;
        }

        private void CheckLoss(IntPtr pointer)
        {
            var p = Marshal.PtrToStructure<Native.Properties>(pointer);
            state?.CheckLoss(p.EventsLost, p.RealtimeBuffersLost, p.LogBuffersLost, clock());
        }

        private void OnEvent(IntPtr pointer)
        {
            lock (gate)
            {
                try
                {
                    var record = Marshal.PtrToStructure<Native.EventRecord>(pointer);
                    state!.Decode(record.Header,
                        name => api.Number(pointer, name), name => api.String(pointer, name));
                }
                catch (Exception) { Gap("Unsupported or incomplete ETW event"); }
            }
        }

        private void StopNative()
        {
            if (owned)
            {
                try
                {
                    using var props = new Native.PropertiesBuffer(name);
                    uint result = api.ControlTrace(controller, name, props.Pointer, 1);
                    lock (gate)
                    {
                        if (result != 0) Gap("ETW session stop failed");
                        else CheckLoss(props.Pointer);
                    }
                }
                catch (Exception) { lock (gate) Gap("ETW session stop failed"); }
                finally { owned = false; }
            }
            if (consumer != ulong.MaxValue)
            {
                try
                {
                    uint result = api.CloseTrace(consumer);
                    // Pending closure drains buffered events while ProcessTrace returns.
                    if (result != 0 && result != ErrorCtxClosePending)
                        lock (gate) Gap("ETW consumer close failed");
                }
                catch (Exception) { lock (gate) Gap("ETW consumer close failed"); }
                finally { consumer = ulong.MaxValue; }
            }
        }

        private void FreeBuffers()
        {
            if (logfile != IntPtr.Zero) { Marshal.FreeHGlobal(logfile); logfile = IntPtr.Zero; }
            if (loggerName != IntPtr.Zero) { Marshal.FreeHGlobal(loggerName); loggerName = IntPtr.Zero; }
            GC.KeepAlive(callback);
            GC.KeepAlive(bufferCallback);
        }

        public bool HasFailed
        {
            get { lock (gate) return state!.HasFailed; }
        }

        public bool CanStop(DateTimeOffset now)
        {
            lock (gate) return state!.CanStop;
        }

        public void Complete()
        {
            lock (gate) state!.Complete();
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (!state!.Stop(clock())) return;
            }
            try
            {
                StopNative();
                pump?.GetAwaiter().GetResult();
            }
            finally { FreeBuffers(); }
            lock (gate) completed(state!.Report());
        }
    }
}

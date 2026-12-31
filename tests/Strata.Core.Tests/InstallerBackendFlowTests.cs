using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using CORE.Plugins.Installations;
using CORE.Plugins.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerBackendFlowTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddDays(20000);
    private static DateTimeOffset T(int seconds) => Start.AddSeconds(seconds);

    private sealed class Source : IInstallerLaunchSource
    {
        internal readonly InstallerLaunch Launch = new(10, T(0), "fictional setup");
        internal bool Running = true;
        public IReadOnlyList<InstallerLaunch> FindCandidates() => Running ? [Launch] : [];
        public bool IsRunning(InstallerLaunch launch) => Running &&
            launch.ProcessId == Launch.ProcessId && launch.StartedUtc == Launch.StartedUtc;
    }

    // No OS tracing or path access. The fake invokes the same unmanaged callback
    // pointers supplied to OpenTrace, using allocated fictional event records.
    private sealed class TraceApi(uint closeResult) : IInstallerTraceApi, IDisposable
    {
        private readonly ManualResetEventSlim delivered = new(false);
        private readonly ManualResetEventSlim closed = new(false);
        private Native.RecordCallback? callback;
        private Native.BufferCallback? buffer;
        private IntPtr logfile;
        private IntPtr record;
        private Dictionary<string, ulong> numbers = new();
        private string path = "";
        internal Exception? Failure;
        internal int Starts, Stops, Closes, Queries;
        internal readonly List<Guid> Providers = new();

        public uint StartTrace(out ulong handle, string name, IntPtr properties)
        {
            Starts++;
            handle = 1;
            return 0;
        }

        public void Enable(ulong handle, Guid provider, ulong keywords) => Providers.Add(provider);

        public ulong OpenTrace(IntPtr logfile)
        {
            this.logfile = logfile;
            var data = Marshal.PtrToStructure<Native.LogFile>(logfile);
            callback = Marshal.GetDelegateForFunctionPointer<Native.RecordCallback>(data.Record);
            buffer = Marshal.GetDelegateForFunctionPointer<Native.BufferCallback>(data.Buffer);
            return 2;
        }

        public ulong Number(IntPtr pointer, string name) =>
            pointer == record ? numbers[name] : throw new InvalidOperationException("Unexpected record");

        public string String(IntPtr pointer, string name) =>
            pointer == record && name == "FileName" ? path : throw new InvalidOperationException("Unexpected property");

        private void Event(bool process, ushort id, int second, uint pid, uint tid,
            Dictionary<string, ulong> fields, string file = "")
        {
            var header = new Native.Header
            {
                Provider = process ? Native.ProcessProvider : Native.FileProvider,
                Event = new Native.Descriptor { Id = id, Version = 1 },
                Timestamp = T(second).UtcDateTime.ToFileTimeUtc(),
                ProcessId = pid, ThreadId = tid
            };
            numbers = fields;
            path = file;
            Marshal.StructureToPtr(new Native.EventRecord { Header = header }, record, false);
            callback!(record);
        }

        private void Create(int second, uint pid, ulong irp, ulong obj, string file, bool directory = false)
        {
            Event(false, 12, second, pid, 7, new()
            {
                ["Irp"] = irp, ["FileObject"] = obj, ["IssuingThreadId"] = 7,
                ["CreateOptions"] = directory ? 1UL : 0UL
            }, file);
            End(second + 1, irp, 2);
        }

        private void End(int second, ulong irp, ulong information, ulong status = 0) =>
            Event(false, 24, second, 0, 0, new()
            {
                ["Irp"] = irp, ["ExtraInformation"] = information, ["Status"] = status
            });

        private void ProcessStart(int second, uint pid, uint parent) =>
            Event(true, 1, second, pid, 0, new()
            {
                ["ProcessID"] = pid, ["ParentProcessID"] = parent,
                ["CreateTime"] = (ulong)T(second).UtcDateTime.ToFileTimeUtc()
            });

        private void ProcessStop(int second, uint pid) =>
            Event(true, 2, second, pid, 0, new() { ["ProcessID"] = pid });

        public uint ProcessTrace(ulong handle)
        {
            try
            {
                record = Marshal.AllocHGlobal(Marshal.SizeOf<Native.EventRecord>());
                try
                {
                    buffer!(logfile);
                    buffer(logfile); // Same clock tick must not repeat the loss query.
                    ProcessStart(0, 22, 10);
                    Create(1, 10, 90, 90, @"X:\Fiction\before");
                    Event(false, 12, 2, 10, 7, new()
                    {
                        ["Irp"] = 5, ["FileObject"] = 15, ["IssuingThreadId"] = 7,
                        ["CreateOptions"] = 0
                    }, @"X:\Fiction\root-file");
                    End(3, 5, 0, 0xC0000034); // Missing file probe; identifiers can be reused after completion.
                    Create(3, 10, 1, 11, @"X:\Fiction\directory", true);
                    Create(4, 10, 5, 15, @"X:\Fiction\root-file");
                    ProcessStart(5, 20, 10);
                    ProcessStop(6, 10);
                    Create(7, 20, 2, 12, @"Y:\Fiction\settings");
                    Event(false, 16, 9, 20, 7, new()
                    {
                        ["Irp"] = 3, ["FileObject"] = 12, ["FileKey"] = 12, ["IssuingThreadId"] = 7
                    });
                    End(10, 3, 8);
                    ProcessStart(11, 30, 99);
                    Create(12, 30, 4, 14, @"Y:\Fiction\neighbor");
                    ProcessStop(14, 20);
                }
                finally
                {
                    Marshal.FreeHGlobal(record);
                    record = IntPtr.Zero;
                }
            }
            catch (Exception ex) { Failure = ex; }
            finally { delivered.Set(); }
            return closed.Wait(TimeSpan.FromSeconds(10)) ? 0u : 1223u;
        }

        internal void WaitForDelivery()
        {
            Assert.True(delivered.Wait(TimeSpan.FromSeconds(10)), "Fake trace delivery timed out.");
            Assert.Null(Failure);
        }

        public uint ControlTrace(ulong handle, string name, IntPtr properties, uint control)
        {
            if (control == 1) Stops++;
            if (control == 0) Queries++;
            return 0;
        }

        public uint CloseTrace(ulong handle)
        {
            Closes++;
            closed.Set();
            return closeResult;
        }

        public void Dispose()
        {
            closed.Set();
            delivered.Dispose();
            closed.Dispose();
        }
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(7007u)]
    public void ConsentThroughNativeCallbackAndSessionImportPreservesOnlyTrackedEvidence(uint closeResult)
    {
        using var fixture = new ConfinedFixture();
        fixture.DirectoryAt("Collection");
        fixture.DirectoryAt("Collection/SyntheticApp");
        fixture.Write("Collection/SyntheticApp/Synthetic.exe", Encoding.UTF8.GetBytes("fictional executable"));
        fixture.DirectoryAt("Collection/OtherCopy");
        fixture.Write("Collection/OtherCopy/Synthetic.exe", Encoding.UTF8.GetBytes("unrelated fictional executable"));
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var indexPath = fixture.FileAt("index.db");
        CatalogStore.Initialize(catalog);
        var app = CatalogStore.Add(catalog, fixture.PathFor("Collection/SyntheticApp"), "Synthetic.exe");
        var sibling = CatalogStore.Add(catalog, fixture.PathFor("Collection/OtherCopy"), "Synthetic.exe", app.DetectedName);
        CollectionHistory.Update(fixture.PathFor("Collection"), history, catalog);

        using var api = new TraceApi(closeResult);
        var source = new Source();
        var now = T(1);
        var reports = new List<InstallerTraceReport>();
        var backend = new WindowsInstallerTrackingBackend(reports.Add, source, api, () => now);
        using var consent = new InstallerConsent(source, backend, T(-1), () => now);
        var prompt = Assert.Single(consent.Poll());
        Assert.Equal(0, api.Starts);
        now = T(2);
        Assert.True(consent.Respond(prompt.Id, true, now));
        api.WaitForDelivery();
        Assert.Equal(new[] { Native.ProcessProvider, Native.FileProvider }, api.Providers);
        Assert.Empty(reports);
        source.Running = false;
        now = T(15);
        consent.Poll();
        Assert.Empty(reports);
        now = T(18);
        consent.Poll();
        consent.Dispose();
        var report = Assert.Single(reports);
        Assert.Equal(1, api.Starts);
        Assert.Equal(1, api.Stops);
        Assert.Equal(1, api.Closes);
        Assert.Equal(1, api.Queries);
        Assert.Equal("Stopped", report.Status);
        Assert.Empty(report.Gaps);
        Assert.Equal(new[] { "DirectoryCreated", "Create", "Create", "Write" }, report.Files.Select(f => f.Operation));
        Assert.Equal(new[] { 10, 10, 20, 20 }, report.Files.Select(f => f.ProcessId));
        Assert.Equal(new[]
        {
            @"X:\Fiction\directory", @"X:\Fiction\root-file",
            @"Y:\Fiction\settings", @"Y:\Fiction\settings"
        }, report.Files.Select(f => f.Path));
        Assert.Equal(new InstallerTraceProcess[]
        {
            new(10, null, T(0), T(6)),
            new(20, 10, T(5), T(14))
        }, report.Processes!);
        Assert.NotNull(report.SessionId);
        var other = report with { SessionId = Guid.NewGuid(), Status = "Partial" };
        using var input = new StringReader(JsonSerializer.Serialize(other) + "\n" + JsonSerializer.Serialize(report));
        Assert.True(PassportCommands.Run(
            ["passport", "installer", history, app.Id.ToString(), "--session", report.SessionId.Value.ToString(), "--confirm"], input));
        var saved = Assert.Single(CollectionHistory.ShowPassport(history, app.Id).InstallerEvidence);
        Assert.Equal(app.Sha256, saved.CatalogSha256);
        Assert.Equal(report.Files.ToArray(), saved.Report.Files.ToArray());
        Assert.Equal(report.Processes!.ToArray(), saved.Report.Processes!.ToArray());

        // Save fictional observations without scanning any real program locations.
        var epoch = T(20);
        var index = new PathIndexDocument(1, [fixture.PathFor("Collection")],
        [
            new(app.Path, true, epoch, epoch, false),
            new(Path.Combine(app.Path, app.Executable), false, epoch, epoch, false),
            new(sibling.Path, true, epoch, epoch, false),
            new(Path.Combine(sibling.Path, sibling.Executable), false, epoch, epoch, false)
        ], [], epoch);
        PathIndex.Save(indexPath, index);
        var reopenedCatalog = new ProductCatalog(CatalogStore.ReadProducts(catalog), CatalogStore.Read(catalog));
        var reopenedPassports = CollectionHistory.ListPassports(history);
        var cards = IndexedCards.Build(PathIndex.Load(indexPath), catalog: reopenedCatalog, passports: reopenedPassports);
        var copies = cards.Cards.Where(c => c.Kind == "CatalogCopy").SelectMany(c => c.Instances).ToArray();
        var tracked = Assert.Single(copies, c => c.CatalogId == app.Id);
        var unrelated = Assert.Single(copies, c => c.CatalogId == sibling.Id);
        Assert.Equal(app.Id, tracked.PassportId);
        Assert.Equal(report.Files.ToArray(), tracked.Passport!.InstallerEvidence.Single().Report.Files.ToArray());
        Assert.Equal(sibling.Id, unrelated.PassportId);
        Assert.Empty(unrelated.Passport!.InstallerEvidence);
        Assert.Equal("IdentityNotReverified", tracked.State);
        Assert.Null(tracked.MainExecutable);
    }
}

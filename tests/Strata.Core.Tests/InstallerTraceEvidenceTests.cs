using CORE.Plugins.Installations;
using Xunit;

namespace Strata.Core.Tests;

public sealed class InstallerTraceEvidenceTests
{
    private static readonly DateTimeOffset Epoch = DateTimeOffset.UnixEpoch;
    private static DateTimeOffset T(int seconds) => Epoch.AddSeconds(seconds);
    private static InstallerTraceEvidence NewTrace() => new(new InstallerLaunch(10, T(1), "setup"), T(5));

    [Fact]
    public void EscapedPathsCannotGrowACompletedReportBeyondTheImportLimit()
    {
        var trace = NewTrace();
        var path = @"D:\Fiction\" + new string('Я', 32000);
        for (var i = 0; i < 300; i++)
        {
            trace.FileBegin(1, 10, T(6), path, true);
            trace.FileEnd(1, T(6), 0, 2);
        }
        Assert.True(trace.IsClosed);
        var report = trace.Snapshot("Partial");
        Assert.Contains("File evidence size limit reached", report.Gaps);
        Assert.InRange(report.Files.Count, 1, 299);
        InstallerCommands.WriteReport(Stream.Null, report);
    }

    [Fact]
    public void UnrelatedProcessChurnDoesNotExhaustRelatedProcessLimit()
    {
        var trace = NewTrace();
        for (int i = 0; i < 5000; i++) trace.ProcessStart(100 + i, 99, T(6));
        trace.ProcessStart(6000, 10, T(7));
        Assert.True(trace.IsTracked(6000, T(8)));
        trace.ProcessStop(10, T(8));
        Assert.True(trace.HasTrackedProcesses);
        trace.ProcessStop(6000, T(9));
        Assert.False(trace.HasTrackedProcesses);
        trace.ProcessStart(6000, 99, T(10));
        Assert.False(trace.IsTracked(6000, T(11)));
        Assert.Contains("Process ID reused", trace.Snapshot("Stopped").Gaps);
    }

    [Fact]
    public void OnlyConsentedRootAndProvenChildrenCanContributeOutsideJournal()
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), @"D:\Example\root.bin", true);
        trace.FileEnd(1, T(7), 0, 2);
        trace.ProcessStart(20, 10, T(8));
        trace.FileBegin(2, 20, T(9), @"E:\Example\child.bin", false);
        trace.FileEnd(2, T(10), 0, 32);
        trace.ProcessStart(30, 99, T(11));
        trace.FileBegin(3, 30, T(12), @"D:\Example\editor.bin", false);
        trace.FileEnd(3, T(13), 0, 32);
        trace.FileBegin(4, 40, T(14), @"D:\Example\unknown.bin", false);
        trace.FileEnd(4, T(15), 0, 32);
        var files = trace.Snapshot("Stopped").Files;
        Assert.Equal(2, files.Count);
        Assert.Equal("Create", files[0].Operation);
        Assert.Equal("Write", files[1].Operation);
        Assert.Equal(20, files[1].ProcessId);
    }

    [Fact]
    public void LateConsentDoesNotRecoverEarlierChildrenOrWrites()
    {
        var trace = NewTrace();
        trace.ProcessStart(20, 10, T(3));
        trace.FileBegin(1, 10, T(4), "before", true);
        trace.FileEnd(1, T(4), 0, 2);
        trace.FileBegin(2, 20, T(6), "child", false);
        trace.FileEnd(2, T(7), 0, 1);
        Assert.Empty(trace.Snapshot("Stopped").Files);
    }

    [Theory]
    [InlineData(0xC0000034u, true, 0, false)]
    [InlineData(0xC000003Au, true, 5, false)]
    [InlineData(0xC0000034u, false, 0, true)]
    [InlineData(0xC000003Au, false, 5, true)]
    [InlineData(0xC0000034u, true, 2, true)]
    [InlineData(0xC0000022u, true, 0, true)]
    [InlineData(0xC0000001u, true, 0, true)]
    public void OnlyMissingOpenResultsCanBeIgnored(uint status, bool create, int information, bool gap)
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), "probe", create);
        trace.FileEnd(1, T(7), unchecked((int)status), (ulong)information);
        var report = trace.Snapshot("Stopped");
        Assert.Empty(report.Files);
        if (gap) Assert.Equal("File request failed", Assert.Single(report.Gaps));
        else Assert.Empty(report.Gaps);
    }

    [Fact]
    public void OpenDeniedIncompleteAndZeroByteWritesAreNotCreationEvidence()
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), "opened", true);
        trace.FileEnd(1, T(7), 0, 1);
        trace.FileBegin(2, 10, T(8), "denied", true);
        trace.FileEnd(2, T(9), unchecked((int)0xC0000022), 2);
        trace.FileBegin(3, 10, T(10), "directory", true, true);
        trace.FileEnd(3, T(11), 0, 2);
        trace.FileBegin(4, 10, T(12), "incomplete", false);
        trace.FileBegin(5, 10, T(13), "empty-write", false);
        trace.FileEnd(5, T(14), 0, 0);
        var report = trace.Snapshot("Stopped");
        Assert.Equal("DirectoryCreated", Assert.Single(report.Files).Operation);
        Assert.Contains("Incomplete file requests", report.Gaps);
        Assert.Contains("File request failed", report.Gaps);
        Assert.Equal(10, report.Launch.ProcessId);
        Assert.Equal(T(5), report.ConsentUtc);
    }

    [Theory]
    [InlineData(0, "Supersede")]
    [InlineData(2, "Create")]
    [InlineData(3, "Overwrite")]
    public void SuccessfulFileCreateCompletionsPreserveDisposition(int information, string operation)
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), "file", true);
        trace.FileEnd(1, T(7), 0, (ulong)information);
        var file = Assert.Single(trace.Snapshot("Stopped").Files);
        Assert.Equal("file", file.Path);
        Assert.Equal(operation, file.Operation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(99)]
    public void NonCreatingDirectoryCompletionsAreNotEvidence(int information)
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), "directory", true, true);
        trace.FileEnd(1, T(7), 0, (ulong)information);
        Assert.Empty(trace.Snapshot("Stopped").Files);
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(0, 5, true)]
    [InlineData(0, 4, true)]
    [InlineData(0, 99, true)]
    [InlineData(unchecked((int)0xC0000022), 0, true)]
    [InlineData(unchecked((int)0xC0000022), 3, true)]
    [InlineData(unchecked((int)0xC0000022), 2, true)]
    [InlineData(0, 0, false)]
    public void InvalidCompletionsAndEmptyWritesAreNotEvidence(int status, int information, bool create)
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), "file", create);
        trace.FileEnd(1, T(7), status, (ulong)information);
        Assert.Empty(trace.Snapshot("Stopped").Files);
    }

    [Fact]
    public void ReusedPidCannotInheritAttribution()
    {
        var trace = NewTrace();
        trace.ProcessStart(20, 10, T(6));
        trace.ProcessStop(20, T(7));
        trace.ProcessStart(20, 10, T(8));
        Assert.False(trace.IsTracked(20, T(9)));
        trace.FileBegin(1, 20, T(9), "replacement", false);
        trace.FileEnd(1, T(10), 0, 1);
        Assert.Empty(trace.Snapshot("Stopped").Files);
        Assert.Contains("Process ID reused", trace.Snapshot("Stopped").Gaps);
    }

    [Fact]
    public void ExitingTrackedProcessWithPendingRequestClosesAttribution()
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), "completed", true);
        trace.FileEnd(1, T(7), 0, 2);
        trace.ProcessStart(20, 10, T(8));
        trace.FileBegin(2, 20, T(9), "pending", true);
        trace.ProcessStop(99, T(10)); // Unrelated exits do not interrupt attribution.
        Assert.True(trace.IsTracked(20, T(10)));
        trace.ProcessStop(20, T(11));
        trace.FileEnd(2, T(12), 0, 2);
        trace.FileBegin(3, 10, T(13), "after-gap", true);
        trace.FileEnd(3, T(14), 0, 2);
        var report = trace.Snapshot("Stopped");
        Assert.Equal("completed", Assert.Single(report.Files).Path);
        Assert.Contains("Process exited with incomplete file requests", report.Gaps);
    }

    [Fact]
    public void UnrelatedExitDoesNotDiscardTrackedPendingRequest()
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), "pending", true);
        trace.ProcessStop(99, T(7));
        trace.FileEnd(1, T(8), 0, 2);
        var report = trace.Snapshot("Stopped");
        Assert.Empty(report.Gaps);
        Assert.Equal("pending", Assert.Single(report.Files).Path);
    }

    [Fact]
    public void LossAndDuplicateRequestsCloseAttribution()
    {
        var trace = NewTrace();
        trace.FileBegin(1, 10, T(6), "first", false);
        trace.FileBegin(1, 10, T(7), "second", false);
        trace.FileEnd(1, T(8), 0, 1);
        trace.ProcessStart(20, 10, T(9));
        Assert.False(trace.IsTracked(10, T(10)));
        Assert.False(trace.IsTracked(20, T(10)));
        Assert.Empty(trace.Snapshot("Stopped").Files);
        Assert.Contains("Duplicate file request", trace.Snapshot("Stopped").Gaps);

        var lost = NewTrace();
        lost.Gap("Access denied", T(6));
        lost.FileBegin(2, 10, T(7), "unknown", true);
        lost.FileEnd(2, T(8), 0, 2);
        Assert.Empty(lost.Snapshot("Stopped").Files);
        Assert.Contains("Access denied", lost.Snapshot("Stopped").Gaps);
    }
}

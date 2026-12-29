using CORE.Library;

namespace RecognitionReport;

internal sealed record ReportRoot(string Path, string Origin);
internal sealed record ReportIssue(string Path, string Reason);
internal sealed record TopologyRow(string Root, string Path, string RelativePath, int Depth,
    int DirectExe, int DirectDll, int DirectOther, int UtilityExe, int NameMatchedExe, int NonUtilityExe,
    bool HasBin, bool HasArch, bool HasUninstaller, bool HasGameMarker, string? ExcludedReason,
    int ParentChildCount, bool SegmentVersionLike, bool SegmentGuidLike, bool SegmentSystemLike,
    bool SegmentMaintenanceLike, bool NameMatchesParent, string? Status, bool Ambiguous, string? Issue);
internal sealed record ReportMetrics(int Roots, int Entries, int Products, int Insufficient,
    int Ambiguous, int Components, int Artifacts, int Issues, int TopologyFolders,
    long BrowseMilliseconds, long TopologyMilliseconds, long AllocatedBytes, long PeakWorkingSetBytes);
internal sealed record ReportDelta(bool Comparable, string Explanation, string? PreviousRun,
    string[] Added, string[] Missing, string[] Changed, string[] ArtifactsAdded, string[] ArtifactsMissing);
internal sealed record RunReport(int SchemaVersion, string RunId, DateTimeOffset StartedUtc,
    DateTimeOffset CompletedUtc, bool Complete, string CoreModuleId, ReportRoot[] Roots,
    DiscoveryEntry[] Entries, DiscoveredArtifact[] Artifacts, ReportIssue[] Issues,
    ReportMetrics Metrics, ReportDelta Delta);
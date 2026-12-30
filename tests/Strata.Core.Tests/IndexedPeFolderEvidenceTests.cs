using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedPeFolderEvidenceTests
{
    private const string Root = @"Q:\Fiction";
    private const string Folder = Root + @"\Editor";
    private const string Exe = Folder + @"\Editor.exe";
    private const string Link = Root + @"\Links\Editor.lnk";
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    // All paths are fictional strings. No files or targets are opened.
    private static IndexedRecognitionEvidence Observe(string folder = Folder,
        ExecutableMetadata? pe = null, bool staleLink = false, bool staleExe = false,
        bool conflict = false, bool extra = false, bool noLink = false)
    {
        var exe = Path.Combine(folder, "Editor.exe");
        IndexEntry[] entries =
        [
            new(Root, true, null, Now, false),
            new(folder, true, null, Now, false),
            new(exe, false, Now, Now, staleExe)
                { Metadata = new(pe ?? new("Editor", "Fiction Works", "Editor.exe", "1.0", null), null, null) },
            .. (noLink ? Array.Empty<IndexEntry>() : new IndexEntry[] { new(Link, false, Now, Now, staleLink)
                { Metadata = conflict
                    ? new(null, null, "ShortcutConflict") { Conflict = new(exe, Root + @"\Other.exe") }
                    : new(null, exe, null) } }),
            .. (extra ? new IndexEntry[] { new(Path.Combine(folder, "Viewer.exe"), false, Now, Now, false) } : [])
        ];
        return Assert.Single(IndexedRecognition.Build(new(1, [Root], entries, [], Now)), r => r.Path == folder);
    }

    [Fact]
    public void MissingStaleOrConflictingShortcutDoesNotErasePeEvidenceOrAuthorizeLaunch()
    {
        foreach (var result in new[] { Observe(noLink: true), Observe(staleLink: true), Observe(conflict: true) })
        {
            Assert.Equal(IndexedRecognitionKind.PossibleProduct, result.Classification);
            Assert.Null(result.MainExecutable);
            Assert.Contains("PeProductMatchesFolder", result.Reasons);
            Assert.Contains("PeCompanyAndVersion", result.Reasons);
            Assert.DoesNotContain("CurrentShortcutReferencesExecutable", result.Reasons);
        }
    }

    [Fact]
    public void ConsistentMetadataAndIndependentShortcutExplainPossibleProductOnly()
    {
        var result = Observe();
        Assert.Equal(IndexedRecognitionKind.PossibleProduct, result.Classification);
        Assert.Null(result.MainExecutable);
        Assert.Contains("PeProductMatchesFolder", result.Reasons);
        Assert.Contains("PeCompanyAndVersion", result.Reasons);
        Assert.Contains("CurrentShortcutReferencesExecutable", result.Reasons);
    }

    [Fact]
    public void MissingOrConflictingEvidenceCannotCorroborateTheFolder()
    {
        var cases = new[]
        {
            Observe(pe: new("Other", "Fiction Works", "Editor.exe", "1.0", null)),
            Observe(pe: new("Editor", null, "Editor.exe", "1.0", null)),
            Observe(pe: new("Editor", "Fiction Works", "Editor.exe", null, null)),
            Observe(staleExe: true), Observe(extra: true),
            Observe(folder: Root + @"\SDK\Editor"),
            Observe(folder: Root + @"\Support\Editor")
        };
        foreach (var result in cases)
            Assert.DoesNotContain("PeProductMatchesFolder", result.Reasons);
    }

    [Fact]
    public void OriginalFilenameConflictIsVisibleWithoutChangingClassification()
    {
        var result = Observe(pe: new("Editor", "Fiction Works", "Other.exe", "1.0", null));
        Assert.Equal(IndexedRecognitionKind.PossibleProduct, result.Classification);
        Assert.Null(result.MainExecutable);
        Assert.Contains("PeOriginalFilenameConflict", result.Reasons);
        Assert.DoesNotContain("PeProductMatchesFolder", result.Reasons);
        Assert.Contains(result.Executables.Single(e => e.Path == Exe).Evidence,
            reason => reason.Contains("Other.exe", StringComparison.Ordinal));
    }
}

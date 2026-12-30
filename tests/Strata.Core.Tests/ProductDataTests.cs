using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ProductDataTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(10);
    private const string Root = @"Q:\Fiction";
    private const string First = Root + @"\Editor\editor.exe";
    private const string Second = Root + @"\Other\other.exe";
    private const string Document = Root + @"\Cache\notes.docx";
    private static IndexEntry File(string path, long size = 12, bool stale = false) =>
        new(path, false, Time, Time, stale, size);
    private static ProductDataInstallation[] Apps() =>
    [
        new("editor-1", "editor", First, 12, Time),
        new("other-1", "other", Second, 12, Time)
    ];
    private static ProductDataLink Link(string path, string id, string kind) =>
        new(path, id, kind, "UserAssertion", Time, Root, "Asserted");

    [Fact]
    public void PersonalDocumentUsedByTwoProgramsDoesNotBecomeOwnedByEither()
    {
        var evidence = new ProductDataEvidence(Apps(),
            [Link(Document, "editor-1", "Usage"), Link(Document, "other-1", "Usage")]);
        var report = ProductData.Build(Document, evidence, [File(Document), File(First), File(Second)], Time, []);
        Assert.True(report.PersonalProtection);
        Assert.True(report.MixedOrUncertain);
        Assert.Empty(report.Ownership);
        Assert.Equal(2, report.Usage.Length);
        Assert.NotNull(report.Containment);
        Assert.Equal("None", report.ActionAuthorization);
    }

    [Fact]
    public void BackupInCacheRetainsProtectionAndIndependentContext()
    {
        const string backup = Root + @"\Cache\project.bak";
        var report = ProductData.Build(backup, new(Apps(), []),
            [File(backup), File(First), File(Second)], Time, []);
        Assert.True(report.PersonalProtection);
        Assert.Contains(report.Roles, r => r.Role == "CacheOrTemporaryContext");
        Assert.Empty(report.Ownership);
    }

    [Fact]
    public void ReplacementAndChangedSourceInvalidateProductRules()
    {
        const string save = Root + @"\Game\slot.bin";
        const string manifest = Root + @"\Editor\manifest.json";
        var rule = new ProductDataRule("editor-1", Root + @"\Game", ".bin", "Save",
            "Manifest", Time, manifest, 8, Time);
        var evidence = new ProductDataEvidence(Apps(), [Link(save, "editor-1", "Ownership")], [rule]);
        var replacement = ProductData.Build(save, evidence,
            [File(save), File(First, 99), File(Second), File(manifest, 8)], Time, []);
        Assert.Equal("IdentityChanged", Assert.Single(replacement.RuleAssessments).Status);
        Assert.DoesNotContain(replacement.Roles, r => r.Role == "Save");
        Assert.Equal("IdentityChanged", Assert.Single(replacement.Ownership).Assessment);
        var changed = ProductData.Build(save, evidence,
            [File(save), File(First), File(Second), File(manifest, 9)], Time, []);
        Assert.Equal("SourceChanged", Assert.Single(changed.RuleAssessments).Status);
        var stale = ProductData.Build(save, evidence,
            [File(save), File(First), File(Second), File(manifest, 8, true)], Time, []);
        Assert.Equal("SourceUnavailableOrStale", Assert.Single(stale.RuleAssessments).Status);
    }

    [Fact]
    public void ProductRulesRespectPathBoundariesAndCopiesRemainIndependent()
    {
        const string original = Root + @"\Game\slot.bin";
        const string copy = Root + @"\Game-backup\slot.bin";
        var rule = new ProductDataRule("editor-1", Root + @"\Game", ".bin", "ReproducibleResource",
            "Manifest", Time);
        var evidence = new ProductDataEvidence(Apps(), [Link(original, "editor-1", "Ownership")], [rule]);
        IndexEntry[] entries = [File(original), File(copy), File(First), File(Second)];
        var a = ProductData.Build(original, evidence, entries, Time, []);
        var b = ProductData.Build(copy, evidence, entries, Time, []);
        Assert.Contains(a.Roles, r => r.Role == "ReproducibleResource");
        Assert.Empty(b.RuleAssessments);
        Assert.Empty(b.Ownership);
    }

    [Fact]
    public void ConflictsAndGapsRemainVisible()
    {
        var evidence = new ProductDataEvidence(Apps(),
            [Link(Document, "editor-1", "Ownership"), Link(Document, "other-1", "Ownership")]);
        var report = ProductData.Build(Document, evidence,
            [File(Document), File(First), File(Second)], Time, [Root + @"\Editor"]);
        Assert.True(report.MixedOrUncertain);
        Assert.Equal(2, report.Ownership.Length);
        Assert.Contains(report.CoverageGaps, g => g == Root + @"\Editor");
        Assert.Contains(report.Ownership, l => l.Binding == "UnavailableOrStale");
    }

    [Fact]
    public void PersonalDirectoriesAndMediaRemainProtectedWithoutBlanketRole()
    {
        const string folder = Root + @"\Documents\Profiles";
        const string image = Root + @"\Assets\photo.jpg";
        var evidence = new ProductDataEvidence(Apps(), []);
        var directory = ProductData.Build(folder, evidence,
            [new(folder, true, null, Time, false)], Time, []);
        Assert.True(directory.PersonalProtection);
        Assert.DoesNotContain(directory.Roles, r => r.Role == "Personal");
        var media = ProductData.Build(image, evidence, [File(image)], Time, []);
        Assert.True(media.PersonalProtection);
        Assert.Contains(media.Roles, r => r.Role == "Resources");
    }

    [Fact]
    public void ScopedRulesKeepConflictsProvenanceAndFutureEvidenceSeparate()
    {
        const string path = Root + @"\Game\options.bin";
        var scope = Root + @"\Game";
        var evidence = new ProductDataEvidence(Apps(), [Link(path, "editor-1", "Provenance")],
        [
            new("editor-1", scope, ".bin", "Settings", "Manifest", Time),
            new("editor-1", scope, ".bin", "Cache", "Manifest", Time),
            new("editor-1", scope, ".bin", "Save", "Manifest", Time.AddDays(1)),
            new("editor-1", Root + @"\GameOther", ".bin", "Personal", "Manifest", Time)
        ]);
        var report = ProductData.Build(path, evidence, [File(path), File(First)], Time, []);
        Assert.Contains(report.Roles, r => r.Role == "Settings");
        Assert.Contains(report.Roles, r => r.Role == "Cache");
        Assert.DoesNotContain(report.Roles, r => r.Role is "Save" or "Personal");
        Assert.Contains(report.RuleAssessments, r => r.Status == "EvidenceNewerThanIndex");
        Assert.True(report.MixedOrUncertain);
        Assert.Single(report.Provenance);
        Assert.Empty(report.Usage);
        Assert.Empty(report.Ownership);
    }
}

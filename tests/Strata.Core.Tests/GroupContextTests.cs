using CORE.Entities;
using CORE.Indexing;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class GroupContextTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.UnixEpoch.AddDays(40);

    private static IndexEntry File(string path, bool stale = false) =>
        new(path, false, Time, Time, stale, 10);

    private static PathIndexDocument Index(params IndexEntry[] entries) =>
        new(1, [@"Q:\", @"R:\"], entries, [], Time);

    [Fact]
    public void HistoricalNeighborCannotDowngradeFreshSave()
    {
        const string save = @"R:\Work\Fiction\tests\data\sample.sav";
        const string oldCode = @"R:\Work\Fiction\tests\data\fixture.py";
        var report = PathIndex.DiscoverDataFiles(Index(File(save), File(oldCode, true)), ModuleRegistry.CreateBundled());
        Assert.Contains(Assert.Single(report.Files, f => f.Path == save).Assessments, a => a.Value == "PotentialUserValue");
    }

    [Fact]
    public void PackageDocumentationAndPayloadRemainDistinctInSelection()
    {
        const string docs = @"R:\Users\Fiction\.nebmods\game\package\README.txt";
        const string payload = @"R:\Users\Fiction\.nebmods\game\package\scripts\patch.payload";
        var report = PathIndex.DiscoverDataFiles(Index(File(docs), File(payload)), ModuleRegistry.CreateBundled(),
            picks: [docs, payload]);
        var doc = Assert.Single(report.Files, f => f.Path == docs);
        Assert.Contains("ModificationDocumentation", doc.Roles);
        Assert.Contains(doc.Assessments, a => a.Value == "Operational");
        Assert.DoesNotContain(doc.Assessments, a => a.Value == "PotentialUserValue");
        Assert.Contains(Assert.Single(report.Files, f => f.Path == payload).Roles, r => r == "Modification");
        Assert.Contains(Assert.Single(report.Selection!.Items, i => i.Resource!.Location == docs).Facts,
            f => f.Property == "Role" && f.Value == "ModificationDocumentation");
        Assert.Contains(Assert.Single(report.Selection.Items, i => i.Resource!.Location == payload).Facts,
            f => f.Property == "Role" && f.Value == "Modification");
    }

    [Fact]
    public void SamePathChangesAssessmentWithFixtureNeighbors()
    {
        const string file = @"R:\Work\Fiction\tests\data\sample.sav";
        var modules = ModuleRegistry.CreateBundled();
        var alone = Index(File(file));
        var together = Index(File(file), File(@"R:\Work\Fiction\tests\data\fixture.py"));
        var singleFile = Assert.Single(PathIndex.DiscoverDataFiles(alone, modules).Files, f => f.Path == file);
        var groupedFile = Assert.Single(PathIndex.DiscoverDataFiles(together, modules).Files, f => f.Path == file);
        Assert.Contains(singleFile.Assessments, a => a.Value == "PotentialUserValue");
        Assert.DoesNotContain(groupedFile.Assessments, a => a.Value == "PotentialUserValue");
        Assert.Contains(groupedFile.Sources, s => s.Contains("GroupContext", StringComparison.Ordinal));
        var singleGroup = Assert.Single(PathIndex.DiscoverData(alone, modules).Groups);
        var groupedGroup = Assert.Single(PathIndex.DiscoverData(together, modules).Groups);
        Assert.Contains(singleGroup.Assessments, a => a.Value == "PotentialUserValue");
        Assert.DoesNotContain(groupedGroup.Assessments, a => a.Value == "PotentialUserValue");
    }

    [Fact]
    public void StaleModPayloadRemainsSelectableWithoutValueAssessor()
    {
        const string payload = @"R:\Users\Fiction\AppData\Roaming\.nebmods\game\package\scripts\patch.payload";
        const string docs = @"R:\Users\Fiction\AppData\Roaming\.nebmods\game\package\README.txt";
        const string sibling = @"R:\Users\Fiction\AppData\Roaming\.nebmods\game\other\scripts\patch.payload";
        const string save = @"R:\Users\Fiction\Saved Games\Nova\slot.sav";
        var index = Index(File(payload, stale: true), File(docs), File(sibling), File(save));
        var modules = ModuleRegistry.CreateBundled();
        var report = PathIndex.DiscoverDataFiles(index, modules, picks: [payload, save]);
        var file = Assert.Single(report.Files, f => f.Path == payload);
        Assert.Contains("Modification", file.Roles);
        Assert.Equal(ObservationState.Stale, file.State);
        Assert.DoesNotContain(report.Files, f => f.Path == sibling && f.Roles.Contains("Modification"));
        Assert.Contains(Assert.Single(report.Files, f => f.Path == save).Assessments, a => a.Value == "PotentialUserValue");
        var selected = Assert.Single(report.Selection!.Items, i => i.Resource!.Location == payload);
        Assert.True(selected.Protected);
        Assert.True(report.Selection.Incomplete);
        Assert.True(modules.SetEnabled(ModuleRegistry.DataValueModule, false));
        var disabled = PathIndex.DiscoverDataFiles(index, modules, picks: [payload]);
        Assert.Contains("Modification", Assert.Single(disabled.Files, f => f.Path == payload).Roles);
        Assert.Equal(payload, Assert.Single(disabled.Selection!.Items).Resource!.Location);
    }

    [Fact]
    public void BundledImagesDoNotSuppressUnrelatedPersonalPhotosOrSaves()
    {
        const string image = @"R:\Work\Fiction\node_modules\atlas\cover.png";
        const string image2 = @"R:\Work\Fiction\node_modules\atlas\banner.png";
        const string photo = @"R:\Users\Fiction\Pictures\gallery\holiday.png";
        const string save = @"R:\Work\Fiction\tests\data\Saves\slot.sav";
        var report = PathIndex.DiscoverDataFiles(Index(File(image), File(image2), File(photo), File(save)),
            ModuleRegistry.CreateBundled());
        var bundled = Assert.Single(report.Files, f => f.Path == image);
        Assert.Contains("Content", bundled.Roles);
        Assert.DoesNotContain(bundled.Assessments, a => a.Value == "PotentialUserValue");
        Assert.Contains(Assert.Single(report.Files, f => f.Path == photo).Assessments, a => a.Value == "PotentialUserValue");
        Assert.Contains(Assert.Single(report.Files, f => f.Path == save).Assessments, a => a.Value == "PotentialUserValue");
    }
}

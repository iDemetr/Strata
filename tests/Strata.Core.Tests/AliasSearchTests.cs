using CORE.Library;
using CORE.Logic.Detectors;
using CORE.Modules;
using Xunit;

namespace Strata.Core.Tests;

public sealed class AliasSearchTests
{
    private static CatalogEntry Entry(Guid id, string folder, params CatalogAlias[] aliases) =>
        new(id, Path.Combine(@"Q:\Fiction", folder), "example.exe", new string('a', 64),
            "Unrelated product", null, null, [], false, false)
        {
            Aliases = aliases
        };

    [Fact]
    public void SearchRetainsSourcesAndCompetingInstallations()
    {
        var first = Entry(Guid.NewGuid(), "Orbit", new CatalogAlias("Shared Name", "User"));
        var second = Entry(Guid.NewGuid(), "Orbit", new CatalogAlias("Shared Name", "Manifest"));
        var library = AppLibrary.FromCatalog([first, second]);

        var matches = library.SearchAliases("shared");
        Assert.Equal(2, matches.Length);
        Assert.Contains(matches, m => m.InstallationId == first.Id && m.Source == "User" && !m.Inferred);
        Assert.Contains(matches, m => m.InstallationId == second.Id && m.Source == "Manifest" && !m.Inferred);
        Assert.All(library.SearchAliases("orbit"), m => Assert.True(m.Inferred));
        Assert.Empty(library.SearchAliases(" "));
    }

    [Fact]
    public void FolderHintsUseWholeSegmentsAndRespectExclusions()
    {
        var first = Entry(Guid.NewGuid(), "Orbit", new CatalogAlias("Shared Name", "User"));
        var second = Entry(Guid.NewGuid(), "Orbit", new CatalogAlias("Shared Name", "Manifest")) with
        {
            Exclusions = [Path.Combine(@"Q:\Fiction", "Shared Name")]
        };
        var library = AppLibrary.FromCatalog([first, second]);
        var path = Path.Combine(@"Q:\Fiction", "Shared Name", "Saves");
        var report = FolderInspector.InspectObserved(new FolderObservation(path, []), library);
        var hint = Assert.Single(report.AliasHints);
        Assert.Equal(first.Id, hint.InstallationId);
        Assert.False(hint.Inferred);
        Assert.Empty(report.Associations);
        Assert.Empty(report.Installations);

        var inferred = FolderInspector.InspectObserved(
            new FolderObservation(Path.Combine(@"Q:\Fiction", "Orbit", "Saves"), []), library);
        Assert.Equal(2, inferred.AliasHints.Length);
        Assert.All(inferred.AliasHints, m => Assert.True(m.Inferred));

        var nearMiss = FolderInspector.InspectObserved(
            new FolderObservation(Path.Combine(@"Q:\Fiction", "OrbitPlatformAPI", "Saves"), []), library);
        Assert.Empty(nearMiss.AliasHints);
    }
}

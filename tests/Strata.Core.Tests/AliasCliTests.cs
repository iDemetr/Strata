using System;
using System.IO;
using System.Linq;
using CORE.Library;
using CORE.Logic.Detectors;
using Xunit;

namespace Strata.Core.Tests;

public sealed class AliasCliTests
{
    [Fact]
    public void SearchRendersEverySourcedInstallationWithoutChoosingOne()
    {
        var first = Entry(Guid.NewGuid(), "First");
        var second = Entry(Guid.NewGuid(), "Second");
        var library = AppLibrary.FromCatalog([first, second]);
        var matches = library.SearchAliases("Ink");
        Assert.Equal(2, matches.Length);
        Assert.Contains(matches, m => m.InstallationId == first.Id && !m.Inferred);
        Assert.Contains(matches, m => m.InstallationId == second.Id && !m.Inferred);
        using var output = new StringWriter();
        CatalogCommands.PrintAliasMatches(output, matches);
        Assert.Contains(first.Id.ToString(), output.ToString());
        Assert.Contains(second.Id.ToString(), output.ToString());
        Assert.Contains("User", output.ToString());
    }

    [Fact]
    public void InspectionRendersInferredHintsAsSuch()
    {
        var id = Guid.NewGuid();
        var report = new FolderReport("fictional", "Unmatched", [], [])
        {
            AliasHints = [new AliasMatch(id, "Ink", "Folder name", true)]
        };
        using var output = new StringWriter();
        CatalogCommands.PrintAliasMatches(output, report.AliasHints);
        Assert.Contains("Alias hint: Ink", output.ToString());
        Assert.Contains("Folder name", output.ToString());
        Assert.Contains(id.ToString(), output.ToString());
    }

    private static CatalogEntry Entry(Guid id, string name) =>
        new(id, name, "app.exe", "fictional", name, null, null, [], false, false)
        {
            Aliases = [new CatalogAlias("Ink", "User")]
        };
}

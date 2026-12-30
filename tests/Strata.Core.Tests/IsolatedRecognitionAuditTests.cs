using System.Text;
using CORE.History;
using CORE.Indexing;
using CORE.Library;
using Xunit;
using Xunit.Abstractions;

namespace Strata.Core.Tests;

// The oracle describes product roots independently of discovery and review.
// All paths and executable contents are fictional and confined to the fixture.
public sealed class IsolatedRecognitionAuditTests(ITestOutputHelper output)
{
    [Fact]
    public void DiscoveryAndReviewAccountForTheFictionalCollection()
    {
        using var fixture = new ConfinedFixture();
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Folder(string relative)
        {
            fixture.DirectoryAt(relative);
            directories.Add(fixture.PathFor(relative));
        }
        void FileIn(string folder, string name) =>
            fixture.Write(folder + "/" + name, Encoding.UTF8.GetBytes("fictional fixture " + name));
        void Product(string folder, params string[] files)
        {
            Folder(folder);
            foreach (var file in files) FileIn(folder, file);
        }

        Folder("collection");
        Folder("collection/portable");
        Folder("collection/installed");
        Folder("collection/games");
        Folder("collection/copies");
        Folder("collection/shared");
        Folder("collection/unknown");
        Folder("collection/archive");
        Folder("collection/deep");
        Product("collection/portable/InkPad", "InkPad.exe");
        Product("collection/installed/Vector", "Vector.exe", "unins000.exe");
        Product("collection/games/Orbit", "Orbit.exe", "UnityPlayer.dll");
        Product("collection/copies/InkPad", "InkPad.exe");
        Product("collection/installed/Maintenance", "setup.exe", "Updater.exe");
        Product("collection/archive/InkPad-notes", "manual.exe.txt", "settings.json");
        Product("collection/unknown/Mystery", "Mystery.exe");
        FileIn("collection/shared", "shared.db");
        Folder("collection/deep/vendor");
        Folder("collection/deep/vendor/group");
        Product("collection/deep/vendor/group/DeepTool", "DeepTool.exe");
        Folder("collection/portable/InkPad/cache");
        FileIn("collection/portable/InkPad/cache", "temporary.log");

        // Mystery is an unverified executable, not an asserted product.
        // DeepTool is a product even if it is beyond the discovery depth.
        string[] products =
        [
            "collection/portable/InkPad", "collection/installed/Vector",
            "collection/games/Orbit", "collection/copies/InkPad",
            "collection/deep/vendor/group/DeepTool"
        ];
        var expected = products.Select(fixture.PathFor).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var root = fixture.PathFor("collection");
        var catalog = fixture.FileAt("catalog.json");
        var history = fixture.FileAt("history.json");
        var indexPath = fixture.FileAt("index.json");
        CatalogStore.Initialize(catalog);
        var first = CatalogStore.Add(catalog, fixture.PathFor(products[0]), "InkPad.exe", "InkPad");
        var second = CatalogStore.Add(catalog, fixture.PathFor(products[3]), "InkPad.exe", "InkPad");
        var shared = fixture.PathFor("collection/shared");
        CatalogStore.LinkFolder(catalog, first.Id, shared, "Shared");
        CatalogStore.LinkFolder(catalog, second.Id, shared, "Shared");

        var discovery = ApplicationDiscovery.Browse([root]);
        var detected = discovery.Entries.Where(e => e.Status != DiscoveryStatus.InsufficientEvidence)
            .Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.True(detected.SetEquals(new[] { fixture.PathFor(products[1]), fixture.PathFor(products[2]) }),
            "Discovery must identify exactly the installed application and game.");
        CollectionHistory.UpdateRoots([root], history, catalog);
        var snapshot = CollectionHistory.LatestReviewObservations(history);
        var index = PathIndex.Refresh(indexPath, [root]);
        var review = DirectoryReview.Build(index, snapshot.Installations, snapshot.CapturedAtUtc);
        var indexed = index.Entries.Where(e => e.IsDirectory).Select(e => e.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var reviewed = review.Directories.Select(d => d.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.True(directories.SetEquals(indexed), "Recursive index must account for every fixture directory.");
        Assert.True(directories.SetEquals(reviewed), "Review must account for every fixture directory.");
        Assert.Empty(index.Issues);
        var sharedReview = Assert.Single(review.Directories, d => d.Path == shared);
        Assert.Contains("Shared", sharedReview.Reasons);
        var mystery = Assert.Single(review.Directories, d => d.Path == fixture.PathFor("collection/unknown/Mystery"));
        Assert.Contains("ExecutableHint", mystery.Reasons);
        Assert.Contains("Unknown", mystery.Reasons);
        var confirmed = snapshot.Installations.Where(i => i.CatalogId != null).ToArray();
        var firstCopy = Assert.Single(confirmed, i => i.CatalogId == first.Id.ToString("N"));
        var secondCopy = Assert.Single(confirmed, i => i.CatalogId == second.Id.ToString("N"));
        Assert.NotEqual(firstCopy.CatalogId, secondCopy.CatalogId);
        Assert.NotEqual(firstCopy.PhysicalPath, secondCopy.PhysicalPath);
        Assert.Contains(sharedReview.Matches, m => m.InstallationId == firstCopy.CatalogId && m.Kind == "ExplicitFolder");
        Assert.Contains(sharedReview.Matches, m => m.InstallationId == secondCopy.CatalogId && m.Kind == "ExplicitFolder");
        var integrated = detected.Concat(confirmed.Select(i => i.PhysicalPath).OfType<string>())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.True(integrated.SetEquals(products.Take(4).Select(fixture.PathFor)),
            "Integrated product paths must include exactly the two copies, installed application and game.");
        Assert.DoesNotContain(fixture.PathFor("collection/installed/Maintenance"), integrated);
        Assert.DoesNotContain(fixture.PathFor("collection/unknown/Mystery"), integrated);
        Assert.DoesNotContain(fixture.PathFor(products[4]), integrated);
        Assert.DoesNotContain(confirmed, i => i.PhysicalPath == fixture.PathFor("collection/unknown/Mystery"));
        var deep = Assert.Single(review.Directories, d => d.Path == fixture.PathFor(products[4]));
        Assert.Contains("Unknown", deep.Reasons);
        Assert.Contains("ExecutableHint", deep.Reasons);
        Assert.Equal(IndexedRecognitionKind.PossibleProduct, deep.Recognition?.Classification);

        string Relative(string path) => Path.GetRelativePath(root, path);
        void List(string label, IEnumerable<string> paths) =>
            output.WriteLine($"{label}: {string.Join(", ", paths.Select(Relative).Order())}");
        output.WriteLine($"Expected {expected.Count}; detected {detected.Count}; hits {detected.Intersect(expected, StringComparer.OrdinalIgnoreCase).Count()}; " +
            $"extras {detected.Except(expected, StringComparer.OrdinalIgnoreCase).Count()}; misses {expected.Except(detected, StringComparer.OrdinalIgnoreCase).Count()}");
        List("Extras", detected.Except(expected, StringComparer.OrdinalIgnoreCase));
        List("Misses", expected.Except(detected, StringComparer.OrdinalIgnoreCase));
        output.WriteLine($"Integrated unique paths {integrated.Count}; hits {integrated.Intersect(expected, StringComparer.OrdinalIgnoreCase).Count()}; " +
            $"extras {integrated.Except(expected, StringComparer.OrdinalIgnoreCase).Count()}; misses {expected.Except(integrated, StringComparer.OrdinalIgnoreCase).Count()}");
        List("Integrated misses", expected.Except(integrated, StringComparer.OrdinalIgnoreCase));
        output.WriteLine($"Directories indexed {indexed.Count}; reviewed {reviewed.Count}; unknown {review.Statistics.Unknown}; " +
            $"shared {review.Statistics.Shared}; ambiguous {review.Statistics.Ambiguous}; executable hints {review.Statistics.ExecutableHints}");
    }
}

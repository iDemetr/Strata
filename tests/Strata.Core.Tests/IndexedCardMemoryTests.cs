using CORE.Indexing;
using CORE.Plugins.Library;
using System.Text.Json;
using Xunit;

namespace Strata.Core.Tests;

public sealed class IndexedCardMemoryTests
{
    [Fact]
    public void UnrelatedFilesDoNotChangeRecognitionOrCardsButStaleDirectFilesDo()
    {
        var epoch = DateTimeOffset.UnixEpoch;
        const string root = @"Q:\Fiction";
        const string app = @"Q:\Fiction\Orbit";
        const string data = @"Q:\Fiction\Data";
        var baseline = new PathIndexDocument(1, [root],
            [new(root, true, epoch, epoch, false), new(app, true, epoch, epoch, false),
             new(app + @"\Orbit.exe", false, epoch, epoch, false),
             new(app + @"\UnityPlayer.dll", false, epoch, epoch, false),
             new(data, true, epoch, epoch, false)], [], epoch);
        var expanded = baseline with { Entries = [.. baseline.Entries,
            .. Enumerable.Range(0, 1000).Select(n =>
                new IndexEntry(Path.Combine(data, n + ".dat"), false, epoch, epoch, n % 2 == 0))] };
        Assert.Equal(JsonSerializer.Serialize(IndexedRecognition.Build(baseline)),
            JsonSerializer.Serialize(IndexedRecognition.Build(expanded)));
        Assert.Equal(JsonSerializer.Serialize(IndexedCards.Build(baseline)),
            JsonSerializer.Serialize(IndexedCards.Build(expanded)));

        var stale = expanded with { Entries = [.. expanded.Entries,
            new(app + @"\unrelated.dat", false, epoch, epoch, true)] };
        var result = Assert.Single(IndexedRecognition.Build(stale), r => r.Path == app);
        Assert.True(result.Stale);
        Assert.Null(result.MainExecutable);
    }
}

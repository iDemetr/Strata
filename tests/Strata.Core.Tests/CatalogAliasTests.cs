using System.Text;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class CatalogAliasTests
{
    private static CatalogEntry Entry(string name) =>
        new(Guid.NewGuid(), @"Q:\Fiction\Apps", name + ".exe", new string('A', 64),
            name, "Display " + name, "Tools", ["tag"], true, false);

    [Fact]
    public void ExplicitAliasesRoundTripWithoutChangingOtherSettingsOrMergingCopies()
    {
        var first = Entry("Editor") with
        {
            Folders = [new(@"Q:\Fiction\Data", "Settings")],
            Exclusions = [@"Q:\Fiction\Excluded"],
            UserVersion = "1.2"
        };
        var second = Entry("Player");
        var edited = CatalogAliases.Change(first, " Shared ", " User ", true);
        edited = CatalogAliases.Change(edited, "Shared", "Vendor", true);
        var other = CatalogAliases.Change(second, "Shared", "User", true);
        var bytes = CatalogStore.Serialize(new CatalogStore.Document(1, [edited, other]));
        var parsed = CatalogStore.Parse(bytes).Entries;
        Assert.Equal([new CatalogAlias("Shared", "User"), new CatalogAlias("Shared", "Vendor")], parsed[0].Aliases);
        Assert.Equal([new CatalogAlias("Shared", "User")], parsed[1].Aliases);
        Assert.Equal(first.Id, parsed[0].Id);
        Assert.Equal(first.DisplayName, parsed[0].DisplayName);
        Assert.Equal(first.Tags, parsed[0].Tags);
        Assert.Equal(first.Folders, parsed[0].Folders);
        Assert.Equal(first.Exclusions, parsed[0].Exclusions);
        Assert.Equal(first.UserVersion, parsed[0].UserVersion);
        Assert.True(parsed[0].Favorite);
        var removed = CatalogAliases.Change(parsed[0], "shared", "User", false);
        Assert.Equal(new CatalogAlias("Shared", "Vendor"), Assert.Single(removed.Aliases));
        Assert.Single(parsed[1].Aliases);
    }

    [Fact]
    public void OlderCatalogWithoutAliasesRemainsReadable()
    {
        const string json = """
            {"version":1,"entries":[{"id":"11111111-1111-1111-1111-111111111111",
            "path":"Q:\\Fiction\\Apps","executable":"Editor.exe",
            "sha256":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
            "detectedName":"Editor","displayName":null,"category":null,"tags":[],
            "favorite":false,"hidden":false}]}
            """;
        var entry = Assert.Single(CatalogStore.Parse(Encoding.UTF8.GetBytes(json)).Entries);
        Assert.Empty(entry.Aliases);
        Assert.Empty(Assert.Single(CatalogStore.Parse(
            CatalogStore.Serialize(new CatalogStore.Document(1, [entry]))).Entries).Aliases);
    }

    [Fact]
    public void InvalidPairsAndDuplicatePairsAreRejected()
    {
        var entry = Entry("Editor");
        Assert.Throws<ArgumentException>(() => CatalogAliases.Change(entry, " ", "User", true));
        Assert.Throws<ArgumentException>(() => CatalogAliases.Change(entry, "Name", "", true));
        Assert.Throws<ArgumentException>(() => CatalogAliases.Change(entry, "Name\n", "User", true));
        var edited = CatalogAliases.Change(entry, "Name", "User", true);
        Assert.Throws<InvalidOperationException>(() => CatalogAliases.Change(edited, "NAME", "User", true));
        Assert.Throws<ArgumentException>(() => CatalogAliases.Change(edited, "Name", "user", false));
        Assert.Throws<InvalidDataException>(() => CatalogStore.Serialize(new CatalogStore.Document(1,
            [entry with { Aliases = [new("Name", "User"), new("NAME", "User")] }])));
        Assert.Throws<InvalidDataException>(() => CatalogStore.Serialize(new CatalogStore.Document(1,
            [entry with { Aliases = [new("Name", "")] }])));
        Assert.Throws<InvalidDataException>(() => CatalogStore.Serialize(new CatalogStore.Document(1,
            [entry with { Aliases = null! }])));
    }
}

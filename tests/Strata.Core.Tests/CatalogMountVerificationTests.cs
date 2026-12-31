using System.Security.Cryptography;
using CORE.Indexing;
using CORE.Library;
using Xunit;

namespace Strata.Core.Tests;

public sealed class CatalogMountVerificationTests
{
    private sealed class Volumes(string root, string alias) : IVolumeTopologySource
    {
        public VolumeEnumeration Enumerate(DateTimeOffset observedUtc) =>
            new([new("fictional-volume", [root, alias])], []);
    }

    private sealed class Listings(string root, string executable, DateTimeOffset written, int size) : IPathIndexSource
    {
        public IReadOnlyList<IndexNode> ReadDirectory(string path) => path == root
            ? [new(executable, false, written, SizeBytes: size)]
            : throw new UnauthorizedAccessException();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AliasProofRequiresStableMountAndUniqueCatalogTarget(bool stable, bool duplicate)
    {
        using var fixture = new ConfinedFixture();
        var root = fixture.DirectoryAt("app");
        var alias = fixture.DirectoryAt("long-alias");
        var executable = fixture.PathFor("app/Editor.exe");
        var recorded = fixture.PathFor("long-alias/Editor.exe");
        byte[] bytes = "fictional executable"u8.ToArray();
        fixture.Write("app/Editor.exe", bytes);
        var written = new DateTimeOffset(File.GetLastWriteTimeUtc(executable));
        var index = PathIndex.BuildAllVolumes(new Volumes(root, alias),
            new Listings(root, executable, written, bytes.Length));
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var entry = new CatalogEntry(Guid.NewGuid(), alias, "Editor.exe", hash, "Editor", null, null, [], false, false);
        var catalog = new ProductCatalog([], duplicate
            ? [entry, entry with { Id = Guid.NewGuid(), Path = root }] : [entry]);
        var verifications = 0;
        var proofs = PathIndex.VerifyCatalog(index, catalog, path =>
        {
            Assert.Equal(executable, path);
            return true;
        }, matches: (mount, identity) => mount == alias && identity == "fictional-volume" &&
            (++verifications == 1 || stable));

        if (stable && !duplicate)
        {
            var proof = Assert.Single(proofs);
            Assert.Equal(executable, proof.ExecutablePath);
            Assert.Equal(recorded, proof.RecordedExecutablePath);
            Assert.Equal(hash, proof.Sha256);
            Assert.Equal(2, verifications);
        }
        else
        {
            Assert.Empty(proofs);
            Assert.Equal(duplicate ? 0 : 2, verifications);
        }
    }
}

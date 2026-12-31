using CORE.Modules;
using CORE.Plugins.Configuration;
using System.Text.Json.Serialization;

namespace CORE.Library;

[JsonConverter(typeof(JsonStringEnumConverter<DiscoveredArtifactKind>))]
public enum DiscoveredArtifactKind { WindowsPackage, PackageArchive, Plugin, Extension, NuGetPackage }
public sealed record DiscoveredArtifact(string Path, DiscoveredArtifactKind Kind, string[] Evidence);

internal interface IArtifactSource : IStrataModule
{
    DiscoveredArtifact[] Scan(IEnumerable<string> roots, IEnumerable<CandidateFolder> candidates, List<DiscoveryIssue>? issues);
}

internal sealed class CollectionArtifactSource(PluginSettings settings) : StrataModule(ModuleRegistry.ArtifactModule,
    "Collection artifacts", ModuleKind.Source, "Finds package and plugin filename hints during browsing."), IArtifactSource
{
    public DiscoveredArtifact[] Scan(IEnumerable<string> roots, IEnumerable<CandidateFolder> candidates, List<DiscoveryIssue>? issues) =>
        ArtifactDiscovery.Scan(roots, candidates, issues, settings);
}


using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Entities;

internal sealed class EntityGraphBuilder
{
    readonly EntityGraph _graph = new();

    public EntityGraph Build(
        IEnumerable<(DirectoryEvidence Evidence, DetectionResult Result)> detections)
    {
        foreach (var (evidence, result) in detections)
        {
            AddInstallDir(evidence, result);
        }

        return _graph;
    }

    void AddInstallDir(
        DirectoryEvidence evidence,
        DetectionResult result)
    {
        var installId = $"inst:{evidence.Path.ToLowerInvariant()}";

        var installNode = _graph.GetOrCreate(
            installId,
            EntityKind.InstallDir,
            name: evidence.Name,
            path: evidence.Path);

        installNode.Properties["score"] = result.Score.ToString("F3");
        installNode.Properties["detector"] = result.EntityId;

        var appName =
            ApplicationIdentityExtractor.NormalizeAppName(evidence.Name);

        var appId = $"app:{appName}";

        var appNode = _graph.GetOrCreate(
            appId,
            EntityKind.Application,
            name: appName);

        installNode.LinkTo(appNode);

        var version =
            ApplicationIdentityExtractor.ExtractVersion(evidence.Entries);

        if (version != null)
            installNode.Properties["version"] = version;

        var vendor =
            ApplicationIdentityExtractor.ExtractVendor(evidence.Path);

        if (vendor != null)
        {
            var vendorId = $"vendor:{vendor.ToLowerInvariant()}";

            var vendorNode = _graph.GetOrCreate(
                vendorId,
                EntityKind.Vendor,
                name: vendor);

            appNode.LinkTo(vendorNode);
        }
    }
}
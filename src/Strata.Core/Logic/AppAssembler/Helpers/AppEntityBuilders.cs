
using System.Runtime.InteropServices;
using CORE.Logic.TopologyAnalyzer;
using CORE.Library;

namespace CORE.Logic.AppAssembler.Helpers;

internal static class NamespaceBuilder
{
    internal static Namespace Build(ArtifactDescriptor desc, out string key, bool isGhost = false)
    {
        key = GetKey(desc);
        return new Namespace(key) { IsGhost = isGhost };
    }

    internal static string GetKey(ArtifactDescriptor desc) => desc.Name!;
}

internal static class ProductBuilder
{
    internal static Product Build(ArtifactDescriptor desc, TypeEntity type, Namespace? ns, bool isGhost = false)
    {
        var key = GetKey(desc, ns);
        var p = new Product(desc.Name!, type, key, parent: ns) { IsGhost = isGhost };
        p.Fingerprint.Add(desc.Name!);

        ns?.Products.Add(p);
        ns?.Fingerprint.Add(p.Name!);
        return p;
    }

    internal static string GetKey(ArtifactDescriptor desc, Namespace? ns) => $"{ns?.Name}::{desc.Name}";
}

internal static class ReleaseBuilder
{
    internal static Release Build(ArtifactDescriptor desc, Product prod)
    {
        var key = GetKey(desc, prod);
        var r = new Release(desc.Channel ?? string.Empty, desc.Version ?? new Version(0, 0), prod, key);
        prod.Releases.Add(r);
        return r;
    }

    internal static string GetKey(ArtifactDescriptor desc, Product prod)
        => $"{prod.Key}::{desc.Version}::{desc.Channel}";
}

internal static class ArtifactBuilder
{
    internal static ArtifactBase BuildRelease(Release release, string path, TypeArtifact type, Architecture arch)
    {
        var artifact = new ReleaseArtifact(release, path, type) { Arch = arch };
        release.Artifacts.Add(artifact);
        return artifact;
    }

    internal static ArtifactBase BuildProduct(Product product, string path, TypeArtifact type, Architecture arch)
    {
        var artifact = new ProductArtifact(product, path, type) { Arch = arch };
        product.Artifacts.Add(artifact);
        return artifact;
    }

    internal static ArtifactBase BuildOrphan(Namespace ns, string path, TypeArtifact type, Architecture arch)
    {
        var artifact = new NSArtifact(ns, path, type) { Arch = arch };
        ns.Artifacts.Add(artifact);
        return artifact;
    }
}

internal static class ComponentBuilder
{
    internal static ReleaseComponent BuildReleaseComp(ReleaseArtifact artifact, string name, string path, TypeEntity type)
    {
        var component = new ReleaseComponent(artifact, name, path, type);
        artifact.Components.Add(component);
        artifact.Release.Product.Fingerprint.Add(name);
        return component;
    }

    internal static ProductComponent BuildProductComp(Product product, string name, string path, TypeEntity type)
    {
        var component = new ProductComponent(product, name, path, type);
        product.Components.Add(component);
        product.Fingerprint.Add(name);
        return component;
    }
}
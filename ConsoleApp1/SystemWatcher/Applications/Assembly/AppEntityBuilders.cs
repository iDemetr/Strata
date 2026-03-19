using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Text;

using ConsoleApp1.SystemWatcher.TopologyAnalyzer;

namespace ConsoleApp1.SystemWatcher.Applications.Assembly;

internal static class NamespaceBuilder
{
    //internal static List<(Namespace, List<DetectionResult>)> Build(IEnumerable<DetectionResult> dirs)
    //{
    //    return dirs
    //        .GroupBy(x => Tokenizer.NormalizeName(Tokenizer.GetPartPath(x.Evidence.RelativePath, 0)), StringComparer.OrdinalIgnoreCase)
    //        .Select(g => (new Namespace(g.Key), g.ToList()))
    //        .ToList();
    //}

    internal static Namespace Build(ArtifactDescriptor desc, out string key)
    {
        key = GetKey(desc);
        return new Namespace(key);
    }

    internal static string GetKey(ArtifactDescriptor desc) => desc.Name!;
}

internal static class ProductBuilder
{
    internal static Product Build(ArtifactDescriptor desc, TypeEntity type, Namespace ns)
    {
        var key = GetKey(desc, ns);
        var p = new Product(ns, desc.Name!, type, key);
        p.Fingerprint.Add(desc.Name!);

        ns.Products.Add(p);
        ns.Fingerprint.Add(p.Name!);
        return p;
    }

    internal static string GetKey(ArtifactDescriptor desc, Namespace ns) => $"{ns.ID}::{desc.Name}";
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

    internal static string GetKey(ArtifactDescriptor desc, Product prod) => $"{prod.Key}::{desc.Version}::{desc.Channel}";
}

internal static class ArtifactBuilder
{
    internal static ArtifactBase Build(ArtifactDescriptor desc, Release? release, Product? product, string path, TypeArtifact type)
    {
        ArtifactBase artifact;
        if (release is not null)
        {
            artifact = new ReleaseArtifact(release, path, type)
            {
                Arch = desc.Arch ?? default
            };
        }
        else if (product is not null)
        {
            artifact = new ProductArtifact(product, path, type);
        }
        else
        {
            artifact = new ProductArtifact(null, path, type);
        }
        return artifact;
    }
}

internal static class ComponentBuilder
{
    internal static ReleaseComponent BuildReleaseComp(ArtifactDescriptor desc, ReleaseArtifact artifact, string path, TypeEntity type)
    {
        var component = new ReleaseComponent(artifact, desc.Name, path, type);

        artifact.Components.Add(component);
        artifact.Release.Product.Fingerprint.Add(desc.Name);

        return component;
    }

    internal static ProductComponent BuildProductComp(ArtifactDescriptor desc, Product product, string path, TypeEntity type)
    {
        var name = Path.GetFileName(path);
        var component = new ProductComponent(product, name, path, type);

        product.Components.Add(component);
        product.Fingerprint.Add(name);

        return component;
    }
}

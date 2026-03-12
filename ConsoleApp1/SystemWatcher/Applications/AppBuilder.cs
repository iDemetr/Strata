
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Indexer;
using ConsoleApp1.SystemWatcher.Interfaces;

namespace ConsoleApp1.SystemWatcher.Applications;

internal sealed class AppBuilder
{
    /// <summary>
    /// 
    /// </summary>
    AppIndexer Indexer { get; set; }
    /// <summary>
    /// 
    /// </summary>
    ArtifactParserFactory Parsers { get; set; } = new();
    /// <summary>
    /// 
    /// </summary>
    //AppLibrary AppLibrary { get; init; }

    /// <summary>
    /// 
    /// </summary>
    //const double Threshold = 0.45;

    internal AppBuilder(AppLibrary library, AppIndexer indexer)
    {
        //AppLibrary = library;
        Indexer = indexer;

        Parsers.Register(new WindowsAppsParser());
        //Parsers.Register(new WingetParser());
        //Parsers.Register(new NodeJSParsers());
        Parsers.Register(new ScoopParser());
        Parsers.Register(new DefaultParser());
    }

    public void Build(IEnumerable<DetectionResult> detections)
    {
        var domains = NamespaceBuilder.Build(detections);
        var result = new List<Product>();

        foreach (var (@namespace, childrens) in domains)
        {
            Dictionary<string, Product> products = new();
            foreach (var detected in childrens)
            {
                //var descriptor = Parsers.Parse(detected);
                //var entityType = TypeDetectionConverter.ToEntity(detected.Type);

                var chain = Parsers.Parse(detected);

                // Контекст сборки — заполняется по мере обхода цепочки
                Namespace? ns = null;
                Product? product = null;
                Release? release = null;
                ReleaseArtifact? artifact = null;

                foreach (var descriptor in chain)
                {
                    switch (descriptor.Role)
                    {
                        case TypeDescriptor.Namespace:
                            ns = namespaces.GetOrCreate(descriptor.Name,
                                () => new Namespace(descriptor.Name));
                            break;

                        case TypeDescriptor.Product:
                            var productKey = $"{ns?.ID}::{descriptor.Name}";
                            product = products.GetOrCreate(productKey,
                                () => ProductBuilder.Build(descriptor, ns!));
                            break;

                        case TypeDescriptor.Release:
                            var releaseKey = $"{productKey}::{descriptor.Version}::{descriptor.Channel}";
                            release = releases.GetOrCreate(releaseKey,
                                () => ReleaseBuilder.Build(descriptor, product!));
                            break;

                        case TypeDescriptor.Artifact:
                            if (release != null)
                            {
                                artifact = artifacts.GetOrCreate(descriptor.Path,
                                    () => ArtifactBuilder.BuildRelease(descriptor, release))
                                    as ReleaseArtifact;
                            }
                            else
                            {
                                // ProductArtifact — Data/Cache/Config без Release
                                artifacts.GetOrCreate(descriptor.Path,
                                    () => ArtifactBuilder.BuildProduct(descriptor, product));
                            }
                            break;

                        case TypeDescriptor.Component:
                            if (artifact != null)
                                ComponentBuilder.Build(descriptor, artifact);
                            break;
                    }
                }

                // Orphan — нет продукта
                if (product == null && ns != null)
                {
                    var orphan = ArtifactBuilder.Build(detected, null);
                    orphan.Index = Indexer.BuildLazyIndex(detected.Evidence.Path);
                    @namespace.Artifacts.Add(artifact);
                }             
            }
        }
    }
}

internal static class NamespaceBuilder
{
    static string GetPartPath(string path, int index)
    {
        var parts = Tokenizer.SplitPath(path);
        return parts.Length > index ? (string)parts.GetValue(index) : "";
    }

    internal static List<(Namespace, List<DetectionResult>)> Build(IEnumerable<DetectionResult> dirs)
    {
        return dirs
            .GroupBy(x => Tokenizer.NormalizeName(GetPartPath(x.Evidence.RelativePath, 0)), StringComparer.OrdinalIgnoreCase)
            .Select(g => (new Namespace(g.Key), g.ToList()))
            .ToList();
    }
}

internal static class ProductBuilder
{
    internal static Product Build(ArtifactDescriptor desc, TypeEntity type, Namespace @namespace)
    {
        var name = desc.Product;
        var prod = new Product(@namespace, name, type);
        prod.Fingerprint.Add(name);

        @namespace.Products.Add(prod);
        @namespace.Fingerprint.Add(name);

        return prod;
    }
}

internal static class ReleaseBuilder
{
    internal static Release Build(ArtifactDescriptor desc, Product prod)
    {        
        var rel = new Release(desc.Channel, desc.Version, prod);

        prod.Releases.Add(rel);

        return rel;
    }
}

internal static class ArtifactBuilder
{
    internal static ArtifactBase Build(ArtifactDescriptor desc, Release? release)
    {
        ArtifactBase artifact;
        var pathArtifact = Get(detection);
        var type = TypeDetectionConverter.ToArtifact(detection.Type);

        if (release == null)
        {
            artifact = new ProductArtifact(null, pathArtifact, type);
        }
        else
        {
            artifact = new ReleaseArtifact(release, pathArtifact, type)
            {
                //Arch = 
            };
            release.Artifacts.Add((ReleaseArtifact)artifact);
        }
        return artifact;
    }
}

internal static class ComponentBuilder
{
    internal static Component Build(ArtifactDescriptor desc, ReleaseArtifact artifact)
    {
        var name = Get(detection);
        var component = new Component(artifact, name, detection.Evidence.Path, TypeEntity.Application);

        artifact.Components.Add(component);
        artifact.Release.Product.Fingerprint.Add(name);

        return component;
    }
}


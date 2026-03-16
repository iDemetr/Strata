
using System;
using System.Diagnostics;
using ConsoleApp1.SystemWatcher.Applications.Assembly;
using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Indexer;
using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.TopologyAnalyzer;

namespace ConsoleApp1.SystemWatcher.Applications;

// ─────────────────────────────────────────────────────────────────────────────
//  AppBuilder
//
//  Потребляет коллекцию DetectionResult и собирает из них дерево:
//  Namespace → Product → Release → ReleaseArtifact → Component
//                     ↘ ProductArtifact (без Release)
//
//  Состояние хранится внутри, поэтому Build() можно вызывать инкрементально.
// ─────────────────────────────────────────────────────────────────────────────
internal sealed class AppBuilder
{
    // ── зависимости ───────────────────────────────────────────────────────────

    readonly AppIndexer _indexer;
    readonly AppLibrary _library;
    readonly ArtifactParserFactory _parsers = new();

    // ── конструктор ───────────────────────────────────────────────────────────

    internal AppBuilder(AppIndexer indexer, AppLibrary library)
    {
        _indexer = indexer;
        _library = library;

        _parsers.Register(new WindowsAppsParser());
        _parsers.Register(new ScoopParser());
        // DefaultParser используется как fallback внутри фабрики
    }

    // ── основной метод ────────────────────────────────────────────────────────

    public void Build(IEnumerable<DetectionResult> detections)
    {
        foreach (var detection in detections)
            ProcessOne(detection);
    }

    // ─────────────────────────────────────────────────────────────────────────

    void ProcessOne(DetectionResult detection)
    {
        var intent = DetectionIntent.Resolve(detection.Type);
        var chain = _parsers.Parse(detection);

        // Применяем маппинг TypeDetection → TypeArtifact / TypeEntity
        var artifactType = TypeConversions.ToArtifact(detection.Type);
        var entityType = TypeConversions.ToEntity(detection.Type);
        var compEntityType = TypeConversions.ComponentEntity(detection.Type);

        // ── контекст сборки ───────────────────────────────────────────────────
        Namespace? ns = null;
        Product? product = null;
        Release? release = null;
        ArtifactBase? artifact = null;

        string? nsKey = null;
        string? productKey = null;
        string? releaseKey = null;

        foreach (var descriptor in chain)
        {
            switch (descriptor.Role)
            {
                // ── Namespace ──────────────────────────────────────────────
                case DescriptorRole.Namespace:
                    nsKey = NamespaceBuilder.GetKey(descriptor);
                    if(!_library.TryGetNamespace(nsKey, out ns))
                    {
                        ns = NamespaceBuilder.Build(descriptor, out _);
                        _library.Append(nsKey, ns);
                    } 
                    break;

                // ── Product ────────────────────────────────────────────────
                case DescriptorRole.Product:
                    if (ns is null)
                        throw new Exception("Обнаружен продукт без пространства имён!");

                    productKey = ProductBuilder.GetKey(descriptor, ns);
                    if (!_library.TryGetApp(productKey, out product))
                    {
                        product = ProductBuilder.Build(descriptor, entityType, ns);
                        _library.Append(productKey, product);
                    }
                    break;

                // ── Release ────────────────────────────────────────────────
                case DescriptorRole.Release:
                    // Release строим только если DetectionIntent требует
                    if (product is null || intent != BuildIntent.ReleaseArtifact)
                        throw new Exception("Обнаружен продукт без пространства имён!");

                    releaseKey = ReleaseBuilder.GetKey(descriptor, product);
                    if(!_library.TryGetRelease(releaseKey, out release))
                    {
                        release = ReleaseBuilder.Build(descriptor, product);
                        _library.Append(releaseKey, release);
                    }
                    break;

                // ── Artifact ───────────────────────────────────────────────
                case DescriptorRole.Artifact:
                    var artifactPath = descriptor.Path ?? detection.Evidence.Path;
                    if (_library.TryGetArtifact(artifactPath, out artifact))
                        break;

                    if (intent == BuildIntent.ReleaseArtifact)
                    {
                        releaseKey ??= ReleaseBuilder.GetKey(descriptor, product);
                        if (!_library.TryGetRelease(releaseKey, out release))
                        {
                            release = ReleaseBuilder.Build(descriptor, product);
                            _library.Append(releaseKey, release);
                        }
                        
                        artifact = ArtifactBuilder.Build(descriptor, release, null, artifactPath, artifactType);
                        release.Artifacts.Add(artifact as ReleaseArtifact);
                    }
                    else if (intent == BuildIntent.ProductArtifact && product is not null)
                    {
                        artifact = ArtifactBuilder.Build(descriptor, null, product, artifactPath, artifactType);
                        product.Namespace.Artifacts.Add(artifact);                        
                    }
                    else if (intent == BuildIntent.Orphan || product is null)
                    {
                        artifact = ArtifactBuilder.Build(descriptor, null, null, artifactPath, artifactType);
                        ns.Artifacts.Add(artifact);                        
                    }
                    else
                    {
                        Debug.WriteLine($"Last Artifact:{artifactPath}");
                        Debugger.Break();
                    }
                    
                    artifact.Index = _indexer.BuildLazyIndex(artifactPath);
                    _library.Append(artifactPath, artifact);

                    break;

                // ── Component ──────────────────────────────────────────────
                case DescriptorRole.Component:
                    if (artifact is null || descriptor.Name is null)
                        break;

                    var comPath = descriptor.Path ?? detection.Evidence.Path;
                    var comp = ComponentBuilder.Build(descriptor, artifact as ReleaseArtifact, comPath, compEntityType);
                    
                    break;
            }
        }
    }
}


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
        var key = ProductBuilder.GetKey(desc, ns);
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
        else {
            artifact = new ProductArtifact(null, path, type);            
        }        
        return artifact;
    }
}

internal static class ComponentBuilder
{
    internal static Component Build(ArtifactDescriptor desc, ReleaseArtifact artifact, string path, TypeEntity type)
    {
        var component = new Component(artifact, desc.Name, path, type);

        artifact.Components.Add(component);
        artifact.Release.Product.Fingerprint.Add(desc.Name);

        return component;
    }
}

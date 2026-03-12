
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

using ConsoleApp1.SystemWatcher.Detectors;
using ConsoleApp1.SystemWatcher.Indexer;
using ConsoleApp1.SystemWatcher.Interfaces;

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
    // ── состояние ─────────────────────────────────────────────────────────────

    readonly Dictionary<string, Namespace> _namespaces = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Product> _products = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Release> _releases = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, ArtifactBase> _artifacts = new(StringComparer.OrdinalIgnoreCase);

    // ── зависимости ───────────────────────────────────────────────────────────

    readonly AppIndexer _indexer;
    readonly ArtifactParserFactory _parsers = new();

    // ── публичный результат ───────────────────────────────────────────────────

    public IReadOnlyDictionary<string, Namespace> Namespaces => _namespaces;

    // ── конструктор ───────────────────────────────────────────────────────────

    internal AppBuilder(AppIndexer indexer)
    {
        _indexer = indexer;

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

        // ── контекст сборки ───────────────────────────────────────────────────
        Namespace? ns = null;
        Product? product = null;
        Release? release = null;
        ReleaseArtifact? artifact = null;

        string? nsKey = null;
        string? productKey = null;

        foreach (var descriptor in chain)
        {
            switch (descriptor.Role)
            {
                // ── Namespace ──────────────────────────────────────────────
                case DescriptorRole.Namespace:
                    nsKey = descriptor.Name!;
                    ns = _namespaces.GetOrAdd(nsKey,
                        _ => new Namespace(nsKey));
                    break;

                // ── Product ────────────────────────────────────────────────
                case DescriptorRole.Product:
                    if (ns is null) break;

                    productKey = $"{nsKey}::{descriptor.Name}";
                    product = _products.GetOrAdd(productKey, _ =>
                    {
                        var p = new Product(ns, descriptor.Name!, entityType);
                        p.Fingerprint.Add(descriptor.Name!);
                        ns.Products.Add(p);
                        ns.Fingerprint.Add(descriptor.Name!);
                        return p;
                    });
                    break;

                // ── Release ────────────────────────────────────────────────
                case DescriptorRole.Release:
                    // Release строим только если DetectionIntent требует
                    if (product is null || intent != BuildIntent.RequiresRelease) break;

                    var releaseKey = $"{productKey}::{descriptor.Version}::{descriptor.Channel}";
                    release = _releases.GetOrAdd(releaseKey, _ =>
                    {
                        var r = new Release(
                            descriptor.Channel ?? string.Empty,
                            descriptor.Version ?? new Version(0, 0),
                            product);
                        product.Releases.Add(r);
                        return r;
                    });
                    break;

                // ── Artifact ───────────────────────────────────────────────
                case DescriptorRole.Artifact:
                    var artifactPath = descriptor.Path ?? detection.Evidence.Path;

                    if (intent == BuildIntent.RequiresRelease && release is not null)
                    {
                        // ReleaseArtifact
                        var ra = _artifacts.GetOrAdd(artifactPath, _ =>
                        {
                            var a = new ReleaseArtifact(release, artifactPath, artifactType)
                            {
                                Arch = descriptor.Arch ?? default
                            };
                            a.Index = _indexer.BuildLazyIndex(artifactPath);
                            release.Artifacts.Add(a);
                            return a;
                        }) as ReleaseArtifact;

                        artifact = ra;
                    }
                    else if (intent == BuildIntent.ProductArtifact && product is not null)
                    {
                        // ProductArtifact — без Release
                        _artifacts.GetOrAdd(artifactPath, _ =>
                        {
                            var a = new ProductArtifact(product, artifactPath, artifactType);
                            a.Index = _indexer.BuildLazyIndex(artifactPath);
                            product.Namespace.Artifacts.Add(a);
                            return a;
                        });
                    }
                    else if (intent == BuildIntent.Orphan || product is null)
                    {
                        // Orphan — кладём в Namespace.Artifacts
                        if (ns is not null)
                        {
                            _artifacts.GetOrAdd(artifactPath, _ =>
                            {
                                var a = new ProductArtifact(null, artifactPath, artifactType);
                                a.Index = _indexer.BuildLazyIndex(artifactPath);
                                ns.Artifacts.Add(a);
                                return a;
                            });
                        }
                    }
                    else 
                    {
                    }

                    break;

                // ── Component ──────────────────────────────────────────────
                case DescriptorRole.Component:
                    if (artifact is null || descriptor.Name is null) break;

                    var compEntityType = TypeConversions.ComponentEntity(detection.Type);
                    var comp = new Component(
                        artifact,
                        descriptor.Name,
                        descriptor.Path ?? detection.Evidence.Path,
                        compEntityType);

                    artifact.Components.Add(comp);
                    product?.Fingerprint.Add(descriptor.Name);
                    break;
            }
        }
    }
}


using System;
using System.Diagnostics;

using ConsoleApp1.SystemWatcher.Indexer;
using ConsoleApp1.SystemWatcher.Interfaces;
using ConsoleApp1.SystemWatcher.TopologyAnalyzer;
using ConsoleApp1.SystemWatcher.Applications.Assembly;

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

struct BuildingState(AppLibrary library)
{
    internal ArtifactDescriptor Desc;

    internal Namespace? ns = null;
    internal Product? product = null;
    internal Release? release = null;
    internal ArtifactBase? artifact = null;

    internal string? nsKey = null;
    internal string? productKey = null;
    internal string? releaseKey = null;

    internal BuildIntent intent { get; init; }
    internal TypeArtifact artifactType { get; init; }
    internal TypeEntity entityType { get; init; }
    internal TypeEntity compEntityType { get; init; }

    internal AppLibrary Library { get; init; } = library;
}

internal sealed class AppBuilder
{
    // ── зависимости ───────────────────────────────────────────────────────────

    readonly AppIndexer _indexer;
    readonly AppLibrary _library;
    readonly AppSignatureParsersFactory _parsers = new();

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
        // ── контекст сборки ───────────────────────────────────────────────────
        var state = new BuildingState(_library)
        {
            intent          = DetectionIntent.Resolve(detection.Type),
            // Применяем маппинг TypeDetection → TypeArtifact / TypeEntity
            artifactType    = TypeConversions.ToArtifact(detection.Type),
            entityType      = TypeConversions.ToEntity(detection.Type),
            compEntityType  = TypeConversions.ComponentEntity(detection.Type)
        };

        var chain = _parsers.Parse(detection);
        foreach (var descriptor in chain)
        {
            state.Desc = descriptor;
            switch (descriptor.Role)
            {
                case DescriptorRole.Namespace: NamespaceHandler(ref state); 
                    break;

                case DescriptorRole.Product: ProductHandler(ref state); 
                    break;

                case DescriptorRole.Release: ReleaseHandler(ref state); 
                    break;

                // ── Artifact ───────────────────────────────────────────────
                case DescriptorRole.Artifact:
                    var artifactPath = descriptor.Path ?? detection.Evidence.Path;
                    if (_library.TryGetArtifact(artifactPath, out state.artifact))
                        break;

                    if (state.intent == BuildIntent.ReleaseArtifact)
                    {
                        ReleaseArtifactHandler(ref state, artifactPath);
                    }
                    else if (state.intent == BuildIntent.ProductArtifact && state.product is not null)
                    {
                        ProductArtifactHandler(ref state, artifactPath);
                    }
                    else if (state.intent == BuildIntent.Orphan || state.product is null)
                    {
                        ArtifactHandler(ref state, artifactPath);
                    }
                    else
                    {
                        Debug.WriteLine($"Last Artifact:{artifactPath}");
                        Debugger.Break();
                    }

                    state.artifact.Index = _indexer.BuildLazyIndex(artifactPath);
                    _library.Append(artifactPath, state.artifact);

                    break;

                // ── Component ──────────────────────────────────────────────
                case DescriptorRole.Component:
                    var comPath = descriptor.Path ?? detection.Evidence.Path;
                    ComponentHandler(ref state, comPath);
                    break;
            }
        }
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    static void NamespaceHandler(ref BuildingState state)
    {
        state.nsKey = NamespaceBuilder.GetKey(state.Desc);
        if (!state.Library.TryGetNamespace(state.nsKey, out state.ns))
        {
            state.ns = NamespaceBuilder.Build(state.Desc, out _);
            state.Library.Append(state.nsKey, state.ns);
        }
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <exception cref="Exception"></exception>
    static void ProductHandler(ref BuildingState state)
    {
        if (state.ns is null)
            throw new Exception("Обнаружен продукт без пространства имён!");

        state.productKey = ProductBuilder.GetKey(state.Desc, state.ns);
        if (!state.Library.TryGetApp(state.productKey, out state.product))
        {
            state.product = ProductBuilder.Build(state.Desc, state.entityType, state.ns);
            state.Library.Append(state.productKey, state.product);
        }
    }
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <exception cref="Exception"></exception>
    static void ReleaseHandler(ref BuildingState state)
    {
        // Release строим только если DetectionIntent требует
        if (state.product is null || state.intent != BuildIntent.ReleaseArtifact)
            throw new Exception("Обнаружен продукт без пространства имён!");

        state.releaseKey = ReleaseBuilder.GetKey(state.Desc, state.product);
        if (!state.Library.TryGetRelease(state.releaseKey, out state.release))
        {
            state.release = ReleaseBuilder.Build(state.Desc, state.product);
            state.Library.Append(state.releaseKey, state.release);
        }
    }
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="artifactPath"></param>
    static void ReleaseArtifactHandler(ref BuildingState state, string artifactPath)
    {
        state.releaseKey ??= ReleaseBuilder.GetKey(state.Desc, state.product);
        if (!state.Library.TryGetRelease(state.releaseKey, out state.release))
        {
            state.release = ReleaseBuilder.Build(state.Desc, state.product);
            state.Library.Append(state.releaseKey, state.release);
        }

        state.artifact = ArtifactBuilder.Build(state.Desc, state.release, null, artifactPath, state.artifactType);
        state.release.Artifacts.Add(state.artifact as ReleaseArtifact);
    }
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="artifactPath"></param>
    static void ProductArtifactHandler(ref BuildingState state, string artifactPath)
    {
        state.artifact = ArtifactBuilder.Build(state.Desc, null, state.product, artifactPath, state.artifactType);
        state.product.Namespace.Artifacts.Add(state.artifact);
    }
    
    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="artifactPath"></param>
    static void ArtifactHandler(ref BuildingState state, string artifactPath)
    {
        state.artifact = ArtifactBuilder.Build(state.Desc, null, null, artifactPath, state.artifactType);
        state.ns.Artifacts.Add(state.artifact);
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="state"></param>
    /// <param name="compPath"></param>
    static void ComponentHandler(ref BuildingState state, string compPath)
    {
        if (state.artifact is null || state.Desc.Name is null)
            Debugger.Break();

        var comp = ComponentBuilder.Build(state.Desc, state.artifact as ReleaseArtifact, compPath, state.compEntityType);
    }
}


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

struct BuildingState()
{
    internal ArtifactDescriptor Desc;

    internal Namespace? ns = null;
    internal Product? product = null;
    internal Release? release = null;
    internal ArtifactBase? artifact = null;

    internal string? nsKey = null;
    internal string? productKey = null;
    internal string? releaseKey = null;
    internal string currentPath;

    internal bool isEnd;

    internal BuildIntent intent { get; init; }
    internal TypeArtifact artifactType { get; init; }
    internal TypeEntity entityType { get; init; }
    internal TypeEntity compEntityType { get; init; }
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
        var state = new BuildingState()
        {
            intent = DetectionIntent.Resolve(detection.Type),
            // Применяем маппинг TypeDetection → TypeArtifact / TypeEntity
            artifactType = TypeConversions.ToArtifact(detection.Type),
            entityType = TypeConversions.ToEntity(detection.Type),
            compEntityType = TypeConversions.ComponentEntity(detection.Type)
        };

        var chain = _parsers.Parse(detection);
        foreach (var descriptor in chain)
        {
            state.Desc = descriptor;
            state.currentPath = descriptor.Path ?? detection.Evidence.Path;
            state.isEnd = descriptor.Path == detection.Evidence.Path;

            switch (descriptor.Role)
            {
                case DescriptorRole.Namespace:
                    NamespaceHandler(ref state);
                    break;

                case DescriptorRole.Product:
                    ProductHandler(ref state);
                    break;

                case DescriptorRole.Release:
                    ReleaseHandler(ref state);
                    break;

                case DescriptorRole.Artifact:
                    ArtifactHandler(ref state);
                    break;

                case DescriptorRole.Component:
                    ReleaseComponentHandler(ref state);
                    // Ничего не делать - ниже универсальный обработчик
                    break;
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="state"></param>
        void NamespaceHandler(ref BuildingState state)
        {
            state.nsKey = NamespaceBuilder.GetKey(state.Desc);
            if (!_library.TryGetNamespace(state.nsKey, out state.ns))
            {
                state.ns = NamespaceBuilder.Build(state.Desc, out _);
                _library.Append(state.nsKey, state.ns);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="state"></param>
        /// <exception cref="Exception"></exception>
        void ProductHandler(ref BuildingState state)
        {
            if (state.ns is null)
                throw new Exception("Обнаружен продукт без пространства имён!");

            state.productKey = ProductBuilder.GetKey(state.Desc, state.ns);
            if (!_library.TryGetApp(state.productKey, out state.product))
            {
                state.product = ProductBuilder.Build(state.Desc, state.entityType, state.ns);
                _library.Append(state.productKey, state.product);
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="state"></param>
        /// <exception cref="Exception"></exception>
        void ReleaseHandler(ref BuildingState state)
        {
            // Release строим только если DetectionIntent требует
            if (state.product is null || (state.intent > BuildIntent.Component))
                throw new Exception("Обнаружен релиз без инициализированного продукта!");

            state.releaseKey = ReleaseBuilder.GetKey(state.Desc, state.product);
            if (!_library.TryGetRelease(state.releaseKey, out state.release))
            {
                state.release = ReleaseBuilder.Build(state.Desc, state.product);
                _library.Append(state.releaseKey, state.release);
            }
        }

        void ArtifactHandler(ref BuildingState state)
        {
            if (_library.TryGetArtifact(state.currentPath, out state.artifact))
                return;

            if (state.intent is BuildIntent.ReleaseArtifact || state.intent is BuildIntent.Component)
            {
                ReleaseArtifactHandler(ref state);
            }
            else if (state.intent is BuildIntent.ProductArtifact && state.product is not null)
            {
                ProductArtifactHandler(ref state);
            }
            else if (state.intent is BuildIntent.Orphan)
            {
                NamespaceArtifactHandler(ref state);
            }
            else
            {
                Debugger.Break();
            }

            if (state.artifact != null)
            {
                state.artifact.Index = _indexer.BuildLazyIndex(state.currentPath);
                _library.Append(state.currentPath, state.artifact);
            }
            else
            {
                Debug.WriteLine($"Last Artifact:{state.currentPath}");
                Debugger.Break();
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="state"></param>
        /// <param name="artifactPath"></param>
        void ReleaseArtifactHandler(ref BuildingState state)
        {
            state.releaseKey ??= ReleaseBuilder.GetKey(state.Desc, state.product);
            if (!_library.TryGetRelease(state.releaseKey, out state.release))
            {
                state.release = ReleaseBuilder.Build(state.Desc, state.product);
                _library.Append(state.releaseKey, state.release);
            }

            state.artifact = ArtifactBuilder.Build(state.Desc, state.release, null, state.currentPath, state.artifactType);
            state.release.Artifacts.Add(state.artifact as ReleaseArtifact);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="state"></param>
        /// <param name="artifactPath"></param>
        void ProductArtifactHandler(ref BuildingState state)
        {
            state.artifact = ArtifactBuilder.Build(state.Desc, null, state.product, state.currentPath, state.artifactType);
            state.product.Artifacts.Add(state.artifact as ProductArtifact);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="state"></param>
        /// <param name="artifactPath"></param>
        void NamespaceArtifactHandler(ref BuildingState state)
        {
            state.artifact = ArtifactBuilder.Build(state.Desc, null, null, state.currentPath, state.artifactType);
            state.ns.Artifacts.Add(state.artifact);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="state"></param>
        /// <param name="compPath"></param>
        void ReleaseComponentHandler(ref BuildingState state)
        {
            if (state.artifact is null || state.Desc.Name is null)
                Debugger.Break();

            var comp = ComponentBuilder.BuildReleaseComp(state.Desc, state.artifact as ReleaseArtifact, state.currentPath, state.compEntityType);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="state"></param>
        /// <param name="compPath"></param>
        void ProductComponentHandler(ref BuildingState state)
        {
            if (state.product is null)
                Debugger.Break();

            var comp = ComponentBuilder.BuildProductComp(state.Desc, state.product, state.currentPath, state.compEntityType);
        }
    }
}

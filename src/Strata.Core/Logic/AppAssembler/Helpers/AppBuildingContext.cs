
using CORE.Logic.TopologyAnalyzer;
using CORE.Library;

namespace CORE.Logic.AppAssembler.Helpers;

// ─────────────────────────────────────────────────────────────────────────────
//  Намерение сборщика для каждого типа детекции
// ─────────────────────────────────────────────────────────────────────────────

internal enum BuildIntent
{
    /// <summary> Application / Install — строим полную цепочку Namespace→Product→Release→Artifact </summary>
    ReleaseArtifact,

    /// <summary> SDK / Updater / Uninstaller — Component релиза или продукта </summary>
    Component,

    /// <summary> Data / Cache / Config / Logs и т.д. — ProductArtifact без Release </summary>
    ProductArtifact,

    /// <summary> Unknown — кладём в Namespace.Artifacts как orphan </summary>
    Orphan,

    /// <summary> Незаконная операция </summary>
    Illegal
}

// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
//  BuildMode — управляет поведением BuildingMachine при отсутствии сущностей в библиотеке
// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

internal enum BuildMode
{
    /// <summary>
    /// Build() — детектор подтвердил путь как приложение.
    /// Создаём все сущности, все типы известны.
    /// </summary>
    Full,

    /// <summary>
    /// Bonding() — обычный бесхозный путь без детекции.
    /// Только присоединяем к существующим сущностям, не создаём новых.
    /// При отсутствии Product → деградируем до NSArtifact.
    /// При отсутствии Namespace → remains.
    /// </summary>
    AttachOnly,

    /// <summary>
    /// Bonding() — путь из детерминированного репозитория (WindowsApps, Scoop и т.д.)
    /// Парсер однозначно определил структуру → создаём как призрака если не найдено.
    /// IsGhost=true, TypeEntity.Unknow, TypeArtifact.Unknow.
    /// </summary>
    CreateGhost,
}


// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
//  AppBuildingState
// ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

internal class AppBuildingContext()
{
    private ArtifactDescriptor? descriptor;
    internal ArtifactDescriptor Desc
    {
        get => descriptor ?? throw new InvalidOperationException("Сборка ещё не началась.");
        set => descriptor = value;
    }

    internal Namespace? ns = null;
    internal Product? product = null;
    internal Release? release = null;
    internal ArtifactBase? artifact = null;

    internal string? nsKey = null;
    internal string? productKey = null;
    internal string? releaseKey = null;

    internal string currentPath => Desc.Path ?? fullPath;
    internal required string fullPath { get; init; }

    internal bool isEnd;

    // ── режим сборки ─────────────────────────────────────────────────────────
    internal BuildMode mode { get; init; }

    // ── типы из DetectionResult (заполнены только в режиме Full) ─────────────
    internal BuildIntent intent { get; init; }
    internal TypeArtifact artifactType { get; init; }
    internal TypeEntity entityType { get; init; }
    internal TypeEntity compEntityType { get; init; }

    // ── хелперы ──────────────────────────────────────────────────────────────
    internal bool CanCreate => mode is BuildMode.Full or BuildMode.CreateGhost;
    internal bool IsGhostMode => mode is BuildMode.CreateGhost;
}

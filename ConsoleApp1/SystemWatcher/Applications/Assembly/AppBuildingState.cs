using ConsoleApp1.SystemWatcher.TopologyAnalyzer;

namespace ConsoleApp1.SystemWatcher.Applications.Assembly;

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

internal class AppBuildingState()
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
    internal string fullPath { get; init; }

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

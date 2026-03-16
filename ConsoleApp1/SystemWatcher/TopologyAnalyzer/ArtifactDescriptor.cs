using System.Runtime.InteropServices;

namespace ConsoleApp1.SystemWatcher.TopologyAnalyzer;

// ─────────────────────────────────────────────────────────────────────────────
//  Роль дескриптора в иерархии сборки
// ─────────────────────────────────────────────────────────────────────────────

internal enum DescriptorRole
{
    Namespace,
    Product,
    Release,
    Artifact,
    Component
}

// ─────────────────────────────────────────────────────────────────────────────
//  Плоский дескриптор — результат разбора одного пути парсером
// ─────────────────────────────────────────────────────────────────────────────

internal record ArtifactDescriptor
{
    public required DescriptorRole Role { get; init; }

    /// <summary>Имя: для Namespace / Product / Component</summary>
    public string? Name { get; init; }

    /// <summary>Физический путь: для Artifact / Component</summary>
    public string? Path { get; init; }

    public Version? Version { get; init; }
    public string? Channel { get; init; }
    public Architecture? Arch { get; init; }
}


// ── фабрики дескрипторов ──────────────────────────────────────────────────
internal sealed class ArtifactDescriptorFabric
{
    internal static ArtifactDescriptor Ns(string name) => new()
    {
        Role = DescriptorRole.Namespace,
        Name = name
    };

    internal static ArtifactDescriptor Product(string name) => new()
    {
        Role = DescriptorRole.Product,
        Name = name
    };

    internal static ArtifactDescriptor Release(Version? version, string? channel) => new()
    {
        Role = DescriptorRole.Release,
        Version = version,
        Channel = channel ?? string.Empty
    };

    internal static ArtifactDescriptor Artifact(string path, Architecture? arch) => new()
    {
        Role = DescriptorRole.Artifact,
        Path = path,
        Arch = arch
    };

    internal static ArtifactDescriptor Component(string name, string path, Version? version) => new()
    {
        Role = DescriptorRole.Component,
        Name = name,
        Path = path,
        Version = version
    };
}
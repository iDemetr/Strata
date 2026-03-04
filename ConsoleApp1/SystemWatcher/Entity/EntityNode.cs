using System.Collections.Concurrent;

namespace ConsoleApp1.SystemWatcher.Entities;

internal sealed class EntityNode
{
    public required string Id { get; init; }
    public required EntityKind Kind { get; init; }

    public string? Name { get; set; }
    public string? Path { get; set; }

    public Dictionary<string, string> Properties { get; } = new();

    public HashSet<EntityNode> Parents { get; } = new();
    public HashSet<EntityNode> Children { get; } = new();

    public void LinkTo(EntityNode parent)
    {
        Parents.Add(parent);
        parent.Children.Add(this);
    }
}

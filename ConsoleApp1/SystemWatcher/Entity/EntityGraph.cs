using System.Collections.Concurrent;

namespace ConsoleApp1.SystemWatcher.Entities;

internal sealed class EntityGraph
{
    readonly ConcurrentDictionary<string, EntityNode> _nodes = new();

    public IEnumerable<EntityNode> Nodes => _nodes.Values;

    public EntityNode GetOrCreate(
        string id,
        EntityKind kind,
        string? name = null,
        string? path = null)
    {
        return _nodes.GetOrAdd(id, _ =>
        {
            return new EntityNode
            {
                Id = id,
                Kind = kind,
                Name = name,
                Path = path
            };
        });
    }

    public IEnumerable<EntityNode> OfKind(EntityKind kind)
        => _nodes.Values.Where(n => n.Kind == kind);
}
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CORE.Entities;

// IDs describe user selections, not proof of the identity of a file at the selected location.
public sealed record SelectedLocation(Guid Id, string Kind, string Location);
public sealed record DataSet(Guid Id, string Label, Guid[] Members, Guid[] CatalogCopies, DateTimeOffset EditedUtc)
{
    [JsonIgnore]
    public string EntityId => $"dataset:{Id:N}";
}

public sealed record UserSelections(SelectedLocation[] Locations, DataSet[] Sets)
{
    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    public byte[] Serialize()
    {
        Validate();
        return JsonSerializer.SerializeToUtf8Bytes(this, Options);
    }

    public static UserSelections Parse(ReadOnlySpan<byte> json)
    {
        var result = JsonSerializer.Deserialize<UserSelections>(json, Options) ?? throw new InvalidDataException();
        result.Validate();
        return result;
    }

    internal void Validate()
    {
        if (Locations == null || Sets == null) throw new InvalidDataException();
        var ids = new HashSet<Guid>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var location in Locations)
            if (location == null || location.Id == Guid.Empty || !ids.Add(location.Id) ||
                string.IsNullOrWhiteSpace(location.Kind) || string.IsNullOrWhiteSpace(location.Location) ||
                !paths.Add(location.Location) || location.Kind is "File" or "Directory" &&
                (!Path.IsPathFullyQualified(location.Location) ||
                 Path.TrimEndingDirectorySeparator(Path.GetFullPath(location.Location)) != location.Location))
                throw new InvalidDataException("Invalid or duplicate selected location.");

        var sets = new HashSet<Guid>();
        foreach (var set in Sets)
            if (set == null || set.Id == Guid.Empty || !sets.Add(set.Id) || string.IsNullOrWhiteSpace(set.Label) ||
                set.Members == null || set.Members.Length == 0 || !set.Members.All(ids.Contains) ||
                set.CatalogCopies == null || set.CatalogCopies.Contains(Guid.Empty) || set.EditedUtc == default)
                throw new InvalidDataException("Invalid dataset or reference.");
    }
}

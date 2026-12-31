using System.Text.Json;
using System.Text.Json.Serialization;
using CORE.Indexing;
using CORE.Modules;
using CORE.Library;
using CORE.History;
using CORE.Plugins.Library;

namespace CORE.Plugins.Sources;

/// <summary>Reads and writes bounded normalized inventory observations.</summary>
public static class InventorySnapshot
{
    private const int MaxBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        WriteIndented = true, MaxDepth = 32, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static InventoryObservation Validate(InventoryObservation? o)
    {
        if (o == null || o.IndexUtc == default || !Guid.TryParseExact(o.IndexRevision, "N", out _) ||
            o.Sources == null || o.Packages == null || o.Issues == null ||
            o.Sources.Length > UnconventionalEvidence.MaxSources || o.Packages.Length > UnconventionalEvidence.MaxSources ||
            o.Issues.Length > 32768 || o.Sources.Any(s => s == null || !Enum.IsDefined(s.Kind) ||
                string.IsNullOrWhiteSpace(s.SourcePath) || s.SourcePath.Length > 32768 || s.Content == null ||
                s.Content.Length > UnconventionalEvidence.MaxContentChars || s.ObservedUtc != o.IndexUtc) ||
            o.Packages.Any(p => p == null || string.IsNullOrWhiteSpace(p.Identity) || string.IsNullOrWhiteSpace(p.Name) ||
                string.IsNullOrWhiteSpace(p.Source) || p.ObservedUtc != o.IndexUtc || p.Evidence == null ||
                p.Evidence.Any(string.IsNullOrWhiteSpace)) ||
            o.Issues.Any(i => i == null || string.IsNullOrWhiteSpace(i.Source) || string.IsNullOrWhiteSpace(i.Reason)))
            throw new InvalidDataException("Invalid inventory observations.");
        return o;
    }

    public static byte[] Encode(InventoryObservation observation)
    {
        Validate(observation);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(observation, Json);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Observation output exceeds the limit.");
        return bytes;
    }

    private static InventoryObservation Decode(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Observation file exceeds the limit.");
        try { return Validate(JsonSerializer.Deserialize<InventoryObservation>(bytes, Json)); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid inventory JSON.", ex); }
    }

    /// <summary>Load observations and index from the same revision. An explicit file takes precedence.</summary>
    public static (PathIndexDocument Index, InventoryObservation Observation) Read(string database, string? file = null) =>
        ReadCore(database, file, null);

    /// <summary>Replay saved observations without exposing a partial index to callers.</summary>
    public static (IndexedCardReport Report, InventoryObservation Observation) Replay(string database,
        ModuleRegistry modules, string? file = null, ProductCatalog? catalog = null,
        IReadOnlyList<InstallationPassport>? passports = null, bool includeRegistry = false)
    {
        var (index, observation) = ReadCore(database, file, IndexedCards.CreateProjection(modules));
        var report = modules.BuildIndexedCards(index, observation.Sources, catalog, passports,
            observation.Packages, includeRegistry);
        return (report, observation);
    }

    private static (PathIndexDocument Index, InventoryObservation Observation) ReadCore(string database,
        string? file, PathIndex.EntryProjection? projection)
    {
        InventoryObservation? external = null;
        if (file != null)
        {
            using var input = File.OpenRead(file);
            if (input.Length > MaxBytes) throw new InvalidDataException("Observation file exceeds the limit.");
            var bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) throw new InvalidDataException("Observation file changed.");
            external = Decode(bytes);
        }
        var snapshot = PathIndex.LoadInventorySnapshot(database, includeStored: file == null, projection: projection);
        var observation = external ?? Decode(snapshot.Payload ??
            throw new InvalidDataException("No saved inventory observations."));

        if (observation.IndexUtc != snapshot.Index.RefreshedUtc || observation.IndexRevision != snapshot.Revision)
            throw new InvalidDataException("Observations do not match this index refresh.");
        return (snapshot.Index, observation);
    }
}

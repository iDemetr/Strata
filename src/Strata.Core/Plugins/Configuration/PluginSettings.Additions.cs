using System.Text.Json;
using System.Text.Json.Nodes;

namespace CORE.Plugins.Configuration;

public sealed partial class PluginSettings
{
    internal static PluginSettings ParseWithAdditions(byte[] defaults, byte[] additions)
    {
        if (additions.Length > MaxBytes)
            throw new InvalidDataException("Plugin settings additions exceed the size limit.");
        // Defaults must stand on their own even if additions could fill a gap.
        _ = Parse(defaults);

        try
        {
            var options = new JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                MaxDepth = 12
            };
            using var document = JsonDocument.Parse(additions, options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var version) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1)
                throw new InvalidDataException("Unsupported plugin settings additions.");

            var effective = JsonNode.Parse(defaults)!.AsObject();
            foreach (var property in root.EnumerateObject())
            {
                if (property.Name == "version") continue;
                if (property.Name is "applicationRules" or "artifactRules" or "profiles" or "maintenancePairs")
                {
                    AppendArray(effective, property);
                    continue;
                }

                if (property.Name is not ("recognition" or "launchRanking" or "folders" or "environment" or "artifacts" or "storageRoles") ||
                    property.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid plugin settings additions.");

                var target = effective[property.Name]?.AsObject()
                    ?? throw new InvalidDataException("Missing plugin settings section.");
                foreach (var member in property.Value.EnumerateObject())
                {
                    if (property.Name == "storageRoles" &&
                        (member.Value.ValueKind != JsonValueKind.Array || member.Value.GetArrayLength() == 0))
                        throw new InvalidDataException("Storage role additions must be nonempty arrays.");
                    if (property.Name == "artifacts" &&
                        member.Name is not ("packageExtensions" or "nugetExtensions" or "pluginExtensions"))
                        throw new InvalidDataException("Invalid artifact additions.");
                    AppendArray(target, member);
                }
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(effective);
            if (bytes.Length > MaxBytes)
                throw new InvalidDataException("Effective plugin settings exceed the size limit.");
            return Parse(bytes);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid plugin settings additions JSON.", ex);
        }
    }

    private static void AppendArray(JsonObject target, JsonProperty property)
    {
        if (property.Value.ValueKind != JsonValueKind.Array || property.Value.GetArrayLength() > 256 ||
            !target.TryGetPropertyValue(property.Name, out var existing) || existing is not JsonArray array)
            throw new InvalidDataException("Invalid plugin settings additions array.");

        foreach (var item in property.Value.EnumerateArray())
        {
            RejectNulls(item);
            array.Add(JsonNode.Parse(item.GetRawText()));
        }
    }

    private static void RejectNulls(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Null)
            throw new InvalidDataException("Null values are not allowed in plugin settings additions.");
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectNulls(item);
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject()) RejectNulls(property.Value);
    }
}

using CORE.Backup;
using System.IO.Compression;
using System.Text.Json;

namespace CORE.Modules;

internal interface IBackupModule : IStrataModule
{
    void Write(Stream output, BackupManifest manifest, Func<BackupEntry, Stream> openSource,
        CancellationToken cancellationToken);
    BackupManifest ReadManifest(Stream input);
}

internal sealed class ZipBackupModule() : StrataModule("backup-zip", "ZIP backup", ModuleKind.Backup,
    "Writes and reads self-contained ZIP backups."), IBackupModule
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 32,
        RespectRequiredConstructorParameters = true
    };

    internal static string EntryName(BackupEntry entry) =>
        $"data/{entry.RootId}/{entry.Path}" + (entry.IsDirectory ? "/" : "");

    public void Write(Stream output, BackupManifest manifest, Func<BackupEntry, Stream> openSource,
        CancellationToken cancellationToken)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var item in manifest.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = zip.CreateEntry(EntryName(item), CompressionLevel.Optimal);
            if (item.IsDirectory) continue;
            using var source = openSource(item);
            using var target = entry.Open();
            BackupArchive.CopyVerified(source, target, item, cancellationToken);
        }
        using var json = zip.CreateEntry("manifest.json").Open();
        JsonSerializer.Serialize(json, manifest, Json);
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0u);
        }
        return ~crc;
    }

    public BackupManifest ReadManifest(Stream input)
    {
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        var manifests = zip.Entries.Where(e => e.FullName == "manifest.json").ToArray();
        if (manifests.Length != 1 || manifests[0].Length > 16 * 1024 * 1024)
            throw new InvalidDataException("Archive must contain one bounded manifest.json.");
        using var stream = manifests[0].Open();
        var bytes = new byte[checked((int)manifests[0].Length)];
        try { stream.ReadExactly(bytes); }
        catch (EndOfStreamException ex) { throw new InvalidDataException("Truncated manifest.", ex); }
        if (stream.ReadByte() != -1 || Crc32(bytes) != manifests[0].Crc32)
            throw new InvalidDataException("Manifest checksum mismatch.");
        try
        {
            return JsonSerializer.Deserialize<BackupManifest>(bytes, Json)
                ?? throw new InvalidDataException("Invalid backup manifest.");
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid backup manifest.", ex); }
    }
}

namespace CORE.Backup;

public sealed record BackupManifest(int Version, Guid SnapshotId, DateTimeOffset CreatedUtc,
    IReadOnlyList<BackupRoot> Roots, IReadOnlyList<BackupEntry> Entries);
public sealed record BackupRoot(string Id, string SourceKind, string SourcePath, bool IsDirectory);
public sealed record BackupEntry(string RootId, string Path, bool IsDirectory, long Size, string? Sha256);
public sealed record RestoreItem(string Path, bool Exists);

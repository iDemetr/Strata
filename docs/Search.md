# Local index search

The index stores names, paths, logical file sizes and modification times from explicitly selected
roots. It is a point-in-time view. It does not start a watcher or infer ownership.
Keep the index private because paths can disclose local information.

## Build and refresh

Use these fictional paths only with disposable data in an isolated environment.

```powershell
dotnet run --project src/Strata.Cli -- index build "index.json" "D:\ExampleApps" --root "E:\ExampleApps"
dotnet run --project src/Strata.Cli -- index status "index.json"
```

The build command refreshes the specified index file. Select only roots you
intend to read. Directory redirects are skipped and reported. The index and its
write sidecars are excluded from traversal. Refresh explicitly to observe
changes. A failed directory read reports a coverage issue and retains previously
observed descendants as stale when available. A successful listing can remove
entries no longer observed. Absence from the index does not prove deletion.

An explicit `index build <json> --all-volumes` selects the enumerated volume
roots. Previously selected volumes that disappear remain in the index as
unavailable, with their prior entries marked stale. Use this option only in an
authorized isolated environment with disposable volumes. An explicit-root build
replaces the selected root set.

## Search

```powershell
dotnet run --project src/Strata.Cli -- index search "index.json" "InkPad" --name
dotnet run --project src/Strata.Cli -- index search "index.json" "InkPad" --path
dotnet run --project src/Strata.Cli -- index search "index.json" "settings" --name --installation "D:\ExampleApps\InkPad"
```

Search reads the saved index without probing recorded paths. Name search is the
default. The installation option restricts results to the selected path and its
descendants through the same index used for general search. Path containment
does not establish that the installation owns a result.

Review coverage issues and stale labels before interpreting results.
`Covered by selected root` describes the configured path scope, which can still
contain inaccessible or skipped directories. A missing result can reflect an
incomplete or old index. Refresh and inspect status to evaluate coverage.

## Storage map

```powershell
dotnet run --project src/Strata.Cli -- index map "index.json"
dotnet run --project src/Strata.Cli -- index map "index.json" --installation "D:\ExampleApps\InkPad"
dotnet run --project src/Strata.Cli -- index applications "index.json" "history.json"
```

The map reports recursive logical file sizes by directory and extension.
Candidate totals identify possible logs, temporary files and caches by name.
Personal documents, saves and protected file types are excluded from these
candidate estimates. Unknown sizes and stale observations are reported
separately. Candidate file examples are limited to 100 and the report marks
truncation. Safe removal bytes remain unverified.

The application view uses the latest saved history observations and the same
index. It includes explicitly linked folders and reports overlapping scopes
as shared bytes for each affected copy. A file is counted once per copy even
when its scopes overlap. Tentative identities, uncovered scopes and coverage
issues remain visible. These figures describe path containment and logical
sizes. They do not establish ownership, physical disk allocation or permission
to remove data. Keep all output private.

The application view withholds totals for a copy when its selected executable
or installation scope cannot be matched to fresh indexed metadata. Missing or
stale linked scopes are also withheld and listed as unverified. A metadata
match cannot prove that the same installation still occupies the path.

See [index changes](IndexChanges.md) for explicit event batches and
[directory review](DirectoryReview.md) for unresolved folder evidence.
The [selective journal](IndexJournal.md) retains imported changes for selected
indexed roots within the configured retention period.

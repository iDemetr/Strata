# Local index search

The index stores names, paths and modification times from explicitly selected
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

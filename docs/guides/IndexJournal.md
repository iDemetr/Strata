---
name: indexjournal
description: Selective index journal.
genre: reference
mode: DocumentMode
status: live
---

# Selective index journal

The journal is disabled by default. It records only changes explicitly imported
with `index apply` while enabled. It does not watch directories or record
filesystem activity automatically. A refresh reconciles the index without
inventing journal events.

Use fictional paths and a disposable index in an isolated environment for these
examples. The selected journal roots must be within the index roots.

```powershell
dotnet run --project src/Strata.Cli -- index journal configure "index.sqlite" 48 "D:\ExampleApps\InkPad"
dotnet run --project src/Strata.Cli -- index journal status "index.sqlite"
dotnet run --project src/Strata.Cli -- index apply "index.sqlite" "events.json"
dotnet run --project src/Strata.Cli -- index journal list "index.sqlite"
dotnet run --project src/Strata.Cli -- index journal prune "index.sqlite"
dotnet run --project src/Strata.Cli -- index journal disable "index.sqlite" --confirm
```

Configure accepts a positive whole number of hours and additional roots with
`--root`. Reconfiguring narrows previously stored records to the new scope and
applies the new retention immediately. Disabling removes the journal and its
configuration from the index. It does not alter filesystem data.

Journal timestamps are the UTC time of import, which may differ from the actual
filesystem event time. The journal stores the kind and selected path sides only.
A move crossing the selected boundary records only the side inside it. The
ordinary index still contains its own paths outside the journal scope. Keep the
entire index private.

Reads omit expired entries. Apply, refresh, reconfiguration and explicit prune
remove expired records from the saved index. Without a write, expired records may
remain in the file. Longer retention and frequent imports can increase memory
and file size. There is no automatic background pruning.

Changing indexed roots so that a journal root falls outside them is rejected.
Disable the journal first if the scope must change. A rejected import leaves the
index and journal unchanged. See [index changes](IndexChanges.md) for batch
format and reconciliation behavior.

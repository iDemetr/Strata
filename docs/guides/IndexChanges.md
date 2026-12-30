---
name: indexchanges
description: Apply simulated index changes.
genre: reference
mode: DocumentMode
status: live
---

# Apply simulated index changes

The index accepts an explicit batch of observations through `index apply`.
It does not monitor the filesystem or perform the described operations. Only the
selected index file is updated. Use fictional paths and a disposable isolated
index when exercising the examples.

```powershell
dotnet run --project src/Strata.Cli -- index apply "index.sqlite" "events.json"
```

The events file is a JSON array. Paths must be absolute, canonical and inside
the index's selected roots. Property names use camel case. The following example
assumes the root and its parent directory have already been indexed.

```json
[
  {
    "kind": "create",
    "path": "D:\\ExampleApps\\Notes",
    "node": { "path": "D:\\ExampleApps\\Notes", "isDirectory": true },
    "emptyDirectory": true
  },
  {
    "kind": "create",
    "path": "D:\\ExampleApps\\Notes\\draft.txt",
    "node": { "path": "D:\\ExampleApps\\Notes\\draft.txt", "isDirectory": false, "sizeBytes": 12 }
  },
  { "kind": "move", "path": "D:\\ExampleApps\\Notes\\draft.txt", "destination": "D:\\ExampleApps\\Notes\\final.txt" },
  { "kind": "modify", "path": "D:\\ExampleApps\\Notes\\final.txt",
    "node": { "path": "D:\\ExampleApps\\Notes\\final.txt", "isDirectory": false, "sizeBytes": 18 } },
  { "kind": "delete", "path": "D:\\ExampleApps\\Notes\\final.txt" },
  { "kind": "offline", "path": "D:\\ExampleApps" }
]
```

Create and modify require matching node metadata. A directory creation without
`emptyDirectory: true` leaves its contents unobserved and requires a refresh
before applying changes below it. A move rebases a complete indexed subtree.
Collisions, unknown paths, redirects, stale or incomplete subtrees and changes
to selected roots are rejected. A move or delete cannot affect a strict ancestor
of an active selective journal root. A move destination also cannot be such an
ancestor. Changes at the journal root itself retain their existing semantics.
A rejected batch leaves the index unchanged, including earlier changes in that
batch.
An offline event marks the subtree stale without removing its entries.

After restarting, load or search the saved index normally. Missed events cannot
be recovered from the batch. Run `index build` explicitly with the selected
roots to reconcile with a fresh listing. A failed read retains prior entries as
stale, while a complete listing can remove entries no longer observed. A missing
entry alone does not establish deletion. No event authorizes a filesystem action.

For SQLite, the batch reads affected subtrees and ancestors, then writes changed
entries and the header in one transaction. A revision check prevents overwriting
a concurrently changed index. The lock and database sidecars are workspace
outputs beside the selected index. Legacy JSON is read only. Import it to SQLite before applying changes.
Large affected
subtrees can still require substantial memory. See [search](Search.md) for
scoped reads and their limits.

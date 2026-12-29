---
name: strata-work
description: Find, claim, split, verify and close Strata work in GitHub Issues using PowerShell and GitHub CLI.
---

# Work with Strata issues

Start with the [board](../../../TASKS.md). Use the requested issue first.
For unassigned work, prefer `next` and then `priority: high`. Check blockers before claiming.
Use PowerShell. Substitute the selected issue number throughout.

```powershell
$repo = 'iDemetr/Strata'
gh issue list -R $repo --search 'no:assignee -label:"in progress" label:next' --limit 5
$n = 21
gh issue view $n -R $repo --json title,state,body,labels,assignees,comments
gh api "repos/$repo/issues/$n/dependencies/blocked_by" --paginate --jq '.[] | [.number,.state,.state_reason,.title] | @tsv'
```

An open prerequisite blocks work. A closed prerequisite still needs review if it was
cancelled. Check comments for decisions, ownership and concurrent work.
If a command fails, check the account and permissions before relying on its output.
When offline, report pending updates and reconcile with GitHub on reconnect.

## Coordinate

Issues are public. Use only authorized writes. Keep private paths, credentials,
inventories and raw reports out of titles, bodies, comments and attachments.
If write access is unavailable, give the operator a proposed update.

Reread state immediately before claiming. Skip assigned or active work unless
resuming your own assignment. With the operator's authorization, claim it.

```powershell
gh issue edit $n -R $repo --add-assignee '@me' --add-label 'in progress'
gh issue view $n -R $repo --json state,assignees,labels,comments
```

Assignment is not atomic. Stop on a competing claim. Agents using the same account
share one coordinator. Give each worker a distinct scope, write boundaries, expected
result and verification. The coordinator owns integration and public updates.
On handoff record what changed, evidence, remaining blockers and the next check.

## Create and link

Search open and closed issues for the same outcome before creating one.
Write a concise English title, context, acceptance checklist and relevant source links.
Use existing labels. Reserve `next` for selected work.

```powershell
gh issue list -R $repo --state all --search 'scanner in:title' --limit 10
gh issue create -R $repo --title $title --body $body
```

For a real prerequisite set `$blocker` to its issue number and `$n` to the dependent issue.
Use the numeric database ID in the request. Verify the resulting list with the read above.

```powershell
$id = gh api "repos/$repo/issues/$blocker" --jq .id
if ($LASTEXITCODE -eq 0 -and $id) {
    gh api "repos/$repo/issues/$n/dependencies/blocked_by" -F "issue_id=$id"
}
```

## Finish

Reread the issue and check each criterion against the integrated result.
Preserve concurrent edits. Include tests run, outcomes and remaining limits in
`$evidence`. Leave incomplete work open and comment with the blocker.
For a verified fix going through review, use a closing reference in the PR and
allow the default-branch merge to close it. For completed work ready to close directly:

```powershell
gh issue close $n -R $repo --reason completed --comment $evidence
gh issue edit $n -R $repo --remove-label 'in progress' --remove-label next
gh issue view $n -R $repo --json state,stateReason,labels
```

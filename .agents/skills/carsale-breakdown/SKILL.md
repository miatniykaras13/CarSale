---
name: carsale-breakdown
description: "Split an approved CarSale specification into linked GitHub sub-issues, check coverage or reconcile an existing epic after a spec change."
---

# Break down an epic

1. Read the epic and verify the approved spec on its published [epic branch](../../../AGENTS.md#epic-branch). If missing, resume `carsale-spec` before creating children. Check existing sub-issues, related work and changes already merged into the epic branch.
2. Prefer vertical slices. Give each slice an observable outcome that can be implemented, reviewed and verified in one PR. Check affected code for shared contracts and conflicting edits. Record blockers and identify slices safe to run in parallel.
3. Map each active FR and SC to child issues or final acceptance in a compact table in the epic. List cross-slice scenarios with their expected outcomes for final verification. Ensure every FR has an implementation owner and every SC has a check. Resolve gaps, overlapping scope and dependency cycles before publication.
4. Prepare children using the [issue template](../carsale-issue/assets/issue-template.md). Include the epic, the shared spec link at its approved commit, the epic branch as base and PR target, applicable IDs, local checks and dependencies. Link shared constraints instead of copying requirements. On revision, match existing children by scope and IDs, retaining completed work and flagging changed acceptance.
5. Publish the agreed breakdown when authorized. Reuse or update matching issues, create missing GitHub sub-issues under the epic and record dependency links. Replace provisional references with issue numbers and verify parent links and coverage. Report links and any unresolved gaps. If publication is unavailable, return the proposed table and drafts with outstanding actions.

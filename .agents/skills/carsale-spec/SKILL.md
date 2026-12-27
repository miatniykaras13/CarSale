---
name: carsale-spec
description: "Draft or revise a CarSale specification for an issue, a shared epic or a feature brief."
---

# Write a CarSale specification

1. Start from the supplied issue, epic, brief or existing spec. Reuse an applicable shared spec across issues. Review linked decisions and inspect relevant code through `AGENTS.md` where evidence is missing.
2. Identify existing architecture constraints, contract owners, producers and consumers. Check relevant authorization, sensitive data, configuration failures, retries and recovery. Express their observable effects and link binding contracts. Leave general engineering conventions in `DEVELOPMENT.md`.
3. Use the [specification template](assets/spec-template.md). Keep the existing path on revision. For new specs use `docs/specs/<issue-or-epic-number>-<short-slug>.md`. For an unnumbered brief use the requested destination or return a draft in chat.
4. Keep FR and SC IDs stable across edits and reordering. Assign fresh IDs to new requirements and criteria. Retire removed IDs without reusing them. Flag affected issues and checks when changing agreed behavior.
5. Verify that each requirement can be checked through an observable scenario and each success criterion has a measurable outcome. When requirements or success criteria change, reset the status to Draft and present the changes and open decisions to the maintainer. Mark the spec Approved only after agreement. Preserve approval for editorial edits.
6. For an approved epic, follow [Epic Branch](../../../AGENTS.md#epic-branch). Verify the published spec on the epic branch, then pass its link and revision to `carsale-breakdown`. Reconcile affected children after approved changes.

The template follows the core sections of [GitHub Spec Kit's feature template](https://github.com/github/spec-kit/blob/eab9f1649e25a3c73bbe3e58d4de6028c5875daf/templates/spec-template.md), with CarSale issue references and scope fields.

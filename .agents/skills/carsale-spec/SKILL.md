---
name: carsale-spec
description: "Draft or revise a standalone CarSale specification from a GitHub issue or feature brief using the project template."
---

# Write a CarSale specification

1. Read the issue and relevant context using `AGENTS.md`. Verify existing behavior or contracts that affect acceptance. If unresolved product decisions call for an interview, offer [`$grill-me`](https://github.com/mattpocock/skills/blob/main/docs/productivity/grill-me.md) when it and its [`grilling`](https://github.com/mattpocock/skills/blob/main/skills/productivity/grilling/SKILL.md) dependency are installed.
2. Fill the [specification template](assets/spec-template.md). Add or revise `docs/specs/<issue-number>-<short-slug>.md` for an issue. For a brief without an issue number, use the requested destination or return the draft in chat.
3. Check that the draft describes observable behavior, including relevant roles and cross-service failures. Present it with the unresolved decisions that affect scope or behavior.

The template follows the core sections of [GitHub Spec Kit's feature template](https://github.com/github/spec-kit/blob/eab9f1649e25a3c73bbe3e58d4de6028c5875daf/templates/spec-template.md), with CarSale issue references and scope fields.

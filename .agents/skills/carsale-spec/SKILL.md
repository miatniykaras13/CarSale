---
name: carsale-spec
description: "Draft or revise a CarSale feature specification from a GitHub issue or feature brief using the project's Spec Kit-based Markdown template. Use during planning when the user requests a standalone specification or wants to agree on behavior across services."
---

# Write a CarSale specification

1. Read the issue and the linked context. Use the root `AGENTS.md` to locate the affected service guides and use `GLOSSARY.md` for domain terms. Confirm existing behavior against the code or its documented contract when it matters to an acceptance criterion.
2. Fill the [specification template](assets/spec-template.md). For an issue, save it as `docs/specs/<issue-number>-<short-slug>.md` or revise its existing spec. For a brief without an issue number, use the requested destination or return the draft in chat.
3. Prioritize user journeys. Give each a way to verify it independently and describe observable acceptance scenarios using Given, When, and Then. Number functional requirements and success criteria for easy reference in review. Cover relevant roles, invalid states, and cross-service failure behavior. Keep the spec focused on observable behavior and include key entities when the change involves data.
4. Record assumptions and scope boundaries. Ask the user to resolve open questions that change scope or expected behavior. Before handing over the draft, check that each requirement can be verified and that each success criterion has an observable outcome.
5. Present the draft and open decisions to the maintainer. The Planner hands the agreed spec to the Implementer after the maintainer authorizes implementation.

The template follows the core sections of [GitHub Spec Kit's feature template](https://github.com/github/spec-kit/blob/eab9f1649e25a3c73bbe3e58d4de6028c5875daf/templates/spec-template.md), with CarSale issue references and scope fields.

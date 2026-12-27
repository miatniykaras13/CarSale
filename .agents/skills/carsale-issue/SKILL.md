---
name: carsale-issue
description: "Create or refine a CarSale GitHub issue or epic from an idea, bug report or technical task."
---

# Prepare an issue or epic

1. Read the supplied issue or brief. Search open and closed GitHub issues by affected behavior and component. Reuse an existing match, link related work and flag any previously closed decision that changes the scope.
2. Follow the component links in `AGENTS.md`. Check the current behavior, relevant contracts and closest implementation patterns using `DEVELOPMENT.md`. Reuse current research where available.
3. Resolve questions from the code first. Ask the maintainer only about remaining choices that affect scope, behavior or acceptance. Use `grilling` if a deeper interview is useful and available.
4. Draft or refine the [issue template](assets/issue-template.md). Omit irrelevant sections. For a bug, include reproduction steps and actual behavior. For an issue without a spec, make the acceptance criteria independently testable. For a feature with a spec, summarize the outcome and link the spec when available. Keep an epic focused on the overall feature. For a child, link the parent and shared spec and name the epic branch as the PR target.
5. Check the target repository and preserve existing decisions. When authorized, create or update the GitHub item and return its link. Otherwise return the draft. If the existing item is sufficient, return its link without rewriting it.

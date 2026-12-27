## What is CarSale

CarSale is a car marketplace built with .NET microservices. Sellers create ads using a shared vehicle catalog and submit them for moderation. Buyers browse published ads.

## Find the relevant component

Start with the index for each affected component. Follow the links that match your task.

| If the change touches…                                            | Start here                                               |
| ----------------------------------------------------------------- | -------------------------------------------------------- |
| Ad lifecycle, moderation, listing queries, or ad photos           | [Ad Service](docs/agents/ad-service/README.md)           |
| Vehicle specifications, catalog configurations, or catalog photos | [Auto Catalog](docs/agents/auto-catalog/README.md)       |
| User profiles, profile photos, or ad snapshots on a profile       | [Profile Service](docs/agents/profile-service/README.md) |
| The file gRPC contract, streaming, thumbnails, or file storage    | [File Management](docs/agents/file-management/README.md) |
| Public REST routes, proxy forwarding, Swagger and Keycloak sign-in, or aggregate health | [API Gateway](docs/agents/api-gateway/README.md) |

## Shared context

- Read the [business glossary](GLOSSARY.md) when interpreting terms for ads, catalog configurations, snapshots, or user identity.
- Read the [architecture overview](README.md#architecture) when changing service boundaries, data ownership, or inter-service communication.
- Use the [local setup instructions](README.md#how-to-run) when you need to start the stack.
- Check the [.NET CI workflow](.github/workflows/dotnet.yml) when you need the SDK version or the exact commands CI runs.

## Working rules

- Read [Development conventions](DEVELOPMENT.md) when implementing or reviewing code changes.
- For code or configuration changes, open `TESTING.md` for every affected component and run the checks relevant to the change.
- When a change makes a documented rule, contract, or verification step inaccurate, update the affected guide in the same change.
- When editing `AGENTS.md`, role files, or skills, consult [`writing-for-agents`](https://github.com/mattpocock/skills/blob/main/skills/productivity/writing-for-agents/SKILL.md).
- Write all commit messages using [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/), for example `docs: define Codex SDD roles`.
- Name new issue branches `<type>/issue-<issue-number>`, for example `features/issue-103`, `docs/issue-115`, or `test/issue-98`.

## Spec-driven development

The main Codex chat is the Planner. Inspect the request and relevant code, then choose the smallest sufficient workflow. Reuse current artifacts and approvals. Start at the first missing or outdated step.

| Scale | When to use it | Planning steps |
| --- | --- | --- |
| Small | Clear criteria and an established pattern | [`carsale-issue`](.agents/skills/carsale-issue/SKILL.md). The issue's acceptance criteria are the contract. |
| Medium | Complex behavior, business rules or failures that fit one PR | `carsale-issue` → [`carsale-spec`](.agents/skills/carsale-spec/SKILL.md). Commit the approved spec separately as the first commit on the issue branch before implementation. |
| Large | A feature needs several independently verifiable changes | `carsale-issue` (epic) → `carsale-spec` → [Epic Branch](#epic-branch) → [`carsale-breakdown`](.agents/skills/carsale-breakdown/SKILL.md). |

### Epic Branch

1. Create `epic/issue-<epic-number>` from `main`. Commit the approved shared spec as its first commit and push it before breaking down the epic.
2. Start each child branch from the latest epic branch after its blockers merge. Target the epic branch for child PRs and use it as the review base. Keep approved spec revisions on the epic branch.
3. After all children merge, verify the integrated branch against the full spec, including end-to-end scenarios and shared success criteria. Present one epic PR into `main` with the results. Close the epic after maintainer acceptance and merge.

### Delivery

1. Obtain maintainer approval for new or changed requirements. Each issue gets its own branch and PR. Standalone PRs target `main`. Children inherit the approved shared spec and follow Epic Branch.
2. Give the [Implementer](.codex/agents/implementer.toml) the issue, branch, applicable spec IDs and shared constraints. Pass references instead of planning history.
3. Give a separate [Reviewer](.codex/agents/reviewer.toml) the same scope, diff range and verification results. Route findings to the Implementer. Return fixes with finding IDs, the new diff range and updated checks.
4. Present the draft PR and verification results to the maintainer for acceptance and merge.

Run this cycle per child. Parallel work requires independent changes without conflicts and isolated Git worktrees.

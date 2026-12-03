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

For changes to [shared code](src/BuildingBlocks) or a shared contract, identify the affected consumers and read their service indexes.

## Shared context

- Read the [business glossary](GLOSSARY.md) when interpreting terms for ads, catalog configurations, snapshots, or user identity.
- Read the [architecture overview](README.md#architecture) when changing service boundaries, data ownership, or inter-service communication.
- Use the [local setup instructions](README.md#how-to-run) when you need to start the stack.
- Check the [.NET CI workflow](.github/workflows/dotnet.yml) when you need the SDK version or the exact commands CI runs.

## Working rules

- Follow the affected service's project and feature layout. Use [`.editorconfig`](.editorconfig) for C# style.
- For code or configuration changes, open `TESTING.md` for every affected component and run the checks relevant to the change.
- When a change makes a documented rule, contract, or verification step inaccurate, update the affected guide in the same change.
- When editing `AGENTS.md`, role files, or skills, consult [`writing-for-agents`](https://github.com/mattpocock/skills/blob/main/skills/productivity/writing-for-agents/SKILL.md).
- Write all commit messages using [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/), for example `docs: define Codex SDD roles`.
- Name new issue branches `<type>/issue-<issue-number>`, for example `features/issue-103`, `docs/issue-115`, or `test/issue-98`.

## Spec-driven development

1. Plan in the main Codex chat. Agree on requirements with the maintainer using the issue or a standalone spec from [`$carsale-spec`](.agents/skills/carsale-spec/SKILL.md).
2. After maintainer approval, delegate the agreed requirements and branch to the [Implementer](.codex/agents/implementer.toml).
3. Pass the diff and verification results to a separate [Reviewer](.codex/agents/reviewer.toml). Route findings to the Implementer and return the fixes for review.
4. Present the draft PR and verification results to the maintainer for acceptance and merge.

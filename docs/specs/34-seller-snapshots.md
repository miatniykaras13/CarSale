# Manage per-ad seller contacts and remove ads when a profile is deleted

**Epic** · [CarSale #34](https://github.com/miatniykaras13/CarSale/issues/34)

**Status** · Approved

## User scenarios and testing

### Create and edit an ad on someone else's behalf (P1)

**Independent check** · With Profile Service offline, sign in and call `POST /api/ads` without a body. Verify the draft has an owner and empty contact fields. Then send `PATCH /api/ads/{id}` with `application/merge-patch+json` and the following body.

```json
{
  "seller": {
    "displayName": "Иван",
    "phone": { "number": "+375291234567" }
  }
}
```

- **Given** a valid request below the limit with no draft, **when** creation succeeds, **then** the response is `201`, the owner is the JWT subject and both contact fields are null.
- **Given** an existing draft below the limit, **when** the owner submits another creation request, **then** the response is `200` with the original ID and unchanged contacts.
- **Given** two ads under one account, **when** the owner edits one through `PATCH /ads/{id}`, **then** only that ad changes. Subsequent edits to the profile leave both ads unchanged.

- **Given** an otherwise ready draft or denied ad, **when** its owner submits it with either contact missing, **then** the status stays unchanged. After the owner fills both fields, submission moves it to PENDING.

### Delete a profile permanently (P1)

**Independent check** · Prime the detail cache for two owners with identical contact values. Delete one profile through `DELETE /api/profiles/me`. Repeat with an administrator calling `DELETE /api/profiles/{id}` on another fixture.

- **Given** a committed deletion, **when** Ad Service processes it, **then** every ad owned by the deleted account is physically removed, including ads listing another person's contacts. The other owner's ads remain available.
- **Given** ads with photos, **when** file cleanup completes, **then** File Management has removed the originals and all generated thumbnails. Files referenced by surviving ads remain available.
- **Given** a failed or rolled-back profile deletion, **then** the ads and their photos remain intact.

### See each ad's contacts on my profile (P1)

**Independent check** · Compare two ads with their entries in `GET /api/profiles/me/ads` by ad ID after creation and editing.

- **Given** a published ad and a draft, **when** a visitor reads `GET /api/profiles/{id}/ads`, **then** the visitor sees only the published ad and its contacts. The owner sees both ads through `GET /api/profiles/me/ads`.

### Edge cases

- At the three-ad limit, a valid request returns `409` even if a draft exists.
- A profile may still be awaiting registration. Draft creation remains available and summary delivery must tolerate that delay.
- Exercise a deletion during draft creation, a duplicate deletion and a late summary after deletion. None may leave an orphaned ad or recreate a profile.

### Upgrade an existing installation (P1)

**Independent check** · Compare all ad IDs, owner IDs, contact values (including nulls) and ad photo references before and after migration. Keep the existing data intact.

## Requirements

### Functional requirements

- **FR-001** · Authenticate `POST /ads` without a request body. Use the validated Keycloak subject as the only source of ownership. Set `CreatedBy` to `"system"` on new ads. Preserve the three-ad limit before draft reuse. Return an existing draft without modifying it. Make no Profile Service call and remove the obsolete lookup stub, client wiring and unused lookup contracts.
- **FR-002** · Rename `SellerSnapshot` to `SellerContact`. Initialize only `SellerId` from the JWT. Persist `DisplayName` and `PhoneNumber` as null until supplied by the owner. Keep profile photos and registration dates out of ad contacts and events.
- **FR-005** · Use MassTransit over RabbitMQ for ad summaries from Ad Service to Profile Service and profile deletion events from Profile Service to Ad Service. Deliver committed changes reliably across temporary broker or consumer downtime. Handle duplicates, reordering and replay without stale summaries or resurrected data. Rolled-back operations produce no effects. Document recovery for failed deliveries.
- **FR-006** · After propagation, cached details and list responses must agree. Keep the existing public seller response fields and access checks.
- **FR-009** · Seed matching profiles for the six demo sellers using stable account IDs. Preserve existing ad IDs, owners, contacts and statuses. Repeated seeding must preserve edits and avoid duplicates. Each service writes only its own database.
- **FR-010** · Persist nullable `displayName` and `phoneNumber` on each Profile Service `AdSnapshot` and expose both as strings in `AdSnapshotDto`. Copy the ad's effective name and E.164 phone, including nulls. Never substitute the owner's profile values for missing ad contacts. Existing rows remain readable before backfill.
- **FR-011** · Project existing and new ads into the owner's profile by account and ad ID. Update the summary after contact edits, status changes, ordinary deletion and restoration. Preserve profile fields. A delayed summary must never create a profile. Support delivery after delayed registration.
- **FR-012** · Return all of the owner's summaries through authenticated `/profiles/me/ads`. Restrict `/profiles/{id}/ads` to public ad statuses (PUBLISHED, ARCHIVED and SOLD). Do not expose private ads or their contacts through that route.
- **FR-013** · Rename `SellerSnapshots` to `SellerContacts` in place through a forward migration. Rename affected keys, constraints and indexes. Remove only the seller's `ImageId` and `RegistrationDate` columns. Update the EF Core mapping and current model snapshot. Preserve historical migrations, every ad ID, owner ID, contact value and ad photo.
- **FR-014** · Apply `SellerContact` naming throughout the aggregate, factories, handlers, queries, integration contracts, both `SellerContactDto` types, `SellerContactFaker`, seeders, files, tests, OpenAPI schemas, glossary and guides. Preserve public JSON names and shapes, including `seller` in reads and edits. Keep the separate Profile Service `AdSnapshot` name.
- **FR-015** · Use owner-only `PATCH /ads/{id}` to set `seller.displayName` and `seller.phone.number` together or separately. Omitted fields retain their values. Drafts may have incomplete contacts. Reject supplied invalid values with `400` and no write. A complete contact requires a nonblank 1–50 character name and valid E.164 phone. Document bodyless creation and contact editing in OpenAPI and the creation guide.
- **FR-016** · Profile deletion is the only profile change consumed by Ad Service. After a successful self-service or admin deletion, Profile Service publishes the deleted owner's Keycloak ID, even when the route takes a local profile ID. Exclude credentials and contact data. Profile edits never alter ads.
- **FR-017** · On profile deletion, physically delete every matching ad and dependent database row, including contacts and photo references, across all statuses and expiry dates. Invalidate cached results. Prevent restoration and ensure concurrent creation leaves no surviving ad for the deleted owner. Preserve unrelated accounts and ordinary ad deletion semantics.
- **FR-018** · Remove original ad photos and all their thumbnails through File Management's existing `DeleteFile` operation on each distinct original. Preserve files still referenced by surviving ads. Retain pending file IDs durably until cleanup succeeds, including across service outages and restarts. Replaying a completed deletion is safe. Ordinary soft deletion retains photos for restoration.
- **FR-019** · Check contact completeness only on submission for moderation, including resubmission from DENIED. Reject incomplete contacts without changing state or emitting submission events. Preserve the existing publication, resume and published-ad editing rules.

### Key entities

- **Account** · The Keycloak subject identifies the owner across services. Profile Service owns the separate local profile ID.
- **Seller contact (`SellerContact`)** · Ad Service owns each ad's submitted name and phone. They may identify someone other than the account holder.
- **Ad snapshot (`AdSnapshot`)** · Profile Service stores the summary and contacts of an ad under its owner's profile.

## Success criteria

- **SC-001** · Create drafts under two JWT subjects with Profile Service unavailable. Verify zero profile lookups, null contact fields, `CreatedBy = "system"` and JWT ownership even if the body attempts to supply a different owner. Missing or invalid authentication returns `401` with zero inserts.
- **SC-004** · Verify both message directions using MassTransit and RabbitMQ. Reverse and replay summary deliveries, stop and restart the consumer, interrupt broker availability and replay a profile deletion. Verify the latest committed summaries for surviving owners and no resurrection for deleted owners.
- **SC-007** · Run seeding twice on fresh and previously seeded databases. Each of the six demo ads resolves to one matching profile. Verify stable IDs, preserved manual edits and no duplicates or changes to unrelated accounts.
- **SC-008** · Compare stored and returned summaries with their source ads before and after updates, including null fields, delayed deliveries and replay. Verify one row per ad, correct contacts and unchanged profile contact fields. After delivery, verify `GET /profiles/me/ads` returns all of the authenticated owner's ads and `GET /profiles/{id}/ads` returns exactly those in `PUBLISHED`, `ARCHIVED` or `SOLD` status.
- **SC-009** · Initialize a fresh PostgreSQL database and upgrade a populated one. Both schemas contain `SellerContacts` without the two removed columns. Neither contains `SellerSnapshots` or keys, constraints or indexes bearing its name. Compare all recorded values from the upgrade scenario, then create and edit a draft. Verify public Ad Service response shapes and ad photo references in both installations.
- **SC-010** · Check active source, filenames, EF Core model, tests, OpenAPI and documentation for obsolete seller snapshot names. Allow historical migrations and explicit rename references. Verify list, detail and merge-patch JSON contracts remain compatible.
- **SC-011** · PATCH drafts with valid E.164 numbers and 1- and 50-character names. Verify partial edits preserve omitted values. Blank and 51-character names and malformed numbers return `400` without changes. Exercise draft reuse and limit cases. Edit one ad and then the profile. Check list, cached detail and profile summary values for both ads.
- **SC-012** · Exercise both deletion routes with distinct local and Keycloak IDs. Across fixtures covering every status, including expired and already deleted ads, verify zero matching ads and dependent rows, detail `404`, empty list results for those IDs and failed restoration. Verify other owners are unaffected.
- **SC-013** · Race draft creation with deletion, deliver a late summary and retry deletion. Verify no remaining ads or recreated profile. Verify failed and rolled-back profile deletions leave all ads unchanged.
- **SC-014** · For each profile deletion route, record original and thumbnail IDs for multiple photos. After cleanup, verify zero corresponding MinIO objects and SQLite rows and gRPC `NotFound` from `GetDownloadLink` for each ID. Verify a surviving ad's files remain downloadable, including a shared fixture.
- **SC-015** · Interrupt File Management after partial cleanup, restart the consumer and replay deletion. Verify cleanup finishes for all pending files without recreating ads. Repeat ordinary soft deletion and restoration separately and confirm the photos remain accessible.
- **SC-016** · From DRAFT and DENIED, submit otherwise valid ads with neither field, name only, phone only and both fields. Only the complete pair permits PENDING. Verify failed submissions leave the status and events unchanged and that publication and resume retain their existing rules.

## Scope

- **Approved decisions** · Create drafts with the owner ID alone. Collect seller contacts through PATCH before submission for moderation. Use the JWT only for authentication and ownership. Rename the domain type and table to `SellerContact` and `SellerContacts`. Physically delete all ads and their original photos and thumbnails on profile deletion.

## References

- [File deletion contract](../agents/file-management/ARCHITECTURE.md) and [thumbnail cleanup checks](../agents/file-management/TESTING.md#check-thumbnails-and-cleanup)
- [Self-service deletion](../../src/Services/ProfileService/ProfileService.Application/Commands/DeleteMyProfile/DeleteMyProfileCommandHandler.cs) and [admin deletion](../../src/Services/ProfileService/ProfileService.Application/Commands/DeleteProfileById/DeleteProfileByIdCommandHandler.cs)
- [Ad snapshot](../../src/Services/ProfileService/ProfileService.Domain/ValueObjects/AdSnapshot.cs), [response DTO](../../src/Services/ProfileService/ProfileService.Application/Dtos/AdSnapshotDto.cs) and [public query](../../src/Services/ProfileService/ProfileService.Application/Queries/GetProfileAdsById/GetProfileAdsByIdQueryHandler.cs)
- [Ad seeds](../../src/Services/AdService/AdService.Infrastructure.Postgres/Extensions/DbContextExtensions.cs) and [profile seeds](../../src/Services/ProfileService/ProfileService.Infrastructure.Postgres/Extensions/DbContextExtensions.cs)
- [Ad lifecycle](../agents/ad-service/DOMAIN.md) and [profile identity](../agents/profile-service/DOMAIN.md)
- [Draft creation](../../src/Services/AdService/AdService.Application/Commands/CreateAd/CreateAdHandler.cs) and [seller edits](../../src/Services/AdService/AdService.Application/Commands/MergePatchAd/MergePatchAdHandler.cs)

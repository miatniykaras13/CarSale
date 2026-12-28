# Profile Service architecture

Profile Service follows Clean Architecture. `ProfileService.Application` places feature folders under `Commands` and `Queries`.

## Where changes enter

[`ProfileService.Web/Program.cs`](../../../src/Services/ProfileService/ProfileService.Web/Program.cs) starts the host and maps Carter routes. Carter modules live in [Presenters](../../../src/Services/ProfileService/ProfileService.Presenters/Endpoints). The application layer coordinates the aggregate and its persistence, identity, and file storage interfaces. Public response DTOs live in [`ProfileService.Application/Dtos`](../../../src/Services/ProfileService/ProfileService.Application/Dtos).

## Demo profiles

The [demo sellers](../../../src/BuildingBlocks/BuildingBlocks/Seeding/DemoSeller.cs) match the seven users in the [Keycloak realm](../../../keycloak/realm/realm-export.json) by account ID. Profile Service seeds only an empty profile table. Each profile gets a separate local ID. See [demo sign-in](../../../README.md#demo-accounts) for the verification steps.

## Registration delivery

After a user completes self-registration, Keycloak publishes a registration event to RabbitMQ. Profile Service consumes the [registration event](../../../src/BuildingBlocks/BuildingBlocks.Messaging/Events/ProfileService/RegistrationEvent.cs) through [MassTransit](../../../src/Services/ProfileService/ProfileService.Infrastructure.MessageBus/EventHandlers/RegistrationEventHandler.cs) and creates a profile only if the account has none. Repeat deliveries leave existing profiles unchanged.

### Inspect and replay

Profile Service retries temporary failures and sends unresolved events to an error queue for review. After fixing the cause, operators can verify the Keycloak account, replay the registration and confirm that the profile exists.

## Ad summary delivery

The [MassTransit consumer](../../../src/Services/ProfileService/ProfileService.Infrastructure.MessageBus/EventHandlers/AdSummaryChangedHandler.cs) receives [ad summaries](../../../src/BuildingBlocks/BuildingBlocks.Messaging/Events/AdService/AdSummaryChanged.cs) from Ad Service on `profile-ad-summaries`. It uses MassTransit envelopes. Keycloak raw JSON is confined to the registration queue.

[Projection](../../../src/Services/ProfileService/ProfileService.Infrastructure.Postgres/Data/AdSnapshotProjection.cs) serializes deliveries, registration and deletion using a PostgreSQL transaction lock on the account ID. Each ad accepts only a higher revision. Legacy rows start at revision zero with null contacts. If the account has no profile, `PendingAdSnapshots` stores the newest summary per ad until registration attaches it in the same transaction as the profile insert. Deletion records the account ID in `DeletedProfiles`, discards pending summaries and prevents late deliveries from storing contacts. A delayed registration for a deleted account also checks this marker under the lock and produces a single `account_missing` report without retries. Summary delivery never creates a profile or modifies its contact or audit fields.

### Recover and replay summaries

1. On the [producer](../ad-service/ARCHITECTURE.md#ad-summaries), check `SELECT count(*) FROM "AdSummaryOutbox" WHERE "Pending";`. Restore RabbitMQ connectivity and confirm the backlog drains. A stopped consumer leaves messages queued durably. Restart Profile Service to resume.
2. Check `profile-ad-summaries_error` if delivery still fails after retries. Restrict access to queues and pending rows because they contain contact data. Keep message bodies out of logs. Repair the underlying failure and move the original envelope back to the main queue with headers intact. Duplicate and stale revisions are ignored.
3. For a missing profile, check `PendingAdSnapshots` by owner ID and recover registration first. Never remove a deletion marker to force replay.
4. To rebuild from the authoritative ad, run the following parameterized statement in the Ad Service database with the affected ad ID. Verify the owner’s `GET /profiles/me/ads` after delivery. A replay increments the revision so it can also repair the current row.

```sql
UPDATE "AdSummaryOutbox"
SET "Pending" = true, "Revision" = "Revision" + 1
WHERE "AdId" = $1;
```

## Follow a profile picture replacement

1. [`PUT /profiles/me/picture`](../../../src/Services/ProfileService/ProfileService.Presenters/Endpoints/Put/UpdateMyProfilePicture.cs) requires authentication, reads the Keycloak account ID from the principal, and passes the multipart file stream to MediatR.
2. The [picture update handler](../../../src/Services/ProfileService/ProfileService.Application/Commands/UpdateMyProfilePicture/UpdateMyProfilePictureCommandHandler.cs) finds the profile by `KeycloakId`, checks the stream and configured size limit, and uploads the image through the File Management client.
3. The handler saves the new file ID in PostgreSQL before attempting to delete a different previous picture. On `DbUpdateException`, it attempts to delete the newly uploaded file and rethrows. File cleanup is best effort.
4. [`GET /profiles/me`](../../../src/Services/ProfileService/ProfileService.Application/Queries/GetMyProfile/GetMyProfileQueryHandler.cs) reads the saved file ID and asks File Management for a temporary download URL.

## Infrastructure and contracts

| Boundary | Where to start |
| --- | --- |
| PostgreSQL | [`AppDbContext`](../../../src/Services/ProfileService/ProfileService.Infrastructure.Postgres/Data/AppDbContext.cs) and [profile mapping](../../../src/Services/ProfileService/ProfileService.Infrastructure.Postgres/Data/Configurations/UserProfileConfiguration.cs) define profile persistence. The host [applies migrations on startup](../../../src/Services/ProfileService/ProfileService.Web/ApiExtensions.cs). |
| Keycloak | [Web authentication and authorization](../../../src/Services/ProfileService/ProfileService.Web/DependencyInjection.cs) validate bearer tokens and define the admin role `profile-service-admin`. Profile edits and account deletion call the [Keycloak admin adapter](../../../src/Services/ProfileService/ProfileService.Infrastructure.Keycloak/Services/AdminKeycloakService.cs) before saving the local change. |
| File Management | The [file storage adapter](../../../src/Services/ProfileService/ProfileService.Infrastructure.FileStorage/MinioFileStorage.cs) uses the [gRPC contract](../../../src/Services/FileManagement/FileManagement.Grpc/Protos/file_manager.proto) to upload, fetch a download link, and delete profile pictures. |
| Ad Service | Profile endpoints read the ad snapshots stored on each profile. Ad Service creates drafts with only the owner ID in the seller contact. Owners supply ad-specific contact details via merge patch. |

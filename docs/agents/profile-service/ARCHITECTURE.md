# Profile Service architecture

Profile Service follows Clean Architecture. `ProfileService.Application` places feature folders under `Commands` and `Queries`.

## Where changes enter

[`ProfileService.Web/Program.cs`](../../../src/Services/ProfileService/ProfileService.Web/Program.cs) starts the host and maps Carter routes. Carter modules live in [Presenters](../../../src/Services/ProfileService/ProfileService.Presenters/Endpoints). The application layer coordinates the aggregate and its persistence, identity, and file storage interfaces. Public response DTOs live in [`ProfileService.Application/Dtos`](../../../src/Services/ProfileService/ProfileService.Application/Dtos).

## Registration delivery

The [Keycloak 26.0.0 provider](../../../keycloak/registration-listener) publishes a persistent JSON message after a successful self-registration commits in `carsale`. The provider and [registration worker](../../../src/Services/ProfileService/ProfileService.Web/Registrations) declare the same durable queue, `profile-registrations`, bound by name to the default exchange. A failed or unconfirmed publication leaves the account intact. Check the listener logs before investigating the consumer. Reconciliation of missed publications is deferred to [#118](https://github.com/miatniykaras13/CarSale/issues/118).

The [handler](../../../src/Services/ProfileService/ProfileService.Application/Commands/RegisterProfile) checks for an existing profile before reading the account through the Keycloak Admin API. PostgreSQL enforces unique subjects and usernames. A conflicting insert succeeds as a duplicate only if the subject already exists. The worker acknowledges successful creation after commit. If it stops earlier, RabbitMQ redelivers the message.

After three retries, the worker checks PostgreSQL and the Admin API independently of the failing account. During an outage, registration processing pauses and unfinished work stays in RabbitMQ. Both checks must pass before processing resumes. Permanent errors and exhausted isolated failures go to `profile-registrations_error` with a reason and available IDs. The worker waits for broker confirmation before acknowledging the original.

### Inspect and replay

1. In [RabbitMQ management](http://localhost:15672), open **Queues and Streams**, select `profile-registrations_error` and use **Get messages** with requeue enabled. Inspect `reason`, `eventId` and `keycloakUserId`. The error contains no original account data.
2. Resolve the cause and verify the subject in the configured realm. If the subject is missing from the error, recover it from a trusted source before proceeding. Never guess a subject or change an existing profile to force a replay.
3. Open `profile-registrations` and publish a persistent message with content type `application/json`. Use a new UUID and the current UTC time for this manual delivery. Replace the sample subject with the verified account ID.

   ```json
   {
     "eventId": "0cc9eae8-68d9-43ce-ad6a-172685906adb",
     "schemaVersion": 1,
     "occurredAt": "2026-12-13T10:00:00Z",
     "realm": "carsale",
     "type": "REGISTER",
     "keycloakUserId": "54db9907-8652-4751-a161-f8a7b06ce17c"
   }
   ```

4. Verify one row in `"UserProfiles"` for that `"KeycloakId"` and check for a new error. Keep unrelated failures available for investigation.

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
| Ad Service | Profile endpoints read the ad snapshots stored on each profile. Ad Service currently uses an [in-process seller profile stub](../../../src/Services/AdService/AdService.Infrastructure.ProfileService/ProfileServiceClient.cs) when creating drafts. |

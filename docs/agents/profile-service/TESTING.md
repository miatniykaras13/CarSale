# Profile Service testing

Run tests from the repository root with the .NET 9 SDK. The application tests use [EF Core InMemory](../../../src/Services/ProfileService/ProfileService.Tests/Support/ProfileTestDatabase.cs) and mock Keycloak and file storage where needed. Use the local stack to check HTTP authorization, PostgreSQL behavior, and calls to real services.

## Choose a check

| If you change… | Start with |
| --- | --- |
| Profile validation, audit data, or snapshot rules | [`UserProfileTests`](../../../src/Services/ProfileService/ProfileService.Tests/Unit/UserProfileTests.cs) |
| Profile or snapshot lookups by local ID or Keycloak ID | [Profile queries](../../../src/Services/ProfileService/ProfileService.Tests/Application/GetProfileQueryTests.cs) and [ad snapshot queries](../../../src/Services/ProfileService/ProfileService.Tests/Application/GetProfileAdsQueryTests.cs) |
| Profile edits or account deletion | [Profile update tests](../../../src/Services/ProfileService/ProfileService.Tests/Application/UpdateMyProfileCommandTests.cs) and [deletion tests](../../../src/Services/ProfileService/ProfileService.Tests/Application/DeleteProfileCommandTests.cs) |
| Picture replacement or cleanup | [Picture update tests](../../../src/Services/ProfileService/ProfileService.Tests/Application/UpdateMyProfilePictureCommandTests.cs) and the manual picture check below. |

## Run automated checks

```sh
dotnet test ./src/Services/ProfileService/ProfileService.Tests/ProfileService.Tests.csproj
```

To target a test class, append `--filter FullyQualifiedName~UserProfileTests` and substitute the relevant class name. The [CI workflow](../../../.github/workflows/dotnet.yml) runs this project with PostgreSQL and RabbitMQ.

## Verify ad summaries

Set the two integration variables described below. Run `dotnet test ./src/Services/ProfileService/ProfileService.Tests --filter FullyQualifiedName~AdSummaryTests`. The [cross-service tests](../../../src/Services/ProfileService/ProfileService.Tests/Integration/AdSummaryTests.cs) use separate PostgreSQL schemas and unique durable queues. They exercise backfill, a legacy upgrade, a rollback, delayed registration, an offline consumer, repeated and out-of-order deliveries, nullable contacts, soft deletion, restoration and a late delivery after profile deletion. They prime the FusionCache detail entry and compare both ads across detail, list and owner summary after editing the ad and then the profile. Registration tests exercise a delayed Keycloak response and a replay after deletion. [Query tests](../../../src/Services/ProfileService/ProfileService.Tests/Application/GetProfileAdsQueryTests.cs) check contact visibility.

For a real broker outage, use a disposable stack. Prime an ad detail, stop RabbitMQ and edit the contact. Verify the matching `AdSummaryOutbox` row remains pending. Restart RabbitMQ and verify the row clears. Compare list, detail and owner summary for both the edited and untouched ads. Edit the profile phone and verify both ads retain their own contacts. Follow the [replay guide](ARCHITECTURE.md#recover-and-replay-summaries) and check one summary per ad.

## Verify registration and recovery

The [registration integration tests](../../../src/Services/ProfileService/ProfileService.Tests/Integration/RegistrationTests.cs) require a disposable PostgreSQL server and RabbitMQ on the default virtual host. Set `PROFILE_SERVICE_TEST_POSTGRES` to an Npgsql connection string for the `postgres` database with permission to create databases. Set `PROFILE_SERVICE_TEST_RABBITMQ` to an AMQP URI including credentials. Run the test command above. Without both settings these tests are skipped. The suite disables connections to its own test databases and substitutes the Keycloak HTTP endpoint.

Use a fresh disposable Compose project for the following checks. The [delivery guide](ARCHITECTURE.md#registration-delivery) describes queue inspection and replay.

1. Sign in through Swagger with the seeded account. Then log out and select **Register**. Try an empty phone, `+0123456`, five digits and sixteen digits. Expect validation errors and no registration message. Register with a unique username and `+123456`. Within 30 seconds, expect one profile via `GET /api/profiles/me`. Compare its account fields, null picture and local ID with the database row for the token subject.
2. Replace the phone using `PUT /api/profiles/me` and all required fields. Replay the registration and verify the same local ID and edited number. The Keycloak account must retain the original number.
3. Stop `profileservice.web`, register another user and inspect the queued message with requeue enabled. Expect only the six contract fields. Start the service and verify automatic creation. Repeat with `profileservicedb` stopped during delivery. Register several users, wait through multiple dependency checks, then restore the database. Repeat with a consumer restart and check that all profiles appear once and the error queue stays empty.
4. Stop `rabbitmq` and register a different account. Confirm successful sign-in and a publication warning in the Keycloak logs. Check that the warning contains no credentials, tokens or profile fields. Restart RabbitMQ. This missed publication requires separate recovery.

## Check a profile on the local stack

1. Start the stack using the [root README](../../../README.md#how-to-run). Use a disposable development instance with a [seeded local profile](../../../src/Services/ProfileService/ProfileService.Infrastructure.Postgres/Extensions/DbContextExtensions.cs) and its matching account in the imported Keycloak realm. Open the [shared Swagger UI](../../../README.md#api-requests-and-swagger) and select Profile Service.
2. Call `GET /api/profiles/me` without a token and expect `401`. Sign in as the seeded account and repeat the request. Expect `200` with the profile's local `id`. Use that ID for `GET /api/profiles/{id}/short` and expect the same ID and username.
3. For changes to account fields, use `PUT /api/profiles/me` with all required fields and change `name`. Expect `204`. Check the new name in `GET /api/profiles/me` and in the account's first name in Keycloak.
4. For picture changes, send a small image in the multipart field `file` to `PUT /api/profiles/me/picture`. Expect `200` with a file ID. Repeat `GET /api/profiles/me` and open the returned `picture` URL to check that it serves the uploaded image.

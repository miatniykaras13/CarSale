# Ad Service testing

Run commands from the repository root with the .NET 9 SDK. Use the [root README](../../../README.md#how-to-run) to start the local stack for manual API checks.

## Choose a check

| If you change… | Start with |
| --- | --- |
| Ad states, moderation, or aggregate validation | Run the [aggregate tests](../../../src/Services/AdService/AdService.Tests/Unit/AdTests.cs). Check both the expected state and relevant domain events. |
| Draft creation, seller contacts, or ownership | Run the [draft creation tests](../../../src/Services/AdService/AdService.Tests/Integration/CreateAdTests.cs) with a PostgreSQL connection. The test host uses signed JWTs and starts without Profile Service. |
| Listing filters, visibility, paging, or image enrichment | Run the [PostgreSQL pagination tests](../../../src/Services/AdService/AdService.Tests/Integration/AdsPaginationTests.cs). These exercise `GET /ads` with real PostgreSQL and a test file-storage implementation. |
| Car option pagination | On a local stack, check that `GET /api/car-options` accepts `pageSize=0` and `100` and returns `400` for `pageSize=101`. |
| HTTP authorization, real image uploads, or publication across services | Use the manual workflow below with the local stack and separate seller and moderator accounts. |

## Run automated checks

For aggregate changes, run the unit tests without external services.

```sh
dotnet test ./src/Services/AdService/AdService.Tests/AdService.Tests.csproj --filter FullyQualifiedName~AdTests
```

For listing or draft creation changes, set `AD_SERVICE_TEST_POSTGRES` to a local test PostgreSQL connection string in the shell that runs the tests. The user must be able to create databases because the fixture creates and removes a temporary database per test class. An unset variable makes xUnit skip these tests.

```sh
dotnet test ./src/Services/AdService/AdService.Tests/AdService.Tests.csproj --filter FullyQualifiedName~AdsPaginationTests
dotnet test ./src/Services/AdService/AdService.Tests/AdService.Tests.csproj --filter FullyQualifiedName~CreateAdTests
```

The [.NET CI workflow](../../../.github/workflows/dotnet.yml) builds `AdService.Web` and runs the full test project with PostgreSQL configured. To match the CI test selection locally, keep `AD_SERVICE_TEST_POSTGRES` set and run the test command without a filter.

## Check ad summary delivery

Run the [cross-service tests and outage check](../profile-service/TESTING.md#verify-ad-summaries) for changes to the outbox, projection or broker topology.

## Exercise publication on the local stack

1. Open the [shared Swagger UI](../../../README.md#api-requests-and-swagger), select Ad Service, and sign in as a seller and follow the [publication walkthrough](../../../README.md#example-publishing-a-volkswagen-passat-ad) to select a vehicle, enter the required details, and upload a photo for a seller-owned draft.
2. Clear the phone via `PATCH /api/ads/{adId}` with `{"seller":{"phone":null}}`. As the owner, call `POST /api/ads/{adId}/submit` and expect `409`. Restore the phone via merge patch and repeat submission. Expect `200`. Attempt `POST /api/ads/{adId}/publish` with the same seller account without moderator or admin privileges and expect `403`.
3. Sign in as a moderator and publish the ad. Expect `200`. As an anonymous caller, fetch the ad and its images. The ad is `PUBLISHED`, and the image links resolve to the uploaded photo or its thumbnails.

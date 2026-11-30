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

To target a test class, append `--filter FullyQualifiedName~UserProfileTests` and substitute the relevant class name. Run this project explicitly. The [current CI workflow](../../../.github/workflows/dotnet.yml) runs the Ad Service test project.

## Check a profile on the local stack

1. Start the stack using the [root README](../../../README.md#how-to-run). Use a disposable development instance with a [seeded local profile](../../../src/Services/ProfileService/ProfileService.Infrastructure.Postgres/Extensions/DbContextExtensions.cs) and its matching account in the imported Keycloak realm. Open the [shared Swagger UI](../../../README.md#api-requests-and-swagger) and select Profile Service.
2. Call `GET /api/profiles/me` without a token and expect `401`. Sign in as the seeded account and repeat the request. Expect `200` with the profile's local `id`. Use that ID for `GET /api/profiles/{id}/short` and expect the same ID and username.
3. For changes to account fields, use `PUT /api/profiles/me` with all required fields and change `name`. Expect `204`. Check the new name in `GET /api/profiles/me` and in the account's first name in Keycloak.
4. For picture changes, send a small image in the multipart field `file` to `PUT /api/profiles/me/picture`. Expect `200` with a file ID. Repeat `GET /api/profiles/me` and open the returned `picture` URL to check that it serves the uploaded image.

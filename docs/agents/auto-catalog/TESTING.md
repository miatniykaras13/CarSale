# Auto Catalog testing

Run build commands from the repository root with the .NET 9 SDK. Use the [root README](../../../README.md#how-to-run) to start the local stack. Select Auto Catalog in the [shared Swagger UI](../../../README.md#api-requests-and-swagger) for manual checks.

## Choose a check

| If you change… | Start with |
| --- | --- |
| Catalog reads, filters, or seeded data | Build the Web project and run the public read check below. |
| Car configuration search or index refresh | Run the [search checks](#check-car-configuration-search) on a disposable local stack. |
| Catalog validation or admin authorization | Use a disposable local stack. Submit a brand update with a signed-in user who lacks `auto-catalog-admin` and expect `403`. Run the update as a catalog admin to check the write and readback. |
| A RabbitMQ event or its payload | Run the brand rename check below and verify the affected [Ad Service checks](../ad-service/TESTING.md). |
| Car photos or the file contract | As a catalog admin on a disposable local stack, upload a test image with `PUT /api/cars/{id}/image` using multipart field `file`. Expect `200` and an image ID. Fetch `GET /api/cars/{id}` and open the returned `photoUrl` to confirm it serves the uploaded image. |

## Build

```sh
dotnet build ./src/Services/AutoCatalog/AutoCatalog.Web/AutoCatalog.Web.csproj
```

The [.NET CI workflow](../../../.github/workflows/dotnet.yml) restores and builds the Web project. Use manual API checks for Auto Catalog behavior.

## Read seeded catalog data

1. Start the local stack and select Auto Catalog in Swagger. Call [`GET /api/brands`](../../../src/Services/AutoCatalog/AutoCatalog.Application/Brands/GetBrands/GetBrandsEndpoint.cs) without a token.
2. Expect `200` and a nonempty JSON list on a freshly seeded database. Take an ID from that list and call [`GET /api/brands/{id}`](../../../src/Services/AutoCatalog/AutoCatalog.Application/Brands/GetBrandById/GetBrandByIdEndpoint.cs). Expect `200` with the same name and ID.

## Check car configuration search

1. Start the stack and confirm Compose waits for Typesense to become healthy before starting Auto Catalog. In the Auto Catalog Swagger document, use `GET /api/cars/search` without signing in. Check `Volkswagen Pass`, `Volkwagen Passat`, and `vOLKSwagen pASSat b5 tDi dIEsEl mANuAl fWd sEdAn`. Expect the seeded Passat, its catalog GUID, engine name, fuel type, horsepower, and its transmission, drive, and body details. Fetch that GUID through `GET /api/cars/{id}` to confirm the full record, including `engine.volume`, and check the existing filters on `GET /api/cars`.
2. Check missing or blank `q`, `pageNumber=0` or `abc`, and `pageSize=0`, `101`, or `2147483648` for `400`. In Development, check that malformed numbers also report status `400` and a `traceId` in the problem response. Repeat `pageNumber=abc`, `pageSize=101`, and `pageSize=2147483648` on `GET /api/cars` for `400`, and check `pageSize=0` for `200`. In the search OpenAPI operation, confirm that `q` is required and the description explains the paging defaults and allowed page sizes.
3. Check a query without any matches for `200` and an empty `items` array. With at least five distinct model names sharing a prefix under one brand, search for the brand and that prefix. Use `pageSize=1` and successive pages in an unchanged catalog. Repeat the requests and check that all matching GUIDs appear, with no duplicates and in the same order.
4. Use the catalog admin API to add, rename or update, and then delete configurations. Check that the corresponding search results reflect each committed change within 60 seconds. Compare two configurations of the same model and generation with different specifications. Update a shared specification such as an engine's horsepower, and test a parent deletion that cascades to configurations.
5. Stop Typesense after Auto Catalog has started on the disposable stack. Expect search `503` with `cars.search_unavailable`, the request path, and a `traceId` in the problem response. Check that Auto Catalog remains healthy and that direct catalog reads and admin writes succeed. Restart Typesense and confirm it catches up with the changes. Repeat with fresh Typesense storage and the existing PostgreSQL volume to check initial indexing. Use `docker compose logs autocatalog.web` to find the failed refresh stage and the later successful publication.

## Check a brand rename across services

1. On a disposable local stack, use a seller-owned draft with a selected catalog car, following the [vehicle selection example](../../../README.md#example-publishing-a-volkswagen-passat-ad).
2. Sign in as a catalog admin. Read the matching brand, then send `PUT /api/brands/{id}` with a distinct name, the original country and start year, and the stored end year. For an active brand, send `yearTo: null`. Expect `200`. Read the brand again and verify the new name.
3. After RabbitMQ delivers `BrandUpdatedEvent`, fetch the draft as its owner. Expect the vehicle snapshot to show the new brand name. See the [event walkthrough](../../../README.md#propagating-catalog-updates-through-rabbitmq) to check how published ads handle the same update.

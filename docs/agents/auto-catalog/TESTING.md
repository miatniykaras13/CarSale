# Auto Catalog testing

Run build commands from the repository root with the .NET 9 SDK. Use the [root README](../../../README.md#how-to-run) to start the local stack. Auto Catalog's development Swagger UI is at `https://localhost:6060/docs`.

## Choose a check

| If you change… | Start with |
| --- | --- |
| Catalog reads, filters, or seeded data | Build the Web project and run the public read check below. |
| Catalog validation or admin authorization | Use a disposable local stack. Submit a brand update with a signed-in user who lacks `auto-catalog-admin` and expect `403`. Run the update as a catalog admin to check the write and readback. |
| A RabbitMQ event or its payload | Run the brand rename check below and verify the affected [Ad Service checks](../ad-service/TESTING.md). |
| Car photos or the file contract | As a catalog admin on a disposable local stack, upload a test image with `PUT /cars/{id}/image` using multipart field `file`. Expect `200` and an image ID. Fetch `GET /cars/{id}` and open the returned `photoUrl` to confirm it serves the uploaded image. |

## Build

```sh
dotnet build ./src/Services/AutoCatalog/AutoCatalog.Web/AutoCatalog.Web.csproj
```

The [.NET CI workflow](../../../.github/workflows/dotnet.yml) restores and builds the Web project. Use manual API checks for Auto Catalog behavior. The repository currently has dedicated test projects for Ad Service and Profile Service.

## Read seeded catalog data

1. Start the local stack and open Auto Catalog's Swagger UI. Call [`GET /brands`](../../../src/Services/AutoCatalog/AutoCatalog.Application/Brands/GetBrands/GetBrandsEndpoint.cs) without a token.
2. Expect `200` and a nonempty JSON list on a freshly seeded database. Take an ID from that list and call [`GET /brands/{id}`](../../../src/Services/AutoCatalog/AutoCatalog.Application/Brands/GetBrandById/GetBrandByIdEndpoint.cs). Expect `200` with the same name and ID.

## Check a brand rename across services

1. On a disposable local stack, use a seller-owned draft with a selected catalog car, following the [vehicle selection example](../../../README.md#example-publishing-a-volkswagen-passat-ad).
2. Sign in as a catalog admin. Read the matching brand, then send `PUT /brands/{id}` with a distinct name, the original country and start year, and the stored end year. For an active brand, send `yearTo: null`. Expect `200`. Read the brand again and verify the new name.
3. After RabbitMQ delivers `BrandUpdatedEvent`, fetch the draft as its owner. Expect the vehicle snapshot to show the new brand name. See the [event walkthrough](../../../README.md#propagating-catalog-updates-through-rabbitmq) to check how published ads handle the same update.

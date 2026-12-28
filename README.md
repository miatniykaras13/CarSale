# CarSale

CarSale is a microservices platform for selling cars. Sellers create ads, select vehicle specifications from a shared catalog, upload photos, and submit their ads for moderation. Buyers can browse ads once they are published.

The backend is written in C# on .NET 9. The project explores service-to-service communication over REST, gRPC, and RabbitMQ. It is inspired by [av.by](https://av.by) and [drom.ru](https://drom.ru).

## Contents

- [Microservices](#microservices)
- [Architecture](#architecture)
- [Example: publishing a Volkswagen Passat ad](#example-publishing-a-volkswagen-passat-ad)
- [Service communication](#service-communication)
- [How to run](#how-to-run)
- [Roadmap](#roadmap)

## Microservices

| Service             | Responsibility                                                                                                            | Stack                                                                   |
| ------------------- | ------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------- |
| **Ad Service**      | Manages ads, moderation, filtering, and pagination. Stores a vehicle snapshot and seller contact with each ad.                     | ASP.NET Core REST API, PostgreSQL, EF Core, MediatR, FusionCache, Redis |
| **Auto Catalog**    | Manages brands, models, generations, engines, and vehicle configurations. Publishes events for supported catalog updates. | ASP.NET Core REST API, PostgreSQL, EF Core, MediatR, MassTransit        |
| **File Management** | Streams file uploads, generates thumbnails, and issues temporary download links.                                          | ASP.NET Core gRPC, MinIO, SQLite, ImageSharp                            |
| **Profile Service** | Manages user profiles and profile photos. Exposes profile details and ad snapshots.                                       | ASP.NET Core REST API, PostgreSQL, EF Core, Keycloak, gRPC client       |

Ad Service uses Clean Architecture, DDD, and CQRS. Auto Catalog organizes its endpoints and CQRS handlers into vertical slices. GitHub Actions builds Ad Service and Auto Catalog and runs tests for Ad Service, Profile Service and API Gateway. [CI workflow](.github/workflows/dotnet.yml)

## Architecture

### API access and identity

The client obtains an access token from Keycloak and sends it to protected REST endpoints through the YARP gateway. The downstream service validates the token and applies its authorization policies. A buyer can read a published ad without signing in.

```mermaid
flowchart LR
    Client["API client"]
    Keycloak["Keycloak"]
    Gateway["YARP API gateway"]
    APIs["REST APIs<br/>Ad Service · Auto Catalog · Profile Service"]

    Client <-->|"OIDC sign-in and access token"| Keycloak
    Client -->|"HTTPS · /api"| Gateway
    Gateway -->|"HTTP · Docker network"| APIs
    APIs -->|"OIDC metadata and signing keys"| Keycloak
```

### Communication between services

Ad Service fetches vehicle specifications from Auto Catalog over REST. Catalog updates travel back to Ad Service as events through RabbitMQ. Each service uses File Management over gRPC for its own photos.

```mermaid
flowchart LR
    Ad["Ad Service"]
    Catalog["Auto Catalog"]
    Broker["RabbitMQ"]
    Profile["Profile Service"]
    Files["File Management"]
    Keycloak["Keycloak"]

    Catalog -->|"Publish catalog events via MassTransit"| Broker
    Broker -->|"Deliver catalog events"| Ad
    Keycloak -->|"Publish committed registrations"| Broker
    Broker -->|"Deliver registrations"| Profile
    Ad -->|"Send committed ad summaries"| Broker
    Broker -->|"Deliver ad summaries"| Profile
    Ad -->|"REST · vehicle specifications"| Catalog


    Catalog -->|"gRPC · catalog photos"| Files
    Ad -->|"gRPC · ad photos and thumbnails"| Files
    Profile -->|"gRPC · profile photos"| Files
    Profile -->|"REST · account administration"| Keycloak
```

Ad Service stores the contact name and phone supplied by the seller. Draft creation works while Profile Service is offline. Profile Service projects each ad into its owner’s profile by account ID. See [summary delivery and replay](docs/agents/profile-service/ARCHITECTURE.md#ad-summary-delivery). [Profile API endpoints](src/Services/ProfileService/ProfileService.Presenters/Endpoints)

### Data ownership

Ad Service, Auto Catalog, Profile Service, and Keycloak each have a PostgreSQL database. Ad Service also uses Redis as a distributed cache. File Management stores file contents in MinIO and file metadata in SQLite.

```mermaid
flowchart LR
    Ad["Ad Service"] --> AdDB[("PostgreSQL · ads and snapshots")]
    Ad --> Redis[("Redis · distributed cache")]
    Catalog["Auto Catalog"] --> CatalogDB[("PostgreSQL · vehicle catalog")]
    Profile["Profile Service"] --> ProfileDB[("PostgreSQL · profiles")]
    Keycloak["Keycloak"] --> IdentityDB[("PostgreSQL · identities")]
    Files["File Management"] --> MinIO[("MinIO · file contents")]
    Files --> SQLite[("SQLite · file metadata")]
```

## Example: publishing a Volkswagen Passat ad

| Step                | Request                                        | Result                                                                                                                          |
| ------------------- | ---------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------- |
| Create a draft      | `POST /ads`                                    | Ad Service records the owner ID from the JWT and leaves the name and phone empty.                                               |
| Select the vehicle  | `PATCH /ads/{adId}/car`                        | Ad Service checks the selected specifications and stores a vehicle snapshot.                                                    |
| Add ad details      | `PATCH /ads/{adId}`                            | The seller sets the contact name, phone number, title, price, city, and region.                                                 |
| Upload a photo      | `POST /ads/{adId}/images`                      | The seller sends `multipart/form-data` with a `file` field. File Management stores the original and generates three thumbnails. |
| Submit for review   | `POST /ads/{adId}/submit`                      | The seller moves the ad from `DRAFT` to `PENDING` after filling in the required fields and adding a photo.                      |
| Approve and publish | `POST /ads/{adId}/publish`                     | A moderator moves the ad to `PUBLISHED`.                                                                                        |
| View the ad         | `GET /ads/{adId}` and `GET /ads/{adId}/images` | A buyer can read the ad and retrieve its photos.                                                                                |

Create the draft through the gateway over HTTPS with the seller's access token.

```http
POST /api/ads HTTP/1.1
Host: localhost:6064
Authorization: Bearer <access_token>
```

Send no request body. A new draft returns `201` with its ID and a `Location` header. Below the three-ad limit, an existing draft returns `200` with its original ID and keeps its contacts. At the limit, creation returns `409`.

Fill in the ad's contact details together or separately. Only the owner can edit them. A name must contain 1–50 characters, including at least one non-whitespace character and no null characters. Send the phone in E.164 format with a leading `+` and 6–15 ASCII digits, starting with 1–9. Invalid values return `400`. Submission for moderation requires both fields.

```http
PATCH /api/ads/{adId} HTTP/1.1
Host: localhost:6064
Authorization: Bearer <access_token>
Content-Type: application/merge-patch+json

{
  "seller": {
    "displayName": "Ivan",
    "phone": { "number": "+375291234567" }
  }
}
```

Use the returned draft ID in the following request. It selects the seeded Volkswagen Passat B5 restyling configuration and sets the year to 2004. [Seeded vehicles](src/Services/AutoCatalog/AutoCatalog.Infrastructure/Seeding/InitialData/Cars.cs) · [Seeded generations](src/Services/AutoCatalog/AutoCatalog.Infrastructure/Seeding/InitialData/Generations.cs)

```http
PATCH /api/ads/{adId}/car HTTP/1.1
Host: localhost:6064
Authorization: Bearer <access_token>
Content-Type: application/merge-patch+json

{
  "brandId": 1,
  "modelId": 2,
  "generationId": 2,
  "engineId": 2,
  "driveTypeId": 3,
  "transmissionTypeId": 1,
  "bodyTypeId": 1,
  "year": 2004
}
```

## Service communication

### Setting vehicle details over REST

Ad Service retrieves changed catalog references through a typed `HttpClient` when they are missing from the cache. It validates the selected specifications and saves a vehicle snapshot with the ad. [Catalog client](src/Services/AdService/AdService.Infrastructure.AutoCatalog/AutoCatalogClient.cs) · [Vehicle update handler](src/Services/AdService/AdService.Application/Commands/MergePatchAdsCar/MergePatchAdsCarHandler.cs)

```mermaid
sequenceDiagram
    actor Seller
    participant Ad as Ad Service
    participant Cache as FusionCache and Redis
    participant Catalog as Auto Catalog
    participant DB as Ads database

    Seller->>Ad: PATCH /ads/{adId}/car
    loop Each changed catalog reference
        Ad->>Cache: Look up specifications by ID
        alt Cache hit
            Cache-->>Ad: Cached specifications
        else Cache miss
            Ad->>Catalog: REST lookup, e.g. GET /brands/{id}
            Catalog-->>Ad: Catalog specifications
            Ad->>Cache: Cache the response
        end
    end
    Ad->>Ad: Validate the configuration and vehicle year
    Ad->>DB: Save the vehicle snapshot
    Ad-->>Seller: 200 OK
```

### Uploading ad photos over gRPC

The seller sends a photo to Ad Service over REST. Ad Service streams it to File Management, requests three thumbnail sizes, and saves the returned IDs with the ad. [Photo upload handler](src/Services/AdService/AdService.Application/Commands/UploadImage/UploadImageHandler.cs)

```mermaid
sequenceDiagram
    actor Seller
    participant Ad as Ad Service
    participant Files as File Management
    participant DB as Ads database

    Seller->>Ad: POST /ads/{adId}/images
    Ad->>Files: gRPC UploadFile with a client stream
    Files->>Files: Store the original in MinIO and metadata in SQLite
    Files-->>Ad: Original file ID

    loop Three thumbnail sizes
        Ad->>Files: gRPC GenerateThumbnail
        Files->>Files: Generate and store the thumbnail
        Files-->>Ad: Thumbnail ID
    end

    Ad->>DB: Save the original and thumbnail IDs
    Ad-->>Seller: 200 OK with the original file ID
```

Profile Service also calls File Management over gRPC to upload profile photos and request temporary download links. [Profile photo upload](src/Services/ProfileService/ProfileService.Application/Commands/UpdateMyProfilePicture/UpdateMyProfilePictureCommandHandler.cs) · [Profile lookup](src/Services/ProfileService/ProfileService.Application/Queries/GetMyProfile/GetMyProfileQueryHandler.cs)

### Propagating catalog updates through RabbitMQ

When an administrator renames a brand, Auto Catalog publishes `BrandUpdatedEvent`. Ad Service finds ads with the matching brand ID and attempts to update their vehicle snapshots. Drafts can accept the change. Published ads reject brand changes under the current domain rules, and the consumer logs those rejections. [Event publisher](src/Services/AutoCatalog/AutoCatalog.Application/Brands/UpdateBrand/UpdateBrandHandler.cs) · [Event consumer](src/Services/AdService/AdService.Infrastructure.MessageBus/EventHandlers/BrandUpdatedEventHandler.cs) · [Ad domain rules](src/Services/AdService/AdService.Domain/Aggregates/Ad.cs)

```mermaid
sequenceDiagram
    actor Admin as Catalog admin
    participant Catalog as Auto Catalog
    participant CatalogDB as Catalog database
    participant Broker as RabbitMQ
    participant Ad as Ad Service
    participant AdDB as Ads database

    Admin->>Catalog: PUT /brands/{id}
    Catalog->>CatalogDB: Load the brand
    Catalog->>Broker: Publish BrandUpdatedEvent via MassTransit
    par Catalog write
        Catalog->>CatalogDB: Save the new brand name
        Catalog-->>Admin: 200 OK
    and Event delivery
        Broker-->>Ad: Deliver BrandUpdatedEvent
        Ad->>AdDB: Load ads with the matching brand ID
        alt Ad allows the update
            Ad->>AdDB: Save the updated vehicle snapshot
        else Ad rejects the update
            Ad->>Ad: Log the rejected update
        end
    end
```

## How to run

Docker Compose defines the development stack. The development override mounts local ASP.NET Core user secrets and an HTTPS certificate into the .NET containers. [Compose services](docker-compose.yml) · [Development override](docker-compose.override.yml)

1. Create a `.env` file in the repository root. Run `docker compose config --variables` to see the variables used by Compose.
2. Set the PostgreSQL database names, users, and passwords. Set `AUTOCATALOG_POSTGRES_SERVER`, `ADSERVICE_POSTGRES_SERVER`, `PROFILESERVICE_POSTGRES_SERVER`, and `KEYCLOAK_POSTGRES_SERVER` to `autocatalogdb`, `adservicedb`, `profileservicedb`, and `keycloakdb` respectively.
3. Set `RABBITMQ_DEFAULT_USER` and `RABBITMQ_DEFAULT_PASS`. Compose passes them to Ad Service and Profile Service. Configure the same values as `RabbitMQ:Username` and `RabbitMQ:Password` for Auto Catalog. Set `KEYCLOAK_DEMO_PASSWORD` for the local demo accounts. Set `KEYCLOAK_ADMIN_SECRET` to the secret for the `profile-service` client in Keycloak. For File Management, set `Minio:AccessKey` and `Minio:SecretKey` to match the MinIO instance and set `Minio:UseSSL` to `false` for the local HTTP endpoint.
4. Set `AUTOCATALOG_TYPESENSE_API_KEY` in `.env`. Compose passes this key to Typesense and Auto Catalog. When running Auto Catalog outside Compose, configure `Typesense:Endpoint` and `Typesense:ApiKey` for that deployment.
5. Place `aspnetapp.pfx` under `${USERPROFILE}/.aspnet/https/` and set its password as `GATEWAY_HTTPS_CERT_PASSWORD` in `.env` and as `Kestrel:Certificates:Default:Password` in the .NET service user secrets. The Compose override mounts user secrets from `${APPDATA}/Microsoft/UserSecrets/`.
6. Validate the configuration and start the stack.

    ```bash
    docker compose config --quiet
    docker compose up --build
    ```

Compose waits for Typesense to pass its `/health` check before starting Auto Catalog. Once Auto Catalog is running, its health endpoint and catalog reads and writes use PostgreSQL. Search returns `503` during a Typesense outage. Compose starts the gateway after Ad Service, Auto Catalog, and Profile Service pass their health checks. Run `docker compose ps` to see service health statuses.

| Service              | Local address                   |
| -------------------- | ------------------------------- |
| REST API gateway     | `https://localhost:6064/api`    |
| Swagger UI           | `https://localhost:6064/docs`   |
| REST service health  | `https://localhost:6064/health` |
| File Management gRPC | `https://localhost:6061`        |
| Keycloak             | `http://localhost:8080`         |
| RabbitMQ management  | `http://localhost:15672`        |
| MinIO console        | `http://localhost:9001`         |

### Self-registration

On a fresh Keycloak database, Compose imports the `carsale` realm with the registration listener and a required phone field. The Keycloak image builds the Java provider with Maven. Compose passes the same RabbitMQ credentials to the listener and Profile Service. Existing realms skip import and need separate migration. Keep existing volumes intact when testing against a fresh database.

Open [Swagger](https://localhost:6064/docs), select **Authorize**, then **Register**. Enter a phone number such as `+375291234567`. After registration, call `GET /api/profiles/me`. Profile Service creates the profile asynchronously, so a brief `404` is possible. If RabbitMQ never accepts the event, sign-in still works but the profile may remain missing. See [delivery, inspection and replay](docs/agents/profile-service/ARCHITECTURE.md#registration-delivery).

### Demo accounts

Use fresh Keycloak, Profile Service and Ad Service databases together. An existing realm skips import. Profile Service skips seeding if any profile exists, and Ad Service does the same if any ad exists. Restarting preserves edits and does not fill gaps. Use separate development volumes to keep existing data.

Sign in through Swagger as `alex`, `bob`, `tom`, `anna`, `kate`, `max` or `vlad`. Use the `KEYCLOAK_DEMO_PASSWORD` set in your local `.env` before the first import. Only `vlad` has the additional ad and catalog administrator roles. Keep the [realm users](keycloak/realm/realm-export.json) in sync with [DemoSeller](src/BuildingBlocks/BuildingBlocks/Seeding/DemoSeller.cs).

1. Call `GET /api/profiles/me`. Check the username, email and phone against the imported account.
2. Call `POST /api/ads` without a body. Expect `200` with the existing draft ID. Use that ID to edit the contact via `PATCH /api/ads/{adId}`.
3. Repeat for each user in a separate sign-in session. Each should receive a different draft ID. Restart both services and verify that the IDs and edits are unchanged.

### API requests and Swagger

Open `/docs` and choose Ad Service, Auto Catalog, or Profile Service. Select **Authorize** once to sign in through Keycloak, then use **Try it out** across the three documents. Swagger UI saves the authorization in the browser. Select **Logout** in the authorization dialog to clear it. The public OpenAPI endpoints are `/openapi/ad-service.json`, `/openapi/auto-catalog.json`, and `/openapi/profile-service.json`.

For an existing `carsale` realm, Keycloak skips startup import. In the Keycloak admin console, create an OpenID Connect client named `swagger-gateway` with client authentication off, Standard flow on, and PKCE set to `S256`. Set its valid redirect URI to `https://localhost:6064/docs/oauth2-redirect.html` and Web origin to `https://localhost:6064`. Assign `adservice.FullAccess`, `autocatalog.FullAccess`, and `profileService.FullAccess` as default client scopes. For another environment, configure the gateway's `Keycloak__RealmUrl` and register the corresponding Swagger callback and origin in Keycloak.

```bash
curl https://localhost:6064/api/brands
curl -H "Authorization: Bearer $ACCESS_TOKEN" https://localhost:6064/api/profiles/me
curl -i https://localhost:6064/health
```

The examples assume the local HTTPS certificate is trusted. `/health` returns `200` when all three REST services are healthy and `503` when any check fails. Each service's status appears in the response.

## Roadmap

- Show ad summaries on profiles and remove the owner's ads and photos when a profile is deleted.
- Build a web UI for browsing, creating, and moderating ads.

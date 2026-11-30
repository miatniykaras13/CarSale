# Ad Service architecture

Ad Service follows Clean Architecture. The `AdService.Application` project groups use cases by feature within `Commands` and `Queries`, keeping each request, handler, and any validator together.

## Where changes enter

[`AdService.Web/Program.cs`](../../../src/Services/AdService/AdService.Web/Program.cs) starts the ASP.NET Core host and maps Carter routes. [Presenters](../../../src/Services/AdService/AdService.Presenters/Endpoints) translate HTTP requests into MediatR commands and queries. [Application](../../../src/Services/AdService/AdService.Application) coordinates use cases through its infrastructure interfaces. [Domain](../../../src/Services/AdService/AdService.Domain) contains the ad aggregate and its business rules. Public response DTOs live in [`AdService.Contracts`](../../../src/Services/AdService/AdService.Contracts).

## Follow a publication request

1. [`POST /ads/{adId}/publish`](../../../src/Services/AdService/AdService.Presenters/Endpoints/Post/PublishAd.cs) applies [`ModeratorPolicy`](../../../src/Services/AdService/AdService.Web/DependencyInjection.cs), which accepts either the moderator or the admin role. The endpoint takes the moderator ID from the authenticated principal and sends a MediatR command.
2. The [publish handler](../../../src/Services/AdService/AdService.Application/Commands/PublishAd/PublishAdHandler.cs) loads the ad, constructs an accepted moderation result, and calls `Ad.Publish` with the configured lifespan. See [Drafts and moderation](DOMAIN.md#drafts-and-moderation) for the allowed states.
3. The handler saves the aggregate through [`IAppDbContext`](../../../src/Services/AdService/AdService.Application/Abstractions/Data/IAppDbContext.cs). The [PostgreSQL save interceptor](../../../src/Services/AdService/AdService.Infrastructure.Postgres/Data/Interceptors/DispatchDomainEventsInterceptor.cs) dispatches domain events, and the [ad update handler](../../../src/Services/AdService/AdService.Application/EventHandlers/Domain/AdUpdatedEventHandler.cs) invalidates the cached ad detail.

## Infrastructure and contracts

| Boundary | Where to start |
| --- | --- |
| PostgreSQL and Redis | [`AppDbContext`](../../../src/Services/AdService/AdService.Infrastructure.Postgres/Data/AppDbContext.cs) for EF Core persistence and snapshot reads. [The detail query](../../../src/Services/AdService/AdService.Application/Queries/GetAdById/GetAdByIdHandler.cs) uses the hybrid cache. [The list query](../../../src/Services/AdService/AdService.Application/Queries/GetAds/GetAdsHandler.cs) pages in PostgreSQL and resolves image URLs for the requested page. |
| Auto Catalog | [`PATCH /ads/{adId}/car`](../../../src/Services/AdService/AdService.Presenters/Endpoints/Patch/MergePatchAdsCar.cs) is the entry point for selecting car specifications over REST. [RabbitMQ consumers](../../../src/Services/AdService/AdService.Infrastructure.MessageBus/EventHandlers) apply supported catalog updates to stored snapshots. |
| File Management | [The upload handler](../../../src/Services/AdService/AdService.Application/Commands/UploadImage/UploadImageHandler.cs) coordinates photo and thumbnail creation through [the gRPC client](../../../src/Services/AdService/AdService.Infrastructure.FileStorage/MinioFileStorage.cs). Check the [shared protobuf contract](../../../src/Services/FileManagement/FileManagement.Grpc/Protos/file_manager.proto) when changing a file operation. |
| Seller profile | [The profile client](../../../src/Services/AdService/AdService.Infrastructure.ProfileService/ProfileServiceClient.cs) is an in-process stub used when creating drafts. It returns placeholder profile data for the supplied seller ID. |

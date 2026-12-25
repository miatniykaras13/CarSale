# CarSale development conventions

Use the affected [component guide](AGENTS.md#find-the-relevant-component), [C# style](.editorconfig) and [build defaults](Directory.Build.props) when implementing or reviewing code.

## Choosing a design

- Find the closest operation in the owning component. For a new pattern there, check other services and BuildingBlocks for the same responsibility. Reuse a compatible approach and explain material departures.
- Prefer existing data and integration interfaces. Before adding an abstraction, identify the complexity it hides or the dependency it isolates. If removing it only removes forwarding, use the existing interface directly.
- Keep independent reasons for change separate. For example, keep the event contract distinct from decoding and schema checks, consumer routing and application decisions.

## Feature layout and naming

- Use the owning component's project layout. In the Carter/MediatR services, keep an operation's request, handler, and any validator together in the feature folder. Follow the component guide for endpoint and DTO placement. File Management and API Gateway have their own entry points and layouts.
- Keep the operation name consistent across the feature folder and related files. Match nearby filename and type suffixes. For example, Ad Service has `PublishAdHandler.cs` with a `PublishAdCommandHandler` type, while Profile Service uses `UpdateMyProfilePictureCommandHandler.cs`. Auto Catalog uses the `Endpoint` suffix for its slice endpoints. [Ad Service example](src/Services/AdService/AdService.Application/Commands/PublishAd/PublishAdHandler.cs) · [Profile Service example](src/Services/ProfileService/ProfileService.Application/Commands/UpdateMyProfilePicture/UpdateMyProfilePictureCommandHandler.cs) · [Auto Catalog example](src/Services/AutoCatalog/AutoCatalog.Application/Brands/UpdateBrand/UpdateBrandEndpoint.cs)

## Responsibilities and contracts

- In layered services, use Web only to wire integrations. Keep RabbitMQ consumers, topology and delivery policies with MassTransit in Infrastructure. Where projects are split by adapter, use or create `Infrastructure.MessageBus` as in [Ad Service](src/Services/AdService/AdService.Infrastructure.MessageBus/DependencyInjection.cs). For a consolidated layout, use the existing [Infrastructure project](src/Services/AutoCatalog/AutoCatalog.Infrastructure/DependencyInjection.cs).
- At a Carter endpoint, bind input, resolve caller identity when needed, apply the endpoint's authorization policy, dispatch through MediatR, and keep HTTP status codes and OpenAPI metadata aligned with the actual responses. Use the existing validation pipeline and result-to-HTTP mapping for compatible operations. [Validation behavior](src/BuildingBlocks/BuildingBlocks/Behaviors/ValidationBehavior.cs) · [Problem details mapping](src/BuildingBlocks/BuildingBlocks/Extensions/ProblemDetailsExtensions.cs)
- Keep use-case orchestration in the handler and state transitions in the owning domain model when the service has one. Use the component's data and integration interfaces. Carry the request cancellation token through async I/O and preserve intentional independent cleanup. [Ad aggregate](src/Services/AdService/AdService.Domain/Aggregates/Ad.cs) · [Profile aggregate](src/Services/ProfileService/ProfileService.Domain/Aggregates/UserProfile.cs) · [Data abstraction](src/Services/ProfileService/ProfileService.Application/Abstractions/Data/IAppDbContext.cs) · [Cleanup example](src/Services/ProfileService/ProfileService.Application/Commands/UpdateMyProfilePicture/UpdateMyProfilePictureCommandHandler.cs)
- Put EF Core mapping changes in the owning component's `*Configuration.cs` files and follow its database initialization and schema update path. Check existing persisted data when a change alters how it is read or written. [EF Core mapping example](src/Services/ProfileService/ProfileService.Infrastructure.Postgres/Data/Configurations/UserProfileConfiguration.cs)
- For a change to shared code or an HTTP, protobuf, or integration event contract, trace the affected producers and consumers. Check compatibility for routes, authorization, payloads, and errors where they apply. [Gateway contracts](docs/agents/api-gateway/ARCHITECTURE.md#public-rest-requests) · [File protobuf](src/Services/FileManagement/FileManagement.Grpc/Protos/file_manager.proto) · [Integration event example](src/BuildingBlocks/BuildingBlocks.Messaging/Events/AutoCatalog/BrandUpdatedEvent.cs)

## Configuration and secrets

- Supply credentials through external configuration without built-in credential defaults. Validate required settings at startup. Verify that missing or invalid values fail clearly without exposing secrets.
- Check messages, logs and errors for leaked credentials, tokens and sensitive payloads, including failure paths.

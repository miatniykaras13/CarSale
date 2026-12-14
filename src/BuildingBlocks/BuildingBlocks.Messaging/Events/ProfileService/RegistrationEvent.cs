using System.Text.Json.Serialization;

namespace BuildingBlocks.Messaging.Events.ProfileService;

[JsonConverter(typeof(RegistrationEventConverter))]
public sealed record RegistrationEvent(
    Guid KeycloakUserId,
    string? Realm,
    string? Type,
    int? SchemaVersion) : IntegrationEvent;

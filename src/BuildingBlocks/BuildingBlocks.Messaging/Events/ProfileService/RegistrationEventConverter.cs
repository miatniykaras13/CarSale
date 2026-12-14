using System.Text.Json;
using System.Text.Json.Serialization;

namespace BuildingBlocks.Messaging.Events.ProfileService;

// Keycloak uses different metadata names and sends no .NET type information.
internal sealed class RegistrationEventConverter : JsonConverter<RegistrationEvent>
{
    private static readonly JsonSerializerOptions WireOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public override bool HandleNull => true;

    public override RegistrationEvent Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() > 6)
            throw new JsonException();

        var data = root.Deserialize<Payload>(WireOptions) ?? throw new JsonException();
        var timestamp = data.OccurredAt;
        if (timestamp.Kind == DateTimeKind.Local &&
            root.GetProperty("occurredAt").GetString()!.EndsWith("+00:00", StringComparison.Ordinal))
            timestamp = timestamp.ToUniversalTime();

        return new RegistrationEvent(data.KeycloakUserId, data.Realm, data.Type, data.SchemaVersion)
        {
            Id = data.EventId,
            OccuredOn = timestamp,
        };
    }

    public override void Write(Utf8JsonWriter writer, RegistrationEvent value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(
            writer,
            new Payload(value.Id, value.OccuredOn, value.KeycloakUserId, value.Realm, value.Type, value.SchemaVersion),
            WireOptions);

    private sealed record Payload(
        Guid EventId, DateTime OccurredAt, Guid KeycloakUserId, string? Realm, string? Type, int? SchemaVersion);
}

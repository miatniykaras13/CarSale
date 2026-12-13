using System.Text.Json;

namespace ProfileService.Web.Registrations;

internal sealed record RegistrationMessage(Guid? EventId, Guid? KeycloakUserId, string? Error, bool Ignore = false)
{
    public static RegistrationMessage Parse(ReadOnlyMemory<byte> body, string realm)
    {
        const string malformed = "malformed_registration";
        Guid? eventId = null;
        Guid? userId = null;
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new(null, null, malformed);

            eventId = ReadId(root, "eventId");
            userId = ReadId(root, "keycloakUserId");
            var type = ReadString(root, "type");
            var source = ReadString(root, "realm");
            if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(source))
                return new(eventId, userId, malformed);

            if (type != "REGISTER" || source != realm)
                return new(eventId, userId, null, Ignore: true);

            if (!root.TryGetProperty("schemaVersion", out var schema) ||
                schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version))
                return new(eventId, userId, malformed);

            if (version != 1)
                return new(eventId, userId, "unsupported_schema");

            if (eventId is null || userId is null || root.EnumerateObject().Count() != 6 ||
                !root.TryGetProperty("occurredAt", out var timestamp) || !IsUtcTimestamp(timestamp))
                return new(eventId, userId, malformed);

            return new(eventId, userId, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // JsonElement decodes string escapes lazily, including invalid surrogate pairs.
            return new(eventId, userId, malformed);
        }
    }

    private static bool IsUtcTimestamp(JsonElement timestamp)
    {
        if (timestamp.ValueKind != JsonValueKind.String || !timestamp.TryGetDateTimeOffset(out var time) ||
            time.Offset != TimeSpan.Zero)
            return false;

        var value = timestamp.GetString()!;
        return value.EndsWith('Z') || value.EndsWith("+00:00", StringComparison.Ordinal);
    }

    private static Guid? ReadId(JsonElement root, string key) =>
        Guid.TryParseExact(ReadString(root, key), "D", out var id) && id != Guid.Empty ? id : null;

    private static string? ReadString(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

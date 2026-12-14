using System.Text.Json;
using BuildingBlocks.Messaging.Events.AutoCatalog;
using BuildingBlocks.Messaging.Events.ProfileService;
using Xunit;

namespace ProfileService.Tests.Unit;

public sealed class RegistrationEventTests
{
    [Fact]
    public void KeycloakContractPreservesExactlySixFields()
    {
        var id = Guid.NewGuid();
        var user = Guid.NewGuid();
        var json = $$"""
            {"eventId":"{{id}}","schemaVersion":1,"occurredAt":"2026-12-13T10:00:00Z",
             "realm":"carsale","type":"REGISTER","keycloakUserId":"{{user}}"}
            """;
        var message = JsonSerializer.Deserialize<RegistrationEvent>(json)!;

        Assert.Equal(id, message.Id);
        Assert.Equal(user, message.KeycloakUserId);
        Assert.Equal(new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc), message.OccuredOn);
        var serialized = JsonSerializer.SerializeToElement(message);
        Assert.Equal(6, serialized.EnumerateObject().Count());
        foreach (var field in JsonSerializer.Deserialize<JsonElement>(json).EnumerateObject())
            Assert.Equal(field.Value.GetRawText(), serialized.GetProperty(field.Name).GetRawText());
    }

    [Fact]
    public void ExplicitZeroOffsetIsUtc()
    {
        const string json = """{"occurredAt":"2026-12-13T10:00:00+00:00"}""";
        var message = JsonSerializer.Deserialize<RegistrationEvent>(json)!;
        Assert.Equal(DateTimeKind.Utc, message.OccuredOn.Kind);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{"schemaVersion":"1"}""")]
    [InlineData("""{"password":"never-forward"}""")]
    public void RejectsInvalidPayloads(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<RegistrationEvent>(json));
    }

    [Fact]
    public void MissingMetadataIsNotGeneratedForIncomingRegistrations()
    {
        var message = JsonSerializer.Deserialize<RegistrationEvent>("{}")!;
        Assert.Equal(Guid.Empty, message.Id);
        Assert.Equal(default, message.OccuredOn);
    }

    [Fact]
    public void CatalogEventsKeepGeneratedMetadataAcrossSerialization()
    {
        var message = new BrandUpdatedEvent
        {
            BrandId = 1, BrandName = "Test", Country = "Italy", YearFrom = 1990, YearTo = null,
        };

        var copy = JsonSerializer.Deserialize<BrandUpdatedEvent>(JsonSerializer.Serialize(message))!;
        Assert.NotEqual(Guid.Empty, message.Id);
        Assert.Equal(message.Id, copy.Id);
        Assert.Equal(message.OccuredOn, copy.OccuredOn);
    }
}

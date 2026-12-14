using System.Runtime.Serialization;
using System.Text.Json;
using MassTransit;

namespace ProfileService.Infrastructure.MessageBus;

internal static class MessageExceptionHandler
{
    public static Task HandleAsync(ExceptionReceiveContext context, string queue)
    {
        var exception = context.Exception;
        if (exception is InvalidDataException)
            return ReportAsync(context, queue, "invalid_profile");

        // MassTransit represents JSON null as an undefined JsonElement before invoking the converter.
        if (exception is SerializationException or JsonException || exception.GetBaseException() is JsonException ||
            (exception is InvalidOperationException && context.Body.GetBytes().AsSpan().Trim(" \t\r\n"u8).SequenceEqual("null"u8)))
            return ReportAsync(context, queue, "malformed_registration");

        // Let RabbitMQ requeue interrupted deliveries and failed error transfers.
        return Task.FromException(exception);
    }

    public static async Task ReportAsync(ReceiveContext context, string queue, string reason)
    {
        Guid? eventId = null;
        Guid? userId = null;
        try
        {
            using var json = JsonDocument.Parse(context.Body.GetBytes());
            eventId = ReadId(json.RootElement, "eventId");
            userId = ReadId(json.RootElement, "keycloakUserId");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Never forward the original payload, even when it cannot be parsed.
        }

        var endpoint = await context.SendEndpointProvider.GetSendEndpoint(new Uri($"queue:{queue}_error"));
        await endpoint.Send(new RegistrationError(eventId, userId, reason), context.CancellationToken);
    }

    private static Guid? ReadId(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var id) && id != Guid.Empty ? id : null;
}

public sealed record RegistrationError(Guid? EventId, Guid? KeycloakUserId, string Reason);

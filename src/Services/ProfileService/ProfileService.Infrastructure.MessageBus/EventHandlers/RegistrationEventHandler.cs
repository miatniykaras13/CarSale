using System.Data.Common;
using BuildingBlocks.Errors;
using BuildingBlocks.Messaging.Events.ProfileService;
using MassTransit;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProfileService.Application.Abstractions.Data;
using ProfileService.Application.Abstractions.IdentityProvider;
using ProfileService.Application.Commands.RegisterProfile;
using ProfileService.Infrastructure.Keycloak;
using ProfileService.Infrastructure.MessageBus.Options;

namespace ProfileService.Infrastructure.MessageBus.EventHandlers;

public sealed class RegistrationEventHandler(
    IServiceScopeFactory scopes,
    IOptions<KeycloakOptions> keycloak,
    IOptions<RabbitMQOptions> broker,
    ILogger<RegistrationEventHandler> logger) : IConsumer<RegistrationEvent>
{
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(3);

    public async Task Consume(ConsumeContext<RegistrationEvent> context)
    {
        var message = context.Message;
        string? reason;
        if (string.IsNullOrWhiteSpace(message.Type) || string.IsNullOrWhiteSpace(message.Realm))
            reason = "malformed_registration";
        else if (message.Type != "REGISTER" || message.Realm != keycloak.Value.Realm)
            return;
        else if (message.SchemaVersion is null || message.Id == Guid.Empty || message.KeycloakUserId == Guid.Empty ||
                 message.OccuredOn.Kind != DateTimeKind.Utc)
            reason = "malformed_registration";
        else if (message.SchemaVersion != 1)
            reason = "unsupported_schema";
        else
            reason = await ProcessAsync(message.KeycloakUserId, context.CancellationToken);

        if (reason is not null)
            await MessageExceptionHandler.ReportAsync(context.ReceiveContext, broker.Value.RegistrationQueue, reason);
    }

    private static bool IsDatabaseConnectionFailure(Exception error)
    {
        // EF may wrap provider failures in DbUpdateException or InvalidOperationException.
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is DbException db)
            {
                // Connection exception, shutdown, startup, capacity or disabled database.
                return db.SqlState?.StartsWith("08", StringComparison.Ordinal) == true ||
                       db.SqlState is "57P01" or "57P02" or "57P03" or "53300" or "55000" ||
                       (db.SqlState is null && db.IsTransient);
            }
        }

        return false;
    }

    private async Task<string?> ProcessAsync(Guid keycloakId, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sender = scope.ServiceProvider.GetRequiredService<ISender>();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var result = await sender.Send(new RegisterProfileCommand(keycloakId), timeout.Token);
                if (result.IsSuccess)
                    return null;

                return result.Error[0].Type switch
                {
                    ErrorType.NOT_FOUND => "account_missing",
                    ErrorType.CONFLICT => "username_conflict",
                    ErrorType.VALIDATION or ErrorType.DOMAIN => "invalid_profile",
                    _ => "processing_failed",
                };
            }
            catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadRequest
                                                     or System.Net.HttpStatusCode.UnprocessableEntity)
            {
                return "processing_failed";
            }
            catch (Exception ex) when (ex is not InvalidDataException && !ct.IsCancellationRequested)
            {
                logger.LogWarning("Registration attempt {Attempt} failed ({ErrorType}).", attempt, ex.GetType().Name);
                if (attempt < 4)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), ct);
                    continue;
                }

                // A shared failure may end before the first probe. Only an account-specific
                // failure can be rejected when the dependencies answer that probe.
                if (ex is not KeycloakTokenException && !IsDatabaseConnectionFailure(ex) &&
                    await DependenciesAvailableAsync(ct))
                    return "processing_failed";

                // Keep this delivery unacknowledged. Closing the channel on shutdown requeues it.
                logger.LogWarning("Registration processing paused until PostgreSQL and Keycloak recover.");
                do
                {
                    await Task.Delay(ProbeInterval, ct);
                }
                while (!await DependenciesAvailableAsync(ct));

                logger.LogInformation("Registration processing resumed.");
                attempt = 0;
            }
        }
    }

    private async Task<bool> DependenciesAvailableAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
            await db.UserProfiles.AnyAsync(timeout.Token);
            var admin = scope.ServiceProvider.GetRequiredService<IAdminKeycloakService>();
            await admin.CheckAvailabilityAsync(timeout.Token);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}

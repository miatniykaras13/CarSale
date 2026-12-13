using System.Data.Common;
using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ProfileService.Application.Abstractions.Data;
using ProfileService.Application.Abstractions.IdentityProvider;
using ProfileService.Application.Commands.RegisterProfile;
using ProfileService.Infrastructure.Keycloak;
using RabbitMQ.Client;

namespace ProfileService.Web.Registrations;

public sealed class RegistrationConsumer(
    IServiceScopeFactory scopes,
    IOptions<RegistrationOptions> broker,
    IOptions<KeycloakOptions> keycloak,
    ILogger<RegistrationConsumer> logger) : BackgroundService
{
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(3);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = broker.Value;
        var factory = new ConnectionFactory
        {
            HostName = options.Host,
            Port = options.Port,
            UserName = options.Username,
            Password = options.Password,
            AutomaticRecoveryEnabled = false,
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeAsync(factory, options.RegistrationQueue, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Registration channel interrupted ({ErrorType}). Reconnecting.", ex.GetType().Name);
                await Task.Delay(ProbeInterval, stoppingToken);
            }
        }
    }

    private async Task ConsumeAsync(ConnectionFactory factory, string queue, CancellationToken ct)
    {
        await using var connection = await factory.CreateConnectionAsync(ct);
        var options = new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true);
        await using var channel = await connection.CreateChannelAsync(options, ct);
        var errors = queue + "_error";
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueDeclareAsync(errors, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);

        while (!ct.IsCancellationRequested)
        {
            // Pull one delivery at a time so pausing requires no local backlog or consumer cancellation.
            var delivery = await channel.BasicGetAsync(queue, autoAck: false, ct);
            if (delivery is null)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
                continue;
            }

            var message = RegistrationMessage.Parse(delivery.Body, keycloak.Value.Realm);
            var error = message.Error;
            if (!message.Ignore && error is null)
                error = await ProcessAsync(message.KeycloakUserId!.Value, ct);

            if (error is not null)
            {
                var report = JsonSerializer.SerializeToUtf8Bytes(
                    new { eventId = message.EventId, keycloakUserId = message.KeycloakUserId, reason = error });
                var properties = new BasicProperties { Persistent = true, ContentType = "application/json" };
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                await channel.BasicPublishAsync("", errors, mandatory: true, properties, report, timeout.Token);
                logger.LogWarning("Rejected registration {EventId}: {Reason}", message.EventId, error);
            }

            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
        }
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
                return result switch
                {
                    RegistrationResult.Completed => null,
                    RegistrationResult.AccountMissing => "account_missing",
                    RegistrationResult.InvalidProfile => "invalid_profile",
                    RegistrationResult.UsernameConflict => "username_conflict",
                    _ => "processing_failed",
                };
            }
            catch (InvalidDataException)
            {
                return "invalid_profile";
            }
            catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadRequest
                                                     or System.Net.HttpStatusCode.UnprocessableEntity)
            {
                return "processing_failed";
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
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

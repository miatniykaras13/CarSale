using AdService.Application.Builders;
using AdService.Domain.Aggregates;
using AdService.Infrastructure.Postgres.Data;
using MassTransit;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AdService.Infrastructure.MessageBus;

public sealed class AdSummaryPublisher(
    IServiceScopeFactory scopes,
    IBus bus,
    HybridCache cache,
    IOptions<RabbitMQOptions> options,
    ILogger<AdSummaryPublisher> logger) : BackgroundService
{
    private readonly Uri _destination = new($"queue:{options.Value.AdSummaryQueue}");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await SendBatchAsync(stoppingToken))
                    continue;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Ad summary delivery failed ({ErrorType}). Retrying.", ex.GetType().Name);
            }

            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task<bool> SendBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<AdSummaryOutbox>();
        var messages = await outbox.ReadBatchAsync(ct);
        if (messages.Count == 0)
            return false;

        // A queue address declares durable storage even before Profile Service first starts.
        var endpoint = await bus.GetSendEndpoint(_destination);
        foreach (var message in messages)
        {
            await cache.RemoveAsync(CacheKeyBuilder.Build(nameof(Ad), message.AdId.ToString()), ct);
            await endpoint.Send(message, ct);
            await outbox.AcknowledgeAsync(message, ct);
        }

        return true;
    }
}
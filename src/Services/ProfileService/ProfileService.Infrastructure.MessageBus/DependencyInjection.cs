using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProfileService.Infrastructure.MessageBus.EventHandlers;
using ProfileService.Infrastructure.MessageBus.Options;

namespace ProfileService.Infrastructure.MessageBus;

public static class DependencyInjection
{
    public static IServiceCollection AddMessageBus(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMQOptions>()
            .Bind(configuration.GetSection("RabbitMQ"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.Configure<MassTransitHostOptions>(options =>
        {
            options.ConsumerStopTimeout = TimeSpan.FromSeconds(1);
            options.StopTimeout = TimeSpan.FromSeconds(10);
        });

        services.AddMassTransit(bus =>
        {
            bus.AddConsumer<RegistrationEventHandler>();
            bus.AddConsumer<AdSummaryChangedHandler>();
            bus.UsingRabbitMq((context, cfg) =>
            {
                var options = context.GetRequiredService<IOptions<RabbitMQOptions>>().Value;
                cfg.Host(options.Host, (ushort)options.Port, "/", host =>
                {
                    host.Username(options.Username);
                    host.Password(options.Password);
                });

                cfg.ReceiveEndpoint(options.AdSummaryQueue, endpoint =>
                {
                    endpoint.ConfigureConsumeTopology = false;
                    endpoint.PublishFaults = false;
                    endpoint.UseMessageRetry(retry => retry.Interval(5, TimeSpan.FromSeconds(2)));
                    endpoint.ConfigureConsumer<AdSummaryChangedHandler>(context);
                });

                cfg.ReceiveEndpoint(options.RegistrationQueue, endpoint =>
                {
                    endpoint.ConfigureConsumeTopology = false;
                    endpoint.UseRawJsonSerializer(RawSerializerOptions.AnyMessageType, isDefault: true);
                    endpoint.PrefetchCount = 1;
                    endpoint.PublishFaults = false;

                    // Deserialization failures already produce a sanitized report. Never copy raw input.
                    endpoint.DiscardSkippedMessages();
                    endpoint.ConfigureError(pipe => pipe.UseExecuteAsync(error =>
                        MessageExceptionHandler.HandleAsync(error, options.RegistrationQueue)));
                    endpoint.ConfigureConsumer<RegistrationEventHandler>(context);
                });
            });
        });

        return services;
    }
}

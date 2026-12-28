using BuildingBlocks.Messaging.Events.AdService;
using MassTransit;
using ProfileService.Domain.ValueObjects;
using ProfileService.Infrastructure.Postgres.Data;

namespace ProfileService.Infrastructure.MessageBus.EventHandlers;

public sealed class AdSummaryChangedHandler(AdSnapshotProjection projection) : IConsumer<AdSummaryChanged>
{
    public Task Consume(ConsumeContext<AdSummaryChanged> context)
    {
        var message = context.Message;
        var car = message.Car is { } c
            ? CarSnapshot.Of(c.Brand, c.Model, c.Generation, c.Year, c.DriveType, c.TransmissionType,
                c.EngineVolume, c.FuelType, c.BodyType).Value
            : null;
        var price = message.Price is { } p
            ? Money.Of(Currency.Of(p.Currency).Value, p.Amount).Value
            : null;
        var snapshot = AdSnapshot.Of(message.AdId.ToString(), message.Status, message.Title, car, price,
            message.DisplayName, message.PhoneNumber, message.Revision).Value;

        return projection.ApplyAsync(message.OwnerId, snapshot, context.CancellationToken);
    }
}
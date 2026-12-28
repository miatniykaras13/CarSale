using System.ComponentModel.DataAnnotations;
using BuildingBlocks.Messaging.Events.AdService;

namespace AdService.Infrastructure.MessageBus;

public sealed class RabbitMQOptions
{
    [Required]
    public required string Host { get; init; }

    [Required]
    public required string Username { get; init; }

    [Required]
    public required string Password { get; init; }

    [Required]
    public string AdSummaryQueue { get; init; } = AdSummaryChanged.Queue;
}